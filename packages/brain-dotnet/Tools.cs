using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Rnv.McpBrain.Sql;

namespace Rnv.McpBrain;

[McpServerToolType]
public sealed class ReadTools(AgentRelay relay, AgentRegistry registry)
{
    [McpServerTool(Name = "sapb1_read_tax_code", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lê código de imposto com composição completa: OSTC + família (OTFC/TFC1 com nomes de tipo) + alíquotas por componente (STC1) + alíquotas OSTA. Use para consultar códigos existentes antes de criar novos.")]
    public async Task<string> ReadTaxCode(
        [Description("ID do tenant/cliente. Opcional — usa o primeiro conectado.")] string? tenantId = null,
        [Description("Código específico (ex: \"5102002R\"). Se omitido, lista paginado (use limit/offset).")] string? code = null,
        [Description("Incluir composição da família (TFC1).")] bool includeFamily = true,
        [Description("Incluir alíquotas por componente (STC1: STAType, EfctivRate, FmlId, CST).")] bool includeComponents = true,
        [Description("Incluir alíquotas OSTA com vigência.")] bool includeRates = true,
        [Description("Na listagem (sem code): códigos por página, 1-200 (default 100).")] int limit = 100,
        [Description("Na listagem (sem code): deslocamento inicial (default 0).")] int offset = 0,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_read_tax_code", "Consulta recusada");
        var agent = registry.Resolve(tenantId);
        // Agent inalcancavel e falha de leitura, nao resposta vazia: McpException => isError=true.
        if (agent is null) throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma consulta foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            if (string.IsNullOrEmpty(code))
            {
                var lim = Math.Clamp(limit, 1, 200);
                var off = Math.Max(0, offset);
                var q = TaxCodes.ListTaxCodes(d, schema, lim, off);
                var rows = await relay.QueryAsync(tenantId, q.Sql, q.Params, ct);
                return Util.Json(new { offset = off, limit = lim, count = rows.Count, items = rows });
            }

            var codeQ = TaxCodes.GetTaxCode(d, schema);
            var codeRows = await relay.QueryAsync(tenantId, codeQ.Sql, new List<object?> { code }, ct);
            if (codeRows.Count == 0) return $"Código \"{code}\" não encontrado.";

            var first = codeRows[0];
            var result = new Dictionary<string, object?> { ["taxCode"] = first };
            var tfcId = Util.AsNumber(first, "TfcId");

            if (includeFamily && tfcId is > 0)
            {
                var famQ = TaxCodes.GetTaxCodeFamilyWithNames(d, tfcId.Value, schema);
                result["family"] = await relay.QueryAsync(tenantId, famQ.Sql, famQ.Params, ct);
            }

            if (includeComponents)
            {
                var compQ = TaxCodes.GetTaxCodeComponents(d, schema);
                result["components"] = await relay.QueryAsync(tenantId, compQ.Sql, new List<object?> { code }, ct);
            }

            if (includeRates)
            {
                var rateQ = TaxCodes.GetTaxCodeRates(d, schema);
                result["rates"] = await relay.QueryAsync(tenantId, rateQ.Sql, new List<object?> { code }, ct);
            }

            return Util.Json(result);
        }
        catch (McpException) { throw; }   // recusa de seguranca nao vira texto "Erro:"
        catch (Exception ex)
        {
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }

    [McpServerTool(Name = "sapb1_read_determination", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lê regras de determinação (TCD1→TCD2→TCD3→TCD5). Mostra quais códigos são usados em quais condições e suas vigências.")]
    public async Task<string> ReadDetermination(
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("Filtra por código de imposto.")] string? taxCode = null,
        [Description("Filtra linhas TCD3 por TCD2 específico.")] long? tcd2Id = null,
        [Description("Incluir detalhes TCD5 para cada linha.")] bool includeDetails = false,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_read_determination", "Consulta recusada");
        var agent = registry.Resolve(tenantId);
        // Agent inalcancavel e falha de leitura, nao resposta vazia: McpException => isError=true.
        if (agent is null) throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma consulta foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            if (!string.IsNullOrEmpty(taxCode))
            {
                var tcd2Cols = await ColumnSet(tenantId, d, schema, "TCD2", ct);
                var q = Determinations.GetDeterminationByTaxCode(d, schema, tcd2Cols);
                var rows = await relay.QueryAsync(tenantId, q.Sql, new List<object?> { taxCode }, ct);

                if (includeDetails && rows.Count > 0)
                {
                    var tcd5Cols = await ColumnSet(tenantId, d, schema, "TCD5", ct);
                    var detQ = Determinations.GetTcd5Details(d, schema, tcd5Cols);
                    foreach (var row in rows)
                        row["details"] = await relay.QueryAsync(tenantId, detQ.Sql, new List<object?> { Util.AsNumber(row, "Tcd3Id") }, ct);
                }
                return Util.Json(rows);
            }

            // TS truthy check: tcd2Id === 0 falls through to the full tree.
            if (tcd2Id is not null && tcd2Id != 0)
            {
                var q = Determinations.GetDeterminationByTcd2(d, schema);
                var rows = await relay.QueryAsync(tenantId, q.Sql, new List<object?> { tcd2Id }, ct);
                return Util.Json(rows);
            }

            var treeCols = await ColumnSet(tenantId, d, schema, "TCD2", ct);
            var treeQ = Determinations.GetDeterminationTree(d, schema, treeCols);
            var treeRows = await relay.QueryAsync(tenantId, treeQ.Sql, treeQ.Params, ct);
            return Util.Json(treeRows);
        }
        catch (McpException) { throw; }   // recusa de seguranca nao vira texto "Erro:"
        catch (Exception ex)
        {
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }

    // Colunas que a tabela REALMENTE tem nesta base. As de determinação variam entre bases (medido:
    // TCD2 tem KeyFld_1_V..4_V na Mservice e ..5_V na Casa; TCD5 tem PurTaxCode só na Casa), então
    // projetar por lista fixa devolve "invalid column name" numa das duas.
    private async Task<HashSet<string>> ColumnSet(string? tenantId, DbDialect d, string? schema, string table, CancellationToken ct)
    {
        var q = Schema.GetSpecificTableColumns(d, table, schema);
        var rows = await relay.QueryAsync(tenantId, q.Sql, q.Params, ct);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (row.TryGetValue("COLUMN_NAME", out var value) && value is not null)
                set.Add(value.ToString()!);
        return set;
    }
}

[McpServerToolType]
public sealed class WriteTools(AgentRelay relay, AgentRegistry registry)
{
    [McpServerTool(Name = "sapb1_write_tax_code", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Cria código de imposto (OSTC + família OTFC/TFC1 + alíquotas por componente STC1). " +
        "confirm=\"NO\" devolve prévia + previewToken; " +
        "confirm=\"YES\" grava só com esse previewToken (uso único, expira em 15 min).")]
    public async Task<string> WriteTaxCode(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("Código do imposto (ex: \"RT510003\"). Máx 8 chars.")] string code,
        [Description("Nome descritivo.")] string name,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("Alíquota padrão (ex: 19.5).")] double rate = 0,
        [Description("ID da família OTFC existente. Se omitido, cria nova.")] long? tfcId = null,
        [Description("\"Y\" ou \"N\" — válido para contas a receber.")] string validForAR = "Y",
        [Description("\"Y\" ou \"N\" — válido para contas a pagar.")] string validForAP = "Y",
        [Description("JSON array de linhas TFC1: [{\"dispOrder\":1,\"typeId\":33,\"fmlId\":22},...].")] string? familyLines = null,
        [Description("JSON array de linhas STC1 (alíquota de cada componente DESTE código): " +
            "[{\"stacode\":\"ST1950\",\"statype\":2,\"efctivRate\":19.5,\"fmlId\":1,\"cstCodeIn\":\"\",\"cstSuffix\":\"10\"}]. " +
            "statype/fmlId vêm das linhas TFC1 da família; stacode é o código do componente.")] string? taxCodeLines = null,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_write_tax_code");
        ConfirmationGate.Enter(confirm, previewToken, "sapb1_write_tax_code", TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;
        var sqls = new List<string>();
        var allParams = new List<List<object?>>();

        try
        {
            try
            {
                var existsQ = TaxCodes.CheckTaxCodeExists(d, schema);
                var existsCheck = await relay.QueryAsync(tenantId, existsQ.Sql, new List<object?> { code }, ct);
                if (existsCheck.Count > 0 && Util.AsNumber(existsCheck[0], "Cnt") is > 0)
                    return $"Código \"{code}\" já existe.";
            }
            // best-effort só para conectividade/banco. Uma recusa de segurança chega como McpException e
            // NUNCA pode ser engolida aqui — engolida, o preview roda contra o tenant da rota e a IA lê
            // que gravou no cliente que pediu.
            catch (McpException) { throw; }
            catch { /* pre-check is best-effort (TS swallows) */ }

            var insQ = Writes.InsertTaxCode(d, schema);
            sqls.Add(insQ.Sql);
            allParams.Add(new List<object?> { code, name, rate, tfcId ?? 0L, validForAR, validForAP });

            if ((tfcId is null || tfcId == 0) && !string.IsNullOrEmpty(familyLines))
            {
                List<(long DispOrder, long TypeId, long FmlId)> lines;
                try
                {
                    using var doc = JsonDocument.Parse(familyLines);
                    var root = doc.RootElement.Clone();
                    lines = new List<(long, long, long)>();
                    foreach (var el in root.EnumerateArray())
                        lines.Add((JsonNum(el, "dispOrder"), JsonNum(el, "typeId"), JsonNum(el, "fmlId")));
                }
                catch (JsonException)
                {
                    throw new McpException("Gravação recusada — \"familyLines\" não é um array JSON válido (formato: [{\"dispOrder\":1,\"typeId\":33,\"fmlId\":22}]). Nenhuma operação foi enviada ao SAP.");
                }

                if (lines.Count > 200)
                    throw new McpException($"Gravação recusada — {lines.Count} linhas de família acima do teto de 200 statements por lote. " +
                        "Divida em duas prévias. Nenhuma operação foi enviada ao SAP.");

                // OTFC.AbsId não tem sequence exposta; alocar max+1 na hora. O hack anterior
                // (timestamp % 100000) podia colidir com uma família já existente na base.
                var nextQ = Writes.NextId(d, schema, "OTFC", "AbsId");
                var nextRows = await relay.QueryAsync(tenantId, nextQ.Sql, nextQ.Params, ct);
                var newTfcId = nextRows.Count > 0 ? Util.AsNumber(nextRows[0], "NextId") ?? 1L : 1L;
                var famQ = Writes.InsertTaxFamily(d, schema);
                sqls.Add(famQ.Sql);
                allParams.Add(new List<object?> { newTfcId, code });

                foreach (var line in lines)
                {
                    var lineQ = Writes.InsertTaxCodeFamily(d, schema);
                    sqls.Add(lineQ.Sql);
                    allParams.Add(new List<object?> { newTfcId, line.DispOrder, line.TypeId, line.FmlId });
                }

                sqls.Add(Writes.UpdateTaxCodeFamilyRef(d, schema));
                allParams.Add(new List<object?> { newTfcId, code });
            }

            // STC1: a família (TFC1) diz QUAIS componentes o código tem; o STC1 diz QUANTO cobra de
            // cada um. Sem ele o código fica com Rate=0 e nenhum componente calculado.
            if (!string.IsNullOrEmpty(taxCodeLines))
            {
                List<(string Stacode, long Statype, double EfctivRate, long FmlId, string CstCodeIn, string CstSuffix)> comps;
                try
                {
                    using var doc = JsonDocument.Parse(taxCodeLines);
                    var root = doc.RootElement.Clone();
                    comps = new List<(string, long, double, long, string, string)>();
                    foreach (var el in root.EnumerateArray())
                        comps.Add((JsonStr(el, "stacode"), JsonNum(el, "statype"), JsonRate(el, "efctivRate"),
                            JsonNum(el, "fmlId"), JsonStr(el, "cstCodeIn"), JsonStr(el, "cstSuffix")));
                }
                catch (JsonException)
                {
                    throw new McpException("Gravação recusada — \"taxCodeLines\" não é um array JSON válido (formato: " +
                        "[{\"stacode\":\"ST1950\",\"statype\":2,\"efctivRate\":19.5,\"fmlId\":1}]). Nenhuma operação foi enviada ao SAP.");
                }

                if (comps.Count > 200)
                    throw new McpException($"Gravação recusada — {comps.Count} linhas de STC1 acima do teto de 200 statements por lote. " +
                        "Divida em duas prévias. Nenhuma operação foi enviada ao SAP.");

                for (var i = 0; i < comps.Count; i++)
                {
                    var c = comps[i];
                    var lineQ = Writes.InsertTaxCodeComponentLine(d, schema);
                    sqls.Add(lineQ.Sql);
                    allParams.Add(new List<object?>
                    {
                        code, (long)i, c.Stacode, c.Statype, "", 0L, c.EfctivRate, c.FmlId, c.CstCodeIn, c.CstSuffix, 0L,
                    });
                }
            }

            // Um agent que não declara mutate_batch (build antigo) continua no laço
            // statement-a-statement: melhor gravar sem rollback do que quebrar a escrita do cliente.
            var atomic = agent.Capabilities?.Contains("mutate_batch", StringComparer.OrdinalIgnoreCase) == true;
            var mode = atomic
                ? $"Modo de execução: LOTE ATÔMICO — {sqls.Count} statements numa transação só; se uma falhar, nenhuma fica."
                : $"Modo de execução: FALLBACK — {sqls.Count} chamadas separadas, sem rollback. O agent conectado não declara \"mutate_batch\"; reinstale para ter escrita atômica.";

            if (ConfirmationGate.IsPreview(confirm))
            {
                var preview = string.Join("\n\n",
                    sqls.Select((s, i) => $"-- Step {i + 1}\n-- Params: {Util.CompactJson(allParams[i])}\n{s}"));
                var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, "sapb1_write_tax_code", sqls, allParams);
                Audit.Log(agent.TenantId, "sapb1_write_tax_code", "NO", sqls, allParams.SelectMany(x => x).ToList(),
                    null, null, ConfirmationGate.Fingerprint(token));
                return $"PREVIEW (confirm=NO):\n\n{preview}\n\n{mode}{ConfirmationGate.PreviewInstruction(token)}";
            }

            ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema,
                "sapb1_write_tax_code", sqls, allParams);

            var results = new List<Dictionary<string, object?>>();
            try
            {
                if (atomic)
                {
                    var (rows, _) = await relay.MutateBatchAsync(tenantId,
                        Enumerable.Range(0, sqls.Count).Select(i => (sqls[i], (IReadOnlyList<object?>)allParams[i])).ToList(), ct);
                    for (var i = 0; i < sqls.Count; i++)
                        results.Add(new Dictionary<string, object?>
                        {
                            ["step"] = i + 1, ["sql"] = sqls[i],
                            ["rowsAffected"] = i < rows.Length ? rows[i] : (int?)null,
                        });
                    Audit.Log(agent.TenantId, "sapb1_write_tax_code", "YES", sqls, allParams.SelectMany(x => x).ToList(), results,
                        null, ConfirmationGate.Fingerprint(previewToken!));
                    return $"Código \"{code}\" criado em lote atômico ({results.Count} statements, transação committed).\n\n{Util.Json(results)}";
                }

                for (var i = 0; i < sqls.Count; i++)
                {
                    var r = await relay.MutateAsync(tenantId, sqls[i], allParams[i], ct);
                    results.Add(new Dictionary<string, object?> { ["step"] = i + 1, ["sql"] = sqls[i], ["rowsAffected"] = r });
                }
                Audit.Log(agent.TenantId, "sapb1_write_tax_code", "YES", sqls, allParams.SelectMany(x => x).ToList(), results,
                    null, ConfirmationGate.Fingerprint(previewToken!));
                return $"Código \"{code}\" criado em {results.Count} chamadas separadas (agent sem \"mutate_batch\": sem rollback).\n\n{Util.Json(results)}";
            }
            catch (McpException) { throw; }
            catch (Exception ex)
            {
                Audit.Log(agent.TenantId, "sapb1_write_tax_code", "YES", sqls, null, null, ex.Message,
                    ConfirmationGate.Fingerprint(previewToken!));
                // Sem isto o cliente recebe um texto "Erro:" com isError ausente e lê como sucesso —
                // exatamente a classe de defeito que a trava de confirmação fechou (roadmap §6.4).
                throw new McpException(atomic
                    ? $"Gravação interrompida — {ex.Message} Nada foi confirmado em lote: leia \"desfeito por completo\" " +
                      "na mensagem acima antes de repetir, e confira com sapb1_read_tax_code."
                    : $"Gravação interrompida — {ex.Message} ATENÇÃO: este agent grava statement por statement, sem " +
                      "rollback — parte do lote pode ter ficado gravada. Confira com sapb1_read_tax_code antes de repetir.");
            }
        }
        // McpException = recusa da trava de confirmação: precisa subir para o SDK virar
        // CallToolResult com isError=true. Transformar em string aqui produziria um "Erro:" que o
        // cliente lê como sucesso.
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            // Fora do try interno: falha de preparo (alocação de Id, JSON de familyLines) também é
            // recusa de gravação e precisa chegar como erro MCP.
            Audit.Log(agent.TenantId, "sapb1_write_tax_code", confirm, sqls, null, null, ex.Message,
                previewToken is null ? null : ConfirmationGate.Fingerprint(previewToken));
            throw new McpException($"Gravação não executada — {ex.Message} Nenhuma transação foi confirmada; confira com sapb1_read_tax_code.");
        }
    }

    [McpServerTool(Name = "sapb1_write_tax_code_lock", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Bloqueia ou libera VÁRIOS códigos de imposto numa só chamada: UPDATE OSTC.Lock em lote " +
        "(transação única quando o agent declara \"mutate_batch\"). Substitui N chamadas de sapb1_write_tax_code " +
        "para o mesmo efeito e é retomável: repita a MESMA lista e os códigos já no estado pedido são pulados. " +
        "Estampa o rastro que a tela do ERP mostra: UpdateDate = data do próprio banco, UserSign2 = autor " +
        "(default \"manager\"). \"codes\" aceita array JSON (recomendado) ou texto separado por " +
        "vírgula/ponto-e-vírgula/espaço/quebra de linha. " +
        "confirm=\"NO\" devolve a prévia (o que muda, o que já está assim, o que não existe) + previewToken; " +
        "confirm=\"YES\" executa só com esse token (uso único, 15 min). Teto de 200 códigos por lote.")]
    public async Task<string> WriteTaxCodeLock(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("Lista de códigos de imposto. Prefira array JSON: [\"1102083R\", \"S511205\"]. " +
            "Também aceita texto colado de planilha: \"1102083R, S511205\" ou um por linha.")] JsonElement codes,
        [Description("\"Y\" = bloqueado (o \"Bloqueado\" da tela do ERP), \"N\" = liberado.")] string value,
        [Description("Autor registrado em OSTC.UserSign2: USERID numérico de OUSR (ex.: 1) ou USER_CODE " +
            "(ex.: \"manager\"). Opcional: sem ele usa o USER_CODE \"manager\".")] JsonElement? userSign = null,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        const string tool = "sapb1_write_tax_code_lock";
        // Um lote = uma transação = uma chamada do agent. O teto é o mesmo das outras tools de lote
        // (write_tax_code usa 200 statements) e mantém o preview legível dentro do contexto de quem chama.
        const int LotCap = 200;
        const int RequestCap = 2000;

        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, tool);
        ConfirmationGate.Enter(confirm, previewToken, tool, TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var target = (value ?? "").Trim().ToUpperInvariant();
        if (target != "Y" && target != "N")
            throw new McpException($"Gravação recusada — \"value\" deve ser exatamente \"Y\" (bloquear) ou \"N\" (liberar). " +
                $"Recebido: \"{TrimForMessage(value)}\". Nenhuma operação foi enviada ao SAP.");

        var (requested, malformed) = ParseCodeList(codes);
        if (malformed.Count > 0)
            throw new McpException($"Gravação recusada — {malformed.Count} trechos não parecem código de imposto " +
                $"(mais de 40 caracteres ou com chave de JSON): \"{TrimForMessage(malformed[0])}\". " +
                "Envie só os códigos, em array JSON ou separados por vírgula. Nenhuma operação foi enviada ao SAP.");
        if (requested.Count == 0)
            throw new McpException("Gravação recusada — \"codes\" não contém nenhum código. Formato: array JSON " +
                "[\"1102083R\",\"S511205\"] ou texto separado por vírgula / ponto e vírgula / espaço / linha. " +
                "Nenhuma operação foi enviada ao SAP.");
        if (requested.Count > RequestCap)
            throw new McpException($"Gravação recusada — {requested.Count} códigos acima do teto de {RequestCap} por chamada. " +
                "Divida a lista em duas. Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            // O autor é resolvido no cadastro ANTES de montar o lote: UserSign2 com USERID que não
            // existe em OUSR sai em branco na tela do ERP, e o rastro é justamente o objetivo daqui.
            var who = JsonPiece(userSign);
            var whoWasDefaulted = who.Length == 0;
            if (whoWasDefaulted) who = "manager";
            var byId = long.TryParse(who, out var whoId);
            var whoQ = Writes.ResolveSign(d, schema, byId);
            var whoRows = await relay.QueryAsync(tenantId, whoQ.Sql,
                new List<object?> { byId ? (object)whoId : who }, ct, 5);
            var signId = whoRows.Count > 0 ? Util.AsNumber(whoRows[0], "USERID") ?? -1 : -1;
            var signCode = whoRows.Count > 0 ? CellStr(whoRows[0], "USER_CODE") : "";
            if (signId < 0)
                throw new McpException($"Gravação recusada — \"{TrimForMessage(who)}\" não é usuário deste SAP (OUSR). " +
                    "Leia os usuários com: SELECT USERID, USER_CODE, U_NAME FROM OUSR — e reenvie com userSign=<USERID>. " +
                    "Nenhuma operação foi enviada ao SAP.");
            var whoLabel = $"{signCode} (USERID {signId})";

            // Leitura do estado atual ANTES de montar o lote: sem ela a ferramenta gravaria 200 UPDATEs
            // sobre códigos que já estão bloqueados ou que não existem, e a prévia não diria o que muda.
            var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < requested.Count; i += LotCap)
            {
                var chunk = requested.GetRange(i, Math.Min(LotCap, requested.Count - i));
                var stateQ = Writes.LockStates(d, schema, chunk.Count);
                var rows = await relay.QueryAsync(tenantId, stateQ.Sql, chunk.ConvertAll<object?>(c => c), ct, QueryGuard.MaxRows);
                foreach (var row in rows)
                {
                    var c = CellStr(row, "Code");
                    if (c.Length > 0) current[c] = CellStr(row, "Lock");
                }
            }

            var toChange = new List<string>();
            var already = new List<string>();
            var missing = new List<string>();
            foreach (var c in requested)
            {
                if (!current.TryGetValue(c, out var state)) missing.Add(c);
                else if (state == target) already.Add(c);
                else toChange.Add(c);
            }

            if (toChange.Count == 0)
            {
                Audit.Log(agent.TenantId, tool, confirm, new List<string>(), null,
                    new Dictionary<string, object?> { ["alterar"] = 0, ["jaNoEstado"] = already.Count, ["inexistentes"] = missing.Count },
                    null, previewToken is null ? null : ConfirmationGate.Fingerprint(previewToken));
                return $"Nada a gravar — nenhum dos {requested.Count} códigos precisa mudar para Lock=\"{target}\" no tenant " +
                    $"\"{agent.TenantId}\" ({schema}).\n  já estão em \"{target}\": {already.Count}\n  não existem em OSTC: {missing.Count}" +
                    (missing.Count > 0 ? $"\n  exemplos: {Join(missing, 20)}" : "") +
                    "\nNenhuma operação foi enviada ao SAP.";
            }

            var lot = toChange.GetRange(0, Math.Min(LotCap, toChange.Count));
            var remainder = toChange.Count - lot.Count;

            var lockQ = Writes.UpdateTaxCodeLock(d, schema);
            var sqls = new List<string>();
            var allParams = new List<List<object?>>();
            foreach (var c in lot)
            {
                sqls.Add(lockQ.Sql);
                allParams.Add(new List<object?> { target, signId, c });
            }

            // Um agent que não declara mutate_batch (build antigo) continua no laço statement-a-statement,
            // como em sapb1_write_tax_code: melhor gravar sem rollback do que quebrar o cliente.
            var atomic = agent.Capabilities?.Contains("mutate_batch", StringComparer.OrdinalIgnoreCase) == true;
            var mode = atomic
                ? $"Modo de execução: LOTE ATÔMICO — {sqls.Count} UPDATEs numa transação só; se um falhar, nenhum fica."
                : $"Modo de execução: FALLBACK — {sqls.Count} chamadas separadas, sem rollback. O agent conectado não declara \"mutate_batch\"; reinstale para ter escrita atômica.";

            var summary = $"OSTC.Lock → \"{target}\" no tenant \"{agent.TenantId}\" (database/schema: {schema ?? "(padrão)"}, {d.Name})\n" +
                $"  códigos recebidos: {requested.Count}\n" +
                $"  neste lote (vai mudar): {lot.Count}\n" +
                $"  já estavam em \"{target}\" (pulados): {already.Count}\n" +
                $"  não existem em OSTC (pulados): {missing.Count}\n" +
                $"  restantes para a próxima chamada: {remainder}\n" +
                $"  rastro na tela do ERP: UpdateDate = data do banco, UserSign2 = {whoLabel}";

            if (ConfirmationGate.IsPreview(confirm))
            {
                var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, tool, sqls, allParams);
                Audit.Log(agent.TenantId, tool, "NO", sqls, allParams.SelectMany(x => x).ToList(), null, null,
                    ConfirmationGate.Fingerprint(token));
                return "PREVIEW (confirm=NO):\n\n" + summary + "\n\nCódigos deste lote:\n" + Join(lot, lot.Count) +
                    $"\n\nStatement (idêntica para todos; muda só o último parâmetro):\n{lockQ.Sql}" +
                    $"\n-- Params por código: [\"{target}\", {signId}, \"<código>\"]" +
                    (whoWasDefaulted ? $"\n-- Autor não veio em \"userSign\": usando o padrão do SAP (\"{whoLabel}\")." : "") + "\n\n" +
                    (already.Count > 0 ? $"Já no estado pedido: {Join(already, 40)}\n" : "") +
                    (missing.Count > 0 ? $"Não existem no cadastro: {Join(missing, 40)}\n" : "") +
                    (remainder > 0 ? $"\nFicam para a próxima chamada: {remainder} códigos — repita a MESMA lista com os mesmos parâmetros depois de executar este lote (os já gravados serão pulados)." : "") +
                    $"\n{mode}{ConfirmationGate.PreviewInstruction(token)}";
            }

            ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema, tool, sqls, allParams);

            var anomalies = new List<Dictionary<string, object?>>();
            var changed = 0;
            try
            {
                if (atomic)
                {
                    var (rows, _) = await relay.MutateBatchAsync(tenantId,
                        Enumerable.Range(0, sqls.Count).Select(i => (sqls[i], (IReadOnlyList<object?>)allParams[i])).ToList(), ct);
                    for (var i = 0; i < lot.Count; i++)
                    {
                        var r = i < rows.Length ? rows[i] : -1;
                        if (r == 1) changed++;
                        else anomalies.Add(new Dictionary<string, object?> { ["code"] = lot[i], ["rowsAffected"] = r });
                    }
                }
                else
                {
                    for (var i = 0; i < sqls.Count; i++)
                    {
                        var r = await relay.MutateAsync(tenantId, sqls[i], allParams[i], ct);
                        if (r == 1) changed++;
                        else anomalies.Add(new Dictionary<string, object?> { ["code"] = lot[i], ["rowsAffected"] = r });
                    }
                }

                Audit.Log(agent.TenantId, tool, "YES", sqls, allParams.SelectMany(x => x).ToList(),
                    new Dictionary<string, object?> { ["alterados"] = changed, ["anomalias"] = anomalies.Count,
                        ["pulados"] = already.Count, ["inexistentes"] = missing.Count, ["restantes"] = remainder },
                    null, ConfirmationGate.Fingerprint(previewToken!));

                return $"LOTE EXECUTADO ({(atomic ? "transação única" : $"{sqls.Count} chamadas separadas, sem rollback")}): " +
                    $"{changed}/{lot.Count} códigos com Lock=\"{target}\".\n" +
                    $"  já estavam em \"{target}\": {already.Count} · não existem: {missing.Count} · restantes: {remainder}\n" +
                    (remainder > 0 ? $"  Repita a MESMA chamada (confirm=\"NO\" → \"YES\") para os {remainder} restantes.\n" : "") +
                    (anomalies.Count > 0
                        ? $"  ATENÇÃO — {anomalies.Count} statements não alteraram exatamente 1 linha:\n{Util.Json(anomalies)}\n"
                        : "") +
                    "  Confira com sapb1_read_tax_code ou: SELECT Code, Lock FROM OSTC WHERE Code IN (...).";
            }
            catch (McpException) { throw; }
            catch (Exception ex)
            {
                Audit.Log(agent.TenantId, tool, "YES", sqls, null, null, ex.Message,
                    ConfirmationGate.Fingerprint(previewToken!));
                throw new McpException(atomic
                    ? $"Lote não confirmado — {ex.Message} Em lote atômico o agent desfaz tudo: confira com " +
                      "SELECT Code, Lock FROM OSTC antes de repetir."
                    : $"Lote interrompido — {ex.Message} ATENÇÃO: este agent grava statement por statement, sem rollback — " +
                      "parte do lote pode ter ficado gravada. A lista é retomável: repite-se e os já bloqueados são pulados.");
            }
        }
        // McpException = recusa da trava: sobe para o SDK virar isError=true (ver write_tax_code).
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            Audit.Log(agent.TenantId, tool, confirm, null, null, null, ex.Message,
                previewToken is null ? null : ConfirmationGate.Fingerprint(previewToken));
            throw new McpException($"Gravação não executada — {ex.Message} Nenhuma transação foi confirmada; " +
                "confira com sapb1_read_tax_code.");
        }
    }

    // Linha de STC1 como sai da leitura (TaxCodes.GetTaxCodeComponents), na forma que a prévia mostra.
    private sealed record Line(long LineId, string Stacode, string Statype, double EfctivRate, long FmlId,
        string CstCodeIn, string CstSuffix);

    [McpServerTool(Name = "sapb1_write_tax_code_lines", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Corrige as LINHAS de componente (STC1) de um código de imposto que já existe: código de " +
        "alíquota (stacode), tipo (statype), alíquota efetiva (efctivRate), fórmula (fmlId) e o CST " +
        "(cstCodeIn + cstSuffix) — o campo que a Service Layer nem projeta e a DI API nem escreve. " +
        "Não cria código nem linha: para isso use sapb1_write_tax_code (com taxCodeLines). " +
        "Cada objeto de \"lines\" precisa de um seletor: \"lineId\" (o Line_ID lido com sapb1_read_tax_code) " +
        "ou \"stacode\" (quando stacode é o seletor, ele identifica a linha; para TROCAR o código de alíquota " +
        "selecione por lineId). Campo ausente fica como está; string vazia limpa o CST. Campo que já vale o " +
        "pedido é pulado, então a mesma chamada pode ser reenviada. " +
        "Estampa UpdateDate/UserSign2 no cabeçalho (rastro na tela do ERP) e, com \"rate\", realinha OSTC.Rate " +
        "com a soma das linhas. confirm=\"NO\" devolve a prévia antes→depois + previewToken; confirm=\"YES\" " +
        "executa só com esse token (uso único, 15 min). Teto de 200 linhas por chamada.")]
    public async Task<string> WriteTaxCodeLines(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("Código de imposto já existente em OSTC (ex.: \"1102A001\").")] string code,
        [Description("Array JSON de linhas. Ex.: [{\"lineId\":0,\"cstCodeIn\":\"000000000000004900\",\"cstSuffix\":\"00\"}," +
            "{\"stacode\":\"ST1950\",\"efctivRate\":19.5}]")] JsonElement lines,
        [Description("Novo OSTC.Rate do cabeçalho. Use quando a soma dos efctivRate mudar — a prévia calcula a " +
            "soma projetada e avisa. Omitido = Rate intocado.")] JsonElement? rate = null,
        [Description("Autor em OSTC.UserSign2: USERID (ex.: 1) ou USER_CODE (ex.: \"manager\"). Default \"manager\".")] JsonElement? userSign = null,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        const string tool = "sapb1_write_tax_code_lines";
        const int LotCap = 200;

        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, tool);
        ConfirmationGate.Enter(confirm, previewToken, tool, TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var target = (code ?? "").Trim();
        if (target.Length == 0 || target.Length > 40)
            throw new McpException($"Gravação recusada — \"code\" deve ser um código de imposto existente em OSTC " +
                $"(1 a 40 caracteres). Recebido: \"{TrimForMessage(code)}\". Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            var headQ = TaxCodes.GetTaxCode(d, schema);
            var headRows = await relay.QueryAsync(tenantId, headQ.Sql, new List<object?> { target }, ct, 5);
            if (headRows.Count == 0)
                throw new McpException($"Gravação recusada — \"{target}\" não existe em OSTC no schema {schema ?? "(padrão)"}. " +
                    "Código novo se cria com sapb1_write_tax_code. Nenhuma operação foi enviada ao SAP.");
            var dbRate = NumberCell(headRows[0], "Rate");

            var compQ = TaxCodes.GetTaxCodeComponents(d, schema);
            var rows = await relay.QueryAsync(tenantId, compQ.Sql, new List<object?> { target }, ct, QueryGuard.MaxRows);
            if (rows.Count == 0)
                throw new McpException($"Gravação recusada — \"{target}\" não tem nenhuma linha em STC1. Código sem " +
                    "componente não calcula imposto nenhum, e esta tool só corrige linha que já existe: crie as linhas " +
                    "com sapb1_write_tax_code (parâmetro taxCodeLines). Nenhuma operação foi enviada ao SAP.");

            var existing = rows.Select(r => new Line(
                (long)NumberCell(r, "Line_ID"),
                CellStr(r, "STACode"),
                CellStr(r, "STAType"),
                NumberCell(r, "EfctivRate"),
                (long)NumberCell(r, "FmlId"),
                CellStr(r, "CstCodeIn"),
                CellStr(r, "CstSuffix"))).ToList();

            List<JsonElement> asked;
            if (lines.ValueKind == JsonValueKind.Array)
            {
                asked = lines.EnumerateArray().Select(x => x.Clone()).ToList();
            }
            else
            {
                var text = JsonPiece(lines).Trim();
                if (text.Length == 0)
                    throw new McpException($"Gravação recusada — \"lines\" veio vazio. Formato: " +
                        "[{\"lineId\":0,\"cstCodeIn\":\"...4900\",\"cstSuffix\":\"00\"}]. Nenhuma operação foi enviada ao SAP.");
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
                    asked = doc.RootElement.EnumerateArray().Select(x => x.Clone()).ToList();
                }
                catch (JsonException)
                {
                    throw new McpException($"Gravação recusada — \"lines\" não é um array JSON válido. Formato: " +
                        "[{\"lineId\":0,\"stacode\":\"ST1950\",\"efctivRate\":19.5}]. Nenhuma operação foi enviada ao SAP.");
                }
            }
            if (asked.Count == 0)
                throw new McpException("Gravação recusada — \"lines\" é um array sem nenhum objeto de linha. " +
                    "Nenhuma operação foi enviada ao SAP.");
            if (asked.Count > LotCap)
                throw new McpException($"Gravação recusada — {asked.Count} linhas acima do teto de {LotCap} statements por lote. " +
                    "Divida em duas prévias. Nenhuma operação foi enviada ao SAP.");

            var camel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["STACode"] = "stacode", ["STAType"] = "statype", ["EfctivRate"] = "efctivRate",
                ["FmlId"] = "fmlId", ["CstCodeIn"] = "cstCodeIn", ["CstSuffix"] = "cstSuffix"
            };
            var caps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["STACode"] = 8, ["CstCodeIn"] = 20, ["CstSuffix"] = 2
            };

            var sqls = new List<string>();
            var allParams = new List<List<object?>>();
            var edits = new List<string>();
            var noops = new List<string>();
            var projected = existing.ToDictionary(l => l.LineId, l => l.EfctivRate);
            var touched = new HashSet<long>();

            for (var i = 0; i < asked.Count; i++)
            {
                var el = asked[i];
                if (el.ValueKind != JsonValueKind.Object)
                    throw new McpException($"Gravação recusada — item {i + 1} de \"lines\" não é objeto. Formato: " +
                        "{\"lineId\":0,\"cstCodeIn\":\"...\"}. Nenhuma operação foi enviada ao SAP.");

                var allowed = new HashSet<string>(camel.Values, StringComparer.OrdinalIgnoreCase) { "lineId" };
                string? badKey = null;
                foreach (var p in el.EnumerateObject())
                    if (!allowed.Contains(p.Name)) { badKey = p.Name; break; }
                if (badKey is not null)
                    throw new McpException($"Gravação recusada — item {i + 1} de \"lines\" traz \"{badKey}\", que não é " +
                        $"campo de STC1. Aceitos: lineId (seletor), {string.Join(", ", camel.Values)} " +
                        "(\"stacode\" como seletor apenas identifica a linha). Nenhuma operação foi enviada ao SAP.");

                var hasLineId = TryNumValue(el, "lineId", out var lineIdRaw);
                var hasStacode = TryTextValue(el, "stacode", out var selector);
                if (!hasLineId && !hasStacode)
                    throw new McpException($"Gravação recusada — item {i + 1} de \"lines\" não diz qual linha mudar. " +
                        $"Informe \"lineId\" ou \"stacode\". Linhas de \"{target}\": {Legend(existing)}. " +
                        "Nenhuma operação foi enviada ao SAP.");

                var match = hasLineId
                    ? existing.Where(l => l.LineId == (long)lineIdRaw).ToList()
                    : existing.Where(l => string.Equals(l.Stacode, selector.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (match.Count == 0)
                    throw new McpException($"Gravação recusada — {target} não tem linha com " +
                        (hasLineId ? $"lineId {(long)lineIdRaw}" : $"stacode \"{selector.Trim()}\"") + $". " +
                        $"Linhas existentes: {Legend(existing)}. Nenhuma operação foi enviada ao SAP.");
                if (match.Count > 1)
                    throw new McpException($"Gravação recusada — o stacode \"{selector.Trim()}\" aparece em {match.Count} " +
                        $"linhas de {target} (lineId {Join(match.ConvertAll(l => l.LineId.ToString()), 20)}). " +
                        "Selecione por lineId para não gravar na linha errada. Nenhuma operação foi enviada ao SAP.");

                var row = match[0];
                if (!touched.Add(row.LineId))
                    throw new McpException($"Gravação recusada — a linha {row.LineId} aparece mais de uma vez em \"lines\". " +
                        "Una os campos num só objeto. Nenhuma operação foi enviada ao SAP.");

                var cols = new List<string>();
                var ps = new List<object?>();
                var changes = new List<string>();
                foreach (var col in Writes.TaxCodeLineColumns)
                {
                    // stacode escolhido como seletor é identidade da linha, não mudança pedida.
                    if (col == "STACode" && !hasLineId) continue;
                    var key = camel[col];
                    if (!el.TryGetProperty(key, out var pv)) continue;

                    if (col is "STAType" or "FmlId" or "EfctivRate")
                    {
                        if (!TryNumValue(pv, out var num))
                            throw new McpException($"Gravação recusada — item {i + 1}: \"{key}\" = " +
                                $"\"{TrimForMessage(pv.GetRawText())}\" não é número. Nenhuma operação foi enviada ao SAP.");
                        if (num < 0)
                            throw new McpException($"Gravação recusada — item {i + 1}: \"{key}\" = {Fmt(num)} é negativo. " +
                                "Zerar um componente se faz com 0. Nenhuma operação foi enviada ao SAP.");
                        var beforeNum = col == "STAType" ? ParseOrZero(row.Statype)
                            : col == "FmlId" ? row.FmlId : row.EfctivRate;
                        if (Math.Abs(beforeNum - num) < 0.0000001) continue;
                        cols.Add(col);
                        ps.Add(col == "EfctivRate" ? num : (long)num);
                        changes.Add($"{key}: {Fmt(beforeNum)} → {Fmt(num)}");
                        if (col == "EfctivRate") projected[row.LineId] = num;
                        continue;
                    }

                    if (!TryTextValue(pv, out var txt))
                        throw new McpException($"Gravação recusada — item {i + 1}: \"{key}\" não é texto nem número. " +
                            "Nenhuma operação foi enviada ao SAP.");
                    txt = txt.Trim();
                    if (txt.Length > caps[col])
                        throw new McpException($"Gravação recusada — item {i + 1}: \"{key}\" tem {txt.Length} caracteres, " +
                            $"acima dos {caps[col]} de STC1.{col} (medido no HANA e no SQL Server). Gravar truncado " +
                            "deixaria um CST errado no cadastro. Nenhuma operação foi enviada ao SAP.");
                    if (col == "STACode" && txt.Length == 0)
                        throw new McpException("Gravação recusada — \"stacode\" vazio deixaria a linha sem código de " +
                            "alíquota. Para limpar CST use cstCodeIn/cstSuffix com \"\". Nenhuma operação foi enviada ao SAP.");
                    var before = col == "STACode" ? row.Stacode : col == "CstCodeIn" ? row.CstCodeIn : row.CstSuffix;
                    if (string.Equals(before, txt, StringComparison.Ordinal)) continue;
                    cols.Add(col);
                    ps.Add(txt);
                    changes.Add($"{key}: \"{before}\" → \"{(txt.Length == 0 ? "(vazio)" : txt)}\"");
                }

                if (cols.Count == 0)
                {
                    noops.Add($"linha {row.LineId} ({row.Stacode})");
                    continue;
                }

                sqls.Add(Writes.UpdateTaxCodeLine(d, schema, cols).Sql);
                ps.Add(target);
                ps.Add(row.LineId);
                allParams.Add(ps);
                edits.Add($"  linha {row.LineId} ({row.Stacode}): {string.Join(" · ", changes)}");
            }

            if (sqls.Count == 0)
            {
                Audit.Log(agent.TenantId, tool, confirm, new List<string>(), null,
                    new Dictionary<string, object?> { ["alterar"] = 0, ["jaAssim"] = noops.Count }, null,
                    previewToken is null ? null : ConfirmationGate.Fingerprint(previewToken));
                return $"Nada a gravar — as {noops.Count} linha(s) de \"{target}\" já têm exatamente os valores pedidos" +
                    (noops.Count > 0 ? $": {Join(noops, 20)}" : "") + ". Nenhuma operação foi enviada ao SAP.";
            }

            var who = JsonPiece(userSign);
            var whoWasDefaulted = who.Length == 0;
            if (whoWasDefaulted) who = "manager";
            var byId = long.TryParse(who, out var whoId);
            var whoQ = Writes.ResolveSign(d, schema, byId);
            var whoRows = await relay.QueryAsync(tenantId, whoQ.Sql, new List<object?> { byId ? (object)whoId : who }, ct, 5);
            var signId = whoRows.Count > 0 ? Util.AsNumber(whoRows[0], "USERID") ?? -1 : -1;
            var signCode = whoRows.Count > 0 ? CellStr(whoRows[0], "USER_CODE") : "";
            if (signId < 0)
                throw new McpException($"Gravação recusada — \"{TrimForMessage(who)}\" não é usuário deste SAP (OUSR). " +
                    "Leia os usuários com: SELECT USERID, USER_CODE, U_NAME FROM OUSR — e reenvie com userSign=<USERID>. " +
                    "Nenhuma operação foi enviada ao SAP.");
            var whoLabel = $"{signCode} (USERID {signId})";

            double? headerRate = null;
            if (rate is { } rv && rv.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            {
                if (!TryNumValue(rv, out var r) || r < 0)
                    throw new McpException($"Gravação recusada — \"rate\" deve ser um número ≥ 0 (a alíquota do cabeçalho). " +
                        $"Recebido: \"{TrimForMessage(rv.GetRawText())}\". Nenhuma operação foi enviada ao SAP.");
                headerRate = r;
            }

            var sumBefore = existing.Sum(l => l.EfctivRate);
            var sumAfter = projected.Values.Sum();
            var rateNote = headerRate is null
                ? Math.Abs(sumAfter - dbRate) > 0.0001
                    ? $"  ⚠ OSTC.Rate é {Fmt(dbRate)} e a soma das linhas depois da mudança fica {Fmt(sumAfter)}. " +
                      $"Reenvie a prévia com rate={Fmt(sumAfter)} para o cabeçalho bater com as linhas."
                    : $"  OSTC.Rate ({Fmt(dbRate)}) continua igual à soma das linhas ({Fmt(sumAfter)})."
                : Math.Abs(headerRate.Value - sumAfter) > 0.0001
                    ? $"  ⚠ rate={Fmt(headerRate.Value)} informado difere da soma projetada das linhas ({Fmt(sumAfter)}). " +
                      "O cabeçalho é o que a tela mostra como alíquota do código — confira antes de executar."
                    : $"  OSTC.Rate → {Fmt(headerRate.Value)} = soma das linhas ({Fmt(sumAfter)}).";

            var headerOp = Writes.UpdateTaxCodeHeader(d, schema, headerRate is not null);
            var headerPs = new List<object?>();
            if (headerRate is not null) headerPs.Add(headerRate.Value);
            headerPs.Add(signId);
            headerPs.Add(target);
            sqls.Add(headerOp.Sql);
            allParams.Add(headerPs);

            var atomic = agent.Capabilities?.Contains("mutate_batch", StringComparer.OrdinalIgnoreCase) == true;
            var mode = atomic
                ? $"Modo de execução: LOTE ATÔMICO — {sqls.Count} statements numa transação só; se um falhar, nenhum fica."
                : $"Modo de execução: FALLBACK — {sqls.Count} chamadas separadas, sem rollback. O agent conectado não declara \"mutate_batch\"; reinstale para ter escrita atômica.";

            var summary = $"STC1 de \"{target}\" no tenant \"{agent.TenantId}\" (database/schema: {schema ?? "(padrão)"}, {d.Name})\n" +
                $"  cabeçalho: {CellStr(headRows[0], "Name")} · Rate {Fmt(dbRate)} · TfcId {(long)NumberCell(headRows[0], "TfcId")}\n" +
                $"  linhas do código: {existing.Count} · linhas a mudar: {sqls.Count - 1}\n" +
                (noops.Count > 0 ? $"  já no valor pedido (puladas): {Join(noops, 20)}\n" : "") +
                $"  soma dos EfctivRate: {Fmt(sumBefore)} → {Fmt(sumAfter)}\n" + rateNote + "\n" +
                $"  rastro na tela do ERP: UpdateDate = data do banco, UserSign2 = {whoLabel}";

            if (ConfirmationGate.IsPreview(confirm))
            {
                var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, tool, sqls, allParams);
                Audit.Log(agent.TenantId, tool, "NO", sqls, allParams.SelectMany(x => x).ToList(), null, null,
                    ConfirmationGate.Fingerprint(token));
                return "PREVIEW (confirm=NO):\n\n" + summary + "\n\nMudanças por linha:\n" + Join(edits, edits.Count) +
                    "\n\nStatements:\n" + string.Join("\n", sqls.Select((s, k) => $"-- Step {k + 1}\n-- Params: {Util.CompactJson(allParams[k])}\n{s}")) +
                    (whoWasDefaulted ? $"\n-- Autor não veio em \"userSign\": usando o padrão do SAP (\"{whoLabel}\")." : "") +
                    $"\n{mode}{ConfirmationGate.PreviewInstruction(token)}";
            }

            ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema, tool, sqls, allParams);

            var anomalies = new List<Dictionary<string, object?>>();
            var done = 0;
            try
            {
                if (atomic)
                {
                    var (affected, _) = await relay.MutateBatchAsync(tenantId,
                        Enumerable.Range(0, sqls.Count).Select(k => (sqls[k], (IReadOnlyList<object?>)allParams[k])).ToList(), ct);
                    for (var k = 0; k < sqls.Count; k++)
                    {
                        var r = k < affected.Length ? affected[k] : -1;
                        if (r == 1) done++;
                        else anomalies.Add(new Dictionary<string, object?> { ["step"] = k + 1, ["sql"] = sqls[k], ["rowsAffected"] = r });
                    }
                }
                else
                {
                    for (var k = 0; k < sqls.Count; k++)
                    {
                        var r = await relay.MutateAsync(tenantId, sqls[k], allParams[k], ct);
                        if (r == 1) done++;
                        else anomalies.Add(new Dictionary<string, object?> { ["step"] = k + 1, ["sql"] = sqls[k], ["rowsAffected"] = r });
                    }
                }

                Audit.Log(agent.TenantId, tool, "YES", sqls, allParams.SelectMany(x => x).ToList(),
                    new Dictionary<string, object?> { ["statements"] = sqls.Count, ["afetadas1Linha"] = done,
                        ["anomalias"] = anomalies.Count, ["puladas"] = noops.Count },
                    null, ConfirmationGate.Fingerprint(previewToken!));

                return $"LINHAS ATUALIZADAS ({(atomic ? "transação única" : $"{sqls.Count} chamadas separadas, sem rollback")}): " +
                    $"{done}/{sqls.Count} statements alteraram exatamente 1 linha em \"{target}\".\n" +
                    "  mudanças: " + Join(edits, edits.Count).Replace("\n", " ").Trim() + "\n" +
                    (anomalies.Count > 0 ? $"  ATENÇÃO — {anomalies.Count} statements fora de 1 linha:\n{Util.Json(anomalies)}\n" : "") +
                    "  Confira com sapb1_read_tax_code(code=\"" + target + "\") e, se a caixa tiver DI API, " +
                    "leia as linhas por lá para ver o que o ERP enxerga.";
            }
            catch (McpException) { throw; }
            catch (Exception ex)
            {
                Audit.Log(agent.TenantId, tool, "YES", sqls, null, null, ex.Message, ConfirmationGate.Fingerprint(previewToken!));
                throw new McpException(atomic
                    ? $"Gravação não confirmada — {ex.Message} Em lote atômico o agent desfaz tudo; confira com sapb1_read_tax_code antes de repetir."
                    : $"Gravação interrompida — {ex.Message} ATENÇÃO: este agent grava statement por statement, sem rollback — " +
                      "parte das linhas pode ter ficado gravada. A chamada é retomável: repita e o que já está no valor pedido é pulado.");
            }
        }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            Audit.Log(agent.TenantId, tool, confirm, null, null, null, ex.Message,
                previewToken is null ? null : ConfirmationGate.Fingerprint(previewToken));
            throw new McpException($"Gravação não executada — {ex.Message} Nenhuma transação foi confirmada; " +
                "confira com sapb1_read_tax_code.");
        }
    }

    private static string Legend(List<Line> lines) => string.Join(" · ", lines.Select(l =>
        $"lineId {l.LineId}={l.Stacode}/{Fmt(l.EfctivRate)}/CST \"{l.CstCodeIn}\"+\"{l.CstSuffix}\""));

    private static string Fmt(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static double ParseOrZero(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // Util.AsNumber truncaria decimal para inteiro (19,5 virava 19) e busca a chave com o casing exato do
    // driver, então a leitura de valor numérico do relay tem o seu próprio conversor.
    private static double NumberCell(Dictionary<string, object?> row, string key)
    {
        object? v = null;
        foreach (var kv in row)
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) { v = kv.Value; break; }
        return v switch
        {
            null => 0,
            decimal m => (double)m,
            double dd => dd,
            float ff => ff,
            long l => l,
            int i => i,
            JsonElement je when je.ValueKind == JsonValueKind.Number => je.GetDouble(),
            string s => ParseOrZero(s.Replace(',', '.')),
            _ => 0
        };
    }

    // Chave ausente ≠ chave vazia: aqui a diferença é a própria operação (não mexer vs. limpar o CST),
    // por isso a leitura é por TryGetProperty e não pelo JsonStr, que devolve "" nos dois casos.
    private static bool TryTextValue(JsonElement el, string name, out string value)
    {
        value = "";
        return el.TryGetProperty(name, out var p) && TryTextValue(p, out value);
    }

    private static bool TryTextValue(JsonElement p, out string value)
    {
        value = p.ValueKind switch
        {
            JsonValueKind.String => p.GetString() ?? "",
            JsonValueKind.Number => p.ToString(),
            JsonValueKind.True or JsonValueKind.False => p.ToString(),
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            _ => p.GetRawText()
        };
        return p.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null);
    }

    private static bool TryNumValue(JsonElement el, string name, out double value)
    {
        value = 0;
        return el.TryGetProperty(name, out var p) && TryNumValue(p, out value);
    }

    private static bool TryNumValue(JsonElement p, out double value)
    {
        value = 0;
        if (p.ValueKind == JsonValueKind.Number) { value = p.GetDouble(); return true; }
        if (p.ValueKind != JsonValueKind.String) return false;
        var s = (p.GetString() ?? "").Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        // 19,5 colado do Excel: a vírgula decimal brasileira precisa ser aceita, o ERP é BR.
        return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    // "codes" chega de cola de planilha ou de array JSON. Códigos medidos em OSTC usam apenas letras,
    // dígitos, ponto e hífen ("0.012500", "TRC-001", "1102083R"), então qualquer outro caractere é
    // separador. Acima de 40 caracteres, ou sobrando chave de objeto, não é código: vai para
    // "malformed" e a tool recusa em vez de gravar um UPDATE que não casa com nada.
    private static (List<string> Codes, List<string> Malformed) ParseCodeList(JsonElement el)
    {
        var pieces = new List<string>();

        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                pieces.Add(item.ValueKind == JsonValueKind.String || item.ValueKind == JsonValueKind.Number
                    ? JsonPiece(item)
                    : item.GetRawText()); // objeto/booleano dentro da lista: cai em "malformed" e a tool recusa.
        }
        else
        {
            var text = JsonPiece(el).Trim();
            if (text.StartsWith("["))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in doc.RootElement.EnumerateArray())
                            pieces.Add(item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : item.ToString());
                    }
                }
                catch (JsonException)
                {
                    pieces.Clear(); // cai na leitura por separadores: "['A','B']" ainda sai aproveitável.
                }
            }

            if (pieces.Count == 0)
                pieces.AddRange(text.Split(new[] { ',', ';', ' ', '\t', '\r', '\n', '"', '\'' },
                    StringSplitOptions.RemoveEmptyEntries));
        }

        var codes = new List<string>();
        var malformed = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var piece in pieces)
        {
            var c = piece.Trim().Trim('[', ']', '{', '}').Trim();
            if (c.Length == 0) continue;
            if (c.Length > 40 || c.IndexOfAny(new[] { '{', '}', ':', '"' }) >= 0) { malformed.Add(c); continue; }
            if (seen.Add(c)) codes.Add(c);
        }
        return (codes, malformed);
    }

    // Parâmetro declarado como JsonElement/JsonElement? = o client pode mandar número, texto ou lista
    // sem o SDK recusar a desserialização (recusa dessa classe vem sem mensagem nenhuma para quem chama).
    private static string JsonPiece(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => "",
        JsonValueKind.String => el.GetString() ?? "",
        JsonValueKind.Number => el.ToString(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => el.GetRawText()
    };

    private static string JsonPiece(JsonElement? el) => el is { } v ? JsonPiece(v) : "";

    // Coluna de linha do relay: o nome chega com o casing do driver, então a busca é por igualdade
    // ignorando caixa, não por indexador.
    private static string CellStr(Dictionary<string, object?> row, string key)
    {
        foreach (var kv in row)
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                return kv.Value?.ToString()?.Trim() ?? "";
        return "";
    }

    private static string Join(List<string> items, int cap)
    {
        var shown = items.Take(cap).ToList();
        return string.Join(", ", shown) + (items.Count > shown.Count ? $" … (+{items.Count - shown.Count})" : "");
    }

    private static string TrimForMessage(string? value)
    {
        var v = value ?? "";
        return v.Length <= 32 ? v : v[..32] + "…";
    }

    [McpServerTool(Name = "sapb1_write_determination", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Cria ou atualiza linha de determinação (TCD3 com vigência + código). confirm=\"NO\" devolve " +
        "prévia + previewToken; confirm=\"YES\" grava só com esse token (uso único).")]
    public async Task<string> WriteDetermination(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("INSERT para nova linha, UPDATE para alterar.")] string action,
        [Description("Data início vigência (YYYY-MM-DD).")] string efctFrom,
        [Description("Código de imposto.")] string taxCode,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("ID do TCD2 (obrigatório para INSERT).")] long? tcd2Id = null,
        [Description("ID do TCD3 (obrigatório para UPDATE).")] long? tcd3Id = null,
        [Description("Data fim vigência (YYYY-MM-DD). Vazio = indeterminado.")] string efctTo = "",
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_write_determination");
        ConfirmationGate.Enter(confirm, previewToken, "sapb1_write_determination", TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        if (action == "INSERT" && (tcd2Id is null || tcd2Id == 0))
            throw new McpException("Gravação recusada — tcd2Id é obrigatório para INSERT em sapb1_write_determination. Nenhuma operação foi enviada ao SAP.");
        if (action == "UPDATE" && (tcd3Id is null || tcd3Id == 0))
            throw new McpException("Gravação recusada — tcd3Id é obrigatório para UPDATE em sapb1_write_determination. Nenhuma operação foi enviada ao SAP.");

        var previewExtra = "";
        if (tcd2Id is not null && tcd2Id != 0)
        {
            try
            {
                var existingQ = Determinations.GetDeterminationByTcd2(d, schema);
                var existing = await relay.QueryAsync(tenantId, existingQ.Sql, new List<object?> { tcd2Id }, ct);
                if (existing.Count > 0) previewExtra = $"\n\nVigências existentes para este TCD2:\n{Util.Json(existing)}";
            }
            catch (McpException) { throw; }
            catch { /* pre-read is best-effort (TS swallows) */ }
        }

        // EfctTo é TIMESTAMP nullable — vazio tem que ser NULL, não string vazia (estourava no binding).
        var efctToVal = string.IsNullOrEmpty(efctTo) ? null : (object?)efctTo;

        // TCD3.AbsId é INTEGER NOT NULL sem auto: alocar max+1 antes de inserir.
        long newAbsId = 0;
        if (action == "INSERT")
        {
            var nextQ = Writes.NextId(d, schema, "TCD3", "AbsId");
            var nextRows = await relay.QueryAsync(tenantId, nextQ.Sql, nextQ.Params, ct);
            newAbsId = nextRows.Count > 0 ? Util.AsNumber(nextRows[0], "NextId") ?? 1L : 1L;
        }

        var q = action == "INSERT" ? Writes.InsertDeterminationLine(d, schema) : Writes.UpdateDeterminationLine(d, schema);
        var sqlParams = action == "INSERT"
            ? new List<object?> { newAbsId, tcd2Id, efctFrom, efctToVal, taxCode }
            : new List<object?> { taxCode, efctFrom, efctToVal, tcd3Id };

        if (ConfirmationGate.IsPreview(confirm))
        {
            var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, "sapb1_write_determination", q.Sql, sqlParams);
            Audit.Log(agent.TenantId, "sapb1_write_determination", "NO", q.Sql, sqlParams, null, null,
                ConfirmationGate.Fingerprint(token));
            return $"PREVIEW (confirm=NO):\n\n-- Params: {Util.CompactJson(sqlParams)}\n{q.Sql}{previewExtra}" +
                ConfirmationGate.PreviewInstruction(token);
        }

        ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema,
            "sapb1_write_determination", q.Sql, sqlParams);

        try
        {
            var r = await relay.MutateAsync(tenantId, q.Sql, sqlParams, ct);
            Audit.Log(agent.TenantId, "sapb1_write_determination", "YES", q.Sql, sqlParams,
                new Dictionary<string, object?> { ["rowsAffected"] = r }, null, ConfirmationGate.Fingerprint(previewToken!));
            return $"{action} TCD3 executado. rowsAffected: {r}";
        }
        // Defesa em profundidade: uma recusa de seguranca (McpException) que chegar do relay nao pode
        // trocar de natureza aqui; o catch abaixo a reempacaria como falha de execucao.
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            Audit.Log(agent.TenantId, "sapb1_write_determination", "YES", q.Sql, null, null, ex.Message,
                ConfirmationGate.Fingerprint(previewToken!));
            // McpException => isError=true. "Erro:" como texto normal é lido como sucesso.
            throw new McpException($"{action} TCD3 não executado — {ex.Message} Confira com sapb1_read_determination antes de repetir.");
        }
    }

    // Colunas que a tabela REALMENTE tem nesta base — mesma regra da leitura: TCD5 tem PurTaxCode só
    // no HANA da Casa, então gravar por lista fixa estouraria "invalid column name" na Mservice.
    private async Task<HashSet<string>> ColumnSet(string? tenantId, DbDialect d, string? schema, string table, CancellationToken ct)
    {
        var q = Schema.GetSpecificTableColumns(d, table, schema);
        var rows = await relay.QueryAsync(tenantId, q.Sql, q.Params, ct);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (row.TryGetValue("COLUMN_NAME", out var value) && value is not null)
                set.Add(value.ToString()!);
        return set;
    }

    // TCD5 = determinação POR UTILIZAÇÃO. Em bases em que TCD3.TaxCode vem vazio (medido 18/12 na
    // ZTesteMService: 792 linhas de TCD3 sem TaxCode, 2387 linhas de TCD5) é aqui que o código de
    // imposto mora — trocar só o TCD3 não muda nada nessa base.
    [McpServerTool(Name = "sapb1_write_determination_usage", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Grava a determinação POR UTILIZAÇÃO (TCD5): o código de imposto de cada utilização. " +
        "É onde o código fica nas bases em que TCD3.TaxCode vem vazio. confirm=\"NO\" devolve prévia + " +
        "previewToken; confirm=\"YES\" grava só com esse token (uso único, 15 min).")]
    public async Task<string> WriteDeterminationUsage(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("INSERT para nova utilização, UPDATE para alterar uma existente.")] string action,
        [Description("ID do TCD3 (obrigatório no INSERT).")] long? tcd3Id = null,
        [Description("ID da linha TCD5 (obrigatório no UPDATE; venha de sapb1_read_determination com includeDetails=true).")] long? absId = null,
        [Description("Código de utilização (TCD5.UsageCode).")] long? usageCode = null,
        [Description("Código de imposto desta utilização (TCD5.TaxCode).")] string? taxCode = null,
        [Description("Tipo da utilização (TCD5.Type, 1 caractere).")] string? type = null,
        [Description("Código de imposto esperado (TCD5.ExpTaxCode).")] string? expTaxCode = null,
        [Description("Código de imposto de compra (TCD5.PurTaxCode). Existe só no HANA: a tool recusa se a base não tem a coluna.")] string? purTaxCode = null,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        TenantContext.AssertRouteTenant(tenantId, "sapb1_write_determination_usage");
        ConfirmationGate.Enter(confirm, previewToken, "sapb1_write_determination_usage", TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        var isInsert = string.Equals(action, "INSERT", StringComparison.OrdinalIgnoreCase);
        var isUpdate = string.Equals(action, "UPDATE", StringComparison.OrdinalIgnoreCase);
        if (!isInsert && !isUpdate)
            throw new McpException($"Gravação recusada — action precisa ser INSERT ou UPDATE (recebido \"{action}\"). Nenhuma operação foi enviada ao SAP.");
        if (isInsert && (tcd3Id is null || tcd3Id == 0))
            throw new McpException("Gravação recusada — tcd3Id é obrigatório no INSERT de TCD5. Nenhuma operação foi enviada ao SAP.");
        if (isUpdate && (absId is null || absId == 0))
            throw new McpException("Gravação recusada — absId é obrigatório no UPDATE de TCD5 (venha de sapb1_read_determination com includeDetails=true). Nenhuma operação foi enviada ao SAP.");

        var present = await ColumnSet(tenantId, d, schema, "TCD5", ct);
        if (!present.Contains("AbsId"))
            throw new McpException("Gravação recusada — TCD5 não tem a coluna AbsId nesta base. Nenhuma operação foi enviada ao SAP.");

        // Valor pedido numa coluna que a base não tem para aqui: o INSERT/UPDATE ia estourar
        // "invalid column name" depois do round-trip e a mensagem não diria qual coluna era.
        var asked = new (string Col, object? Value)[]
        {
            ("UsageCode", usageCode), ("TaxCode", taxCode), ("Type", type),
            ("ExpTaxCode", expTaxCode), ("PurTaxCode", purTaxCode),
        };
        var cols = new List<string>();
        var vals = new List<object?>();
        foreach (var (col, value) in asked)
        {
            if (value is null) continue;
            if (!present.Contains(col))
                throw new McpException($"Gravação recusada — TCD5 não tem a coluna {col} nesta base. Nenhuma operação foi enviada ao SAP.");
            cols.Add(col);
            vals.Add(value);
        }
        if (cols.Count == 0)
            throw new McpException("Gravação recusada — nada para gravar: informe ao menos um campo de utilização (usageCode/taxCode/type/expTaxCode/purTaxCode). Nenhuma operação foi enviada ao SAP.");

        long newAbsId = 0;
        if (isInsert)
        {
            // TCD5.AbsId é INTEGER NOT NULL sem auto: alocar max+1 antes de inserir.
            var nextQ = Writes.NextId(d, schema, "TCD5", "AbsId");
            var nextRows = await relay.QueryAsync(tenantId, nextQ.Sql, nextQ.Params, ct);
            newAbsId = nextRows.Count > 0 ? Util.AsNumber(nextRows[0], "NextId") ?? 1L : 1L;
        }

        var q = isInsert
            ? Writes.InsertDeterminationUsage(d, schema, cols)
            : Writes.UpdateDeterminationUsage(d, schema, cols);
        var sqlParams = isInsert
            ? new List<object?> { newAbsId, tcd3Id }.Concat(vals).ToList()
            : vals.Concat(new List<object?> { absId }).ToList();

        if (ConfirmationGate.IsPreview(confirm))
        {
            var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, "sapb1_write_determination_usage", q.Sql, sqlParams);
            Audit.Log(agent.TenantId, "sapb1_write_determination_usage", "NO", q.Sql, sqlParams, null, null,
                ConfirmationGate.Fingerprint(token));
            return $"PREVIEW (confirm=NO):\n\n-- Colunas usadas: {string.Join(", ", cols)}\n-- Params: {Util.CompactJson(sqlParams)}\n{q.Sql}" +
                ConfirmationGate.PreviewInstruction(token);
        }

        ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema,
            "sapb1_write_determination_usage", q.Sql, sqlParams);

        var targetAbsId = isInsert ? newAbsId : absId!.Value;
        try
        {
            var r = await relay.MutateAsync(tenantId, q.Sql, sqlParams, ct);

            // Leitura de volta: updated/rowsAffected não é prova de que a linha ficou como pedido.
            var backQ = Determinations.GetTcd5ByAbsId(d, schema, present);
            var back = await relay.QueryAsync(tenantId, backQ.Sql, new List<object?> { targetAbsId }, ct);

            Audit.Log(agent.TenantId, "sapb1_write_determination_usage", "YES", q.Sql, sqlParams,
                new Dictionary<string, object?> { ["rowsAffected"] = r, ["absId"] = targetAbsId }, null,
                ConfirmationGate.Fingerprint(previewToken!));

            return $"{action} TCD5 executado. rowsAffected: {r}; AbsId {targetAbsId}. " +
                $"Lido de volta do banco: {(back.Count > 0 ? Util.Json(back) : "(linha não encontrada — confira se o AbsId existe)")}";
        }
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            Audit.Log(agent.TenantId, "sapb1_write_determination_usage", "YES", q.Sql, null, null, ex.Message,
                ConfirmationGate.Fingerprint(previewToken!));
            throw new McpException($"{action} TCD5 não executado — {ex.Message} Confira com sapb1_read_determination antes de repetir.");
        }
    }

    [McpServerTool(Name = "sapb1_write_rate", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Insere alíquota com vigência (OSTA). confirm=\"NO\" devolve prévia + previewToken; " +
        "confirm=\"YES\" grava só com esse token (uso único).")]
    public async Task<string> WriteRate(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("Código da alíquota (StaCode).")] string code,
        [Description("Nome descritivo.")] string name,
        [Description("Alíquota (ex: 0.9 para 0.9%).")] double rate,
        [Description("ID do tipo (OSTT.AbsId — ex: 33=CBS, 34=IBS UF).")] long typeId,
        [Description("Data de vigência (YYYY-MM-DD).")] string effectiveDate,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_write_rate");
        ConfirmationGate.Enter(confirm, previewToken, "sapb1_write_rate", TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;
        var q = Writes.InsertRate(d, schema);
        var sqlParams = new List<object?> { code, name, rate, typeId, effectiveDate };

        if (ConfirmationGate.IsPreview(confirm))
        {
            var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, "sapb1_write_rate", q.Sql, sqlParams);
            Audit.Log(agent.TenantId, "sapb1_write_rate", "NO", q.Sql, sqlParams, null, null,
                ConfirmationGate.Fingerprint(token));
            return $"PREVIEW (confirm=NO):\n\n-- Params: {Util.CompactJson(sqlParams)}\n{q.Sql}" +
                ConfirmationGate.PreviewInstruction(token);
        }

        ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema,
            "sapb1_write_rate", q.Sql, sqlParams);

        try
        {
            var r = await relay.MutateAsync(tenantId, q.Sql, sqlParams, ct);
            Audit.Log(agent.TenantId, "sapb1_write_rate", "YES", q.Sql, sqlParams,
                new Dictionary<string, object?> { ["rowsAffected"] = r }, null, ConfirmationGate.Fingerprint(previewToken!));
            return $"Alíquota \"{code}\" inserida. rowsAffected: {r}";
        }
        // Defesa em profundidade: uma recusa de seguranca (McpException) que chegar do relay nao pode
        // trocar de natureza aqui; o catch abaixo a reempacaria como falha de execucao.
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            Audit.Log(agent.TenantId, "sapb1_write_rate", "YES", q.Sql, null, null, ex.Message,
                ConfirmationGate.Fingerprint(previewToken!));
            throw new McpException($"Alíquota \"{code}\" não inserida — {ex.Message} Confira com sapb1_read_tax_code antes de repetir.");
        }
    }

    [McpServerTool(Name = "sapb1_write_default_rate", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Insere ou atualiza linha de AliquotaPadrao. ATENÇÃO: é tabela GLOBAL do add-on — uma linha por tipo de alíquota × vigência, " +
        "NÃO por código de imposto. As alíquotas vão em colunas separadas (cbs/ibs/ibsUf/ibsMun). " +
        "confirm=\"NO\" devolve prévia + previewToken; confirm=\"YES\" grava só com esse token (uso único).")]
    public async Task<string> WriteDefaultRate(
        [Description("Exatamente \"NO\" (prévia, não grava nada) ou \"YES\" (grava; exige previewToken).")] string confirm,
        [Description("INSERT para nova linha, UPDATE para alterar (chave = id).")] string action,
        [Description("Tipo de alíquota: 1 Fixa, 2 Padrão, 3 Sem Alíquota, 4 Uniforme Nacional, 5 Uniforme Setorial.")] long tipoAliquotaId,
        [Description("Início de vigência (YYYY-MM-DD).")] string vigenciaInicio,
        [Description("Fim de vigência (YYYY-MM-DD). Vazio = indeterminado.")] string vigenciaFim,
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("Id da linha (obrigatório para UPDATE; no INSERT é alocado como max+1).")] long? id = null,
        [Description("1 = ativa, 0 = inativa.")] long ativo = 1,
        [Description("AliquotaCBS (ex: 0.9 para 0,9%).")] double cbs = 0,
        [Description("AliquotaIBS.")] double ibs = 0,
        [Description("AliquotaIBSUF.")] double ibsUf = 0,
        [Description("AliquotaIBSMun.")] double ibsMun = 0,
        [Description("PercentualDiferimento.")] double diferimento = 0,
        [Description("PercentualCredPresumido.")] double credPresumido = 0,
        [Description("previewToken devolvido pela prévia (confirm=\"NO\"). Obrigatório para confirm=\"YES\".")] string? previewToken = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_write_default_rate");
        ConfirmationGate.Enter(confirm, previewToken, "sapb1_write_default_rate", TenantContext.Current ?? tenantId);

        var agent = registry.Resolve(tenantId);
        if (agent is null) throw new McpException($"Gravação recusada — {registry.UnreachableMessage(tenantId)}. Nenhuma operação foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        if (action != "INSERT" && action != "UPDATE")
            throw new McpException($"Gravação recusada — \"action\" deve ser INSERT ou UPDATE (recebido: \"{action}\") em sapb1_write_default_rate. Nenhuma operação foi enviada ao SAP.");
        if (action == "UPDATE" && (id is null || id == 0))
            throw new McpException("Gravação recusada — id é obrigatório para UPDATE em sapb1_write_default_rate: AliquotaPadrao é chaveada por Id (o tipo de alíquota se repete entre vigências). Nenhuma operação foi enviada ao SAP.");

        try
        {
            long rowId = id ?? 0;
            if (action == "INSERT")
            {
                var nextQ = Writes.NextId(d, schema, "AliquotaPadrao", "Id");
                var nextRows = await relay.QueryAsync(tenantId, nextQ.Sql, nextQ.Params, ct);
                rowId = nextRows.Count > 0 ? Util.AsNumber(nextRows[0], "NextId") ?? 1L : 1L;
            }

            var inicio = string.IsNullOrEmpty(vigenciaInicio) ? null : (object?)vigenciaInicio;
            var fim = string.IsNullOrEmpty(vigenciaFim) ? null : (object?)vigenciaFim;
            var values = new List<object?> { tipoAliquotaId, inicio, fim, ativo, cbs, ibs, ibsUf, ibsMun, diferimento, credPresumido };

            var q = action == "INSERT" ? DefaultRates.InsertDefaultRate(d, schema) : DefaultRates.UpdateDefaultRate(d, schema);
            var sqlParams = action == "INSERT"
                ? new List<object?> { rowId }.Concat(values).ToList()
                : new List<object?>(values) { rowId };

            if (ConfirmationGate.IsPreview(confirm))
            {
                var token = ConfirmationGate.Issue(agent.TenantId, agent.Schema, "sapb1_write_default_rate", q.Sql, sqlParams);
                Audit.Log(agent.TenantId, "sapb1_write_default_rate", "NO", q.Sql, sqlParams, null, null,
                    ConfirmationGate.Fingerprint(token));
                return $"PREVIEW (confirm=NO):\n\n-- Params: {Util.CompactJson(sqlParams)}\n{q.Sql}" +
                    ConfirmationGate.PreviewInstruction(token);
            }

            ConfirmationGate.RequirePreviewToken(previewToken, agent.TenantId, agent.Schema,
                "sapb1_write_default_rate", q.Sql, sqlParams);

            var r = await relay.MutateAsync(tenantId, q.Sql, sqlParams, ct);
            Audit.Log(agent.TenantId, "sapb1_write_default_rate", "YES", q.Sql, sqlParams,
                new Dictionary<string, object?> { ["rowsAffected"] = r, ["id"] = rowId }, null,
                ConfirmationGate.Fingerprint(previewToken!));
            return $"{action} AliquotaPadrao executado (Id {rowId}). rowsAffected: {r}";
        }
        // McpException = recusa da trava: sobe para o SDK virar isError=true (ver write_tax_code).
        catch (McpException) { throw; }
        catch (Exception ex)
        {
            Audit.Log(agent.TenantId, "sapb1_write_default_rate", "YES", null, null, null, ex.Message,
                previewToken is null ? null : ConfirmationGate.Fingerprint(previewToken));
            // Falha de execução também precisa chegar como erro MCP: "Erro:" em texto plano é lido
            // como sucesso por quem não faz match de string.
            throw new McpException($"{action} AliquotaPadrao não executado — {ex.Message} Confira com sapb1_read_default_rates antes de repetir.");
        }
    }

    private static long JsonNum(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number) return p.TryGetInt64(out var l) ? l : (long)p.GetDouble();
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), out var s)) return s;
        return 0;
    }

    private static double JsonRate(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number) return p.GetDouble();
        if (p.ValueKind == JsonValueKind.String && double.TryParse(p.GetString(), out var s)) return s;
        return 0;
    }

    private static string JsonStr(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return "";
        return p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : p.ToString();
    }
}

