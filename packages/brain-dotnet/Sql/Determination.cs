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

    private static string Tcd2Columns(DbDialect d) =>
        $"c2.{C(d, "DispOrder")} AS {C(d, "Tcd2DispOrder")}, c2.{C(d, "KeyFld_1_V")} AS {C(d, "Key1")}, " +
        $"c2.{C(d, "KeyFld_2_V")} AS {C(d, "Key2")}, c2.{C(d, "KeyFld_3_V")} AS {C(d, "Key3")}, " +
        $"c2.{C(d, "KeyFld_4_V")} AS {C(d, "Key4")}, c2.{C(d, "KeyFld_5_V")} AS {C(d, "Key5")}";

    public static QuerySpec GetDeterminationTree(DbDialect d, string? schema)
    {
        var tcd1 = T(d, "TCD1", schema);
        var tcd2 = T(d, "TCD2", schema);
        var tcd3 = T(d, "TCD3", schema);
        return new QuerySpec(
            $"SELECT c1.{C(d, "AbsId")} AS {C(d, "Tcd1Id")}, c1.{C(d, "Descr")} AS {C(d, "Tcd1Name")}, " +
            $"c2.{C(d, "AbsId")} AS {C(d, "Tcd2Id")}, {Tcd2Columns(d)}, " +
            $"c3.{C(d, "AbsId")} AS {C(d, "Tcd3Id")}, c3.{C(d, "EfctFrom")}, c3.{C(d, "EfctTo")}, c3.{C(d, "TaxCode")} " +
            $"FROM {tcd1} c1 " +
            $"JOIN {tcd2} c2 ON c2.{C(d, "Tcd1Id")} = c1.{C(d, "AbsId")} " +
            $"JOIN {tcd3} c3 ON c3.{C(d, "Tcd2Id")} = c2.{C(d, "AbsId")} " +
            $"ORDER BY c1.{C(d, "AbsId")}, c2.{C(d, "AbsId")}, c3.{C(d, "EfctFrom")}",
            new List<object?>());
    }

    public static QuerySpec GetDeterminationByTaxCode(DbDialect d, string? schema)
    {
        var tcd1 = T(d, "TCD1", schema);
        var tcd2 = T(d, "TCD2", schema);
        var tcd3 = T(d, "TCD3", schema);
        return new QuerySpec(
            $"SELECT c1.{C(d, "AbsId")} AS {C(d, "Tcd1Id")}, c1.{C(d, "Descr")} AS {C(d, "Tcd1Name")}, " +
            $"c2.{C(d, "AbsId")} AS {C(d, "Tcd2Id")}, {Tcd2Columns(d)}, " +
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

    public static QuerySpec GetTcd5Details(DbDialect d, string? schema)
    {
        var tcd5 = T(d, "TCD5", schema);
        // TCD5 real não tem FieldId/Value (medido): AbsId, Tcd3Id, UsageCode, TaxCode, Type, ExpTaxCode, PurTaxCode.
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "Tcd3Id")}, {C(d, "UsageCode")}, {C(d, "TaxCode")}, {C(d, "Type")}, {C(d, "ExpTaxCode")}, {C(d, "PurTaxCode")} FROM {tcd5} WHERE {C(d, "Tcd3Id")} = {d.Param(0)}",
            new List<object?>());
    }
}
