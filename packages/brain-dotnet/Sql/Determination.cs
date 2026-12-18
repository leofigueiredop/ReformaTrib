namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class Determinations
{
    // DDL medido 2026-12-10: TCD1 tem Descr (não Name); TCD2 não tem coluna de nome nenhum —
    // o que identifica um nó são os valores de chave KeyFld_1_V..5_V. Descr é aliasado como Name
    // para manter o contrato que a tool já expõe.
    public static QuerySpec ListDeterminations(DbDialect d, string? schema)
    {
        var tcd1 = T(d, "TCD1", schema);
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "Descr")} AS {C(d, "Name")} FROM {tcd1} ORDER BY {C(d, "AbsId")}",
            new List<object?>());
    }

    // As colunas de chave de TCD2 e as de TCD5 NAO sao as mesmas entre bases: medido 2026-12-18,
    // TCD2 tem KeyFld_1_V..KeyFld_4_V na Mservice (SQL Server 2008) e ate KeyFld_5_V na Casa (HANA);
    // TCD5 tem PurTaxCode so na Casa. Lista fixa quebra uma das duas com "invalid column name", entao
    // a projetacao e montada a partir das colunas que o proprio banco informa.
    private static string Tcd2Columns(DbDialect d, IReadOnlySet<string> present)
    {
        var parts = new List<string> { $"c2.{C(d, "DispOrder")} AS {C(d, "Tcd2DispOrder")}" };
        for (var i = 1; i <= 5; i++)
        {
            var col = $"KeyFld_{i}_V";
            if (present.Contains(col)) parts.Add($"c2.{C(d, col)} AS {C(d, $"Key{i}")}");
        }
        return string.Join(", ", parts);
    }

    private static readonly string[] Tcd5Columns =
        { "AbsId", "Tcd3Id", "UsageCode", "TaxCode", "Type", "ExpTaxCode", "PurTaxCode" };

    public static QuerySpec GetDeterminationTree(DbDialect d, string? schema, IReadOnlySet<string> tcd2Present)
    {
        var tcd1 = T(d, "TCD1", schema);
        var tcd2 = T(d, "TCD2", schema);
        var tcd3 = T(d, "TCD3", schema);
        return new QuerySpec(
            $"SELECT c1.{C(d, "AbsId")} AS {C(d, "Tcd1Id")}, c1.{C(d, "Descr")} AS {C(d, "Tcd1Name")}, " +
            $"c2.{C(d, "AbsId")} AS {C(d, "Tcd2Id")}, {Tcd2Columns(d, tcd2Present)}, " +
            $"c3.{C(d, "AbsId")} AS {C(d, "Tcd3Id")}, c3.{C(d, "EfctFrom")}, c3.{C(d, "EfctTo")}, c3.{C(d, "TaxCode")} " +
            $"FROM {tcd1} c1 " +
            $"JOIN {tcd2} c2 ON c2.{C(d, "Tcd1Id")} = c1.{C(d, "AbsId")} " +
            $"JOIN {tcd3} c3 ON c3.{C(d, "Tcd2Id")} = c2.{C(d, "AbsId")} " +
            $"ORDER BY c1.{C(d, "AbsId")}, c2.{C(d, "AbsId")}, c3.{C(d, "EfctFrom")}",
            new List<object?>());
    }

    public static QuerySpec GetDeterminationByTaxCode(DbDialect d, string? schema, IReadOnlySet<string> tcd2Present)
    {
        var tcd1 = T(d, "TCD1", schema);
        var tcd2 = T(d, "TCD2", schema);
        var tcd3 = T(d, "TCD3", schema);
        return new QuerySpec(
            $"SELECT c1.{C(d, "AbsId")} AS {C(d, "Tcd1Id")}, c1.{C(d, "Descr")} AS {C(d, "Tcd1Name")}, " +
            $"c2.{C(d, "AbsId")} AS {C(d, "Tcd2Id")}, {Tcd2Columns(d, tcd2Present)}, " +
            $"c3.{C(d, "AbsId")} AS {C(d, "Tcd3Id")}, c3.{C(d, "EfctFrom")}, c3.{C(d, "EfctTo")}, c3.{C(d, "TaxCode")} " +
            $"FROM {tcd3} c3 " +
            $"JOIN {tcd2} c2 ON c2.{C(d, "AbsId")} = c3.{C(d, "Tcd2Id")} " +
            $"JOIN {tcd1} c1 ON c1.{C(d, "AbsId")} = c2.{C(d, "Tcd1Id")} " +
            $"WHERE c3.{C(d, "TaxCode")} = {d.Param(0)} " +
            $"ORDER BY c3.{C(d, "EfctFrom")}",
            new List<object?>());
    }

    public static QuerySpec GetDeterminationByTcd2(DbDialect d, string? schema)
    {
        var tcd3 = T(d, "TCD3", schema);
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "EfctFrom")}, {C(d, "EfctTo")}, {C(d, "TaxCode")} FROM {tcd3} WHERE {C(d, "Tcd2Id")} = {d.Param(0)} ORDER BY {C(d, "EfctFrom")}",
            new List<object?>());
    }

    public static QuerySpec GetTcd5Details(DbDialect d, string? schema, IReadOnlySet<string> tcd5Present)
    {
        var tcd5 = T(d, "TCD5", schema);
        var select = Tcd5Columns.Where(tcd5Present.Contains).Select(c => C(d, c));
        return new QuerySpec(
            $"SELECT {string.Join(", ", select)} FROM {tcd5} WHERE {C(d, "Tcd3Id")} = {d.Param(0)}",
            new List<object?>());
    }

    // Leitura de volta por chave: é o que separa "o UPDATE passou" de "a linha ficou como pedido".
    public static QuerySpec GetTcd5ByAbsId(DbDialect d, string? schema, IReadOnlySet<string> tcd5Present)
    {
        var tcd5 = T(d, "TCD5", schema);
        var select = Tcd5Columns.Where(tcd5Present.Contains).Select(c => C(d, c));
        return new QuerySpec(
            $"SELECT {string.Join(", ", select)} FROM {tcd5} WHERE {C(d, "AbsId")} = {d.Param(0)}",
            new List<object?>());
    }
}
