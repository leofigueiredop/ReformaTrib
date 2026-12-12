using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Options;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rnv.McpAgent;

public class AgentWorker : BackgroundService
{
    private readonly AgentConfig _config;
    private readonly DbAdapter _db;
    private readonly ILogger<AgentWorker> _logger;
    private HubConnection? _conn;
    private readonly HttpClient _http;
    private readonly HashSet<string> _slAllowedHosts;
    private readonly string _slBaseUrl;
    private readonly string _slBaseAuthority;
    private string? _slCookie;

    public AgentWorker(IOptions<AgentConfig> config, DbAdapter db, ILogger<AgentWorker> logger)
    {
        _config = config.Value;
        _db = db;
        _logger = logger;

        _slBaseUrl = (_config.SlBaseUrl ?? "").Trim().TrimEnd('/');
        _slBaseAuthority = Uri.TryCreate(_slBaseUrl, UriKind.Absolute, out var u) ? u.Authority : "";
        _slAllowedHosts = new HashSet<string>(
            (_config.SlAllowedHosts ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);

        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            // Service Layer interno costuma usar certificado self-signed; liga por tenant, não por padrão.
            SslOptions = _config.SlIgnoreCertValidation
                ? new SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = static (_, _, _, _) => true,
                }
                : null,
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MCP-Agent v1.0.0 iniciado. Tenant: {Tenant}", _config.TenantId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAsync(stoppingToken);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                LogRedacted(ex, "Falha na conexão com o brain. Retry em 10s...");
                try { if (_conn != null) await _conn.DisposeAsync(); } catch { }
                _conn = null;
                try { await Task.Delay(10_000, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }
    }

    // P0-2a: exceções do SignalR frequentemente citam a URL de conexão (que leva ?token=…) na
    // mensagem e na pilha. Quando há segredo no texto, logamos a versão redigida e o tipo da
    // exceção em vez do objeto original; a resposta ao brain continua exMessage, que nunca
    // carregou credencial (o cookie de sessão fica aqui no agent).
    private void LogRedacted(Exception ex, string message)
    {
        if (!LogSafe.HasSecret(ex.ToString())) { _logger.LogError(ex, "{Message}", message); return; }
        _logger.LogError("{Message} ({Type}): {Detail}", message, ex.GetType().Name, LogSafe.Text(ex.Message));
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        var url = $"{_config.BrainUrl.TrimEnd('/')}/hubs/agents?token={Uri.EscapeDataString(_config.BrainToken)}";
        _conn = new HubConnectionBuilder()
            .WithUrl(url)
            .WithKeepAliveInterval(TimeSpan.FromSeconds(15))
            .WithServerTimeout(TimeSpan.FromSeconds(60))
            .AddJsonProtocol(o =>
            {
                o.PayloadSerializerOptions.PropertyNameCaseInsensitive = true;
                o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            })
            .WithAutomaticReconnect(new[] { TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30) })
            .Build();

        _conn.Reconnected += async (_) => await RegisterAsync();

        _conn.On<QueryRequest, QueryResult>("RunQuery", async req =>
        {
            try
            {
                var guard = QueryGuard.Validate(req.Sql);
                if (!guard.Ok) return new QueryResult(null, $"QueryGuard: {guard.Reason}");
                var rows = await _db.QueryAsync(req.Sql, req.Params, req.MaxRows);
                return new QueryResult(rows, null);
            }
            catch (Exception ex) { LogRedacted(ex, "RunQuery falhou"); return new QueryResult(null, ex.Message); }
        });

        _conn.On<MutateRequest, MutateResult>("RunMutate", async req =>
        {
            try
            {
                var guard = MutationGuard.Validate(req.Sql);
                if (!guard.Ok) return new MutateResult(null, $"MutationGuard: {guard.Reason}");
                var n = await _db.MutateAsync(req.Sql, req.Params);
                return new MutateResult(n, null);
            }
            catch (Exception ex) { LogRedacted(ex, "RunMutate falhou"); return new MutateResult(null, ex.Message); }
        });

        // Lote atômico: TODAS as statements passam pelo MutationGuard antes de qualquer transação
        // ser aberta — uma statement proibida no meio do lote não pode chegar ao banco nem deixar
        // transação pendurada na conexão reutilizada.
        _conn.On<MutateBatchRequest, MutateBatchResult>("RunMutateBatch", async req =>
        {
            var stmts = req.Statements as IReadOnlyList<MutateStatement> ?? Array.Empty<MutateStatement>();
            if (stmts.Count == 0) return new MutateBatchResult(null, "MutationGuard: lote vazio", false);
            // Teto do roadmap (batch cap 200, spike S-BATCH ainda não medido na caixa do cliente):
            // o relay tem 70s e uma transação longa demais segura lock no cadastro do cliente.
            // Recusar aqui é mais honesto do que estourar o timeout no meio do lote.
            if (stmts.Count > 200)
                return new MutateBatchResult(null,
                    $"MutationGuard: lote de {stmts.Count} statements acima do teto de 200 — divida em partes. Nenhuma transação foi aberta.", false);
            for (var i = 0; i < stmts.Count; i++)
            {
                var guard = MutationGuard.Validate(stmts[i].Sql);
                if (!guard.Ok)
                    return new MutateBatchResult(null,
                        $"MutationGuard: statement {i + 1} de {stmts.Count} recusada antes de abrir a transação — {guard.Reason}", false);
            }
            try
            {
                var (rows, rolledBack, error) = await _db.MutateBatchAsync(
                    stmts.Select(s => (s.Sql, s.Params)).ToList());
                return new MutateBatchResult(rows, error, rolledBack);
            }
            catch (Exception ex) { LogRedacted(ex, "RunMutateBatch falhou"); return new MutateBatchResult(null, ex.Message, false); }
        });

        _conn.On<SlRelayRequest, SlRelayResult>("RunSlRelay", async req =>
        {
            try { return await RelayAsync(req); }
            catch (Exception ex) { LogRedacted(ex, "RunSlRelay falhou"); return new SlRelayResult(null, ex.Message); }
        });

        await _conn.StartAsync(ct);
        await RegisterAsync();
        // P0-2a: `url` carrega ?token=… (registro no hub). O Console do serviço vai para stdout,
        // redirect do instalador e EventLog — logar cru faria do log do cliente uma cópia da
        // credencial. Logamos a URL redigida; o tenant já está na linha de boot.
        _logger.LogInformation("Conectado ao brain: {Url}", LogSafe.Url(url));

        _ = HeartbeatLoop(ct);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _conn.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        using var reg = ct.Register(() => { closed.TrySetResult(); try { _conn.DisposeAsync(); } catch { } });
        await closed.Task;
    }

