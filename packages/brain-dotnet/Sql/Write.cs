namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

// Write specs carry ParamCount (the caller supplies the param values), mirroring the TS {sql, paramCount}.
public sealed record SqlOp(string Sql, int ParamCount);

public static class Writes
{
    public static SqlOp InsertTaxCode(DbDialect d, string? schema)
    {
        var ostc = T(d, "OSTC", schema);
        var cols = new[] { "Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {ostc} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 6);
    }

    // PK das tabelas de objeto do add-on não tem identity/sequence (medido 2026-12-10 em 98ONETESTE:
    // TFC1.TfcId, TCD3.AbsId e AliquotaPadrao.Id são INTEGER NOT NULL sem auto). Quem insere tem que atribuir.
    public static QuerySpec NextId(DbDialect d, string? schema, string table, string idCol)
    {
        var t = T(d, table, schema);
        return new QuerySpec($"SELECT COALESCE(MAX({C(d, idCol)}), 0) + 1 AS {C(d, "NextId")} FROM {t}", new List<object?>());
    }

    public static SqlOp InsertTaxCodeFamily(DbDialect d, string? schema)
    {
        var tfc1 = T(d, "TFC1", schema);
        // TFC1 liga à família pelo seu PRÓPRIO nome de coluna: TfcId (aponta para OTFC.AbsId). AbsId não existe aqui.
        var cols = new[] { "TfcId", "DispOrder", "TypeId", "FmlId" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {tfc1} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 4);
    }

    public static SqlOp InsertTaxFamily(DbDialect d, string? schema)
    {
        var otfc = T(d, "OTFC", schema);
        var cols = new[] { "AbsId", "Code" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {otfc} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 2);
    }

    public static SqlOp InsertDeterminationLine(DbDialect d, string? schema)
    {
        var tcd3 = T(d, "TCD3", schema);
        // TCD3.AbsId é NOT NULL sem auto; vem do NextId("TCD3","AbsId") resolvido pela tool.
        var cols = new[] { "AbsId", "Tcd2Id", "EfctFrom", "EfctTo", "TaxCode" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {tcd3} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 5);
    }

    public static SqlOp UpdateDeterminationLine(DbDialect d, string? schema)
    {
        var tcd3 = T(d, "TCD3", schema);
        return new SqlOp(
            $"UPDATE {tcd3} SET {C(d, "TaxCode")} = {d.Param(0)}, {C(d, "EfctFrom")} = {d.Param(1)}, {C(d, "EfctTo")} = {d.Param(2)} WHERE {C(d, "AbsId")} = {d.Param(3)}",
            4);
    }

    // TCD5 = determinação POR UTILIZAÇÃO. É onde o código de imposto mora nas bases em que
    // TCD3.TaxCode vem vazio (medido 18/12 na ZTesteMService: TCD3.TaxCode vazio nas 792 linhas,
    // TCD5 com 2387). Só AbsId é NOT NULL — as outras seis colunas de TCD5 são nullable (medido
    // 18/12 em 98ONETESTE) — e PurTaxCode não existe no SQL Server da Mservice, então a projeção é
    // montada das colunas que o banco informa, pelo mesmo motivo da leitura.
    public static readonly string[] Tcd5UsageColumns =
        { "UsageCode", "TaxCode", "Type", "ExpTaxCode", "PurTaxCode" };

    public static SqlOp InsertDeterminationUsage(DbDialect d, string? schema, IReadOnlyList<string> cols)
    {
        var tcd5 = T(d, "TCD5", schema);
        var all = new List<string> { "AbsId", "Tcd3Id" };
        all.AddRange(cols);
        var quoted = all.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, all.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {tcd5} ({string.Join(", ", quoted)}) VALUES ({string.Join(", ", ps)})", all.Count);
    }

    public static SqlOp UpdateDeterminationUsage(DbDialect d, string? schema, IReadOnlyList<string> cols)
    {
        var tcd5 = T(d, "TCD5", schema);
        var sets = cols.Select((c, i) => $"{C(d, c)} = {d.Param(i)}").ToList();
        var sql = $"UPDATE {tcd5} SET {string.Join(", ", sets)} WHERE {C(d, "AbsId")} = {d.Param(cols.Count)}";
        return new SqlOp(sql, cols.Count + 1);
    }

    // STC1 = alíquota por componente DE CADA código de imposto (TFC1 dá só a estrutura da família:
    // TypeId/FmlId sem valor). Sem STC1 o código existe mas não cobra nada. Colunas medidas
    // 17/12 na ZTesteMService (SELECT * em STC1) — LogInstanc existe e vem 0 nas linhas do template.
    public static SqlOp InsertTaxCodeComponentLine(DbDialect d, string? schema)
    {
        var stc1 = T(d, "STC1", schema);
        var cols = new[] { "STCCode", "Line_ID", "STACode", "STAType", "TaxOnTCode", "TaxOnTType",
                           "EfctivRate", "FmlId", "CstCodeIn", "CstSuffix", "LogInstanc" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {stc1} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 11);
    }

    // O que sapb1_write_tax_code_lines aceita trocar numa linha de STC1. Colunas e limites medidos 18/12
    // nas duas dialecticas (HANA sapb1_inspect_schema e MSSQL sys.columns): STACode 8, CstCodeIn 20,
    // CstSuffix 2 caracteres. TaxOnTCode/TaxOnTType ficam de fora: não há pedido nelas e o ERP as trata
    // como "imposto sobre imposto".
    public static readonly string[] TaxCodeLineColumns =
        { "STACode", "STAType", "EfctivRate", "FmlId", "CstCodeIn", "CstSuffix" };

    // CST do componente mora AQUI (STC1.CstCodeIn / CstSuffix). Medido 18/12: a Service Layer devolve a
    // linha SalesTaxCodes_Lines sem nenhum campo de CST, e a DI API recusa o update do objeto de código
    // de imposto (-5002 [OSTC.TfcId]) antes de chegar na linha. SQL é o caminho que o ERP lê de volta.
    // SET dinâmico: só o que foi pedido, sempre por placeholder (nada de valor concatenado).
    public static SqlOp UpdateTaxCodeLine(DbDialect d, string? schema, IReadOnlyList<string> columns)
    {
        var stc1 = T(d, "STC1", schema);
        var n = columns.Count;
        var sets = columns.Select((c, i) => $"{C(d, c)} = {d.Param(i)}");
        return new SqlOp(
            $"UPDATE {stc1} SET {string.Join(", ", sets)} WHERE {C(d, "STCCode")} = {d.Param(n)} AND {C(d, "Line_ID")} = {d.Param(n + 1)}",
            n + 2);
    }

    // Rastro de quem mexeu (UpdateDate/UserSign2, como no bloqueio em lote) + Rate do cabeçalho quando
    // a soma dos EfctivRate das linhas mudou: Rate é a soma (medido 17/12: 19,5+5+0+0,9+0,1 = 25,5 =
    // OSTC.Rate de TESTSQL2). Linha alterada sem realinhar o cabeçalho deixa a tela do ERP discordando
    // do cálculo — a tool oferece o Rate na mesma transação.
    public static SqlOp UpdateTaxCodeHeader(DbDialect d, string? schema, bool withRate)
    {
        var ostc = T(d, "OSTC", schema);
        var sets = new List<string>();
        var p = 0;
        if (withRate) sets.Add($"{C(d, "Rate")} = {d.Param(p++)}");
        sets.Add($"{C(d, "UpdateDate")} = {(d.Name == "hana" ? "CURRENT_DATE" : "GETDATE()")}");
        sets.Add($"{C(d, "UserSign2")} = {d.Param(p++)}");
        return new SqlOp($"UPDATE {ostc} SET {string.Join(", ", sets)} WHERE {C(d, "Code")} = {d.Param(p)}", p + 1);
    }

    public static SqlOp InsertRate(DbDialect d, string? schema)
    {
        var osta = T(d, "OSTA", schema);
        var cols = new[] { "Code", "Name", "Rate", "Type", "EfctDate" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {osta} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 5);
    }

    // Inline UPDATE OSTC SET TfcId used by write_tax_code (TS lines 67-69, reproduced verbatim incl. MSSQL non-schema literal).
    public static string UpdateTaxCodeFamilyRef(DbDialect d, string? schema)
    {
        if (d.Name == "hana")
            return $"UPDATE {d.QuoteTable(schema, "OSTC")} SET {d.QuoteId("TfcId")} = {d.Param(0)} WHERE {d.QuoteId("Code")} = {d.Param(1)}";
        return "UPDATE [OSTC] SET [TfcId] = @p0 WHERE [Code] = @p1";
    }

    // Bloqueio/desbloqueio em lote de código de imposto. Uma statement por código: é o formato que o
    // MutationGuard do agent já aceita (UPDATE em OSTC está na whitelist desde o início).
    // `Lock` é palavra reservada em SQL Server — por isso passa por C(d,...) e sai entre colchetes.
    // Data do bloqueio: literal do PRÓPRIO banco, não o relógio do brain — é a data que aparece na tela
    // do ERP, e o brain roda em fuso diferente do cliente. Medido 18/12: sem o estampo, OSTC.UpdateDate
    // fica a data antiga e quem abre o cadastro não vê que o código foi alterado.
    // UserSign2 = "última alteração por" e casa com OUSR.USERID (medido: nas duas bases o USERID 1 é
    // "manager", o usuário com que o agent autentica; o job código-a-código deixou exatamente 1).
    public static SqlOp UpdateTaxCodeLock(DbDialect d, string? schema)
    {
        var ostc = T(d, "OSTC", schema);
        // Ordem dos SET = ordem dos parâmetros (o placeholder do HANA é posicional): [Lock, UserSign2, Code].
        var sets = new[]
        {
            $"{C(d, "Lock")} = {d.Param(0)}",
            $"{C(d, "UpdateDate")} = {(d.Name == "hana" ? "CURRENT_DATE" : "GETDATE()")}",
            $"{C(d, "UserSign2")} = {d.Param(1)}"
        };
        return new SqlOp($"UPDATE {ostc} SET {string.Join(", ", sets)} WHERE {C(d, "Code")} = {d.Param(2)}", 3);
    }

    // Quem vai aparecer na tela do ERP como autor da alteração. Aceita as duas formas de identidade do
    // B1: USERID (número) ou USER_CODE (texto). Uma leitura antes do lote — nunca um valor chutado,
    // porque UserSign2 apontando para usuário inexistente sai em branco na tela.
    public static QuerySpec ResolveSign(DbDialect d, string? schema, bool byId)
    {
        var ousr = T(d, "OUSR", schema);
        var col = byId ? "USERID" : "USER_CODE";
        return new QuerySpec(
            $"SELECT {C(d, "USERID")}, {C(d, "USER_CODE")}, {C(d, "U_NAME")} FROM {ousr} " +
            $"WHERE {C(d, col)} = {d.Param(0)}",
            new List<object?>());
    }

    // Estado atual (Code, Lock) dos códigos pedidos, lido ANTES de gravar: é o que separa "vai mudar"
    // de "já está no estado pedido" e de "esse código não existe no cadastro". O IN list é montado com
    // um placeholder por código (mesmo estilo do UPDATE: nada de concatenar valor em SQL).
    public static QuerySpec LockStates(DbDialect d, string? schema, int count)
    {
        var ostc = T(d, "OSTC", schema);
        var ps = Enumerable.Range(0, count).Select(i => d.Param(i));
        return new QuerySpec(
            $"SELECT {C(d, "Code")}, {C(d, "Lock")} FROM {ostc} WHERE {C(d, "Code")} IN ({string.Join(", ", ps)})",
            new List<object?>());
    }

    // A lista tem de casar com a whitelist do agente (MutationGuard.cs): se o brain mandar e o agente
    // recusar, o erro aparece só depois do round-trip e sem explicar qual lado barrou.
    public static readonly string[] MutationTables =
        { "OSTC", "OTFC", "TFC1", "OSTA", "TCD1", "TCD2", "TCD3", "TCD4", "TCD5",
          "AliquotaPadrao", "TributacaoCclass" };
}
