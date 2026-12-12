using ModelContextProtocol;

namespace Rnv.McpBrain;

// Tenant fixed by the MCP route (/mcp/<tenant>). AsyncLocal because the middleware and the tool
// call share the async flow, while tools are singletons serving concurrent requests.
public static class TenantContext
{
    private static readonly AsyncLocal<string?> Pinned = new();

    public static string? Current => Pinned.Value;

    public static IDisposable Begin(string tenantId)
    {
        var previous = Pinned.Value;
        Pinned.Value = tenantId;
        return new Scope(previous);
    }

    // Um tenantId explicito que conflita com o tenant da rota é recusado — a mesma regra já existe em
    // AgentRelay.Target, mas lá ela só chega ao chamador por round-trip: nas tools de escrita as
    // pré-checagens "best-effort" têm um catch sem filtro que engolivia justamente essa recusa, e o
    // preview corria contra o tenant da rota enquanto o cliente pedia outro tenant. Checar antes de
    // qualquer round-trip torna a recusa incondicional. McpException => isError=true no SDK.
    public static void AssertRouteTenant(string? tenantId, string tool, string action = "Gravação recusada")
    {
        var pinned = Current;
        if (string.IsNullOrEmpty(pinned) || string.IsNullOrEmpty(tenantId)) return;
        if (string.Equals(pinned, tenantId, StringComparison.OrdinalIgnoreCase)) return;
        throw new McpException($"{action} — esta rota está fixada no tenant \"{pinned}\"; o argumento " +
            $"tenantId=\"{tenantId}\" foi recusado (ferramenta \"{tool}\"). Nenhuma operação foi enviada ao SAP.");
    }

    private sealed class Scope(string? previous) : IDisposable
    {
        public void Dispose() => Pinned.Value = previous;
    }
}

// Config-driven maps:
//   MCP_TENANT_ROUTES = "casa-do-produtor=/mcp/casa-do-produtor,ferticarga=/mcp/ferticarga"
//   MCP_TOKENS        = "casa-do-produtor=<token>,ferticarga=<token>"
// A tenant route pins the tenant for that path and authenticates with that tenant's own token,
// so one leaked token cannot reach another client's data.
public static class TenantRoutes
{
    public static IReadOnlyDictionary<string, string> Parse(string? raw) => Parse(raw, true);

    public static IReadOnlyDictionary<string, string> ParseTokens(string? raw) => Parse(raw, false);

    private static IReadOnlyDictionary<string, string> Parse(string? raw, bool normalizePath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return map;

        foreach (var item in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sep = item.IndexOf('=');
            if (sep <= 0 || sep == item.Length - 1) continue;

            var key = item[..sep].Trim();
            var value = item[(sep + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0) continue;
            if (normalizePath && !value.StartsWith('/')) value = "/" + value;

            map[key] = value;
        }
        return map;
    }
}