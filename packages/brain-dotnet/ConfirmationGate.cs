using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol;

namespace Rnv.McpBrain;

// P0-9 (revisão B1) — a trava de confirmação.
//
// Antes disto, as ferramentas de escrita testavam `confirm == "NO"` (comparação ordinal) e CAÍAM na
// execução para qualquer outro valor: "", "no", "Yes", "preview", nulo por omissão. Ou seja,
// "nada é gravado sem prévia e confirmação" era falso. A trava agora:
//   * aceita exatamente "NO" ou "YES" e recusa o resto como erro de tool (isError=true);
//   * em "NO" emite um previewToken vinculado a (tenant, schema, tool, sentenças, parâmetros);
//   * em "YES" exige esse token: mesmo vínculo, não expirado, nunca usado.
// O vínculo é o ponto: um cliente não consegue preparar uma operação e executar outra, e um token
// capturado não executa duas vezes. A validação lê o vínculo antes de consumir o token, então uma
// tentativa errada não invalida a prévia legítima que ainda falta executar.
//
// Limites honestos (registrados no roadmap §2.3 item 4 e §6.4): o store é em memória do processo —
// um redeploy invalida prévias em aberto (direção segura: obriga nova prévia) e o servidor roda como
// instância única. Nada aqui substitui transação nem before-image persistido (P1-1).
public static class ConfirmationGate
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(15);

    // Varredura barata: acima disto, descarta expirados antes de emitir.
    private const int PruneThreshold = 4096;

    private sealed record Entry(string Binding, DateTime ExpiresUtc);

    private static readonly ConcurrentDictionary<string, Entry> Issued = new();

    public static bool IsPreview(string? confirm) => confirm == "NO";
    public static bool IsExecute(string? confirm) => confirm == "YES";

    // Chamada no topo de cada ferramenta de escrita, antes de qualquer round-trip no banco: um valor
    // que não é "NO" nem "YES" nunca chega à execução, e "YES" sem token não faz nem a leitura de
    // sequencial (NextId) que a construção do SQL exige.
    public static void Enter(string? confirm, string? previewToken, string tool, string? tenantId)
    {
        RequireKnownValue(confirm);
        if (!IsExecute(confirm) || !string.IsNullOrWhiteSpace(previewToken)) return;
        throw Refusal(
            "confirm=\"YES\" exige o previewToken devolvido pela prévia desta mesma chamada. Rode " +
            $"confirm=\"NO\" primeiro e repita com confirm=\"YES\" + previewToken. Ferramenta \"{tool}\", " +
            $"tenant \"{tenantId ?? "(não informado)"}\". Nenhuma operação foi enviada ao SAP.");
    }

    // Recusa chamada no topo de cada ferramenta de escrita, antes de qualquer round-trip no banco.
    public static void RequireKnownValue(string? confirm)
    {
        if (IsPreview(confirm) || IsExecute(confirm)) return;
        throw Refusal(
            "o parâmetro \"confirm\" deve ser exatamente \"NO\" (prévia, não grava nada) ou " +
            "\"YES\" (executa, exige previewToken da prévia). Recebido: " + Show(confirm) + ". " +
            "Nenhuma operação foi enviada ao SAP.");
    }

    // Usado quando confirm="YES" chega sem token: a mensagem diz o caminho certo.
    public static void RequirePreviewToken(string? previewToken, string tenantId, string? schema,
        string tool, IReadOnlyList<string> sqls, IReadOnlyList<IReadOnlyList<object?>> parameters)
    {
        if (string.IsNullOrWhiteSpace(previewToken))
            throw Refusal(
                "confirm=\"YES\" exige o previewToken devolvido pela prévia. Rode primeiro " +
                $"confirm=\"NO\" e repita confirm=\"YES\" com o token retornado, mantendo os mesmos " +
                $"parâmetros. Nenhuma operação foi enviada ao SAP para \"{tool}\" no tenant \"{tenantId}\".");

        if (Issued.Count > PruneThreshold) Prune();

        // Lê antes de consumir: uma tentativa com vínculo errado (tenant, ferramenta, SQL ou
        // parâmetros diferentes da prévia) é recusada sem destruir a prévia legítima que ainda pode
        // ser executada. O consumo efetivo acontece só depois de tudo validado.
        if (!Issued.TryGetValue(previewToken, out var entry))
            throw Refusal(
                "previewToken inválido: desconhecido, já utilizado ou expirado (validade de " +
                $"{(int)Ttl.TotalMinutes} minutos, uso único). Faça uma nova prévia com confirm=\"NO\". " +
                "Um redeploy do servidor também invalida tokens em aberto. " +
                "Nenhuma operação foi enviada ao SAP.");

        if (entry.ExpiresUtc < DateTime.UtcNow)
        {
            Issued.TryRemove(previewToken, out _);
            throw Refusal(
                $"previewToken expirado (validade de {(int)Ttl.TotalMinutes} minutos). " +
                "Faça uma nova prévia com confirm=\"NO\". Nenhuma operação foi enviada ao SAP.");
        }

        var binding = Bind(tenantId, schema, tool, sqls, parameters);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(entry.Binding), Encoding.ASCII.GetBytes(binding)))
            throw Refusal(
                "previewToken não corresponde a esta operação: tenant, schema, ferramenta, SQL ou " +
                "parâmetros mudaram desde a prévia. Refazendo a prévia com confirm=\"NO\". " +
                "Nenhuma operação foi enviada ao SAP.");

        // Uso único: se outro pedido resgatou o mesmo token entre a leitura e aqui, este falha.
        if (!Issued.TryRemove(previewToken, out _))
            throw Refusal(
                "previewToken já foi utilizado (uso único). Faça uma nova prévia com confirm=\"NO\". " +
                "Nenhuma operação foi enviada ao SAP.");
    }

    // Atalho para as ferramentas de sentença única (determination, rate, default rate, sl_write).
    public static void RequirePreviewToken(string? previewToken, string tenantId, string? schema,
        string tool, string sql, IReadOnlyList<object?> parameters) =>
        RequirePreviewToken(previewToken, tenantId, schema, tool, new[] { sql },
            new IReadOnlyList<object?>[] { parameters });

    // Emite o token na prévia. Retorna o token; o fingerprint vai para o log de auditoria.
    public static string Issue(string tenantId, string? schema, string tool,
        IReadOnlyList<string> sqls, IReadOnlyList<IReadOnlyList<object?>> parameters)
    {
        var binding = Bind(tenantId, schema, tool, sqls, parameters);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Issued[token] = new Entry(binding, DateTime.UtcNow.Add(Ttl));
        return token;
    }

    public static string Issue(string tenantId, string? schema, string tool, string sql,
        IReadOnlyList<object?> parameters) =>
        Issue(tenantId, schema, tool, new[] { sql }, new IReadOnlyList<object?>[] { parameters });

    // O log guarda um resumo, nunca o token: quem lê a auditoria consegue correlacionar a prévia com
    // a execução sem poder reproduzir a chamada.
    public static string Fingerprint(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
    }

    public static string PreviewInstruction(string token) =>
        $"\n\npreviewToken: {token}\n" +
        $"Para executar, reenvie a MESMA chamada com confirm=\"YES\" e previewToken={token} " +
        $"(uso único, validade {(int)Ttl.TotalMinutes} min). Qualquer diferença de parâmetro ou de SQL invalida o token.";

    private static string Bind(string tenantId, string? schema, string tool,
        IReadOnlyList<string> sqls, IReadOnlyList<IReadOnlyList<object?>> parameters)
    {
        var sb = new StringBuilder();
        sb.Append("v1\n").Append(tenantId).Append('\n').Append(schema ?? "").Append('\n').Append(tool).Append('\n');
        for (var i = 0; i < sqls.Count; i++)
        {
            sb.Append(i + 1).Append('|').Append(sqls[i]).Append('|')
              .Append(i < parameters.Count ? System.Text.Json.JsonSerializer.Serialize(parameters[i]) : "[]")
              .Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    private static void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in Issued)
            if (kv.Value.ExpiresUtc < now) Issued.TryRemove(kv.Key, out _);
    }

    private static string Show(string? value) => value is null
        ? "nulo (parâmetro omitido)"
        : value.Length == 0 ? "string vazia" : $"\"{(value.Length > 24 ? value[..24] + "…" : value)}\"";

    // McpException thrown from a tool method becomes a CallToolResult with isError=true and this
    // message as content (SDK 2.4.1, docs de CallToolResult / McpServerToolAttribute).
    private static McpException Refusal(string reason) =>
        new($"Gravação recusada — {reason} Esta recusa é intencional: a ferramenta não aceita valor aproximado de \"confirm\".");
}
