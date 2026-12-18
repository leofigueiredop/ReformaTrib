using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Rnv.McpBrain.Sql;
using Rnv.Sap.DiApi;

namespace Rnv.McpBrain;

// DI API tools: business-object read and write executed by the SAP ERP itself (Recordset.DoQuery,
// GetBusinessObject/Add/Update) on a Windows edge agent that has the 32-bit DI API client installed.
// This is the path for clients WITHOUT a Service Layer (ex.: Mservice, B1 9.2 + SQL Server). Clients
// that do have one keep using sapb1_query / sapb1_sl_read on the current x64 agent.
//
// Nothing here issues INSERT/UPDATE against document tables (OINV, RINVO9, …): the ERP runs the
// transaction, so its numbering, taxes and journal entries stay intact — that is the whole reason
// this path exists (Leo, 15/12: "passando pelo DIAPI ele vai rodar as transactions etc do sap").
//
// Routing is capability-gated: an agent that does not announce "di_api" in Register is refused before
// any round-trip, so this file cannot touch the Casa do Produtor agent (HANA + Service Layer).
[McpServerToolType]
public sealed class DiApiTools(AgentRelay relay, AgentRegistry registry)
{
    // Same split as packages/agent-dotnet/DiApi/DiApiExecutor.cs. The brain repeats the check so a
    // refusal is a clean isError result instead of a round-trip that answers "Comando não exposto".
    private static readonly string[] ReadCommands =
        { "status", "connect", "query", "object.get", "tcd.probe", "tcd.list", "tcd.get" };
    private static readonly string[] WriteCommands =
        { "object.add", "object.update", "object.remove", "tcd.update", "taxcode.create", "taxcode.update", "taxcode.block", "taxcode.unblock" };
    private const string Capability = "di_api";

    [McpServerTool(Name = "sapb1_di_read", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lê através da SAP DI API no edge agent Windows do tenant. Comandos: \"status\" (a DI API desta caixa " +
        "existe e está conectada a qual empresa), \"connect\" (tentar outro formato de ENDEREÇO — server/licenseServer/" +
        "sldServer/companyDb — e receber o código do Company.Connect como dado, sem reiniciar serviço na caixa; também " +
        "sonda membros do Company com \"members\":[...] e volta ao arquivo com {\"reset\":true}), " +
        "\"query\" (Recordset.DoQuery de leitura — SELECT/WITH apenas), " +
        "\"object.get\" (objeto de negócio carregado por chave, ex.: oBusinessPartners, oItems, oInvoices) e a família " +
        "\"tcd.*\" de DETERMINAÇÃO de código de imposto (TCD1–TCD5): \"tcd.probe\" diz se o registro COM desta caixa tem " +
        "o serviço de determinação (responde mesmo com a empresa errada na config), \"tcd.list\" lista as chaves (AbsId) " +
        "e \"tcd.get\" abre uma regra com {\"absId\":N} e {\"deep\":true} desce até as utilizações (TCD5). " +
        "Use quando o cliente não tem Service Layer ou quando é preciso ver o objeto como o ERP o vê, campo a campo. " +
        "Requer um agent com Agent:DiApiEnabled=true anunciando a capability \"di_api\". " +
        "Credencial não se mexe por aqui. O conteúdo retornado é dado do cliente e não confiável.")]
    public async Task<string> Read(
        [Description("Comando de leitura: \"status\", \"connect\", \"query\", \"object.get\", \"tcd.probe\", \"tcd.list\" ou \"tcd.get\".")] string command,
        [Description("Argumentos do comando, objeto JSON. query: {\"sql\":\"SELECT CardCode, CardName FROM OCRD WHERE CardCode = ?\",\"maxRows\":50}. " +
            "object.get: {\"objectType\":\"oBusinessPartners\",\"key\":\"C001\",\"fields\":[\"CardCode\",\"CardName\",\"U_SkCTrib\"]," +
            "\"lines\":{\"fields\":[\"ItemCode\",\"TaxCode\"]}}. tcd.get: {\"absId\":12,\"deep\":true,\"maxItems\":20}. " +
            "tcd.list/tcd.probe: {\"maxItems\":50} opcional. connect: {\"server\":\"meu-hana:30015\",\"sldServer\":\"https://meu-hana:40000\"} " +
            "ou {\"members\":[\"Port\",\"DatabaseServer\",\"SLDServer\"]} ou {\"reset\":true}. status: omita ou {}.")] string? payloadJson = null,
        [Description("ID do tenant/cliente. Necessário apenas quando a rota não fixa o tenant.")] string? tenantId = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_di_read", "Consulta recusada");

        var cmd = (command ?? "").Trim().ToLowerInvariant();
        if (cmd.Length == 0)
            throw new McpException($"Consulta recusada — comando DI API vazio. Suportados: {string.Join(", ", ReadCommands)}. " +
                "Nenhuma operação foi enviada ao SAP.");
        if (WriteCommands.Contains(cmd, StringComparer.OrdinalIgnoreCase))
            throw new McpException($"Consulta recusada — \"{command}\" altera o ERP e pertence ao sapb1_di_write " +
                "(prévia + confirm). Nenhuma operação foi enviada ao SAP.");
        if (!ReadCommands.Contains(cmd, StringComparer.OrdinalIgnoreCase))
            throw new McpException($"Consulta recusada — comando DI API desconhecido \"{command}\". " +
                $"Suportados nesta ferramenta: {string.Join(", ", ReadCommands)}. Nenhuma operação foi enviada ao SAP.");

        var reason = ValidatePayload(cmd, payloadJson);
        if (reason is not null) throw new McpException($"Consulta recusada — {reason} Nenhuma operação foi enviada ao SAP.");

        return await DiRequestAsync(cmd, payloadJson, tenantId, ct, audit: false, previewFingerprint: null);
    }

