using System.Text.RegularExpressions;

namespace Rnv.McpAgent;

// P0-2a (revisão M11) — o token de registro do hub vive na query string da URL
// (`/hubs/agents?token=...`, AgentWorker.cs:70). Logado cru, ele cai no stdout do serviço Windows
// (redirect do instalador) e, a partir do P0-2, no EventLog — durável e legível na máquina do
// cliente, que é o aviso do roadmap: a redação tem que entrar no mesmo build ou antes.
//
// Redundante em camadas:
//   * `Url` redige query string e userinfo de URLs;
//   * `Text` varre `chave=valor` de segredo em texto livre (mensagem de exceção, corpo de erro);
//   * `HasSecret` decide quando o texto original não pode ir para o log.
// Regex falhando, o texto passa como veio — o custo de um falso negativo é uma linha de log a mais
// com o valor; por isso as duas expressões são largas e ancoradas em "=" e em separadores reais.
//
// Limite honesto: só os log sites que controlamos passam por aqui. Se o próprio framework registrar
// a URL de conexão numa categoria dele (Microsoft.AspNetCore.SignalR.Client), o texto não é nosso.
public static class LogSafe
{
    private const string Mask = "***";

    // Qualquer chave que termine ou contenha token / pwd / password / secret / api key.
    // Delimitadores aceitos antes da chave: início, ?, & ou ;. Valor para em &, ;, espaço, CR/LF,
    // aspas ou fim de string.
    private static readonly Regex SecretParam = new(
        "(?<=^|[?&;])((?<k>[A-Za-z0-9_]*(?:token|pwd|password|passwd|secret|apikey|api_key)[A-Za-z0-9_]*)=(?<v>[^&;\\s\"']+))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // user:password@host em URL (userinfo) — o password nunca vai para log.
    private static readonly Regex UserInfo = new(
        "(?<scheme>[a-zA-Z][a-zA-Z0-9+.-]*://)(?<user>[^/:@\\s]+):(?<pw>[^/@\\s]+)@",
        RegexOptions.Compiled);

    public static string Url(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        var result = SecretParam.Replace(url, m => $"{m.Groups["k"].Value}={Mask}");
        result = UserInfo.Replace(result, m => $"{m.Groups["scheme"].Value}{m.Groups["user"].Value}:{Mask}@");
        return result;
    }

    public static string Text(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return SecretParam.Replace(text, m => $"{m.Groups["k"].Value}={Mask}");
    }

    public static bool HasSecret(string? text) =>
        !string.IsNullOrEmpty(text) && (SecretParam.IsMatch(text) || UserInfo.IsMatch(text));
}
