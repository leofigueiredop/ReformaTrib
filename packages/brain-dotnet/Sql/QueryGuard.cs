using System.Text.RegularExpressions;

namespace Rnv.McpBrain.Sql;

// Read-only boundary for sapb1_query. The agent executes reads without validating them, so the
// policy has to live here: one statement, SELECT/WITH only, no stacked query.
// The keyword list stays limited to what a statement starting with SELECT/WITH can still use to
// write (SELECT ... INTO on MSSQL, EXEC/CALL of a procedure) — a longer list would only produce
// false rejections on free-text columns the query legitimately filters by.
public static partial class QueryGuard
{
    public const int MinRows = 1;
    public const int DefaultRows = 200;
    public const int MaxRows = 2000;

    [GeneratedRegex(@"\b(INTO|EXEC|EXECUTE|CALL|MERGE|GRANT|REVOKE|DROP|CREATE|ALTER|TRUNCATE|DELETE|INSERT|UPDATE)\b",
        RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex Forbidden();

    public static (bool Ok, string? Reason) Validate(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return (false, "SQL vazio.");
        if (sql.Contains(';')) return (false, "Ponto e vírgula não é permitido: uma instrução por chamada.");

        var trimmed = sql.TrimStart();
        if (!trimmed.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
            return (false, "Consulta geral aceita apenas SELECT ou WITH.");

        var hit = Forbidden().Match(sql);
        if (hit.Success) return (false, $"Palavra proibida no SQL: {hit.Value.ToUpperInvariant()}.");

        return (true, null);
    }

    public static int ClampRows(int requested) =>
        requested <= 0 ? DefaultRows : Math.Clamp(requested, MinRows, MaxRows);
}