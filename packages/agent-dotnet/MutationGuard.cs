namespace Rnv.McpAgent;

public static class MutationGuard
{
    // STC1 = linhas de imposto do código de imposto (Reforma Tributária). Sem ela o
    // sapb1_write_tax_code com taxCodeLines é recusado statement por statement, e o
    // código fica sem componente algum — a Mservice já tinha esta entrada; o agente da
    // Casa foi gerado antes dela (medido 17/12: "Tabela 'STC1' nao esta na whitelist").
    //
    // TCD1/TCD2/TCD4/TCD5 = a árvore de determinação. TCD5 é a determinação POR UTILIZAÇÃO e é
    // onde o código de imposto mora nas bases em que TCD3.TaxCode vem vazio (medido 18/12 na
    // ZTesteMService: TCD3.TaxCode vazio nas 792 linhas, TCD5 com 2387). Tem de casar com
    // Writes.MutationTables no brain, senão o brain manda e o agente barra sem dizer qual lado.
    private static readonly HashSet<string> AllowedTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "OSTC", "OTFC", "TFC1", "OSTA", "TCD1", "TCD2", "TCD3", "TCD4", "TCD5",
        "AliquotaPadrao", "TributacaoCclass", "TributacaoCclassLinha", "STC1"
    };

    public static (bool Ok, string? Reason) Validate(string sql)
    {
        var upper = sql.ToUpperInvariant().Trim();

        if (upper.StartsWith("DROP") || upper.StartsWith("DELETE") || upper.StartsWith("TRUNCATE")
            || upper.StartsWith("ALTER") || upper.StartsWith("GRANT") || upper.StartsWith("REVOKE"))
            return (false, "Operacao proibida: apenas INSERT/UPDATE permitidos");

        if (!upper.StartsWith("INSERT") && !upper.StartsWith("UPDATE"))
            return (false, "Operacao nao reconhecida: apenas INSERT/UPDATE permitidos");

        // Capture the (possibly schema-qualified) target object and use its final segment as the
        // table. Handles "SCHEMA"."TABLE", SCHEMA.TABLE, [dbo].[TABLE] and bare TABLE.
        var tableMatch = System.Text.RegularExpressions.Regex.Match(sql,
            @"(?:INSERT\s+INTO|UPDATE)\s+(?<obj>(?:\[?""?\w+""?\]?\.){0,1}\[?""?\w+""?\]?)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        if (!tableMatch.Success)
            return (false, "Nao foi possivel identificar a tabela");

        var obj = tableMatch.Groups["obj"].Value;
        var last = obj.Substring(obj.LastIndexOf('.') + 1);
        var table = last.Trim('"', '[', ']', ' ');
        if (!AllowedTables.Contains(table))
            return (false, $"Tabela '{table}' nao esta na whitelist");

        return (true, null);
    }
}
