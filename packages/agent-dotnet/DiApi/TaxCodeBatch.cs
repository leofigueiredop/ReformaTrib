using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rnv.Sap.DiApi;

public sealed record TaxCodeItem(string Code, JsonElement Data);
public sealed record TaxCodeRequest(string Action, IReadOnlyList<TaxCodeItem> Items);
public sealed record TaxCodeOutcome(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("committed")] bool? Committed,
    [property: JsonPropertyName("verified")] bool Verified,
    [property: JsonPropertyName("readBack")] object? ReadBack = null,
    [property: JsonPropertyName("mismatches")] object? Mismatches = null,
    [property: JsonPropertyName("error")] string? Error = null,
    [property: JsonPropertyName("errorCode")] int? ErrorCode = null);

public static class TaxCodeBatch
{
    public const int MaxItems = 200;
    public const int MaxPayloadChars = 32000;
    public static readonly string[] Commands = { "taxcode.create", "taxcode.update", "taxcode.block", "taxcode.unblock" };

    public static TaxCodeRequest Parse(string command, string payloadJson)
    {
        if (!Commands.Contains(command, StringComparer.Ordinal)) throw new ArgumentException("Comando fiscal DI API desconhecido.");
        if (payloadJson.Length > MaxPayloadChars) throw new ArgumentException($"payloadJson acima do teto de {MaxPayloadChars} caracteres; divida o lote.");
        using var doc = JsonDocument.Parse(payloadJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new ArgumentException("payloadJson deve ser objeto JSON.");
        var action = command[8..];
        JsonElement[] items;
        if (root.TryGetProperty("items", out var array))
        {
            if (root.EnumerateObject().Any(p => p.Name != "items")) throw new ArgumentException("Não misture items com code/data no topo do lote.");
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0) throw new ArgumentException("Lote items vazio ou não é array.");
            if (array.GetArrayLength() > MaxItems) throw new ArgumentException($"Lote acima do teto de {MaxItems} códigos; divida a lista.");
            items = array.EnumerateArray().ToArray();
        }
        else items = new[] { root };
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parsed = new List<TaxCodeItem>();
        foreach (var item in items)
        {
            if (item.ValueKind != JsonValueKind.Object) throw new ArgumentException("Cada item deve ser objeto com code e data quando necessário.");
            if (item.EnumerateObject().Any(p => p.Name is not "code" and not "data")) throw new ArgumentException("Item aceita somente code e data; não admite objectType, endereço nem comandos aninhados.");
            if (!item.TryGetProperty("code", out var codeEl) || codeEl.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(codeEl.GetString()))
                throw new ArgumentException("code deve ser string não vazia.");
            var code = codeEl.GetString()!;
            if (code != code.Trim()) throw new ArgumentException("code não pode conter espaços nas extremidades.");
            if (!codes.Add(code)) throw new ArgumentException($"Código repetido no lote: {code}.");
            var hasData = item.TryGetProperty("data", out var data);
            if (action is "block" or "unblock")
            {
                if (hasData) throw new ArgumentException("Bloquear/liberar não aceita data; envia somente o estado de bloqueio.");
                data = JsonSerializer.SerializeToElement(new Dictionary<string, object?>());
            }
            else
            {
                if (!hasData || data.ValueKind != JsonValueKind.Object || !data.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.Null))
                    throw new ArgumentException("data deve ter campos para criar/alterar.");
                ValidateData(data, action == "create");
            }
            parsed.Add(new TaxCodeItem(code, data.Clone()));
        }
        return new TaxCodeRequest(action, parsed);
    }

    private static void ValidateData(JsonElement data, bool creating)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in data.EnumerateObject())
        {
            if (!names.Add(field.Name)) throw new ArgumentException($"Campo repetido: {field.Name}.");
            if (field.Name.Equals("Code", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Code é a chave; informe somente code no topo do item.");
            if (field.Value.ValueKind == JsonValueKind.Null) continue;
            if (!field.Name.Equals("Lines", StringComparison.OrdinalIgnoreCase)) { ValidateValue(field.Value); continue; }
            var lines = field.Value;
            if (lines.ValueKind != JsonValueKind.Array || lines.GetArrayLength() == 0) throw new ArgumentException("lines deve ser array não vazio.");
            if (lines.GetArrayLength() > 200) throw new ArgumentException("lines acima do teto de 200 componentes.");
            bool? indexed = null;
            var indexes = new HashSet<int>();
            foreach (var line in lines.EnumerateArray())
            {
                if (line.ValueKind != JsonValueKind.Object) throw new ArgumentException("Cada linha deve ser objeto.");
                var hasIndex = line.TryGetProperty("lineIndex", out var index);
                if (creating && hasIndex) throw new ArgumentException("Criação usa linhas por posição; não aceita lineIndex.");
                if (indexed.HasValue && indexed.Value != hasIndex) throw new ArgumentException("Não misture linhas com e sem lineIndex.");
                indexed = hasIndex;
                if (hasIndex && (index.ValueKind != JsonValueKind.Number || !index.TryGetInt32(out var number) || number < 0 || !indexes.Add(number)))
                    throw new ArgumentException("lineIndex deve ser inteiro >= 0 e não repetido.");
                var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var changes = 0;
                foreach (var f in line.EnumerateObject())
                {
                    if (!fields.Add(f.Name)) throw new ArgumentException($"Campo de linha repetido: {f.Name}.");
                    if (f.Name == "lineIndex") continue;
                    if (f.Name.Equals("lineIndex", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use lineIndex com essa grafia.");
                    if (f.Value.ValueKind != JsonValueKind.Null) { ValidateValue(f.Value); changes++; }
                }
                if (changes == 0) throw new ArgumentException("Linha sem campos para gravar.");
            }
        }
    }

    private static void ValidateValue(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) return;
        if (value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Count() == 1
            && (value.TryGetProperty("$str", out var str) && str.ValueKind == JsonValueKind.String
                || value.TryGetProperty("$date", out var date) && date.ValueKind == JsonValueKind.String && DateTime.TryParse(date.GetString(), out _))) return;
        throw new ArgumentException("Campo DI API deve ser escalar ou $str/$date; coleções ficam em lines.");
    }

    /// <summary>
    /// Estado parcial do lote para o caso de timeout: códigos concluídos mantêm o resultado real,
    /// o código em voo é "uncertain" (committed=null — o call COM continua vivo e o SAP pode ter
    /// gravado) e os restantes são "not_started". Nunca reporta um código como gravado sem resultado.
    /// </summary>
    public static object Snapshot(TaxCodeRequest request, IReadOnlyList<TaxCodeOutcome> completed, string? activeCode)
    {
        var results = new List<TaxCodeOutcome>();
        foreach (var item in request.Items)
        {
            TaxCodeOutcome? done = null;
            foreach (var c in completed)
            {
                if (string.Equals(c.Code, item.Code, StringComparison.Ordinal)) { done = c; break; }
            }
            if (done != null) { results.Add(done); continue; }
            results.Add(string.Equals(item.Code, activeCode, StringComparison.Ordinal)
                ? new TaxCodeOutcome(item.Code, "uncertain", null, false,
                    Error: "Timeout: o call DI API deste código continua em voo; o SAP pode ter gravado. " +
                           "Confira no ERP antes de repetir — não reenvie automaticamente.")
                : new TaxCodeOutcome(item.Code, "not_started", false, false,
                    Error: "Lote interrompido pelo timeout. Este código não foi enviado ao SAP."));
        }
        return new { action = request.Action, atomic = false, partial = true, total = request.Items.Count, results };
    }

    public static object Run(TaxCodeRequest request, Func<TaxCodeItem, TaxCodeOutcome> apply, Func<bool> shouldStop,
        Action<string>? onStarting = null, Action<TaxCodeOutcome>? onCompleted = null)
    {
        var results = new List<TaxCodeOutcome>();
        string? stopReason = null;
        foreach (var item in request.Items)
        {
            if (stopReason is null && shouldStop()) stopReason = "timeout";
            if (stopReason is not null)
            {
                results.Add(new(item.Code, "not_started", false, false, Error: $"Lote interrompido: {stopReason}. Este código não foi enviado ao SAP."));
                continue;
            }
            TaxCodeOutcome outcome;
            onStarting?.Invoke(item.Code);
            try { outcome = apply(item); }
            catch (Exception ex) { outcome = new(item.Code, "uncertain", null, false, Error: ex.Message); }
            results.Add(outcome);
            onCompleted?.Invoke(outcome);
            if (outcome.Committed is null || outcome.Status is "uncertain" or "verification_failed" or "not_started"
                || outcome.Committed == true && !outcome.Verified)
                stopReason = outcome.Status;
        }
        return new
        {
            action = request.Action,
            atomic = false,
            total = request.Items.Count,
            allSucceeded = results.All(r => r.Verified && r.Status != "rejected"),
            stopReason,
            remaining = results.Where(r => r.Status == "not_started").Select(r => r.Code).ToArray(),
            results,
        };
    }
}
