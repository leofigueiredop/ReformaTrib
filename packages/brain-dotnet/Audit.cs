using System.Text.Json;

namespace Rnv.McpBrain;

// JSONL audit sink mirroring the TS audit.ts: one compact line per entry, timestamp overwritten on write.
public static class Audit
{
    private static readonly object Gate = new();

    private static string LogPath =>
        Environment.GetEnvironmentVariable("AUDIT_LOG_PATH")
        ?? Path.Combine(AppContext.BaseDirectory, "audit-log.jsonl");

    // "preview" é o resumo do previewToken (hash de 4 bytes), nunca o token: a linha de prévia e a
    // linha de execução ficam correlacionáveis sem que quem lê o log consiga reproduzir a chamada.
    public static void Log(string tenantId, string tool, string confirm,
        object? sql = null, List<object?>? paramList = null, object? result = null, string? error = null,
        string? preview = null)
    {
        var entry = new Dictionary<string, object?>
        {
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            ["tenantId"] = tenantId,
            ["tool"] = tool,
            ["confirm"] = confirm,
        };
        if (sql is not null) entry["sql"] = sql;
        if (paramList is not null) entry["params"] = paramList;
        if (result is not null) entry["result"] = result;
        if (error is not null) entry["error"] = error;
        if (preview is not null) entry["preview"] = preview;

        var line = Util.CompactJson(entry) + "\n";
        lock (Gate)
        {
            try { File.AppendAllText(LogPath, line); } catch { /* audit is best-effort, matches swallow semantics */ }
        }
    }
}
