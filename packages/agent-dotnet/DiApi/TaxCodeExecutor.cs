using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using Rnv.Sap.DiApi;

namespace Rnv.McpAgent.DiApi;

/// <summary>One tax-code operation on the session's Company. Accepted writes are never retried.</summary>
[SupportedOSPlatform("windows")]
internal static class TaxCodeExecutor
{
    internal static TaxCodeOutcome Apply(object company, string action, TaxCodeItem item, Func<bool> shouldStop)
    {
        object? obj = null;
        JsonElement expected;
        int? expectedLineCount = null;
        var creating = action == "create";
        var locking = action is "block" or "unblock";
        try
        {
            if (shouldStop()) return NotStarted(item.Code);
            // Reuse the shared boundary validation even for a directly constructed item. In
            // particular, Code may not be changed by data and mixed line selectors are invalid.
            var payload = locking
                ? JsonSerializer.Serialize(new { code = item.Code })
                : JsonSerializer.Serialize(new { code = item.Code, data = item.Data });
            if (locking && (item.Data.ValueKind != JsonValueKind.Object || item.Data.EnumerateObject().Any()))
                throw new ArgumentException("Bloquear/liberar não aceita data com alterações.");
            TaxCodeBatch.Parse("taxcode." + action, payload);

            obj = NewObject(company);
            var found = Convert.ToBoolean(Com.Invoke(obj, "GetByKey", item.Code));
            if (creating && found)
                throw new DiApiException(0, $"Código de imposto '{item.Code}' já existe; criação recusada.");
            if (!creating && !found)
                throw Missing(company, item.Code);

            if (locking)
            {
                var inactive = action == "block" ? 1 : 0;
                expected = JsonSerializer.SerializeToElement(new { Inactive = inactive });
                if (SameValue(inactive, Com.Get(obj, "Inactive")))
                {
                    // A no-op is not a commit. It still needs an independent persisted-state read.
                    SapError.Release(obj);
                    obj = null;
                    return Verify(company, item.Code, expected, null, "unchanged", false);
                }
            }
            else expected = item.Data;

            var linesProperty = expected.EnumerateObject().FirstOrDefault(p =>
                p.Name.Equals("Lines", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Array);
            if (linesProperty.Value.ValueKind == JsonValueKind.Array)
            {
                var lines = linesProperty.Value;
                var indexed = lines[0].TryGetProperty("lineIndex", out _);
                if (indexed)
                {
                    var collection = Com.Get(obj, "Lines");
                    try { expectedLineCount = Convert.ToInt32(Com.Get(collection!, "Count")); }
                    finally { SapError.Release(collection); }
                }
                else expectedLineCount = lines.GetArrayLength();
            }

            if (creating)
            {
                var data = expected.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                // A date-shaped identifier is still a string, not a DateTime property.
                data["Code"] = JsonSerializer.SerializeToElement(new Dictionary<string, string> { ["$str"] = item.Code });
                DiApiExecutor.ApplyData(obj, JsonSerializer.SerializeToElement(data));
            }
            else DiApiExecutor.ApplyData(obj, expected);

            // Loading, field setters and collection preparation can consume the remaining budget.
            // Release here: this return leaves the try without a finally, so the catch below never runs.
            if (shouldStop())
            {
                SapError.Release(obj);
                obj = null;
                return NotStarted(item.Code);
            }
        }
        catch (Exception ex)
        {
            SapError.Release(obj);
            return Failure(item.Code, "rejected", false, ex);
        }

        int ret;
        try
        {
            var result = Com.Invoke(obj!, creating ? "Add" : "Update");
            if (result is null) throw new InvalidOperationException("Add/Update não devolveu um resultado DI API.");
            ret = Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            // The call may already have committed. Never retry or claim a known rejection.
            return Failure(item.Code, "uncertain", null, ex);
        }
        finally { SapError.Release(obj); }

        if (ret != 0)
        {
            var (code, message) = SapError.Read(company, ret);
            return new TaxCodeOutcome(item.Code, "rejected", false, false,
                Error: $"SAP rejeitou {(creating ? "Add" : "Update")} (DI API {ret}): {message}",
                ErrorCode: code == 0 ? ret : code);
        }

        var status = action switch { "create" => "created", "update" => "updated", "block" => "blocked", _ => "unblocked" };
        return Verify(company, item.Code, expected, expectedLineCount, status, true);
    }

    private static TaxCodeOutcome Verify(object company, string code, JsonElement expected, int? expectedLineCount,
        string successStatus, bool committed)
    {
        object? fresh = null;
        var readBack = new Dictionary<string, object?>();
        var mismatches = new List<Dictionary<string, object?>>();
        try
        {
            fresh = NewObject(company);
            if (!Convert.ToBoolean(Com.Invoke(fresh, "GetByKey", code))) throw Missing(company, code);
            var actualCode = ReadField(fresh, "Code");
            readBack["Code"] = Plain(actualCode);
            if (!SameValue(code, actualCode)) Mismatch("Code", code, actualCode);
            foreach (var field in expected.EnumerateObject())
            {
                if (field.Value.ValueKind == JsonValueKind.Null) continue;
                if (field.Name.Equals("Lines", StringComparison.OrdinalIgnoreCase) && field.Value.ValueKind == JsonValueKind.Array)
                {
                    object? lines = null;
                    try
                    {
                        lines = Com.Get(fresh, "Lines");
                        var count = Convert.ToInt32(Com.Get(lines!, "Count"));
                        readBack["lineCount"] = count;
                        if (expectedLineCount.HasValue && count != expectedLineCount.Value)
                            Mismatch("Lines.Count", expectedLineCount.Value, count);
                        var rows = new List<Dictionary<string, object?>>();
                        readBack["Lines"] = rows;
                        var position = 0;
                        foreach (var requestedLine in field.Value.EnumerateArray())
                        {
                            var index = requestedLine.TryGetProperty("lineIndex", out var selector) ? selector.GetInt32() : position;
                            position++;
                            if (index < 0 || index >= count)
                            {
                                Mismatch("Lines", "linha existente", null, index);
                                continue;
                            }
                            Com.Invoke(lines!, "SetCurrentLine", index);
                            var row = new Dictionary<string, object?> { ["lineIndex"] = index };
                            rows.Add(row);
                            foreach (var lineField in requestedLine.EnumerateObject())
                            {
                                if (lineField.NameEquals("lineIndex") || lineField.Value.ValueKind == JsonValueKind.Null) continue;
                                var actual = ReadField(lines!, lineField.Name);
                                row[lineField.Name] = Plain(actual);
                                var requested = DiApiExecutor.ToComValue(lineField.Value);
                                if (!SameValue(requested, actual)) Mismatch(lineField.Name, requested, actual, index);
                            }
                        }
                    }
                    finally { SapError.Release(lines); }
                    continue;
                }
                var value = ReadField(fresh, field.Name);
                readBack[field.Name] = Plain(value);
                var wanted = DiApiExecutor.ToComValue(field.Value);
                if (!SameValue(wanted, value)) Mismatch(field.Name, wanted, value);
            }
            return new TaxCodeOutcome(code, mismatches.Count == 0 ? successStatus : "verification_failed",
                committed, mismatches.Count == 0, readBack, mismatches);
        }
        catch (Exception ex)
        {
            // Keep accepted/no-op semantics even when verification itself cannot be completed.
            return new TaxCodeOutcome(code, "verification_failed", committed, false, readBack, mismatches,
                $"Leitura de volta do código de imposto falhou: {ex.Message}", ErrorCode(ex));
        }
        finally { SapError.Release(fresh); }

        void Mismatch(string field, object? requested, object? actual, int? lineIndex = null)
        {
            var mismatch = new Dictionary<string, object?>
            { ["field"] = field, ["requested"] = Plain(requested), ["readBack"] = Plain(actual) };
            if (lineIndex.HasValue) mismatch["lineIndex"] = lineIndex.Value;
            mismatches.Add(mismatch);
        }
    }

    private static object NewObject(object company) =>
        Com.Invoke(company, "GetBusinessObject", BoEnums.ObjectTypes["oSalesTaxCodes"])
        ?? throw new DiApiException(0, "GetBusinessObject(oSalesTaxCodes) não devolveu um objeto.");

    private static DiApiException Missing(object company, string code)
    {
        var (errorCode, message) = SapError.Read(company, -404);
        return new DiApiException(errorCode == 0 ? -404 : errorCode,
            $"Código de imposto '{code}' não encontrado (GetByKey=false): {message}");
    }

    private static object? ReadField(object obj, string name)
    {
        if (!name.StartsWith("U_", StringComparison.OrdinalIgnoreCase)) return Com.Get(obj, name);
        object? userFields = null, fields = null, field = null;
        try
        {
            userFields = Com.Get(obj, "UserFields");
            fields = Com.Get(userFields!, "Fields");
            field = Com.Invoke(fields!, "Item", name);
            return Com.Get(field!, "Value");
        }
        finally
        {
            SapError.Release(field);
            SapError.Release(fields);
            SapError.Release(userFields);
        }
    }

    private static bool SameValue(object? requested, object? actual)
    {
        if (actual is null or DBNull) return requested is null;
        if (actual is Enum) actual = Convert.ToInt64(actual, CultureInfo.InvariantCulture);
        // Identifiers must be exact, including leading zeros and whitespace. Never parse strings
        // into numbers to make a CST of "01" agree with a stored "1".
        if (requested is string text)
            return string.Equals(text, Convert.ToString(actual, CultureInfo.InvariantCulture), StringComparison.Ordinal);
        if (requested is DateTime date)
            return actual is DateTime actualDate ? date == actualDate
                : actual is string s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) && date == parsed;
        if (requested is bool boolean)
        {
            if (actual is bool actualBoolean) return boolean == actualBoolean;
            if (actual is string textBoolean && bool.TryParse(textBoolean, out var parsedBoolean)) return boolean == parsedBoolean;
            return Number(actual, out var flag) && flag == (boolean ? 1m : 0m);
        }
        if (Number(requested, out var wanted) && Number(actual, out var stored)) return wanted == stored;
        return Equals(requested, actual);
    }

    private static bool Number(object? value, out decimal number)
    {
        if (value is null or bool or DateTime) { number = 0; return false; }
        return decimal.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
            CultureInfo.InvariantCulture, out number);
    }

    private static object? Plain(object? value) => Com.ToPlain(value is Enum ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : value);
    private static int? ErrorCode(Exception ex) => ex is DiApiException di ? di.Code : null;
    private static TaxCodeOutcome Failure(string code, string status, bool? committed, Exception ex) =>
        new(code, status, committed, false, Error: ex.Message, ErrorCode: ErrorCode(ex));
    private static TaxCodeOutcome NotStarted(string code) =>
        new(code, "not_started", false, false, Error: "Prazo esgotado antes da gravação; nada foi enviado ao SAP.");
}
