namespace Rnv.McpAgent;

public static class MutationGuard
{
    private static readonly HashSet<string> AllowedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "OSTC", "OTFC", "TFC1", "OSTA", "TCD3", "AliquotaPadrao", "TributacaoCclass", "TributacaoCclassLinha"
    };

    public static (bool Ok, string? Reason) Validate(string sql)
    {
        var upper = sql.ToUpperInvariant().Trim();

        if (upper.StartsWith("DROP") || upper.StartsWith("DELETE") || upper.StartsWith("TRUNCATE")
            || upper.StartsWith("ALTER") || upper.StartsWith("GRANT") || upper.StartsWith("REVOKE"))
            return (false, "Operacao proibida: apenas INSERT/UPDATE permitidos");

        if (!upper.StartsWith("INSERT") && !upper.StartsWith("UPDATE"))
            return (false, "Operacao nao reconhecida: apenas INSERT/UPDATE permitidos");

        var tableMatch = System.Text.RegularExpressions.Regex.Match(sql,
            @"(?:INSERT\s+INTO|UPDATE)\s+\[?""?(\w+)""?\]?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        if (!tableMatch.Success)
            return (false, "Nao foi possivel identificar a tabela");

        var table = tableMatch.Groups[1].Value;
        if (!AllowedTables.Contains(table))
            return (false, $"Tabela '{table}' nao esta na whitelist");

        return (true, null);
    }
}
