using System.Text.Json;
using ModelContextProtocol;
using Rnv.McpAgent.DiApi;
using Rnv.McpBrain;
using Rnv.Sap.DiApi;

var failures = 0;
var registry = new AgentRegistry();
registry.Register(new AgentInfo("test", "mservice", Rnv.McpBrain.DbType.mssql, "ZTesteMService", "test",
    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, new[] { "di_api", "di_taxcodes" }));
var tools = new DiApiTools(new AgentRelay(null!, registry), registry);
using var tenant = TenantContext.Begin("mservice");
foreach (var action in new[] { "create", "update", "block", "unblock" })
{
    var command = "taxcode." + action;
    var data = action is "create" or "update" ? ",\"data\":{\"Name\":\"ENSAIO\"}" : "";
    await Check(action + " individual preview", async () =>
    {
        using var doc = JsonDocument.Parse(await tools.Write("NO", command, "{\"code\":\"ZZDI1812\"" + data + "}"));
        Require(doc.RootElement.GetProperty("preview").GetBoolean(), "Must issue preview without relay");
    });
    await Check(action + " batch preview binds the entire list", async () =>
    {
        var payload = "{\"items\":[{\"code\":\"A\"" + data + "},{\"code\":\"B\"" + data + "}]}";
        using var doc = JsonDocument.Parse(await tools.Write("NO", command, payload));
        Require(doc.RootElement.GetProperty("payload").GetProperty("items").GetArrayLength() == 2, "Preview must contain both items");
    });
    await Check(action + " rejects empty batch", () => Refused(() => tools.Write("NO", command, "{\"items\":[]}"), "vazio"));
    await Check(action + " rejects duplicate codes", () => Refused(() => tools.Write("NO", command,
        "{\"items\":[{\"code\":\"A\"" + data + "},{\"code\":\"A\"" + data + "}]}"), "repetido"));
    await Check(action + " rejects mixed single/batch", () => Refused(() => tools.Write("NO", command,
        "{\"code\":\"A\",\"items\":[{\"code\":\"B\"" + data + "}]}"), "misture"));
    await Check(action + " forbids other route", () => Refused(() => tools.Write("NO", command,
        "{\"code\":\"A\"" + data + "}", tenantId: "other"), "fixada"));
    await Check(action + " requires token", () => Refused(() => tools.Write("YES", command,
        "{\"code\":\"A\"" + data + "}"), "previewToken"));
}
await Check("update refuses empty data", () => Refused(() => tools.Write("NO", "taxcode.update", "{\"code\":\"A\",\"data\":{}}"), "data"));
await Check("block cannot smuggle other changes", () => Refused(() => tools.Write("NO", "taxcode.block", "{\"code\":\"A\",\"data\":{\"Name\":\"x\"}}"), "data"));
await Check("update cannot change key", () => Refused(() => tools.Write("NO", "taxcode.update", "{\"code\":\"A\",\"data\":{\"Code\":\"B\"}}"), "Code é a chave"));
await Check("update refuses mixed line selectors", () => Refused(() => tools.Write("NO", "taxcode.update", "{\"code\":\"A\",\"data\":{\"lines\":[{\"lineIndex\":0,\"STACode\":\"01\"},{\"STACode\":\"02\"}]}}"), "lineIndex"));
await Check("runner preserves order and per-code successes", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"}]}");
    var calls = new List<string>();
    var result = JsonSerializer.SerializeToElement(TaxCodeBatch.Run(request, item =>
    { calls.Add(item.Code); return new(item.Code, "blocked", true, true); }, () => false));
    Require(calls.SequenceEqual(new[] { "A", "B" }), "Order must be sequential");
    Require(result.GetProperty("results").GetArrayLength() == 2 && result.GetProperty("allSucceeded").GetBoolean(), "Missing verified per-code results");
    Require(!result.GetProperty("atomic").GetBoolean(), "Must not promise a global transaction");
    return Task.CompletedTask;
});
await Check("runner continues after known rejection", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"}]}");
    var result = JsonSerializer.SerializeToElement(TaxCodeBatch.Run(request, item => item.Code == "A"
        ? new(item.Code, "rejected", false, false, Error: "SAP rejected") : new(item.Code, "blocked", true, true), () => false));
    Require(result.GetProperty("results")[1].GetProperty("verified").GetBoolean(), "Known rejection must not lose the rest");
    Require(!result.GetProperty("allSucceeded").GetBoolean(), "Partial rejection is not success");
    return Task.CompletedTask;
});
foreach (var stopStatus in new[] { "uncertain", "verification_failed", "not_started" })
await Check("runner stops after " + stopStatus, () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"}]}");
    var calls = 0;
    var result = JsonSerializer.SerializeToElement(TaxCodeBatch.Run(request, item =>
    { calls++; return new(item.Code, stopStatus, stopStatus == "uncertain" ? null : stopStatus == "verification_failed", false); }, () => false));
    Require(calls == 1 && result.GetProperty("results")[1].GetProperty("status").GetString() == "not_started", "Do not start more writes after uncertain outcome");
    return Task.CompletedTask;
});
await Check("runner skips entire expired queue job", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"code\":\"A\"}");
    var calls = 0;
    var result = JsonSerializer.SerializeToElement(TaxCodeBatch.Run(request, item => { calls++; return new(item.Code, "blocked", true, true); }, () => true));
    Require(calls == 0 && result.GetProperty("results")[0].GetProperty("status").GetString() == "not_started", "Expired job cannot write later");
    return Task.CompletedTask;
});
await Check("runner stops when deadline expires between codes", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"}]}");
    var stopped = false;
    var result = JsonSerializer.SerializeToElement(TaxCodeBatch.Run(request, item => { stopped = true; return new(item.Code, "blocked", true, true); }, () => stopped));
    Require(result.GetProperty("results")[0].GetProperty("verified").GetBoolean() && result.GetProperty("results")[1].GetProperty("status").GetString() == "not_started", "Completed result must survive timeout");
    return Task.CompletedTask;
});
await Check("runner exceptions remain uncertain", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"}]}");
    var result = JsonSerializer.SerializeToElement(TaxCodeBatch.Run(request, _ => throw new Exception("transport failed"), () => false));
    Require(result.GetProperty("results")[0].GetProperty("committed").ValueKind == JsonValueKind.Null && result.GetProperty("results")[1].GetProperty("status").GetString() == "not_started", "Unknown exception cannot be reported as not committed or retried");
    return Task.CompletedTask;
});
await Check("old agent refused before preview", async () =>
{
    var oldRegistry = new AgentRegistry();
    oldRegistry.Register(new AgentInfo("old", "mservice", Rnv.McpBrain.DbType.mssql, "ZTesteMService", "old", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, new[] { "di_api" }));
    var oldTools = new DiApiTools(new AgentRelay(null!, oldRegistry), oldRegistry);
    await Refused(() => oldTools.Write("NO", "taxcode.block", "{\"code\":\"A\"}"), "di_taxcodes");
});
await Check("200-item ceiling refuses before preview", () => Refused(() => tools.Write("NO", "taxcode.block",
    JsonSerializer.Serialize(new { items = Enumerable.Range(0, 201).Select(i => new { code = "C" + i }) })), "teto"));
