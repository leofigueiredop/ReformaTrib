namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class Determinations
{
    public static QuerySpec ListDeterminations(DbDialect d, string? schema)
    {
        var tcd1 = T(d, "TCD1", schema);
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "Name")} FROM {tcd1} ORDER BY {C(d, "AbsId")}",
            new List<object?>());
    }

    public static QuerySpec GetDeterminationTree(DbDialect d, string? schema)
    {
        var tcd1 = T(d, "TCD1", schema);
        var tcd2 = T(d, "TCD2", schema);
        var tcd3 = T(d, "TCD3", schema);
        return new QuerySpec(
            $"SELECT c1.{C(d, "AbsId")} AS {C(d, "Tcd1Id")}, c1.{C(d, "Name")} AS {C(d, "Tcd1Name")}, " +
            $"c2.{C(d, "AbsId")} AS {C(d, "Tcd2Id")}, c2.{C(d, "Name")} AS {C(d, "Tcd2Name")}, " +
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
            $"SELECT c1.{C(d, "AbsId")} AS {C(d, "Tcd1Id")}, c1.{C(d, "Name")} AS {C(d, "Tcd1Name")}, " +
            $"c2.{C(d, "AbsId")} AS {C(d, "Tcd2Id")}, c2.{C(d, "Name")} AS {C(d, "Tcd2Name")}, " +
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
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "Tcd3Id")}, {C(d, "FieldId")}, {C(d, "Value")} FROM {tcd5} WHERE {C(d, "Tcd3Id")} = {d.Param(0)}",
            new List<object?>());
    }
}