    private async Task RegisterAsync()
    {
        if (_conn == null) return;
        await _conn.InvokeAsync("Register", new
        {
            tenantId = _config.TenantId,
            dbType = _config.DbType,
            agentVersion = "1.0.0",
            schema = _config.HanaSchema,
            // Um único capability por enquanto: o brain só oferece o lote atômico a um agent que
            // declara RunMutateBatch. Agent antigo não manda o campo → brain cai no laço
            // statement-a-statement em vez de falhar a escrita inteira.
            capabilities = new[] { "mutate_batch" },
        });
    }

    private async Task HeartbeatLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _conn?.State == HubConnectionState.Connected)
        {
            try { await Task.Delay(30_000, ct); } catch (OperationCanceledException) { return; }
            try { await _conn!.InvokeAsync("Heartbeat"); } catch { /* reconnect handles it */ }
        }
    }

    // O host de SlBaseUrl é sempre permitido; URL absoluta só passa se estiver na allowlist.
    private bool SlHostAllowed(string authority) =>
        string.Equals(authority, _slBaseAuthority, StringComparison.OrdinalIgnoreCase)
        || _slAllowedHosts.Contains(authority);

    private (string? Url, string? Error) ResolveSlUrl(string? requested)
    {
        if (_slBaseUrl.Length == 0)
            return (null, "Service Layer desligado neste agent (Agent:SlBaseUrl vazio no appsettings).");

        if (string.IsNullOrWhiteSpace(requested)) return (_slBaseUrl + "/", null);

        if (Uri.TryCreate(requested, UriKind.Absolute, out var abs))
        {
            if (!SlHostAllowed(abs.Authority))
                return (null, $"Host bloqueado pelo agent: {abs.Authority}. Permitidos: {string.Join(", ", new[] { _slBaseAuthority }.Concat(_slAllowedHosts))}");
            return (abs.ToString(), null);
        }

        return (_slBaseUrl + "/" + requested.TrimStart('/'), null);
    }

    private async Task<SlRelayResult> RelayAsync(SlRelayRequest req)
    {
        var (url, urlError) = ResolveSlUrl(req.Url);
        if (url is null || urlError != null) return new SlRelayResult(null, urlError ?? "URL do Service Layer inválida.");

        var method = string.IsNullOrWhiteSpace(req.Method) ? "GET" : req.Method.Trim();
        // O cookie de sessão só acompanha chamadas à base configurada: um host allowlisted
        // diferente não recebe a credencial do tenant.
        var isBase = url.StartsWith(_slBaseUrl, StringComparison.OrdinalIgnoreCase);
        var credenciado = isBase && !string.IsNullOrWhiteSpace(_config.SlUserName);

        string? cookie = null;
        if (credenciado)
        {
            cookie = _slCookie ?? await LoginAsync();
            if (cookie == null)
                return new SlRelayResult(null, "Service Layer: login falhou. Confira Agent:SlCompanyDb / SlUserName / SlPassword no appsettings do agent.");
        }

        var (status, text) = await SendAsync(url, method, req.Headers, req.Body, cookie);

        // Sessão expirada no meio da operação: renova uma única vez e repete.
        if (status == 401 && cookie != null)
        {
            _slCookie = null;
            cookie = await LoginAsync();
            if (cookie != null) (status, text) = await SendAsync(url, method, req.Headers, req.Body, cookie);
        }

        return new SlRelayResult(new RelayStatus(status, Cap(text), new List<string>()), null);
    }

    private async Task<string?> LoginAsync()
    {
        var payload = JsonSerializer.Serialize(new
        {
            CompanyDB = _config.SlCompanyDb,
            UserName = _config.SlUserName,
            Password = _config.SlPassword,
        });

        using var resp = await _http.PostAsync(_slBaseUrl + "/Login", new StringContent(payload, Encoding.UTF8, "application/json"));
        if (!resp.IsSuccessStatusCode)
        {
            // O corpo do erro não é logado nem devolvido: pode ecoar a requisição com a senha.
            _logger.LogWarning("Service Layer Login HTTP {Status} em {Base}", (int)resp.StatusCode, _slBaseUrl);
            return null;
        }

        _slCookie = resp.Headers.TryGetValues("Set-Cookie", out var sc)
            ? sc.FirstOrDefault(c => c.StartsWith("B1SESSION=", StringComparison.OrdinalIgnoreCase))
            : null;
        return _slCookie;
    }

    private async Task<(int Status, string? Text)> SendAsync(string url, string method, Dictionary<string, string>? headers, string? body, string? cookie)
    {
        using var msg = new HttpRequestMessage(new HttpMethod(method), url);
        if (headers != null)
            foreach (var h in headers)
            {
                // Cookie vem da sessão do agent, nunca do brain.
                if (string.Equals(h.Key, "Cookie", StringComparison.OrdinalIgnoreCase)) continue;
                if (!msg.Headers.TryAddWithoutValidation(h.Key, h.Value))
                    msg.Content ??= new StringContent("");
            }
        if (!string.IsNullOrEmpty(body))
            msg.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (!string.IsNullOrEmpty(cookie))
            msg.Headers.TryAddWithoutValidation("Cookie", cookie);

        using var resp = await _http.SendAsync(msg, HttpCompletionOption.ResponseContentRead);
        var text = await resp.Content.ReadAsStringAsync();
        return ((int)resp.StatusCode, text);
    }

    private string? Cap(string? text)
    {
        var cap = _config.SlMaxResponseChars;
        if (text is null || cap <= 0 || text.Length <= cap) return text;
        return text[..cap] + $"\n…[resposta truncada pelo agent em {cap} chars]";
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        if (_conn != null) await _conn.DisposeAsync();
        await _db.CloseAsync();
        await base.StopAsync(ct);
    }
}
