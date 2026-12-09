namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class DefaultRates
{
    public static QuerySpec ListDefaultRates(DbDialect d, string? schema)
    {
        var ap = T(d, "AliquotaPadrao", schema);
        return new QuerySpec($"SELECT * FROM {ap} ORDER BY {C(d, "TipoAliquotaId")}", new List<object?>());
    }

    public static QuerySpec GetDefaultRate(DbDialect d, string? schema)
    {
        var ap = T(d, "AliquotaPadrao", schema);
        return new QuerySpec($"SELECT * FROM {ap} WHERE {C(d, "TipoAliquotaId")} = {d.Param(0)}", new List<object?>());
    }

    public static SqlOp InsertDefaultRate(DbDialect d, string? schema)
    {
        var ap = T(d, "AliquotaPadrao", schema);
        var cols = new[] { "TipoAliquotaId", "TaxCode", "Rate", "DataInicial", "DataFinal" }.Select(c => C(d, c)).ToList();
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {ap} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", ps)})", 5);
    }

    public static SqlOp UpdateDefaultRate(DbDialect d, string? schema)
    {
        var ap = T(d, "AliquotaPadrao", schema);
        return new SqlOp(
            $"UPDATE {ap} SET {C(d, "Rate")} = {d.Param(0)}, {C(d, "DataInicial")} = {d.Param(1)}, {C(d, "DataFinal")} = {d.Param(2)} WHERE {C(d, "TipoAliquotaId")} = {d.Param(3)}",
            4);
    }
}