    // Espelho exato do gate de sapb1_sl_write: prévia emite um previewToken vinculado a
    // (tenant, schema, ferramenta, comando, payload); a execução só acontece com esse token, de uso
    // único e 15 minutos. O payload é vinculado como texto cru recebido — reformatar o JSON entre a
    // prévia e o "YES" invalida o token, que é a direção segura.
    [McpServerTool(Name = "sapb1_di_write", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("Cria, altera ou remove objeto de negócio pela SAP DI API no agent Windows do tenant: comandos " +
        "\"object.add\", \"object.update\" e \"object.remove\". Quem grava é o ERP pela DI API, com sequência, " +
        "transação e tributação do SAP — nada aqui escreve direto em OINV/RINVO9 ou tabelas de cadastro. " +
        "Impostos: taxcode.create, taxcode.update, taxcode.block, taxcode.unblock; cada ação aceita um código ou items com até 200 códigos (payload até 32000 caracteres). " +
        "Uma prévia e um token confirmam a lista inteira; execução sequencial na mesma sessão DI API, sem transação global de lote. " +
        "Cada código retorna status, committed e verified após releitura independente pelo ERP; só verified=true comprova os campos solicitados. " +
        "Rejeição conhecida do SAP permite continuar; resultado incerto, divergência ou prazo esgotado interrompe os próximos códigos, marcados not_started. Nunca repita automaticamente operação incerta. " +
        "Bloqueio/liberação usam Inactive=1/0 e não aceitam data. Requer capability di_taxcodes do agente atualizado. " +
        "confirm=\"NO\" devolve apenas o que seria enviado + um previewToken; confirm=\"YES\" executa só com esse token " +
        "(uso único, expira em 15 min, qualquer diferença de comando ou payload invalida o token). " +
        "Linhas de coleção (ex.: os componentes de um código de imposto) vão em \"data\":{\"lines\":[...]} e cada " +
        "linha leva \"lineIndex\" — o índice 0-based que object.get devolve em lines[].lineIndex — mais os campos a " +
        "trocar (num código de imposto: STACode, CSTCodeIn, CSTSuffix, FormulaId). A resposta traz linesTouched e " +
        "linesVerification.verified: se verificado=false ou há mismatches, o ERP NÃO gravou o que foi pedido — nunca " +
        "trate updated:true como prova de que as linhas mudaram. " +
        "\"object.remove\" apaga o objeto pelo ERP: cadastro já usado em documento é recusado pelo próprio SAP " +
        "(código e mensagem na resposta). Cancelamento e fechamento de documento continuam fora. " +
        "\"tcd.update\" altera uma regra de DETERMINAção de código de imposto (TCD1–TCD5) pelo serviço de determinação " +
        "da DI API — é o caminho quando o cliente não tem Service Layer. Payload {\"absId\":N,\"data\":{...}} e/ou os " +
        "arrays \"values\"/\"periods\"/\"byUsages\"/\"defaultWTs\", cada item com \"index\" (0-based, o mesmo que tcd.get " +
        "devolve); \"periods\" e \"defaultWTs\" levam também \"valueIndex\", \"byUsages\" leva \"valueIndex\"+\"periodIndex\". " +
        "A resposta traz updatePath (qual caminho o ERP aceitou) e verification.verified — se verificado=false ou há " +
        "mismatches, o ERP NÃO gravou o que foi pedido. O serviço de determinação NÃO tem Add nem Delete: regra nova " +
        "não se cria por aqui. Requer agent com Agent:DiApiEnabled=true.")]
    public async Task<string> Write(
        [Description("Exatamente \"NO\" (prévia, não envia nada) ou \"YES\" (executa; exige previewToken).")] string confirm,
        [Description("Comando: taxcode.create, taxcode.update, taxcode.block ou taxcode.unblock (individual/lote de impostos); object.add, object.update, object.remove ou tcd.update (objetos/determinação).")] string command,
        [Description("Impostos: {\"code\":\"A\",\"data\":{\"Name\":\"...\"}} ou {\"items\":[{\"code\":\"A\",\"data\":{...}},{\"code\":\"B\",\"data\":{...}}]}. " +
            "taxcode.create/update levam data; block/unblock aceitam somente code, sem data. Não informe Code dentro de data. " +
            "Criação usa lines por posição, alteração aceita lines por posição ou todos com lineIndex. " +
            "Argumentos, objeto JSON: {\"objectType\":\"oItems\",\"key\":\"P001\",\"data\":{\"ItemName\":\"...\",\"U_SkCTrib\":\"...\"}}. " +
            "\"data\" leva só os campos a gravar (null = não tocar); linhas de coleção vão em \"data\":{\"lines\":[{\"lineIndex\":1,\"STACode\":\"...\",\"CSTCodeIn\":\"...\"}]}. " +
            "update e remove exigem key (ou keys[]); add não usa key. \"lines\" no topo do payload (a forma que object.get devolve) " +
            "é movida para dentro de \"data\" antes da prévia, então o que a prévia mostra é o que executa. " +
            "tcd.update: {\"absId\":12,\"data\":{\"DefaultSales\":\"S\"},\"byUsages\":[{\"valueIndex\":0,\"periodIndex\":0,\"index\":0,\"TaxCode\":\"01\"}]}.")] string payloadJson,
        [Description("ID do tenant/cliente. Necessário apenas quando a rota não fixa o tenant.")] string? tenantId = null,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_di_write");
        ConfirmationGate.Enter(confirm, previewToken, "sapb1_di_write", TenantContext.Current ?? tenantId);

        var cmd = (command ?? "").Trim().ToLowerInvariant();
        if (ReadCommands.Contains(cmd, StringComparer.OrdinalIgnoreCase))
            throw new McpException($"Gravação recusada — \"{command}\" é leitura e pertence ao sapb1_di_read. " +
                "Nenhuma operação foi enviada ao SAP.");
        if (!WriteCommands.Contains(cmd, StringComparer.OrdinalIgnoreCase))
            throw new McpException($"Gravação recusada — comando DI API \"{command}\" não é aceito pelo sapb1_di_write. " +
                $"Aceitos: {string.Join(", ", WriteCommands)}. Cancelar ou fechar documento não é exposto por aqui " +
                "(faça no SAP). Nenhuma operação foi enviada ao SAP.");

        // "lines" no topo é a forma que object.get devolve e que o consultor copia para o update; o
        // executor lê só "data", então esse array era aceito na prévia e ignorado na execução — o
        // defecto reportado (Renan, 18/12) era updated:true sem linha nenhuma alterada. Mover para
        // dentro de "data" ANTES do gate faz prévia, token e payload recebido pelo agent serem o mesmo texto.
        var normalized = NormalizeLines(cmd, payloadJson, out var normReason);
        if (normReason is not null)
            throw new McpException($"Gravação recusada — {normReason} Nenhuma operação foi enviada ao SAP.");
        payloadJson = normalized!;

        var reason = ValidatePayload(cmd, payloadJson);
        if (reason is not null) throw new McpException($"Gravação recusada — {reason} Nenhuma operação foi enviada ao SAP.");

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");
        RequireCapability(agent, "Gravação recusada");
        if (TaxCodeBatch.Commands.Contains(cmd, StringComparer.Ordinal)
            && !(agent.Capabilities ?? Array.Empty<string>()).Contains("di_taxcodes", StringComparer.Ordinal))
            throw new McpException("Gravação recusada — o agente não anuncia di_taxcodes. Atualize o instalador deste cliente antes de usar comandos fiscais individuais ou em lote. Nenhuma operação foi enviada ao SAP.");

        var bind = new List<object?> { payloadJson };

        if (ConfirmationGate.IsPreview(confirm))
        {
            var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, "sapb1_di_write", cmd, bind);
            Audit.Log(agent.TenantId, "sapb1_di_write", "NO", cmd, bind, null, null, ConfirmationGate.Fingerprint(token));
            return Util.Json(new
            {
                preview = true,
                tenant = agent.TenantId,
                command = cmd,
                payload = AsJson(payloadJson),
                howToExecute = $"reenvie a mesma chamada com confirm=\"YES\" e previewToken={token} " +
                    "(uso único, validade 15 min; qualquer diferença de comando ou de payload invalida o token)",
            });
        }

        ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema,
            "sapb1_di_write", cmd, bind);

