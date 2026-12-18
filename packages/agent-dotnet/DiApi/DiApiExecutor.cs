using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using Rnv.Sap.DiApi;

namespace Rnv.McpAgent.DiApi;

/// <summary>
/// Executa os comandos DI API. Portado da estrutura de
/// DynamikOS/b1-connector/agent/Sap/DiApiExecutor.cs (SOMENTE LEITURA), com a superfície
/// INTENCIONALMENTE menor.
///
/// Todo call roda na thread STA do DiApiSession (a DI API não é thread-safe), um comando por vez.
///
/// O que NÃO foi portado, de propósito:
///   * `invoke` (escape hatch que chamava qualquer método do Company/objeto): com ele, qualquer guarda
///     desta classe é decorativa — a IA alcançaria Remove(), Cancel(), métodos de licença e o que mais
///     o registro expuser. Quem precisa de um call novo pede um comando novo, com guarda.
///   * `object.cancel` / `object.close`: cancelamento de documento tem consequência fiscal e ainda não
///     foi ensaiado em nenhuma base.
///
/// `object.remove` foi exposto a pedido (Leo/Renan, 18/12) para os códigos de imposto duplicados: passa
/// pelo mesmo gate de prévia + confirm do brain e o SAP continua sendo quem decide — Remove() em
/// cadastro já usado em documento devolve código e mensagem, que viram erro legível via CheckResult.
///
/// `tcd.*` (determinação de código de imposto, TCD1–TCD5) está em TcdExecutor: não é objeto de negócio,
/// vive num serviço COM próprio e por isso não passa pelo GetBusinessObject. `tcd.probe` despacha antes
/// do EnsureConnected porque "o registro COM desta caixa tem o serviço?" tem de responder mesmo com a
/// empresa errada na config.
///
/// Requisito do Leo (15/12): "passando pelo DIAPI ele vai rodar as transactions etc do sap" — quem
/// grava é o ERP, pela DI API, nunca INSERT/UPDATE em OINV/RINVO9.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DiApiExecutor
{
    public static readonly string[] ReadCommands =
        { "status", "connect", "query", "object.get", "tcd.probe", "tcd.list", "tcd.get" };
    public static readonly string[] WriteCommands = { "object.add", "object.update", "object.remove", "tcd.update",
        "taxcode.create", "taxcode.update", "taxcode.block", "taxcode.unblock" };

    private static readonly Regex IsoDate = new(@"^\d{4}-\d{2}-\d{2}([T ].*)?$", RegexOptions.Compiled);

    // O teto existe porque o x86 tem 4 GB de espaço de endereçamento: um DoQuery que devolva
    // milhões de linhas não é "lento", é OutOfMemory no processo do cliente.
    private const int DefaultMaxRows = 200;
    private const int HardMaxRows = 5000;

    // `ct` é o prazo do chamador: não aborta call COM em voo (pior do que segurar a fila), mas faz
    // um lote fiscal PARAR de iniciar códigos novos depois de expirado. `tracker` registra o
    // progresso do lote para o timeout poder responder "o que já gravou, o que está em voo".
    public static object? Execute(DiApiSession session, AgentConfig cfg, string command, string? payloadJson,
        CancellationToken ct = default, TaxCodeBatchTracker? tracker = null)
    {
        var name = (command ?? "").Trim().ToLowerInvariant();
        var payload = ParsePayload(payloadJson);

        // status não exige Connect: é a pergunta "a DI API desta caixa existe?" e ela precisa
        // continuar respondendo quando a empresa está errada na config.
        if (name == "status") return Status(session, cfg);

        // connect também despacha antes do EnsureConnected: ele É o Connect, e precisa poder ser
        // chamado quando a sessão está caída (foi para isso que ele existe).
        if (name == "connect") return Connect(session, cfg, payload);

        // tcd.probe pergunta se o registro COM desta caixa tem o serviço de determinação. Não passa
        // por EnsureConnected porque "está registrado?" tem de responder mesmo com a empresa errada
        // na config — foi assim que o -132 da Casa foi fechado sem console na máquina do cliente.
        if (name == "tcd.probe") return TcdExecutor.Probe();

        var company = session.EnsureConnected();

        // Override de endereço é experimento vivo: gravação tem de acontecer na empresa que o
        // appsettings.json da caixa nomeia, não numa que uma chamada "connect" anterior apontou.
        if ((name == "object.add" || name == "object.update" || name == "object.remove" || name == "remove"
                || name == "tcd.update" || name.StartsWith("taxcode.", StringComparison.Ordinal))
            && session.UsingAddressOverrides)
            throw new DiApiException(0,
                "Gravação recusada — esta sessão DI API está conectada com override de endereço vindo do comando " +
                "\"connect\" (o status mostra addressOverrides). Grave a forma que funcionou no appsettings.json " +
                "e reinicie o serviço, ou mande {\"command\":\"connect\",\"payloadJson\":\"{\\\"reset\\\":true}\"} " +
                "para voltar ao arquivo. Nada foi enviado ao SAP.");

        switch (name)
        {
            case "query": return Query(company, payload, cfg);
            case "object.get": return ObjectGet(company, payload, cfg);
            case "object.add": return ObjectAdd(company, payload);
            case "object.update": return ObjectUpdate(company, payload);
            case "object.remove":
            case "remove":
                return ObjectRemove(company, payload);
            case "tcd.list": return TcdExecutor.List(ConfiguredCap(cfg));
            case "tcd.get": return TcdExecutor.Get(company, payload);
            case "tcd.update": return TcdExecutor.Update(company, payload);
            case "taxcode.create":
            case "taxcode.update":
            case "taxcode.block":
            case "taxcode.unblock":
                return TaxCodeRun(company, name, payloadJson, ct, tracker);
            case "object.cancel":
            case "object.close":
            case "invoke":
                throw new DiApiException(0,
                    $"Comando '{name}' não exposto nesta versão do agente. Suportados: " +
                    $"{string.Join(", ", ReadCommands.Concat(WriteCommands))}.");
            default:
                throw new DiApiException(0,
                    $"Comando desconhecido: '{command}'. Suportados: {string.Join(", ", ReadCommands.Concat(WriteCommands))}.");
        }
    }

    // 0 ou negativo na config = usar o padrão do agente (nunca ilimitado: x86 tem 4 GB de endereçamento).
    private static int ConfiguredCap(AgentConfig cfg) =>
        cfg.DiApiMaxRows > 0 ? Math.Min(cfg.DiApiMaxRows, HardMaxRows) : DefaultMaxRows;

    private static object Status(DiApiSession session, AgentConfig cfg)
    {
        // O que a sessão está USANDO, não o que o arquivo diz: depois de um "connect" com overrides,
        // o appsettings da caixa e a realidade divergem e o status mentiria sobre o veredito.
        var eff = session.Effective;
        return new Dictionary<string, object?>
        {
            ["agent"] = "rnv-mcp-agent/1.0.0",
            ["diApi"] = true,
            ["sapConnected"] = session.Connected,
            ["sapVersion"] = session.Connected ? session.SapVersion : (int?)null,
            ["companyDb"] = eff.DiApiCompanyDb,
            ["server"] = eff.DiApiServer,
            ["dbServerType"] = eff.DiApiDbType,
            ["language"] = eff.DiApiLanguage,
            ["licenseServer"] = eff.DiApiLicenseServer,
            ["sldServer"] = CompanySetup.EffectiveSldUrl(eff),
            ["trustedConnection"] = eff.DiApiUseTrusted,
            // Diagnóstico remoto: sem console nem arquivo de log na caixa, isto é o único jeito de saber
            // quais membros o registro COM aceitou e o que o Connect respondeu da última vez.
            ["dbUserSet"] = !string.IsNullOrWhiteSpace(eff.DiApiDbUserName),
            ["dbPasswordSet"] = !string.IsNullOrWhiteSpace(eff.DiApiDbPassword),
            ["setupSkipped"] = session.LastSetupSkipped,
            ["lastConnectReturn"] = session.ConnectAttempted ? session.LastConnectReturn : (int?)null,
            ["connectAttempted"] = session.ConnectAttempted,
            ["addressOverrides"] = session.UsingAddressOverrides ? "sim (último connect trocou o endereço; appsettings intocado)" : (object?)null,
            // Nunca: senha da empresa, senha do SQL, token do brain. Esta resposta vai ao brain e daí ao cliente.
        };
    }

    /// <summary>
    /// Tenta um Company.Connect com outro formato de endereço e devolve o resultado como DADO, não como
    /// erro: o objetivo é varrer as formas que o DI API aceita sem editar appsettings.json + reiniciar
    /// serviço na caixa do cliente a cada tentativa. Credencial não é configurável por aqui — só endereço.
    /// Connect que falha volta para o appsettings, para um experimento ruim não deixar a sessão apontando
    /// para lugar nenhum.
    /// </summary>
    private static object Connect(DiApiSession session, AgentConfig cfg, JsonElement p)
    {
        var applied = new Dictionary<string, object?>();
        foreach (var key in OverridableKeys)
        {
            if (!p.TryGetProperty(key, out var v)) continue;
            applied[key] = v.ValueKind == JsonValueKind.True ? true
                : v.ValueKind == JsonValueKind.False ? false
                : (object?)v.GetString();
        }
        var wantsReset = p.TryGetProperty("reset", out var r) && r.ValueKind == JsonValueKind.True;
        if (applied.Count == 0 && !wantsReset && !p.TryGetProperty("members", out _))
            throw new DiApiException(0,
                "connect exige pelo menos um de " + string.Join("/", OverridableKeys) +
                ", ou {\"reset\":true} para voltar ao appsettings, ou \"members\":[...] — sem nada a mudar, use status.");

        var probe = p.TryGetProperty("members", out var m) && m.ValueKind == JsonValueKind.Array
            ? m.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!)
                  .Where(ProbeSafe).Distinct().Take(40).ToList()
            : (List<string>?)null;

        Dictionary<string, string>? members = null;
        if (probe is { Count: > 0 }) members = session.ProbeMembersOnThread(probe);

        if (applied.Count == 0)
        {
            // reset sem endereço: volta para o arquivo e reconecta, porque a sessão pode estar pendurada
            // no endereço do experimento anterior.
            if (wantsReset && session.UsingAddressOverrides)
            {
                session.ResetAddressOverridesOnThread();
                try
                {
                    session.ConnectOnThread(force: true);
                    return new Dictionary<string, object?>
                    { ["resetado"] = "appsettings.json", ["connected"] = true, ["ret"] = 0,
                      ["members"] = members };
                }
                catch (Exception ex)
                {
                    return new Dictionary<string, object?>
                    { ["resetado"] = "appsettings.json", ["connected"] = false,
                      ["ret"] = ex is DiApiException d ? d.Code : (int?)null, ["erro"] = ex.Message,
                      ["members"] = members };
                }
            }
            return new Dictionary<string, object?> { ["members"] = members, ["tentativas"] = 0 };
        }

        var eff = cfg.WithDiAddressOverrides(
            Str(applied, "server"), Str(applied, "companyDb"), Str(applied, "dbServerType"),
            Str(applied, "language"), Str(applied, "licenseServer"), Str(applied, "sldServer"),
            Bool(applied, "trustedConnection"));
        session.UseAddressOverridesOnThread(eff);

        var attempt = new Dictionary<string, object?>
        {
            ["applied"] = applied,
            ["effective"] = new Dictionary<string, object?>
            {
                ["server"] = eff.DiApiServer, ["companyDb"] = eff.DiApiCompanyDb,
                ["sldServer"] = CompanySetup.EffectiveSldUrl(eff), ["licenseServer"] = eff.DiApiLicenseServer,
                ["dbServerType"] = eff.DiApiDbType, ["trustedConnection"] = eff.DiApiUseTrusted,
            },
        };
        if (members is not null) attempt["members"] = members;

        try
        {
            session.ConnectOnThread(force: true);
            attempt["connected"] = true;
            attempt["ret"] = 0;
            attempt["sapVersion"] = session.SapVersion;
            attempt["setupSkipped"] = session.LastSetupSkipped;
            attempt["atencao"] = "as próximas leituras desta sessão usam este endereço, não o appsettings.json " +
                "da caixa — Grave a forma que funcionou no arquivo e reinicie o serviço, ou use {\"reset\":true}. " +
                "Enquanto vale override, o agente recusa gravação no ERP.";
            return attempt;
        }
        catch (Exception ex)
        {
            // Veredito do experimento é resposta, não falha da ferramenta — senão o brain mostra o
            // erro cru e quem varre as formas perde a comparação entre tentativas.
            session.ResetAddressOverridesOnThread();
            attempt["connected"] = false;
            attempt["ret"] = ex is DiApiException d ? d.Code : (int?)null;
            attempt["erro"] = ex.Message;
            attempt["setupSkipped"] = session.LastSetupSkipped;
            attempt["revertidoParaAppsettings"] = true;
            return attempt;
        }
    }

    // Endereço, nunca credencial: "userName"/"password"/"dbUserName"/"dbPassword" estão fora da lista
    // de propósito — quem muda credencial muda appsettings.json na caixa, com o Leo vendo.
    private static readonly string[] OverridableKeys =
    {
        "server", "companyDb", "dbServerType", "language", "licenseServer", "sldServer", "trustedConnection",
    };

    /// <summary>Nome de membro sondável: rejeita o que tem cara de credencial para o resultado não
    /// virar rota de leitura de senha no log do brain.</summary>
    private static bool ProbeSafe(string name)
    {
        var n = name.ToLowerInvariant();
        return !n.Contains("password") && !n.Contains("token") && !n.Contains("secret")
            && !n.Contains("credential") && !n.Contains("trusted");
    }

    private static string? Str(Dictionary<string, object?> d, string k) => d.TryGetValue(k, out var v) ? v as string : null;
    private static bool? Bool(Dictionary<string, object?> d, string k) => d.TryGetValue(k, out var v) ? v as bool? : null;

    // ── query: Recordset.DoQuery (SELECT; o guard é o mesmo do sapb1_query) ──
    private static object Query(object company, JsonElement p, AgentConfig cfg)
    {
        var sql = RequireString(p, "sql");
        var guard = QueryGuard.Validate(sql);
        if (!guard.Ok)
            throw new DiApiException(0, $"Consulta recusada pela DI API — {guard.Reason} " +
                "Recordset.DoQuery neste agente só aceita leitura.");

        var maxRows = OptionalInt(p, "maxRows") ?? ConfiguredCap(cfg);
        if (maxRows < 1 || maxRows > HardMaxRows)
            throw new DiApiException(0, $"maxRows entre 1 e {HardMaxRows} (recebido {maxRows}).");

        var rs = Com.Invoke(company, "GetBusinessObject", BoEnums.ObjectTypes["BoRecordset"])!; // 300
        try
        {
            var ok = Convert.ToInt32(Com.Invoke(rs, "DoQuery", sql));
            if (ok != 0)
            {
                var (code, msg) = LastError(company, ok);
                throw new DiApiException(code, $"Recordset.DoQuery falhou (DI API {ok}): {msg}");
            }

            var fields = Com.Get(rs, "Fields")!;
            var count = Convert.ToInt32(Com.Get(fields, "Count"));
            var names = new string[count];
            for (var i = 0; i < count; i++)
                names[i] = Convert.ToString(Com.Get(Com.Invoke(fields, "Item", i)!, "Name")) ?? $"col{i}";

            var rows = new List<Dictionary<string, object?>>();
            var truncated = false;
            while (!Convert.ToBoolean(Com.Get(rs, "EoF")))
            {
                if (rows.Count >= maxRows) { truncated = true; break; }
                var row = new Dictionary<string, object?>(count);
                for (var i = 0; i < count; i++)
                {
                    var f = Com.Invoke(fields, "Item", i)!;
                    row[names[i]] = Com.ToPlain(Com.Get(f, "Value"));
                }
                rows.Add(row);
                Com.Invoke(rs, "MoveNext");
            }
            return new Dictionary<string, object?>
            {
                ["rows"] = rows, ["rowCount"] = rows.Count, ["truncated"] = truncated, ["maxRows"] = maxRows,
            };
        }
        finally { SapError.Release(rs); }
    }

    // ── objetos de negócio ────────────────────────────────────────────────
    private static object ObjectGet(object company, JsonElement p, AgentConfig cfg)
    {
        var obj = GetBusinessObject(company, p);
        try
        {
            LoadByKey(company, obj, p);
            var result = new Dictionary<string, object?>();

            // fields omitido devolve nada: objeto de negócio do SAP tem centenas de membros e
            // serializar todos estouraria o relay. Lista explícita é também o que torna a prévia legível.
            if (p.TryGetProperty("fields", out var fieldNames) && fieldNames.ValueKind == JsonValueKind.Array)
            {
                foreach (var name in fieldNames.EnumerateArray())
                {
                    var n = name.GetString();
                    if (string.IsNullOrWhiteSpace(n)) continue;
                    result[n] = ReadField(obj, n);
                }
            }

            var response = new Dictionary<string, object?> { ["fields"] = result };
            if (p.TryGetProperty("lines", out var linesSpec) && linesSpec.ValueKind == JsonValueKind.Object)
            {
                var lineFields = linesSpec.TryGetProperty("fields", out var lf) && lf.ValueKind == JsonValueKind.Array
                    ? lf.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToList()
                    : new List<string>();
                var lines = Com.Get(obj, "Lines")!;
                var lineCount = Convert.ToInt32(Com.Get(lines, "Count"));
                var capped = Math.Min(lineCount, ConfiguredCap(cfg));
                var lineRows = new List<Dictionary<string, object?>>(capped);
                for (var i = 0; i < capped; i++)
                {
                    Com.Invoke(lines, "SetCurrentLine", i);
                    var row = new Dictionary<string, object?> { ["lineIndex"] = i };
                    foreach (var name in lineFields) row[name] = ReadField(lines, name);
                    lineRows.Add(row);
                }
                response["lineCount"] = lineCount;
                response["linesReturned"] = lineRows.Count;
                response["lines"] = lineRows;
            }
            return response;
        }
        finally { SapError.Release(obj); }
    }

    private static object ObjectAdd(object company, JsonElement p)
    {
        var obj = GetBusinessObject(company, p);
        try
        {
            ApplyData(obj, RequireObject(p, "data"));
            CheckResult(company, Com.Invoke(obj, "Add"), "Add");
            // A chave que o SAP aceitou vale mais que a do cache: GetNewObjectKey tem tipagem
            // diferente entre registros e é inútil justamente quando o Add não gravou nada. TryGet
            // porque objeto documental não tem Code/OID — um Add bem-sucedido não pode tombar na leitura.
            var code = Com.TryGet(obj, "Code");
            return new Dictionary<string, object?>
            {
                ["created"] = true,
                ["key"] = Com.ToPlain(code),
                ["code"] = Com.ToPlain(code),
                ["oid"] = Com.ToPlain(Com.TryGet(obj, "OID")),
            };
        }
        finally { SapError.Release(obj); }
    }

    private static object ObjectUpdate(object company, JsonElement p)
    {
        var obj = GetBusinessObject(company, p);
        try
        {
            LoadByKey(company, obj, p);
            var touched = new List<LineTouch>();
            ApplyData(obj, RequireObject(p, "data"), touched);
            CheckResult(company, Com.Invoke(obj, "Update"), "Update");
            var result = new Dictionary<string, object?>
            {
                ["updated"] = true,
                ["oid"] = Com.ToPlain(Com.TryGet(obj, "OID")),
                // Explicit counter: "updated: true" alone cannot be told apart from "updated the
                // header and ignored the lines" — that was the reported defect (Renan, 18/12).
                ["linesTouched"] = touched.Count,
            };
            if (touched.Count > 0) result["linesVerification"] = VerifyLines(obj, touched);
            return result;
        }
        finally { SapError.Release(obj); }
    }

    // Lote fiscal: um código por chamada Apply (mesma Company, mesma thread STA), em sequência.
    // O parser já validou o payload no brain antes do preview; aqui a validação é a mesma fonte
    // (TaxCodeBatch.Parse) para que um payload construído fora do fluxo não alcance o COM.
    private static object TaxCodeRun(object company, string command, string? payloadJson,
        CancellationToken ct, TaxCodeBatchTracker? tracker)
    {
        TaxCodeRequest request;
        try { request = TaxCodeBatch.Parse(command, payloadJson ?? "{}"); }
        catch (ArgumentException ex) { throw new DiApiException(0, ex.Message); }
        catch (JsonException) { throw new DiApiException(0, "payloadJson não é JSON válido."); }

        return TaxCodeBatch.Run(request,
            item => TaxCodeExecutor.Apply(company, command[8..], item, () => ct.IsCancellationRequested),
            () => ct.IsCancellationRequested,
            code => tracker?.Begin(request, code),
            outcome => tracker?.Complete(outcome));
    }

    internal sealed record LineTouch(int Index, List<(string Field, string Requested)> Fields);

    // Update() returning 0 says the ERP accepted the call, not what it stored. Reading each touched
    // line back is what separates "gravou" from "disse que gravou". A mismatch is reported, never
    // thrown: by then the transaction is committed, and an error would hide the fact that it happened.
    private static Dictionary<string, object?> VerifyLines(object obj, List<LineTouch> touched)
    {
        var mismatches = new List<Dictionary<string, object?>>();
        string? reason = null;
        try
        {
            var lines = Com.Get(obj, "Lines")!;
            foreach (var t in touched)
            {
                Com.Invoke(lines, "SetCurrentLine", t.Index);
                foreach (var (field, requested) in t.Fields)
                {
                    var actual = Com.ToPlain(Com.Get(lines, field));
                    if (!SameValue(requested, actual))
                        mismatches.Add(new Dictionary<string, object?>
                        {
                            ["lineIndex"] = t.Index,
                            ["field"] = field,
                            ["requested"] = requested,
                            ["readBack"] = Com.ToPlain(actual),
                        });
                }
            }
        }
        catch (Exception ex) { reason = $"ERP aceitou o Update mas a leitura de volta falhou: {ex.Message}"; }

        return new Dictionary<string, object?>
        {
            ["verified"] = reason is null && mismatches.Count == 0,
            ["reason"] = reason,
            ["mismatches"] = mismatches,
        };
    }

    private static bool SameValue(string requested, object? actual)
    {
        var a = (actual?.ToString() ?? "").Trim();
        var r = requested.Trim();
        if (string.Equals(a, r, StringComparison.Ordinal)) return true;
        return decimal.TryParse(a, NumberStyles.Any, CultureInfo.InvariantCulture, out var na)
            && decimal.TryParse(r, NumberStyles.Any, CultureInfo.InvariantCulture, out var nr)
            && na == nr;
    }

    // Remove() é a remoção pelo próprio ERP: cadastro já usado (imposto aplicado em documento, por
    // exemplo) é recusado pelo SAP com código e mensagem — é essa recusa, e não uma lista de "o que
    // pode ser apagado" mantida aqui, que responde se o objeto pode sair.
    private static object ObjectRemove(object company, JsonElement p)
    {
        var obj = GetBusinessObject(company, p);
        try
        {
            LoadByKey(company, obj, p);
            CheckResult(company, Com.Invoke(obj, "Remove"), "Remove");
            return new Dictionary<string, object?> { ["removed"] = true };
        }
        finally { SapError.Release(obj); }
    }

    // ── helpers ───────────────────────────────────────────────────────────
    private static object GetBusinessObject(object company, JsonElement p)
    {
        var type = BoEnums.Resolve(BoEnums.ObjectTypes, ReadNameOrInt(p, "objectType"), "objectType");
        return Com.Invoke(company, "GetBusinessObject", type)!;
    }

    private static void LoadByKey(object company, object obj, JsonElement p)
    {
        object?[] keys;
        if (p.TryGetProperty("keys", out var keysEl) && keysEl.ValueKind == JsonValueKind.Array)
            keys = keysEl.EnumerateArray().Select(ToComValue).ToArray();
        else if (p.TryGetProperty("key", out var keyEl))
            keys = new[] { ToComValue(keyEl) };
        else
            throw new DiApiException(0, "key (ou keys[]) obrigatório para carregar o objeto — " +
                "sem chave não há como distinguir \"atualizar este documento\" de \"atualizar o primeiro da lista\".");

        var found = Convert.ToBoolean(Com.Invoke(obj, "GetByKey", keys));
        if (!found)
        {
            var (code, msg) = LastError(company, 0);
            throw new DiApiException(code == 0 ? -404 : code,
                msg.Length > 0 ? msg : $"Registro não encontrado (GetByKey=false) para key={string.Join(",", keys.Select(k => k ?? "null"))}.");
        }
    }

    private static object? ReadField(object obj, string name)
    {
        if (name.StartsWith("U_", StringComparison.OrdinalIgnoreCase))
        {
            // Campos de usuário (é onde mora o cadastro da reforma: U_SkCTrib, @SKILL_…) vivem em
            // UserFields.Fields, não como membro direto do objeto.
            var fields = Com.Get(Com.Get(obj, "UserFields")!, "Fields")!;
            try { return Com.ToPlain(Com.Get(Com.Invoke(fields, "Item", name)!, "Value")); }
            catch (DiApiException ex) when (Com.IsMemberAbsent(ex.Code) || ex.Message.Contains("Item"))
            {
                // Um "Item" que rejeita o nome é campo que esta empresa não tem — informação, não erro.
                return null;
            }
        }
        return Com.ToPlain(Com.Get(obj, name));
    }

    internal static void ApplyData(object obj, JsonElement data, List<LineTouch>? touched = null)
    {
        foreach (var prop in data.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Null) continue; // update parcial: null = não tocar

            if (prop.Name.Equals("Lines", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.Array)
            {
                ApplyLines(obj, prop.Value, touched);
                continue;
            }

            if (prop.Name.StartsWith("U_", StringComparison.OrdinalIgnoreCase))
            {
                var fields = Com.Get(Com.Get(obj, "UserFields")!, "Fields")!;
                Com.Set(Com.Invoke(fields, "Item", prop.Name)!, "Value", ToComValue(prop.Value));
                continue;
            }

            Com.Set(obj, prop.Name, ToComValue(prop.Value));
        }
    }

    // Linha de coleção é escrita na linha CORRENTE: é preciso SetCurrentLine(idx) antes de aplicar e
    // só Add() além do que existe — sem posicionar, o update duplicava linhas (medido 15/12 no outro
    // produto). O índice vem de "lineIndex" quando o comando traz, que é o mesmo índice 0-based que
    // object.get devolve em lines[].lineIndex; sem ele, as linhas caem pela posição do array.
    // Medido 18/12 (Renan): trocar o CST de 3 linhas de um código de imposto com 8 linhas era
    // recusado, porque a regra antiga exigia que o comando enviasse todas as linhas da coleção.
    private static void ApplyLines(object obj, JsonElement array, List<LineTouch>? touched)
    {
        var lines = Com.Get(obj, "Lines")!;
        var existing = Math.Max(1, Convert.ToInt32(Com.Get(lines, "Count")));
        var items = array.EnumerateArray().ToList();
        if (items.Count == 0)
            throw new DiApiException(0, "\"lines\":[] é um array vazio — nada seria aplicado. Nenhuma alteração foi enviada.");

        var byIndex = items.All(l => l.ValueKind == JsonValueKind.Object
            && l.TryGetProperty("lineIndex", out var li) && li.ValueKind == JsonValueKind.Number);

        // Passada 1 valida TODOS os índices antes de escrever em qualquer linha: um índice ruim no
        // meio da lista deixaria o objeto com metade aplicado e o Update() nem teria como julgar.
        if (byIndex)
        {
            foreach (var l in items)
            {
                var idx = l.GetProperty("lineIndex").GetInt32();
                if (idx < 0 || idx >= existing)
                    throw new DiApiException(0,
                        $"lineIndex {idx} fora da coleção: o objeto tem {existing} linhas, válidas de 0 a {existing - 1}. " +
                        "Nenhuma alteração foi aplicada.");
            }
        }
        else if (items.Count < existing)
        {
            throw new DiApiException(0,
                $"A coleção tem {existing} linhas no SAP e o comando envia {items.Count} sem \"lineIndex\". " +
                "Sem lineIndex as linhas são aplicadas pela posição (0, 1, 2…), então enviar menos que o total " +
                "deixaria dúvida sobre quais linhas ficam. Para trocar só algumas, informe \"lineIndex\" em cada uma " +
                "(o índice que object.get devolve em lines[].lineIndex). Nenhuma alteração foi aplicada.");
        }

        var i = 0;
        foreach (var line in items)
        {
            var idx = byIndex ? line.GetProperty("lineIndex").GetInt32() : i;
            if (idx >= existing) Com.Invoke(lines, "Add");
            else Com.Invoke(lines, "SetCurrentLine", idx);

            var payload = StripSelector(line);
            var fields = new List<(string, string)>();
            foreach (var f in payload.EnumerateObject())
            {
                if (f.Value.ValueKind == JsonValueKind.Null) continue;
                fields.Add((f.Name, f.Value.ValueKind == JsonValueKind.String ? f.Value.GetString()! : f.Value.GetRawText()));
            }
            ApplyData(lines, payload);
            touched?.Add(new LineTouch(idx, fields));
            i++;
        }
    }

    // "lineIndex" é seletor do conector, não campo do objeto SAP. Se chegar ao Com.Set, o late-binding
    // responde DISP_E_UNKNOWNNAME (0x80020006) e o Update() nem chega a rodar — por isso sai antes.
    private static JsonElement StripSelector(JsonElement line)
    {
        if (line.ValueKind != JsonValueKind.Object || !line.TryGetProperty("lineIndex", out _)) return line;
        var clean = new Dictionary<string, JsonElement>();
        foreach (var f in line.EnumerateObject())
            if (!f.NameEquals("lineIndex")) clean[f.Name] = f.Value;
        return JsonSerializer.SerializeToElement(clean);
    }

    private static void CheckResult(object company, object? ret, string what)
    {
        var code = ret == null ? 0 : Convert.ToInt32(ret);
        if (code == 0) return;
        var (errCode, msg) = LastError(company, code);
        throw new DiApiException(errCode == 0 ? code : errCode,
            $"{what} falhou (DI API {code}): {(msg.Length > 0 ? msg : "sem mensagem de GetLastError")}");
    }

    private static (int code, string msg) LastError(object company, int fallback)
    {
        try
        {
            var args = new object?[2];
            Com.InvokeByRef(company, "GetLastError", args);
            var code = args[0] == null ? fallback : Convert.ToInt32(args[0]);
            var msg = Convert.ToString(args[1]) ?? "";
            if (!string.IsNullOrWhiteSpace(msg)) return (code, msg);
        }
        catch { /* este registro não atende GetLastError by-ref — segue pelos outros caminhos */ }
        return SapError.Read(company, fallback);
    }

    private static JsonElement ParsePayload(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
            return JsonDocument.Parse("{}").RootElement.Clone();
        try
        {
            // Clone: o JsonDocument é descartado aqui e o comando devolve o elemento adiante.
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new DiApiException(0, "payload do comando DI API deve ser um objeto JSON, ex: {\"sql\":\"SELECT ...\"}.");
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new DiApiException(0, $"payload do comando DI API não é JSON válido: {ex.Message}");
        }
    }

    internal static object? ToComValue(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                var s = e.GetString() ?? "";
                // Propriedade de data do DI API espera DateTime; string ISO vira data. Para forçar
                // string literal (ex.: um código que começa com dígitos) use {"$str":"..."}.
                if (IsoDate.IsMatch(s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                    return dt;
                return s;
            case JsonValueKind.Number:
                // Inteiro pequeno sai Int32 de propósito: o DI API é chato com VARIANT i4 vs i8 em
                // chave de objeto (DocEntry/Code).
                if (e.TryGetInt64(out var l))
                {
                    if (l >= int.MinValue && l <= int.MaxValue) return (int)l;
                    return l;
                }
                return e.GetDouble();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Null:
                return null;
            case JsonValueKind.Object:
                if (e.TryGetProperty("$str", out var str)) return str.GetString();
                if (e.TryGetProperty("$date", out var date))
                    return DateTime.Parse(date.GetString() ?? "", CultureInfo.InvariantCulture);
                throw new DiApiException(0, "Objeto JSON não é valor DI API (use $str / $date ou valor escalar).");
            default:
                throw new DiApiException(0, $"Valor JSON {e.ValueKind} não suportado como valor DI API.");
        }
    }

    private static string RequireString(JsonElement p, string name)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString() ?? "";
        throw new DiApiException(0, $"{name} (string) obrigatório neste comando.");
    }

    private static JsonElement RequireObject(JsonElement p, string name)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object)
            return v;
        throw new DiApiException(0, $"{name} (objeto com os campos a gravar) é obrigatório neste comando.");
    }

    private static int? OptionalInt(JsonElement p, string name)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number)
            return v.GetInt32();
        return null;
    }

    private static object? ReadNameOrInt(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var v))
            throw new DiApiException(0, $"{name} obrigatório (nome do SDK, ex: \"oBusinessPartners\", ou inteiro).");
        if (v.ValueKind == JsonValueKind.Number) return v.GetInt32();
        if (v.ValueKind == JsonValueKind.String) return v.GetString();
        throw new DiApiException(0, $"{name} deve ser string ou inteiro.");
    }
}
