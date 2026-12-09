namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class CstClassification
{
    public static QuerySpec ListCstClassifications(DbDialect d, string? schema)
    {
        var tc = T(d, "TributacaoCclass", schema);
        return new QuerySpec(
            $"SELECT {C(d, "Id")}, {C(d, "CST")}, {C(d, "DescricaoCST")} FROM {tc} ORDER BY {C(d, "Id")}",
            new List<object?>());
    }

    public static QuerySpec ListCstClassificationLines(DbDialect d, string? schema)
    {
        var tcl = T(d, "TributacaoCclassLinha", schema);
        return new QuerySpec(
            $"SELECT {C(d, "Id")}, {C(d, "TributacaoId")}, {C(d, "cClassTrib")}, {C(d, "DescricaoClassTrib")}, {C(d, "pRedIBS")}, {C(d, "pRedCBS")} FROM {tcl} ORDER BY {C(d, "cClassTrib")}",
            new List<object?>());
    }

    public static QuerySpec GetCstClassificationLines(DbDialect d, string? schema)
    {
        var tcl = T(d, "TributacaoCclassLinha", schema);
        var tc = T(d, "TributacaoCclass", schema);
        return new QuerySpec(
            $"SELECT l.{C(d, "Id")}, l.{C(d, "TributacaoId")}, l.{C(d, "cClassTrib")}, l.{C(d, "DescricaoClassTrib")}, l.{C(d, "pRedIBS")}, l.{C(d, "pRedCBS")}, " +
            $"c.{C(d, "CST")}, c.{C(d, "DescricaoCST")} AS {C(d, "CstName")} " +
            $"FROM {tcl} l LEFT JOIN {tc} c ON c.{C(d, "Id")} = l.{C(d, "TributacaoId")} ORDER BY l.{C(d, "cClassTrib")}",
            new List<object?>());
    }
}