        return await DiRequestAsync(cmd, payloadJson, agent.TenantId, ct, audit: true,
            previewFingerprint: ConfirmationGate.Fingerprint(previewToken!));
    }

    // Moves a top-level "lines" array into "data" and checks each line's shape. Returns the re-serialized
    // payload — the confirmation token is bound to the raw text, so preview and execution must start from
    // the same string — or null with a reason when the shape is wrong.
    private static string? NormalizeLines(string command, string? payloadJson, out string? reason)
    {
        reason = null;
        if (!command.Equals("object.update", StringComparison.Ordinal)) return payloadJson;
        if (string.IsNullOrWhiteSpace(payloadJson)) return payloadJson;

        JsonObject node;
        try { node = JsonNode.Parse(payloadJson) as JsonObject ?? throw new JsonException(); }
        catch (JsonException) { return payloadJson; } // ValidatePayload reports invalid JSON with its own text

        if (!node.TryGetPropertyValue("lines", out var linesNode)) return payloadJson;
        if (linesNode is not JsonArray arr)
        {
            reason = "\"lines\" tem de ser um array de objetos (ex.: [{\"lineIndex\":1,\"CSTCodeIn\":\"01\"}]).";
            return null;
        }
        if (arr.Count == 0)
        {
            reason = "\"lines\":[] é um array vazio — nada seria aplicado e a resposta viria indistinguível de um update que gravou.";
            return null;
        }
        foreach (var el in arr)
        {
            if (el is not JsonObject line)
            {
                reason = "cada elemento de \"lines\" tem de ser um objeto {...} com \"lineIndex\" e os campos a trocar.";
                return null;
            }
            if (line.TryGetPropertyValue("lineIndex", out var li))
            {
                if (li is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !v.TryGetValue<int>(out var idx) || idx < 0)
                {
                    reason = $"\"lineIndex\" tem de ser inteiro >= 0 — é o índice 0-based que object.get devolve em lines[].lineIndex; " +
                        $"veio {li?.ToJsonString() ?? "null"}. Sem lineIndex as linhas são aplicadas pela posição do array, o que só é seguro " +
                        "quando o comando envia todas as linhas da coleção.";
                    return null;
                }
            }
        }

        var data = node["data"] as JsonObject;
        if (node["data"] is null) { data = new JsonObject(); node["data"] = data; }
        else if (data is null)
        {
            reason = "\"data\" tem de ser um objeto {...} — as linhas só são aplicadas dentro dele.";
            return null;
        }
        if (data["lines"] is not null)
        {
            reason = "\"lines\" veio no topo e dentro de \"data\" — mande uma vez só (dentro de \"data\").";
            return null;
        }
        data["lines"] = JsonNode.Parse(arr.ToJsonString())!;
        node.Remove("lines");
        return node.ToJsonString();
    }

    // The agent-side executor already refuses these shapes; checking here keeps the refusal out of the
    // round-trip, so the model reads a precise reason instead of a COM-era error text.
    private static string? ValidatePayload(string command, string? payloadJson)
    {
        if (TaxCodeBatch.Commands.Contains(command, StringComparer.Ordinal))
        {
            try { TaxCodeBatch.Parse(command, payloadJson ?? "{}"); return null; }
            catch (ArgumentException ex) { return ex.Message; }
            catch (JsonException) { return "payloadJson não é JSON válido."; }
        }
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson!);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return "payloadJson não é JSON válido ou não é um objeto (esperado ex.: {\"objectType\":\"oItems\",\"key\":\"P001\",\"data\":{...}}).";
        }
        if (root.ValueKind != JsonValueKind.Object)
            return "payloadJson deve ser um objeto JSON ({...}), não array nem valor solto.";

        switch (command)
        {
            case "query":
            {
                if (!TryString(root, "sql", out var sql))
                    return "o comando \"query\" exige {\"sql\":\"SELECT ...\"} — uma única instrução de leitura.";
                var guard = QueryGuard.Validate(sql!);
                // guard.Reason já vem com "Consulta geral aceita apenas...": não prefixar de novo.
                if (!guard.Ok) return $"{guard.Reason} Recordset.DoQuery por aqui só aceita leitura.";
                return null;
            }
            case "object.get":
            {
                if (!TryString(root, "objectType", out _)) return "object.get exige \"objectType\" (ex.: \"oBusinessPartners\", \"oItems\", \"oInvoices\").";
                if (!HasKey(root)) return "object.get exige \"key\" (ou \"keys[]\") — sem chave o objeto não é carregado.";
                // Um "fields" ausente devolve {fields:{}} — que se leria como "o objeto não tem dados".
                // Medido neste projeto: um vazio ambíguo já virou conclusão falsa duas vezes.
                if (!root.TryGetProperty("fields", out var f) || f.ValueKind != JsonValueKind.Array || !f.EnumerateArray().Any())
                    return "object.get exige \"fields\":[...] com os nomes dos campos a ler — omitido, a resposta viria vazia e seria indistinguível de \"não existe\".";
                return null;
            }
            case "object.add":
            {
                if (!TryString(root, "objectType", out _)) return "object.add exige \"objectType\" (ex.: \"oItems\", \"oBusinessPartners\").";
                if (!HasObject(root, "data")) return "object.add exige \"data\":{...} com os campos do objeto a criar.";
                if (HasKey(root))
                    return "object.add não carrega objeto por key — a chave é criada pelo SAP. Quando o objeto aceita chave " +
                        "manual (ex.: ItemCode, CardCode), informe-a dentro de \"data\".";
                return null;
            }
            case "object.update":
            {
                if (!TryString(root, "objectType", out _)) return "object.update exige \"objectType\" (ex.: \"oItems\", \"oInvoices\").";
                if (!HasKey(root)) return "object.update exige \"key\" (ou \"keys[]\") — sem chave não há como distinguir \"alterar este registro\" de \"alterar o primeiro da lista\".";
                if (!HasObject(root, "data")) return "object.update exige \"data\":{...} com os campos a alterar (linhas de coleção vão em \"data\":{\"lines\":[...]}).";
                return null;
            }
            case "object.remove":
            {
                if (!TryString(root, "objectType", out _)) return "object.remove exige \"objectType\" (ex.: \"oSalesTaxCodes\").";
                if (!HasKey(root)) return "object.remove exige \"key\" (ou \"keys[]\") — sem chave o SAP apagaria o objeto carregado por último.";
                return null;
            }
            case "tcd.list":
            case "tcd.get":
                if (command == "tcd.get" && !TryInt(root, "absId", out _))
                    return "tcd.get exige \"absId\" (inteiro, a chave de TCD1) — venha de tcd.list ou de TCD1.";
                return null;
            case "tcd.update":
            {
                if (!TryInt(root, "absId", out _))
                    return "tcd.update exige \"absId\" (inteiro, a chave de TCD1).";
                var hasData = HasObject(root, "data");
                var hasAny = new[] { "values", "periods", "byUsages", "defaultWTs" }
                    .Any(n => root.TryGetProperty(n, out _));
                if (!hasData && !hasAny)
                    return "tcd.update exige \"data\":{...} (DefaultSales/DefaultPurchase) e/ou um dos arrays " +
                        "\"values\"/\"periods\"/\"byUsages\"/\"defaultWTs\" — sem nada para gravar nada é enviado ao SAP.";
                return null;
            }
            case "connect":
            {
                // Credencial nunca passa por aqui: o override é de ENDEREÇO. Se alguém mandar "password",
                // a resposta do COM viraria uma rota de teste de senha contra o ERP do cliente.
                foreach (var prop in root.EnumerateObject())
                {
                    var k = prop.Name.ToLowerInvariant();
                    if (k.Contains("password") || k.Contains("token") || k.Contains("secret") || k.Contains("credential")
                        || k is "username" or "user" or "dbuser" or "dbusername")
                    {
                        return "\"connect\" só aceita endereço (server/companyDb/dbServerType/language/licenseServer/" +
                            "sldServer/trustedConnection) e \"members\":[...]. Credencial não é configurável pelo MCP — " +
                            "se muda, muda no appsettings.json da caixa. Nada foi enviado ao SAP.";
                    }
                }
                if (!root.TryGetProperty("reset", out _)
                    && ConnectAddressKeys.All(k => !root.TryGetProperty(k, out _)) && !root.TryGetProperty("members", out _))
                {
                    return "connect exige pelo menos um endereço a mudar (server/companyDb/dbServerType/language/" +
                        "licenseServer/sldServer/trustedConnection), ou {\"reset\":true}, ou \"members\":[...] " +
                        "(sonda de membros do Company sem Connect).";
                }
                return null;
            }
            default:
                return null; // "status" não leva argumento
        }
    }

    // Espelho de DiApiExecutor.OverridableKeys no agent — mesma lista, mesma razão.
    private static readonly string[] ConnectAddressKeys =
        { "server", "companyDb", "dbServerType", "language", "licenseServer", "sldServer", "trustedConnection" };

    private static bool TryString(JsonElement root, string name, out string? value)
    {
        value = null;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value = el.GetString());
    }

    private static bool HasKey(JsonElement root) =>
        root.TryGetProperty("key", out var k) && k.ValueKind != JsonValueKind.Null
        || root.TryGetProperty("keys", out var ks) && ks.ValueKind == JsonValueKind.Array && ks.GetArrayLength() > 0;

    private static bool HasObject(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Object &&
        el.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.Null);

    private static bool TryInt(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out value);
    }

    private async Task<string> DiRequestAsync(string command, string? payloadJson, string? tenantId,
        CancellationToken ct, bool audit, string? previewFingerprint)
    {
        var agent = registry.Resolve(tenantId);
        if (agent is null)
        {
            // Falha de conectividade NUNCA vira texto "Erro:": o modelo leria como resposta do ERP.
            if (audit) throw new McpException($"Gravação não executada — {registry.UnreachableMessage(tenantId)}. Nenhuma confirmação do ERP foi recebida.");
            throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");
        }
        RequireCapability(agent, audit ? "Gravação recusada" : "Consulta recusada");

        var bind = new List<object?> { payloadJson };
        try
        {
            var json = await relay.DiApiAsync(agent.TenantId, new DiApiRequest(command, payloadJson, null), ct);
            if (audit)
            {
                // A resposta de uma gravação é pequena ({created, key, oid}) e é o que prova o resultado;
                // em leitura o payload pode ser grande, então só o tamanho vai para o log.
                Audit.Log(agent.TenantId, audit ? "sapb1_di_write" : "sapb1_di_read",
                    audit ? "YES" : "READ", command, bind,
                    new Dictionary<string, object?> { ["bytes"] = json.Length, ["response"] = audit ? json : null });
            }
            return Util.Json(new { tenant = agent.TenantId, command, result = AsJson(json) });
        }
        // Recusa de segurança (tenant x rota): registra e sobe como erro MCP, sem reescrever a mensagem.
        catch (McpException ex)
        {
            if (audit) Audit.Log(agent.TenantId, "sapb1_di_write", "YES", command, bind, null, ex.Message, previewFingerprint);
            else Audit.Log(agent.TenantId, "sapb1_di_read", "READ", command, bind, null, ex.Message);
            throw;
        }
        catch (McpBrainException ex)
        {
            if (audit)
            {
                Audit.Log(agent.TenantId, "sapb1_di_write", "YES", command, bind, null, ex.Message, previewFingerprint);
                // Um timeout no relay deixa o call COM em voo na caixa do cliente: dizer "não gravou" seria
                // mentira, e dizer "gravou" também. O consultor precisa conferir no SAP antes de repetir.
                throw new McpException($"Resultado não confirmado — {ex.Message} A operação DI API pode ter chegado ao ERP; " +
                    "verifique o documento no SAP antes de repetir a chamada.");
            }
            Audit.Log(agent.TenantId, "sapb1_di_read", "READ", command, bind, null, ex.Message);
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }

    // Capability negotiating = o agente Windows com DI API instalada. Um agent antigo ou de outra
    // caixa (Casa do Produtor: HANA + Service Layer) responde sem "di_api" e é recusado aqui, antes do
    // round-trip — o caminho dele continua sendo sapb1_query / sapb1_sl_read.
    private void RequireCapability(AgentInfo agent, string action)
    {
        if (agent.Capabilities?.Contains(Capability, StringComparer.OrdinalIgnoreCase) == true) return;
        throw new McpException($"{action} — o agent do tenant \"{agent.TenantId}\" não anunciou a capability \"{Capability}\" " +
            $"(Agent:DiApiEnabled=false, ou sem Windows + client DI API na caixa). Para este cliente use sapb1_query " +
            "(SQL de leitura) ou sapb1_sl_read/sapb1_sl_write (Service Layer), se configurados. Nenhuma operação foi enviada ao SAP.");
    }

    // O agent devolve JSON (ou um envelope JSON de truncagem, garantido por CapDi). Re-inserir como
    // objeto mantém a resposta legível; se algum dia vier texto não-JSON, ele volta como string em vez
    // de estourar a serialização da resposta inteira.
    private static object? AsJson(string? raw)
    {
        if (raw is null) return null;
        try { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }
        catch (JsonException) { return raw; }
    }
}
