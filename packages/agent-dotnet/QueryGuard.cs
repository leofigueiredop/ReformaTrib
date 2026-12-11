namespace Rnv.McpAgent;

// Backstop on the client box. sapb1_query is the first tool that lets a model send arbitrary SQL,
// and this process holds the ERP credentials, so a read that is not a read never reaches the
// database even if the brain is misconfigured or its token leaks. The full policy (row cap,
// forbidden keywords) lives in the brain's Sql/QueryGuard.
public static class QueryGuard
{
    public static (bool Ok, string? Reason) Validate(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return (false, "SQL vazio.");
        if (sql.Contains(';')) return (false, "Apenas uma instrução por chamada.");

        var trimmed = sql.TrimStart();
        if (!trimmed.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
            return (false, "Consulta aceita apenas SELECT ou WITH.");

        return (true, null);
    }
}