await Check("payload ceiling refuses before preview", () => Refused(() => tools.Write("NO", "taxcode.update",
    JsonSerializer.Serialize(new { code = "A", data = new { Name = new string('x', 32001) } })), "teto"));
await Check("whole-list token rejects mutation and reordering then rejects replay", async () =>
{
    const string payload = "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"}]}";
    using var preview = JsonDocument.Parse(await tools.Write("NO", "taxcode.block", payload));
    var how = preview.RootElement.GetProperty("howToExecute").GetString()!;
    var token = how.Split("previewToken=", StringSplitOptions.None)[1].Split(' ')[0];
    await Refused(() => tools.Write("YES", "taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"C\"}]}", previewToken: token), "não corresponde");
    await Refused(() => tools.Write("YES", "taxcode.block", "{\"items\":[{\"code\":\"B\"},{\"code\":\"A\"}]}", previewToken: token), "não corresponde");
    ConfirmationGate.RequirePreviewToken(token, "mservice", "ZTesteMService", "sapb1_di_write", "taxcode.block", new List<object?> { payload });
    await Refused(() => tools.Write("YES", "taxcode.block", payload, previewToken: token), "utilizado");
});
await Check("timeout snapshot preserves completed code and marks only active code uncertain", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"},{\"code\":\"C\"}]}");
    var snapshot = JsonSerializer.SerializeToElement(TaxCodeBatch.Snapshot(request, new[] { new TaxCodeOutcome("A", "blocked", true, true) }, "B"));
    var results = snapshot.GetProperty("results");
    Require(results[0].GetProperty("verified").GetBoolean(), "Completed code lost at timeout");
    Require(results[1].GetProperty("committed").ValueKind == JsonValueKind.Null && results[1].GetProperty("status").GetString() == "uncertain", "In-flight code cannot be declared not committed");
    Require(results[2].GetProperty("status").GetString() == "not_started", "Unstarted code incorrectly marked in-flight");
    return Task.CompletedTask;
});
await Check("timeout snapshot of queued job never marks a code written", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"code\":\"A\"}");
    var snapshot = JsonSerializer.SerializeToElement(TaxCodeBatch.Snapshot(request, Array.Empty<TaxCodeOutcome>(), null));
    Require(snapshot.GetProperty("results")[0].GetProperty("status").GetString() == "not_started", "Queued job must remain unstarted");
    return Task.CompletedTask;
});
await Check("runner reports progress before and after each item", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"code\":\"A\"}");
    var events = new List<string>();
    TaxCodeBatch.Run(request, item => { events.Add("apply"); return new(item.Code, "blocked", true, true); }, () => false,
        code => events.Add("start:" + code), outcome => events.Add("complete:" + outcome.Code));
    Require(events.SequenceEqual(new[] { "start:A", "apply", "complete:A" }), "Timeout snapshot must reflect actual item progress");
    return Task.CompletedTask;
});
await Check("tracker keeps completed codes across items (timeout snapshot)", () =>
{
    var request = TaxCodeBatch.Parse("taxcode.block", "{\"items\":[{\"code\":\"A\"},{\"code\":\"B\"},{\"code\":\"C\"}]}");
    var tracker = new TaxCodeBatchTracker();
    TaxCodeBatch.Run(request, item => new TaxCodeOutcome(item.Code, "blocked", true, true), () => false,
        code => tracker.Begin(request, code), outcome => tracker.Complete(outcome));
    var progress = tracker.Current;
    Require(progress is not null && progress.Completed.Count == 3 && progress.ActiveCode is null,
        "Begin reset completed codes between items");
    var snapshot = JsonSerializer.SerializeToElement(TaxCodeBatch.Snapshot(progress!.Request, progress.Completed, progress.ActiveCode));
    Require(snapshot.GetProperty("results")[0].GetProperty("verified").GetBoolean(), "Completed code lost at timeout");
    Require(snapshot.GetProperty("results")[2].GetProperty("status").GetString() == "blocked", "Last item lost");
    return Task.CompletedTask;
});
var comFailures = TaxCodeComTests.Run();
Console.WriteLine($"TOTAL failures={failures + comFailures}");
return failures + comFailures == 0 ? 0 : 1;

async Task Check(string name, Func<Task> test)
{
    try { await test(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
static async Task Refused(Func<Task<string>> action, string reason)
{
    try { await action(); }
    catch (McpException ex) { Require(ex.Message.Contains(reason, StringComparison.OrdinalIgnoreCase), "Wrong refusal: " + ex.Message); return; }
    throw new Exception("Expected refusal before dispatch");
}
static void Require(bool value, string reason) { if (!value) throw new Exception(reason); }
