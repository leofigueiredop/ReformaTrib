namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class DefaultRates
{
    // DDL medido 2026-12-10 em 98ONETESTE: Id! INTEGER (sem auto), TipoAliquotaId INTEGER,
    // VigenciaInicio/VigenciaFim TIMESTAMP, Ativo TINYINT, AliquotaCBS/IBS/IBSUF/IBSMun DECIMAL,
    // PercentualDiferimento/PercentualCredPresumido DECIMAL. Não existem TaxCode, Rate, DataInicial, DataFinal.
    // Domínio de TipoAliquotaId (auditoria 2027): 1 Fixa, 2 Padrão, 3 Sem Alíquota, 4 Uniforme Nacional, 5 Uniforme Setorial.
    private static readonly string[] ValueCols =
    {
        "TipoAliquotaId", "VigenciaInicio", "VigenciaFim", "Ativo",
        "AliquotaCBS", "AliquotaIBS", "AliquotaIBSUF", "AliquotaIBSMun",
        "PercentualDiferimento", "PercentualCredPresumido"
    };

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
        var cols = new List<string> { "Id" };
        cols.AddRange(ValueCols);
        var quoted = cols.Select(c => C(d, c));
        var ps = Enumerable.Range(0, cols.Count).Select(i => d.Param(i));
        return new SqlOp($"INSERT INTO {ap} ({string.Join(", ", quoted)}) VALUES ({string.Join(", ", ps)})", cols.Count);
    }

    // Atualiza por Id (chave real da tabela); TipoAliquotaId é um atributo, não a chave — pode haver
    // várias linhas do mesmo tipo em vigências diferentes.
    public static SqlOp UpdateDefaultRate(DbDialect d, string? schema)
    {
        var ap = T(d, "AliquotaPadrao", schema);
        var sets = ValueCols.Select((c, i) => $"{C(d, c)} = {d.Param(i)}");
        return new SqlOp(
            $"UPDATE {ap} SET {string.Join(", ", sets)} WHERE {C(d, "Id")} = {d.Param(ValueCols.Length)}",
            ValueCols.Length + 1);
    }
}
