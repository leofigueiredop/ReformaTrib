// Late-binding COM (IDispatch) para o SAPbobsCOM — sem assembly de interop da SAP em build ou runtime.
// Portado de /Users/leofigueiredo/DynamikOS/b1-connector/agent/Sap/Com.cs (SOMENTE LEITURA — outro
// produto). Mesma técnica já levada a campo nessa família de clientes; o que muda aqui é o runtime
// (net8.0) e o fato de viver dentro do agente do MCP.
//
// Por que late binding: o SAPbobsCOM é COM in-proc e a superfície do objeto muda com a versão
// registrada na caixa. Um interop fixo quebraria o build por cliente; InvokeMember sobre IDispatch
// responde "membro não existe" em runtime, que é informação (ver Com.TrySet).
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Rnv.McpAgent.DiApi;

internal sealed class DiApiException : Exception
{
    public int Code { get; }

    public DiApiException(int code, string message) : base(message) => Code = code;
}

[SupportedOSPlatform("windows")]
internal static class Com
{
    private const BindingFlags GetFlags = BindingFlags.GetProperty | BindingFlags.IgnoreCase;
    private const BindingFlags SetFlags = BindingFlags.SetProperty | BindingFlags.IgnoreCase;
    private const BindingFlags CallFlags = BindingFlags.InvokeMethod | BindingFlags.IgnoreCase;

    public const int DispUnknownName = unchecked((int)0x80020006);
    public const int DispMemberNotFound = unchecked((int)0x80020003);

    /// <summary>
    /// O ponto exato onde o bitness decide: Type.GetTypeFromProgID resolve HKCR **na visão do próprio
    /// processo** (64-bit x Wow6432Node). DI API instalada como client 32-bit ⇒ só processo 32-bit
    /// enxerga o CLSID; do outro lado vem 0x80040154, que é registro, não defeito do .NET.
    /// </summary>
    public static object Create(string progId)
    {
        var type = Type.GetTypeFromProgID(progId, throwOnError: true)
            ?? throw new DiApiException(0, $"COM '{progId}' não registrado nesta máquina " +
                "(DI API instalado? bitness do processo confere com o DI API? Ver packages/di-probe).");
        return Activator.CreateInstance(type)
            ?? throw new DiApiException(0, $"Falha ao instanciar COM '{progId}'.");
    }

    public static object? Get(object target, string name, params object[] args)
        => Dispatch(target, name, GetFlags, args, null);

    public static void Set(object target, string name, object? value)
        => Dispatch(target, name, SetFlags, new[] { value }, null);

    public static object? Invoke(object target, string name, params object?[] args)
        => Dispatch(target, name, CallFlags, args, null);

    /// <summary>Invoca com parâmetros by-ref (ex.: Company.GetLastError(ref code, ref msg)).</summary>
    public static void InvokeByRef(object target, string name, object?[] args)
        => Dispatch(target, name, CallFlags, args, Mods(args));

    private static ParameterModifier[] Mods(object?[] args)
    {
        var mod = new ParameterModifier(args.Length);
        for (var i = 0; i < args.Length; i++) mod[i] = true;
        return new[] { mod };
    }

    public static bool IsMemberAbsent(int hresult)
        => hresult == DispUnknownName || hresult == DispMemberNotFound;

    /// <summary>
    /// Grava e diz se o membro existe NESTE registro do DI API. Antes do Connect a superfície muda com
    /// a versão instalada: membro ausente é informação, não motivo para abortar.
    /// </summary>
    public static bool TrySet(object target, string name, object? value)
    {
        try { Set(target, name, value); return true; }
        catch (DiApiException ex) when (IsMemberAbsent(ex.Code)) { return false; }
    }

    public static object? TryGet(object target, string name, params object[] args)
    {
        try { return Get(target, name, args); }
        catch (DiApiException ex) when (IsMemberAbsent(ex.Code)) { return null; }
    }

    public static string Describe(object target)
    {
        var type = target.GetType();
        return type.Name == "__ComObject" ? "SAPbobsCOM (late-binding)" : type.Name;
    }

    /// <summary>
    /// Reempacota membro ausente com o nome do membro e desembrulha TargetInvocationException, que é
    /// como o COM entrega o erro real pelo late binding. A tentativa com escopo explícito passa pelo
    /// MESMO tratamento: exceção de um catch não é vista pelos catchs seguintes do try original.
    /// </summary>
    private static object? Dispatch(object target, string name, BindingFlags flags, object?[] args, ParameterModifier[]? mods)
    {
        try
        {
            return Invoke(target, name, flags, args, mods);
        }
        catch (MissingMethodException)
        {
            // objects gerenciados (dobres de teste) não ligam com InvokeMethod/GetProperty/SetProperty|
            // IgnoreCase sozinho — o binder exige o escopo explícito. COM real (__ComObject) nunca
            // chega aqui: nome desconhecido volta como COMException 0x80020003/0x80020006.
            // A segunda tentativa passa pelo MESMO tratamento: um MissingMethodException cru aqui
            // escaparia de TrySet/TryGet, que só capturam DiApiException.
            try { return Invoke(target, name, flags | BindingFlags.Public | BindingFlags.Instance, args, mods); }
            catch (MissingMethodException)
            {
                throw new DiApiException(DispMemberNotFound,
                    $"{name} não existe no objeto {Describe(target)} (HRESULT 0x{DispMemberNotFound:X8}).");
            }
        }
    }

    private static object? Invoke(object target, string name, BindingFlags flags, object?[] args, ParameterModifier[]? mods)
    {
        try
        {
            return target.GetType().InvokeMember(name, flags, null, target, args, mods, CultureInfo.InvariantCulture, null);
        }
        catch (COMException ex) when (IsMemberAbsent(ex.HResult))
        {
            throw new DiApiException(ex.HResult, $"{name} não existe no objeto {Describe(target)} (HRESULT 0x{ex.HResult:X8}).");
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            var inner = ex.InnerException;
            var code = inner is COMException com ? com.HResult : unchecked((int)0x80131604);
            if (IsMemberAbsent(code))
                throw new DiApiException(code, $"{name} não existe no objeto {Describe(target)} (HRESULT 0x{code:X8}).");
            throw new DiApiException(code,
                $"{name} no objeto {Describe(target)}: {inner.Message}"
                + (inner is COMException ? $" (HRESULT 0x{code:X8})." : "."));
        }
    }

    /// <summary>
    /// Converte o que o COM devolve em valor serializável para JSON. Sem isso, um DateTime do Recordset
    /// vira objeto COM no caminho do SignalR e o payload sai inútil (ou estoura). Decimal fica intacto:
    /// é o tipo de valor monetário/tributário do SAP.
    /// </summary>
    public static object? ToPlain(object? value)
    {
        // __ComObject que não casou com um dos tipos escalares abaixo é objeto/coleção de negócio —
        // não é valor. Mandá-lo adiante serializaria nada ou um lixo; devolve-se null e o chamador
        // pede o campo certo.
        if (value?.GetType().Name == "__ComObject") return null;

        switch (value)
        {
            case null:
            case DBNull:
                return null;
            case DateTime dt:
                return dt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            case decimal:
            case string:
            case bool:
                return value;
            case double db:
                return double.IsNaN(db) || double.IsInfinity(db) ? null : db;
            case float f:
                return (double)f;
            case byte:
            case short:
            case int:
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            case long:
                return value;
            case Guid g:
                return g.ToString();
            default:
                return value is IConvertible
                    ? Convert.ToString(value, CultureInfo.InvariantCulture)
                    : value.ToString();
        }
    }
}
