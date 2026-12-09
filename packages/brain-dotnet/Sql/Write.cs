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

    public static SqlOp InsertTaxCodeFamily(DbDialect d, string? schema)
    {
        var tfc1 = T(d, "TFC1", schema);
        var cols = new[] { "AbsId", "DispOrder", "TypeId", "FmlId" }.Select(c => C(d, c)).ToList();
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
        var cols = new[] { "Tcd2Id", "EfctFrom", "EfctTo", "TaxCode" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {tcd3} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 4);
    }

    public static SqlOp UpdateDeterminationLine(DbDialect d, string? schema)
    {
        var tcd3 = T(d, "TCD3", schema);
        return new SqlOp(
            $"UPDATE {tcd3} SET {C(d, "TaxCode")} = {d.Param(0)}, {C(d, "EfctFrom")} = {d.Param(1)}, {C(d, "EfctTo")} = {d.Param(2)} WHERE {C(d, "AbsId")} = {d.Param(3)}",
            4);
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

    public static readonly string[] MutationTables =
        { "OSTC", "OTFC", "TFC1", "OSTA", "TCD3", "AliquotaPadrao", "TributacaoCclass" };
}
