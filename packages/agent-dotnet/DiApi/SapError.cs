using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Rnv.McpAgent.DiApi;

/// <summary>
/// Le o erro do SAP por qualquer caminho que ESTE registro aceite. Portado de
/// DynamikOS/b1-connector/agent/Sap/SapError.cs (SOMENTE LEITURA).
///
/// Por que três caminhos: no 9.2 medido em campo (15/12) o `GetLastError` by-ref tomba em
/// DISP_E_TYPEMISMATCH em alguns registros e a mensagem real do SAP morria ali — restava o código
/// seco. A ordem é a que funciona: texto primeiro, by-ref depois, propriedade por último.
/// Nunca deixa a falha de leitura do erro virar o fato: o código do Connect é o que aconteceu.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class SapError
{
    public static (int code, string msg) Read(object company, int fallbackCode)
    {
        try
        {
            var desc = Convert.ToString(Com.Invoke(company, "GetLastErrorDescription"));
            if (!string.IsNullOrWhiteSpace(desc))
            {
                var onlyCode = fallbackCode;
                try { onlyCode = Convert.ToInt32(Com.Invoke(company, "GetLastErrorCode")); }
                catch { /* o texto já é o que interessa */ }
                return (onlyCode, desc.Trim());
            }
        }
        catch { /* membro ausente neste registro — segue */ }

        foreach (var seed in new[] { new object?[] { 0L, "" }, new object?[] { 0, "" } })
        {
            try
            {
                Com.InvokeByRef(company, "GetLastError", seed);
                var code = seed[0] == null ? fallbackCode : Convert.ToInt32(seed[0]);
                var msg = Convert.ToString(seed[1]);
                return (code, string.IsNullOrWhiteSpace(msg) ? $"(DI API devolveu código {code} sem texto)" : msg.Trim());
            }
            catch { /* tenta a próxima assinatura */ }
        }

        foreach (var name in new[] { "LastErrMsg", "GetLastErrorMessage" })
        {
            try
            {
                var value = Convert.ToString(Com.Get(company, name));
                if (!string.IsNullOrWhiteSpace(value)) return (fallbackCode, value.Trim());
            }
            catch { /* membro ausente neste registro — segue */ }
        }

        return (fallbackCode, "(sem mensagem da DI API: GetLastErrorDescription, GetLastError e LastErrMsg não responderam)");
    }

    /// <summary>Libera o objeto mesmo quando o call de erro falhou. Disconnect só no Company.</summary>
    public static void Release(object? target, bool disconnect = false)
    {
        if (target == null) return;
        if (disconnect) { try { Com.Invoke(target, "Disconnect"); } catch { /* melhor esforço */ } }
        try { Marshal.FinalReleaseComObject(target); } catch { /* melhor esforço */ }
    }
}
