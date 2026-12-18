using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Rnv.McpAgent.DiApi;

/// <summary>
/// Sessão DI API numa thread STA dedicada. Portado de
/// DynamikOS/b1-connector/agent/Sap/DiApiSession.cs (SOMENTE LEITURA).
///
/// A DI API é COM in-proc e NÃO é thread-safe: todo call — Connect, Recordset, objeto de negócio —
/// passa por esta fila, um comando por vez, no apartamento STA (mesmo padrão que já foi a campo).
///
/// Honestidade de timeout: o prazo devolve erro ao brain mas NÃO aborta o call COM em voo — abortar
/// um call COM pendurado é pior do que segurar a fila. O próximo comando continua esperando na fila,
/// e é isso que o consultor precisa ler na mensagem ("operação anterior ainda em voo"), não um
/// resultado vazio que se parece com "não existe".
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DiApiSession : IDisposable
{
    private sealed class Job
    {
        public Func<object?> Work = null!;
        public TaskCompletionSource<object?> Tcs = null!;
        public string Command = "";
    }

    private readonly AgentConfig _cfg;
    // O que vai efetivamente para o Company. Começa sendo _cfg; "connect" troca por uma cópia com
    // overrides de endereço, que passa a valer para as próximas reconexões também.
    private AgentConfig _effective;
    private readonly ILogger? _log;
    private readonly BlockingCollection<Job> _queue = new();
    private readonly Thread _thread;
    private object? _company;
    private int _connected;   // 0/1, lido de outras threads
    private int _sapVersion;
    private IReadOnlyList<string> _lastSetupSkipped = Array.Empty<string>();
    private int _lastConnectReturn;   // o "ret" do último Connect; só tem significado se ConnectAttempted
    private int _connectAttempts;

    // Sobrevive ao Connect que falha de propósito: é o que o status conta para o brain depois de um
    // -132, quando não há console nem arquivo de log na caixa para ler o LogWarning.
    public IReadOnlyList<string> LastSetupSkipped => _lastSetupSkipped;
    public int LastConnectReturn => Volatile.Read(ref _lastConnectReturn);

    /// <summary>Quantas tentativas de Connect este processo já fez. Sem isto, "lastConnectReturn: 0"
    /// significa ao mesmo tempo "nunca tentou" e "conectou" — e medido 17/12 eu li 0 + sapConnected
    /// false como sucesso. O veredito só vale acompanhado desta contagem.</summary>
    public bool ConnectAttempted => Volatile.Read(ref _connectAttempts) > 0;

    public bool Connected => Volatile.Read(ref _connected) == 1;
    public int SapVersion => Volatile.Read(ref _sapVersion);
    public string CompanyDb => _effective.DiApiCompanyDb;

    /// <summary>A config que o agent usa de fato: o appsettings.json, ou a cópia com overrides que o
    /// último "connect" aplicou. É o que o status tem de ecoar, senão "conectou" passa a significar
    /// qualquer coisa.</summary>
    public AgentConfig Effective => _effective;

    /// <summary>true quando "connect" trocou o endereço — o appsettings da caixa NÃO diz o que está
    /// valendo, e uma sessão com overrides sobrevive ao comando que a criou.</summary>
    public bool UsingAddressOverrides => !ReferenceEquals(_effective, _cfg);

    public DiApiSession(AgentConfig cfg, ILogger? log = null)
    {
        _cfg = cfg;
        _effective = cfg;
        _log = log;
        _thread = new Thread(Pump) { IsBackground = true, Name = "Rnv.McpAgent.DIAPI" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>
    /// Enfileira um comando DI API. `payloadJson` é o objeto de argumentos do comando (nunca gravado
    /// em log pelo chamador com credencial — só o agent vê isso, e a senha nunca vai para lá).
    /// </summary>
    public async Task<object?> ExecuteAsync(string command, string? payloadJson, int timeoutMs)
    {
        if (!OperatingSystem.IsWindows())
            throw new DiApiException(0,
                $"DI API exige Windows com o client SAP (DI API) instalado — este agente está em {RuntimeInformation.OSDescription}. " +
                "Nenhuma operação foi enviada ao SAP.");

        var job = new Job
        {
            Command = command,
            Work = () => DiApiExecutor.Execute(this, _cfg, command, payloadJson),
            Tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        _queue.Add(job);

        using var cts = new CancellationTokenSource(timeoutMs);
        await using var reg = cts.Token.Register(() => job.Tcs.TrySetCanceled());
        try
        {
            return await job.Tcs.Task;
        }
        catch (OperationCanceledException)
        {
            throw new DiApiException(0,
                $"Timeout: o comando '{command}' não terminou em {timeoutMs}ms no agente. " +
                "O call DI API continua em voo e os próximos aguardam na fila — confira no SAP se a operação " +
                "chegou a gravar antes de repetir.");
        }
    }

    private void Pump()
    {
        foreach (var job in _queue.GetConsumingEnumerable())
        {
            try
            {
                job.Tcs.TrySetResult(job.Work());
            }
            catch (COMException ex) when (IsFatalCom(ex))
            {
                // COM morreu (RPC/servidor): descarta a company; o próximo comando reconecta.
                SafeDisconnect();
                job.Tcs.TrySetException(new DiApiException(ex.HResult,
                    $"DI API/COM indisponível (HRESULT 0x{ex.HResult:X8}): {ex.Message}"));
            }
            catch (Exception ex)
            {
                job.Tcs.TrySetException(ex);
            }
        }
    }

    private static bool IsFatalCom(COMException ex)
    {
        // RPC_S_SERVER_UNAVAILABLE / RPC_S_CALL_FAILED / RPC_E_DISCONNECTED / CO_E_OBJNOTCONNECTED
        var h = (uint)ex.HResult;
        return h is 0x800706BA or 0x800706BE or 0x80010108 or 0x800401FD;
    }

    /// <summary>Só na thread da sessão. Conecta na primeira necessidade e reusa a sessão.</summary>
    public object EnsureConnected()
    {
        if (_company == null || !Connected) ConnectOnThread(force: false);
        return _company!;
    }

    /// <summary>Só na thread da sessão.</summary>
    public void ConnectOnThread(bool force)
    {
        if (Connected && !force) return;
        SafeDisconnect();

        var company = Com.Create("SAPbobsCOM.Company");
        var cfg = _effective;
        try
        {
            var skipped = CompanySetup.Apply(company, cfg);
            _lastSetupSkipped = skipped;
            if (skipped.Count > 0)
                _log?.LogWarning("DI API: este registro do Company não expõe {Skipped}.", string.Join(", ", skipped));
        }
        catch (DiApiException ex)
        {
            // Sem o prefixo, um membro ausente no Company (connect) e um ausente no Recordset (query)
            // chegam ao brain com a mesma cara.
            SapError.Release(company);
            throw new DiApiException(ex.Code, $"Company antes do Connect — {ex.Message}");
        }

        var ret = Convert.ToInt32(Com.Invoke(company, "Connect"));
        Volatile.Write(ref _connectAttempts, Volatile.Read(ref _connectAttempts) + 1);
        Volatile.Write(ref _lastConnectReturn, ret);
        if (ret != 0)
        {
            // O código do Connect é o fato; a descrição é o significado.
            var (code, msg) = SapError.Read(company, ret);
            SapError.Release(company, disconnect: true);
            throw new DiApiException(code,
                $"Company.Connect falhou (código DI API {ret}): {msg}. " +
                $"Empresa \"{cfg.DiApiCompanyDb}\" @ {cfg.DiApiServer}.");
        }

        _company = company;
        try { Volatile.Write(ref _sapVersion, Convert.ToInt32(Com.Get(company, "Version"))); }
        catch { /* versão é informativa */ }
        Volatile.Write(ref _connected, 1);
        _log?.LogInformation("DI API conectada: empresa {CompanyDb} @ {Server} (versão SAP {Version}).",
            LogSafe.Text(cfg.DiApiCompanyDb), LogSafe.Text(cfg.DiApiServer), SapVersion);
    }

    /// <summary>Só na thread da sessão.</summary>
    public void DisconnectOnThread() => SafeDisconnect();

    /// <summary>Só na thread da sessão. Troca o endereço usado pelo Company (nunca a credencial —
    /// quem constrói a cópia é DiApiExecutor.Connect, que recusa campos de senha).</summary>
    public void UseAddressOverridesOnThread(AgentConfig effective) => Volatile.Write(ref _effective, effective);

    /// <summary>Só na thread da sessão: volta para o appsettings.json. Um experimento que falhou não
    /// pode deixar a sessão apontando para o endereço errado.</summary>
    public void ResetAddressOverridesOnThread() => Volatile.Write(ref _effective, _cfg);

    /// <summary>
    /// Só na thread da sessão. Responde quais membros o SAPbobsCOM.Company DESTA caixa expõe, num
    /// Company novo e SEM Connect: é a única forma de saber se existe uma propriedade de porta do
    /// tenant antes de mandar alguém procurar no client. Get com argumento de método devolve erro que
    /// não é "ausente" — classificado como "existe" porque o dispatch reconheceu o nome.
    /// </summary>
    public Dictionary<string, string> ProbeMembersOnThread(IEnumerable<string> names)
    {
        var found = new Dictionary<string, string>();
        var company = Com.Create("SAPbobsCOM.Company");
        try
        {
            foreach (var n in names)
            {
                if (found.ContainsKey(n)) continue;
                try
                {
                    Com.Get(company, n);
                    found[n] = "existe";
                }
                catch (DiApiException ex) when (Com.IsMemberAbsent(ex.Code)) { found[n] = "ausente"; }
                catch (DiApiException ex) { found[n] = $"existe (getter devolveu 0x{ex.Code:X8})"; }
                catch (Exception ex) { found[n] = $"existe ({ex.GetType().Name})"; }
            }
        }
        finally { SapError.Release(company); }
        return found;
    }

    private void SafeDisconnect()
    {
        var c = _company;
        _company = null;
        Volatile.Write(ref _connected, 0);
        SapError.Release(c, disconnect: true);
    }

    public void Dispose()
    {
        try { _queue.CompleteAdding(); } catch { /* melhor esforço */ }
        try
        {
            // A thread é IsBackground=true, então ela morre com o processo. O Join é só para dar
            // chance a um comando em fila de terminar e para logar quando a STA está ocupada no
            // shutdown do SCM — não travar a parada do serviço é mais importante que o ultimo call.
            if (!_thread.Join(TimeSpan.FromSeconds(5))) _log?.LogWarning("DI API: thread STA ainda ocupada no shutdown.");
        }
        catch { /* melhor esforço */ }
        SafeDisconnect();
        _queue.Dispose();
    }
}
