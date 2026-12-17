namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class D
{
    public static string T(DbDialect d, string table, string? schema) => d.QuoteTable(schema, table);
    public static string C(DbDialect d, string name) => d.QuoteId(name);
}

public static class TaxCodes
{
    public static QuerySpec ListTaxCodes(DbDialect d, string? schema, int limit = 100, int offset = 0)
    {
        var ostc = T(d, "OSTC", schema);
        var page = d.Name == "hana"
            ? $" LIMIT {limit} OFFSET {offset}"
            : $" OFFSET {offset} ROWS FETCH NEXT {limit} ROWS ONLY";
        return new QuerySpec(
            $"SELECT {C(d, "Code")}, {C(d, "Name")}, {C(d, "Rate")}, {C(d, "TfcId")}, {C(d, "ValidForAR")}, {C(d, "ValidForAP")} FROM {ostc} ORDER BY {C(d, "Code")}{page}",
            new List<object?>());
    }

    public static QuerySpec GetTaxCode(DbDialect d, string? schema)
    {
        var ostc = T(d, "OSTC", schema);
        return new QuerySpec(
            $"SELECT {C(d, "Code")}, {C(d, "Name")}, {C(d, "Rate")}, {C(d, "TfcId")}, {C(d, "ValidForAR")}, {C(d, "ValidForAP")} FROM {ostc} WHERE {C(d, "Code")} = {d.Param(0)}",
            new List<object?>());
    }

    public static QuerySpec GetTaxCodeFamily(DbDialect d, string? schema)
    {
        var tfc1 = T(d, "TFC1", schema);
        // TFC1 não tem AbsId (só OTFC tem); a FK da linha é TfcId.
        return new QuerySpec(
            $"SELECT {C(d, "TfcId")}, {C(d, "DispOrder")}, {C(d, "TypeId")}, {C(d, "FmlId")} FROM {tfc1} WHERE {C(d, "TfcId")} = {d.Param(0)} ORDER BY {C(d, "DispOrder")}",
            new List<object?>());
    }

    // Fidelity: filters OSTA."Code" while the caller binds the OSTC tax code (documented quirk — reproduced, not fixed).
    public static QuerySpec GetTaxCodeRates(DbDialect d, string? schema)
    {
        var osta = T(d, "OSTA", schema);
        var ostt = T(d, "OSTT", schema);
        return new QuerySpec(
            $"SELECT a.{C(d, "Code")}, a.{C(d, "Name")}, a.{C(d, "Rate")}, a.{C(d, "Type")}, a.{C(d, "EfctDate")}, t.{C(d, "Name")} AS {C(d, "TypeName")} FROM {osta} a LEFT JOIN {ostt} t ON t.{C(d, "AbsId")} = a.{C(d, "Type")} WHERE a.{C(d, "Code")} = {d.Param(0)} ORDER BY a.{C(d, "Type")}, a.{C(d, "EfctDate")}",
            new List<object?>());
    }

    public static QuerySpec GetTaxCodeFamilyWithNames(DbDialect d, long tfcId, string? schema)
    {
        var tfc1 = T(d, "TFC1", schema);
        var ostt = T(d, "OSTT", schema);
        return new QuerySpec(
            $"SELECT f.{C(d, "DispOrder")}, f.{C(d, "TypeId")}, t.{C(d, "Name")} AS {C(d, "TypeName")}, f.{C(d, "FmlId")} FROM {tfc1} f LEFT JOIN {ostt} t ON t.{C(d, "AbsId")} = f.{C(d, "TypeId")} WHERE f.{C(d, "TfcId")} = {d.Param(0)} ORDER BY f.{C(d, "DispOrder")}",
            new List<object?> { tfcId });
    }

    // STC1 = quanto cada componente do código cobra. STAType casa com TFC1.TypeId e FmlId com
    // TFC1.FmlId — é o par que liga a família ao valor. Medido 17/12 na ZTesteMService.
    public static QuerySpec GetTaxCodeComponents(DbDialect d, string? schema)
    {
        var stc1 = T(d, "STC1", schema);
        return new QuerySpec(
            $"SELECT {C(d, "Line_ID")}, {C(d, "STACode")}, {C(d, "STAType")}, {C(d, "EfctivRate")}, {C(d, "FmlId")}, {C(d, "CstCodeIn")}, {C(d, "CstSuffix")} FROM {stc1} WHERE {C(d, "STCCode")} = {d.Param(0)} ORDER BY {C(d, "Line_ID")}",
            new List<object?>());
    }

    public static QuerySpec CheckTaxCodeExists(DbDialect d, string? schema)
    {
        var ostc = T(d, "OSTC", schema);
        return new QuerySpec(
            $"SELECT COUNT(*) AS {C(d, "Cnt")} FROM {ostc} WHERE {C(d, "Code")} = {d.Param(0)}",
            new List<object?>());
    }
}
