using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;

namespace Rnv.McpAgent.DiApi;

/// <summary>
/// Determinação de código de imposto (TCD1–TCD5) pela DI API.
///
/// Por que é um código à parte e não mais um objectType: determinação NÃO é objeto de negócio. Não
/// existe em BoEnums e não sai do Company.GetBusinessObject — ela vive num serviço COM próprio,
/// SAPbobsCOM.TaxCodeDeterminationsTCDService. Superfície lida do metadado de
/// SAPBusinessOneSDK.dll 1.1.0.1 (x86, Machine 0x014c) em 18/12: o serviço tem
/// GetTaxCodeDeterminationTCDList / GetTaxCodeDeterminationTCD / UpdateTaxCodeDeterminationTCD
/// e NÃO tem Add nem Delete para dados mestres.
///
/// TCD5 (determinação por utilização) é alcançada por TaxCodeDeterminationTCD.Periods[].ByUsages =
/// TaxCodeDeterminationTCDByUsage. O casamento tabela↔objeto é INFERIDO de nomes de coluna, então
/// membro ausente aqui é informação e não motivo para abortar (Com.TryGet já faz isso).
///
/// O que este código serve para MEDIR na caixa: se o ProgID está registrado no 9.2 PL18, qual dos dois
/// caminhos de escrita o ERP aceita (objeto.Update() ou serviço.UpdateTaxCodeDeterminationTCD) e se o
/// Update persiste coleções aninhadas — o objeto-raiz só expõe setter de DefaultSales e
/// DefaultPurchase, então mexer em ByUsages e receber "updated" sem gravar é o defeito já reportado
/// uma vez por este projeto. Por isso a escrita relê o objeto depois (VerifyTcd) e devolve
/// verified/mismatches em vez de só dizer que gravou.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class TcdExecutor
{
    private const string ServiceProgId = "SAPbobsCOM.TaxCodeDeterminationsTCDService";
    private const string ParamsProgId = "SAPbobsCOM.TaxCodeDeterminationTCDParams";

    private const int DefaultMaxItems = 20;
    private const int HardMaxItems = 200;

    private static readonly string[] RootReadFields = { "AbsId", "Type", "DefaultSales", "DefaultPurchase" };
    private static readonly string[] RootWriteFields = { "DefaultSales", "DefaultPurchase" };

    private static readonly string[] KeyFieldFields =
        { "Description", "Priority", "KeyField1", "KeyField2", "KeyField3", "KeyField4", "KeyField5", "LegalText" };
    private static readonly string[] ValueFields = { "DispOrder", "Value1", "Value2", "Value3", "Value4", "Value5" };
    private static readonly string[] PeriodFields = { "EffectFrom", "EffectTo", "TaxCode" };
    private static readonly string[] ByUsageFields =
        { "UsageCode", "TaxCode", "FreightTaxCode", "Type", "PurchaseTaxCode" };
    private static readonly string[] DefaultWtFields = { "WTCode", "Type" };

    // ── leitura ───────────────────────────────────────────────────────────

    /// <summary>
    /// "O registro COM desta caixa tem o serviço?" — responde mesmo com a empresa errada na config,
    /// porque é registro do servidor DI API, não estado da sessão. Foi assim que o -132 da Casa foi
    /// fechado sem console na máquina do cliente.
    /// </summary>
    public static object Probe()
    {
        var result = new Dictionary<string, object?> { ["progId"] = ServiceProgId };

        Type? type;
        try { type = Type.GetTypeFromProgID(ServiceProgId, throwOnError: false); }
        catch (Exception ex) { result["registered"] = false; result["detail"] = ex.Message; return result; }

        if (type is null)
        {
            result["registered"] = false;
            result["detail"] = "ProgID ausente na visão COM deste processo (x86 lê Wow6432Node). " +
                               "Isso é registro do servidor DI API, não defeito do agente.";
            return result;
        }
        result["registered"] = true;

        object? service = null;
        try { service = Activator.CreateInstance(type); }
        catch (Exception ex) { result["instanced"] = false; result["detail"] = ex.Message; return result; }
        result["instanced"] = true;

        try
        {
            var list = Com.Invoke(service!, "GetTaxCodeDeterminationTCDList");
            result["listCount"] = list is null ? null : CountOf(list);
        }
        catch (Exception ex) { result["listError"] = ex.Message; }
        finally { SapError.Release(service); }

        return result;
    }

    public static object List(int maxItems)
    {
        var cap = Clamp(maxItems);
        using var scope = new ServiceScope();
        var list = Com.Invoke(scope.Service, "GetTaxCodeDeterminationTCDList");
        var total = CountOf(list);
        var n = Math.Min(total, cap);
        var ids = new List<object?>(n);
        for (var i = 0; i < n; i++)
        {
            var item = ItemAt(list, i);
            if (item is null) break;
            ids.Add(Com.ToPlain(Com.TryGet(item, "AbsId")));
        }
        return new Dictionary<string, object?>
        {
            ["count"] = total,
            ["returned"] = ids.Count,
            ["truncated"] = n < total,
            ["absIds"] = ids,
        };
    }

    public static object Get(object company, JsonElement p)
    {
        var absId = RequireAbsId(p);
        var deep = p.TryGetProperty("deep", out var d) && d.ValueKind == JsonValueKind.True;
        var cap = Clamp(p.TryGetProperty("maxItems", out var m) && m.TryGetInt32(out var mi) ? mi : DefaultMaxItems);

        using var scope = new ServiceScope();
        var tcd = LoadTcd(scope.Service, absId);
        try
        {
            var root = new Dictionary<string, object?>();
            foreach (var f in RootReadFields) root[f] = Com.ToPlain(Com.TryGet(tcd, f));

            root["keyFields"] = Dump(SafeGet(tcd, "KeyFields"), KeyFieldFields, cap);
            root["values"] = Dump(SafeGet(tcd, "Values"), ValueFields, cap, deep ? (item, row) =>
            {
                row["periods"] = Dump(SafeGet(item, "Periods"), PeriodFields, cap, deep ? (period, prow) =>
                    prow["byUsages"] = Dump(SafeGet(period, "ByUsages"), ByUsageFields, cap) : null);
                row["defaultWTs"] = Dump(SafeGet(item, "DefaultWTs"), DefaultWtFields, cap);
            } : null);
            return root;
        }
        finally { SapError.Release(tcd); }
    }

    // ── escrita ───────────────────────────────────────────────────────────

    public static object Update(object company, JsonElement p)
    {
        var absId = RequireAbsId(p);
        var touched = new List<TcdTouch>();

        using var scope = new ServiceScope();
        var tcd = LoadTcd(scope.Service, absId);
        try
        {
            if (p.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                ApplyFields(tcd, data, RootWriteFields, touched, "root", -1, -1, "raiz");

            ApplyChildren(tcd, p, "values", ValueFields, "Values", touched, null);
            ApplyChildren(tcd, p, "periods", PeriodFields, "Periods", touched, "values");
            ApplyChildren(tcd, p, "byUsages", ByUsageFields, "ByUsages", touched, "periods");
            ApplyChildren(tcd, p, "defaultWTs", DefaultWtFields, "DefaultWTs", touched, "values");

            if (touched.Count == 0)
                throw new DiApiException(0, "tcd.update sem nada para gravar — mande \"data\" (raiz: DefaultSales, " +
                    "DefaultPurchase) e/ou \"values\"/\"periods\"/\"byUsages\"/\"defaultWTs\" com itens indexados.");

            var path = CallUpdate(company, scope.Service, tcd);
            return new Dictionary<string, object?>
            {
                ["updated"] = true,
                ["absId"] = absId,
                ["updatePath"] = path,
                ["fieldsTouched"] = touched.Count,
                ["verification"] = VerifyTcd(scope.Service, absId, touched),
            };
        }
        finally { SapError.Release(tcd); }
    }

    // O metadado do SDK documenta UpdateTaxCodeDeterminationTCD no serviço; o objeto também pode ter
    // Update(). Qual dos dois o 9.2 PL18 aceita é medição, não suposição — tentamos o objeto e, se o
    // membro não existe, caímos no serviço. Devolver qual caminho funcionou é parte do dado.
    private static string CallUpdate(object company, object service, object tcd)
    {
        try
        {
            CheckUpdate(company, Com.Invoke(tcd, "Update"));
            return "object.Update()";
        }
        catch (DiApiException ex) when (Com.IsMemberAbsent(ex.Code))
        {
            CheckUpdate(company, Com.Invoke(service, "UpdateTaxCodeDeterminationTCD", tcd));
            return "service.UpdateTaxCodeDeterminationTCD()";
        }
    }

    private static object LoadTcd(object service, int absId)
    {
        var ps = Com.Create(ParamsProgId);
        try
        {
            Com.Set(ps, "AbsId", absId);
            return Com.Invoke(service, "GetTaxCodeDeterminationTCD", ps)
                   ?? throw new DiApiException(0,
                       $"GetTaxCodeDeterminationTCD devolveu null para AbsId={absId} — o serviço existe mas não acha essa regra.");
        }
        finally { SapError.Release(ps); }
    }

    private readonly struct ServiceScope : IDisposable
    {
        public object Service { get; }
        public ServiceScope() => Service = Com.Create(ServiceProgId);
        public void Dispose() => SapError.Release(Service);
    }

    private sealed record TcdTouch(string Node, int ValueIndex, int PeriodIndex, int Index,
        List<(string Field, string Requested)> Fields);

    private static void ApplyFields(object target, JsonElement data, string[] allowed,
        List<TcdTouch> touched, string node, int valueIndex, int periodIndex, string label)
    {
        var fields = new List<(string, string)>();
        foreach (var prop in data.EnumerateObject())
        {
            if (!allowed.Contains(prop.Name, StringComparer.OrdinalIgnoreCase))
                throw new DiApiException(0, $"Campo '{prop.Name}' não é gravável em {label} — " +
                    $"aceitos: {string.Join(", ", allowed)}. Nada foi enviado ao SAP.");
            Com.Set(target, prop.Name, DiApiExecutor.ToComValue(prop.Value));
            fields.Add((prop.Name, Literal(prop.Value)));
        }
        if (fields.Count > 0) touched.Add(new TcdTouch(node, valueIndex, periodIndex, -1, fields));
    }

    // Itens são endereçados por índice dentro da coleção-pai: o SAP não dá chave estável para uma linha
    // de TCD2/TCD3/TCD5, então "index" é o que existe — e é o mesmo índice que a leitura devolve.
    // Cada array sabe de onde desce: values sai da raiz; periods de um value; byUsages de um period;
    // defaultWTs de um value.
    private static void ApplyChildren(object root, JsonElement p, string arrayName, string[] allowed,
        string collectionName, List<TcdTouch> touched, string? parentArray)
    {
        if (!p.TryGetProperty(arrayName, out var arr) || arr.ValueKind != JsonValueKind.Array) return;

        foreach (var item in arr.EnumerateArray())
        {
            var index = IntOf(item, "index", -1);
            var valueIndex = IntOf(item, "valueIndex", -1);
            var periodIndex = IntOf(item, "periodIndex", -1);

            object parent;
            switch (arrayName)
            {
                case "values":
                    parent = root;
                    break;
                case "periods":
                    parent = ValueAt(root, valueIndex, arrayName);
                    break;
                case "defaultWTs":
                    parent = ValueAt(root, valueIndex, arrayName);
                    break;
                default: // byUsages
                    parent = PeriodAt(root, valueIndex, periodIndex, arrayName);
                    break;
            }

            var collection = SafeGet(parent, collectionName);
            if (collection is null)
                throw new DiApiException(0, $"Coleção '{collectionName}' não existe neste registro — nada foi enviado ao SAP.");

            var total = CountOf(collection);
            if (index < 0 || index >= total)
                throw new DiApiException(0, $"{arrayName}: index {index} fora da coleção '{collectionName}' " +
                    $"(tem {total} itens). Nada foi enviado ao SAP.");

            var target = ItemAt(collection, index)
                         ?? throw new DiApiException(0, $"{arrayName}: não consegui abrir o item {index} de '{collectionName}'.");

            var fields = new List<(string, string)>();
            foreach (var prop in item.EnumerateObject())
            {
                if (prop.Name is "index" or "valueIndex" or "periodIndex") continue;
                if (!allowed.Contains(prop.Name, StringComparer.OrdinalIgnoreCase))
                    throw new DiApiException(0, $"Campo '{prop.Name}' não é gravável em {arrayName} — " +
                        $"aceitos: {string.Join(", ", allowed)}. Nada foi enviado ao SAP.");
                Com.Set(target, prop.Name, DiApiExecutor.ToComValue(prop.Value));
                fields.Add((prop.Name, Literal(prop.Value)));
            }
            if (fields.Count > 0) touched.Add(new TcdTouch(arrayName, valueIndex, periodIndex, index, fields));
        }
    }

    private static object ValueAt(object root, int valueIndex, string arrayName)
    {
        if (valueIndex < 0)
            throw new DiApiException(0, $"{arrayName}: item sem \"valueIndex\" — sem o índice do value não dá para " +
                "saber em qual regra gravar. Nada foi enviado ao SAP.");
        var value = ItemAt(SafeGet(root, "Values"), valueIndex)
                    ?? throw new DiApiException(0, $"{arrayName}: valueIndex {valueIndex} não existe em Values.");
        return value;
    }

    private static object PeriodAt(object root, int valueIndex, int periodIndex, string arrayName)
    {
        var value = ValueAt(root, valueIndex, arrayName);
        if (periodIndex < 0)
            throw new DiApiException(0, $"{arrayName}: item sem \"periodIndex\" — sem o índice do período não dá " +
                "para saber em qual utilização gravar. Nada foi enviado ao SAP.");
        return ItemAt(SafeGet(value, "Periods"), periodIndex)
               ?? throw new DiApiException(0, $"{arrayName}: periodIndex {periodIndex} não existe em Periods do value {valueIndex}.");
    }

    // Update() devolvendo 0 diz que o ERP aceitou a chamada, não o que ele guardou. Reler pelo serviço é
    // o que separa "gravou" de "disse que gravou" — é exatamente a distinção que faltou no
    // object.update com lines (Renan, 18/12).
    private static Dictionary<string, object?> VerifyTcd(object service, int absId, List<TcdTouch> touched)
    {
        var mismatches = new List<Dictionary<string, object?>>();
        string? reason = null;
        try
        {
            var fresh = LoadTcd(service, absId);
            try
            {
                foreach (var t in touched)
                {
                    object? node = FindNode(fresh, t);
                    if (node is null) { mismatches.Add(Miss(t, "(nó não encontrado na relida)")); continue; }
                    foreach (var (field, requested) in t.Fields)
                    {
                        var actual = Com.ToPlain(Com.TryGet(node, field));
                        if (!SameValue(requested, actual)) mismatches.Add(Miss(t, field, requested, actual));
                    }
                }
            }
            finally { SapError.Release(fresh); }
        }
        catch (Exception ex) { reason = $"ERP aceitou o Update mas a leitura de volta falhou: {ex.Message}"; }

        return new Dictionary<string, object?>
        {
            ["verified"] = reason is null && mismatches.Count == 0,
            ["reason"] = reason,
            ["mismatches"] = mismatches,
        };
    }

    private static object? FindNode(object root, TcdTouch t) => t.Node switch
    {
        "root" => root,
        "values" => ItemAt(SafeGet(root, "Values"), t.Index),
        "periods" => ItemAt(SafeGet(ValueAt(root, t.ValueIndex, t.Node), "Periods"), t.Index),
        "defaultWTs" => ItemAt(SafeGet(ValueAt(root, t.ValueIndex, t.Node), "DefaultWTs"), t.Index),
        "byUsages" => ItemAt(SafeGet(PeriodAt(root, t.ValueIndex, t.PeriodIndex, t.Node), "ByUsages"), t.Index),
        _ => null,
    };

    private static Dictionary<string, object?> Miss(TcdTouch t, string field,
        string? requested = null, object? actual = null) => new()
    {
        ["node"] = t.Node, ["valueIndex"] = t.ValueIndex, ["periodIndex"] = t.PeriodIndex, ["index"] = t.Index,
        ["field"] = field, ["requested"] = requested, ["readBack"] = Com.ToPlain(actual),
    };

    // ── apoio ─────────────────────────────────────────────────────────────

    private static Dictionary<string, object?> Dump(object? collection, string[] fields, int cap,
        Action<object, Dictionary<string, object?>>? enrich = null)
    {
        var total = CountOf(collection);
        var n = Math.Min(total, cap);
        var rows = new List<Dictionary<string, object?>>(n);
        for (var i = 0; i < n; i++)
        {
            var item = ItemAt(collection, i);
            if (item is null) break;
            var row = new Dictionary<string, object?> { ["index"] = i };
            foreach (var f in fields) row[f] = Com.ToPlain(Com.TryGet(item, f));
            enrich?.Invoke(item, row);
            rows.Add(row);
        }
        return new Dictionary<string, object?>
        {
            ["count"] = total,
            ["returned"] = rows.Count,
            ["truncated"] = n < total,
            ["rows"] = rows,
        };
    }

    private static object? ItemAt(object? collection, int index)
    {
        if (collection is null) return null;
        try { return Com.Invoke(collection, "Item", index); }
        catch (DiApiException ex) when (Com.IsMemberAbsent(ex.Code))
        {
            return Com.TryGet(collection, "Item", index); // Item como propriedade parametrizada
        }
    }

    private static object? SafeGet(object? target, string name)
    {
        if (target is null) return null;
        try { return Com.TryGet(target, name); }
        catch (DiApiException ex) when (Com.IsMemberAbsent(ex.Code)) { return null; }
    }

    private static int CountOf(object? collection)
    {
        if (collection is null) return 0;
        try { return Convert.ToInt32(Com.Get(collection, "Count"), CultureInfo.InvariantCulture); }
        catch { return 0; }
    }

    private static int IntOf(JsonElement e, string name, int fallback) =>
        e.TryGetProperty(name, out var el) && el.TryGetInt32(out var v) ? v : fallback;

    private static string Literal(JsonElement v) =>
        v.ValueKind == JsonValueKind.String ? v.GetString()! : v.GetRawText();

    private static bool SameValue(string requested, object? actual)
    {
        var a = (actual?.ToString() ?? "").Trim();
        var r = requested.Trim();
        if (string.Equals(a, r, StringComparison.Ordinal)) return true;
        return decimal.TryParse(a, NumberStyles.Any, CultureInfo.InvariantCulture, out var na)
            && decimal.TryParse(r, NumberStyles.Any, CultureInfo.InvariantCulture, out var nr)
            && na == nr;
    }

    private static void CheckUpdate(object company, object? ret)
    {
        var code = ret is null ? 0 : Convert.ToInt32(ret, CultureInfo.InvariantCulture);
        if (code != 0)
        {
            var (c, msg) = SapError.Read(company, code);
            throw new DiApiException(c, $"Update devolveu {code}: {msg}");
        }
    }

    private static int Clamp(int requested) =>
        requested <= 0 ? DefaultMaxItems : Math.Min(requested, HardMaxItems);

    private static int RequireAbsId(JsonElement p)
    {
        if (!p.TryGetProperty("absId", out var el) || !el.TryGetInt32(out var id))
            throw new DiApiException(0, "tcd exige \"absId\" (inteiro) — é a chave de TCD1. " +
                "Sem ele não há como distinguir \"alterar esta regra\" de \"alterar a primeira da lista\".");
        return id;
    }
}