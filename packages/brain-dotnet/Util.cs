using System.Text.Json;
using System.Text.Encodings.Web;

namespace Rnv.McpBrain;

public static class Util
{
    // UnsafeRelaxedJsonEscaping matches JS JSON.stringify: emits \" not \u0022, leaves < > & + literal.
    public static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static readonly JsonSerializerOptions Compact = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Json(object? value) => JsonSerializer.Serialize(value, Indented);
    public static string CompactJson(object? value) => JsonSerializer.Serialize(value, Compact);

    // Truthy-number coercion mirroring the TS `if (row.TfcId)` guard (0/null/absent → false).
    public static long? AsNumber(Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v is null) return null;
        return v switch
        {
            long l => l,
            int i => i,
            decimal m => (long)m,
            double dd => (long)dd,
            string s when long.TryParse(s, out var y) => y,
            JsonElement je when je.ValueKind == JsonValueKind.Number && je.TryGetInt64(out var x) => x,
            _ => null,
        };
    }
}