[McpServerToolType]
public sealed class DomainTools(AgentRelay relay, AgentRegistry registry)
{
    [McpServerTool(Name = "sapb1_read_formulas", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lê fórmulas OFML/FML1 com variáveis e dependências. Use para entender a cadeia de cálculo (ICMS→IPI/PIS/COFINS→CBS/IBS).")]
    public async Task<string> ReadFormulas(
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("ID da fórmula (ex: 22=ICMS, 61=CBS). Se omitido, lista todas.")] long? fmlId = null,
        [Description("Incluir variáveis FML1.")] bool includeVariables = true,
        [Description("Incluir famílias que usam esta fórmula.")] bool includeUsage = false,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_read_formulas", "Consulta recusada");
        var agent = registry.Resolve(tenantId);
        // Agent inalcancavel e falha de leitura, nao resposta vazia: McpException => isError=true.
        if (agent is null) throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma consulta foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            if (fmlId is null || fmlId == 0)
            {
                var q = Formulas.ListFormulas(d, schema);
                var rows = await relay.QueryAsync(tenantId, q.Sql, q.Params, ct);
                return Util.Json(rows);
            }

            var fmlQ = Formulas.GetFormula(d, schema);
            var fmlRows = await relay.QueryAsync(tenantId, fmlQ.Sql, new List<object?> { fmlId }, ct);
            if (fmlRows.Count == 0) return $"Fórmula {fmlId} não encontrada.";

            var result = new Dictionary<string, object?> { ["formula"] = fmlRows[0] };

            if (includeVariables)
            {
                var varQ = Formulas.GetFormulaVariables(d, schema);
                result["variables"] = await relay.QueryAsync(tenantId, varQ.Sql, new List<object?> { fmlId }, ct);
            }

            if (includeUsage)
            {
                var useQ = Formulas.GetFormulaUsage(d, schema);
                result["usedBy"] = await relay.QueryAsync(tenantId, useQ.Sql, new List<object?> { fmlId }, ct);
            }

            return Util.Json(result);
        }
        catch (McpException) { throw; }   // recusa de seguranca nao vira texto "Erro:"
        catch (Exception ex)
        {
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }

    [McpServerTool(Name = "sapb1_read_default_rates", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lê alíquotas padrão globais com vigência (5 linhas: CBS, IBS-UF, etc). Usado na virada 2027.")]
    public async Task<string> ReadDefaultRates(
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("ID do tipo (1=Fixa, 2=Padrão, 3=Sem Alíquota, 4=Uniforme Nacional, 5=Uniforme Setorial).")] long? typeId = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_read_default_rates", "Consulta recusada");
        var agent = registry.Resolve(tenantId);
        // Agent inalcancavel e falha de leitura, nao resposta vazia: McpException => isError=true.
        if (agent is null) throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma consulta foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            var byType = typeId is not null && typeId != 0;
            var q = byType ? DefaultRates.GetDefaultRate(d, schema) : DefaultRates.ListDefaultRates(d, schema);
            var rows = await relay.QueryAsync(tenantId, q.Sql, byType ? new List<object?> { typeId } : q.Params, ct);
            return Util.Json(rows);
        }
        catch (McpException) { throw; }   // recusa de seguranca nao vira texto "Erro:"
        catch (Exception ex)
        {
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }

    [McpServerTool(Name = "sapb1_read_cst_classification", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lê CST e cClassTrib com percentuais de redução (pRedIBS, pRedCBS).")]
    public async Task<string> ReadCstClassification(
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("Incluir linhas com cClassTrib e percentuais.")] bool includeLines = true,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_read_cst_classification", "Consulta recusada");
        var agent = registry.Resolve(tenantId);
        // Agent inalcancavel e falha de leitura, nao resposta vazia: McpException => isError=true.
        if (agent is null) throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma consulta foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;

        try
        {
            var q = includeLines ? CstClassification.GetCstClassificationLines(d, schema) : CstClassification.ListCstClassifications(d, schema);
            var rows = await relay.QueryAsync(tenantId, q.Sql, q.Params, ct);
            return Util.Json(rows);
        }
        catch (McpException) { throw; }   // recusa de seguranca nao vira texto "Erro:"
        catch (Exception ex)
        {
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }

    [McpServerTool(Name = "sapb1_inspect_schema", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lista colunas de tabelas SAP B1 para validar nomes antes de operações. Use para verificar estrutura real. " +
        "Sem \"table\", devolve o início da lista (limitada) com truncated=true — para levantar o banco todo, " +
        "chame uma tabela por vez com \"table=\".")]
    public async Task<string> InspectSchema(
        [Description("ID do tenant/cliente.")] string? tenantId = null,
        [Description("Nome da tabela (ex: \"OSTC\", \"TCD3\"). Se omitido, lista um subconjunto das tabelas do schema.")] string? table = null,
        CancellationToken ct = default)
    {
        // Recusa ANTES de qualquer round-trip: o tenant pedido tem de ser o da rota.
        TenantContext.AssertRouteTenant(tenantId, "sapb1_inspect_schema", "Consulta recusada");
        var agent = registry.Resolve(tenantId);
        // Agent inalcancavel e falha de leitura, nao resposta vazia: McpException => isError=true.
        if (agent is null) throw new McpException($"Consulta não realizada — {registry.UnreachableMessage(tenantId)}. Nenhuma consulta foi enviada ao SAP.");

        var d = DbDialect.Get(agent.DbType.ToString());
        var schema = agent.Schema;
        // Teto curto na listagem: o objetivo é validar nomes antes de gravar, não despejar o catálogo
        // inteiro no contexto de quem chama. Sem teto, a listagem estoura o prazo do relay.
        const int listCap = QueryGuard.DefaultRows;
        // Numa tabela só o teto tem de cobrir o maior caso real: medido 752 colunas em OINV no HANA da
        // Casa (add-ons incham), então o teto de listagem truncaria a resposta de quem já fez o certo.
        const int tableCap = QueryGuard.MaxRows;
        var specific = !string.IsNullOrEmpty(table);

        try
        {
            var q = specific
                ? Schema.GetSpecificTableColumns(d, table!, schema)
                : Schema.GetTableColumns(d, schema, listCap);
            var cap = specific ? tableCap : listCap;
            var rows = await relay.QueryAsync(tenantId, q.Sql, q.Params, ct, cap);

            if (specific && rows.Count == 0)
                return $"Tabela \"{table}\" não encontrada ou sem colunas.";

            var truncated = rows.Count >= cap;
            return Util.Json(new
            {
                tenant = agent.TenantId,
                dbType = d.Name,
                schema,
                table,
                maxRows = cap,
                rowCount = rows.Count,
                truncated,
                hint = truncated
                    ? specific
                        ? $"Colunas truncadas em {cap}: a tabela \"{table}\" tem mais que isso. Filtre com SELECT em SYS.TABLE_COLUMNS (HANA) ou sys.columns (SQL Server) via sapb1_query."
                        : $"Lista truncada em {cap} linhas; para o restante chame com table=\"<TABELA>\"."
                    : null,
                rows,
            });
        }
        catch (McpException) { throw; }   // recusa de seguranca nao vira texto "Erro:"
        catch (Exception ex)
        {
            throw new McpException($"Consulta não realizada — {ex.Message}");
        }
    }
}
