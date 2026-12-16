using Microsoft.AspNetCore.SignalR;
using ModelContextProtocol;

namespace Rnv.McpBrain;

// Dispatches work to a connected agent and awaits the typed result (replaces the Node pending-map).
public sealed class AgentRelay
{
    private readonly IHubContext<AgentHub> _hub;
    private readonly AgentRegistry _registry;
    // Must exceed the slowest legitimate batch read/mutate on the client link; the MCP request
    // deadline (Adília side) is ~75s, so keep the agent-call budget just under it.
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(70);

    public AgentRelay(IHubContext<AgentHub> hub, AgentRegistry registry)
    {
        _hub = hub;
        _registry = registry;
    }

    private ISingleClientProxy Target(string? tenantId)
    {
        var pinned = TenantContext.Current;
        if (!string.IsNullOrEmpty(pinned) && !string.IsNullOrEmpty(tenantId)
            && !string.Equals(pinned, tenantId, StringComparison.OrdinalIgnoreCase))
            // McpException e nao McpBrainException: isso e recusa de seguranca, tem de chegar ao cliente como
            // isError=true. Como McpException nao deriva de McpBrainException, os catches de falha de
            // conectividade/banco das tools continuam tratando só o que tratavam antes.
            throw new McpException($"Esta rota esta fixada no tenant \"{pinned}\"; o argumento tenantId=\"{tenantId}\" foi recusado.");

        var agent = _registry.Resolve(tenantId)
            ?? throw new McpBrainException($"Nenhum agent conectado{(string.IsNullOrEmpty(tenantId) ? "" : $" para tenant \"{tenantId}\"")}");
        return _hub.Clients.Client(agent.ConnectionId);
    }

    public async Task<IReadOnlyList<Dictionary<string, object?>>> QueryAsync(string? tenantId, string sql, IReadOnlyList<object?>? ps, CancellationToken ct, int? maxRows = null)
    {
        var res = await Invoke<QueryResult>(tenantId, "RunQuery", new QueryRequest(sql, ps, maxRows), ct);
        if (!string.IsNullOrEmpty(res.Error)) throw new McpBrainException(res.Error);
        return res.Rows ?? Array.Empty<Dictionary<string, object?>>();
    }

    public async Task<int> MutateAsync(string? tenantId, string sql, IReadOnlyList<object?>? ps, CancellationToken ct)
    {
        var res = await Invoke<MutateResult>(tenantId, "RunMutate", new MutateRequest(sql, ps), ct);
        if (!string.IsNullOrEmpty(res.Error)) throw new McpBrainException(res.Error);
        return res.RowsAffected ?? 0;
    }

    // Lote atômico: o agent executa as N statements numa transação só. O texto do erro carrega se
    // alguma coisa ficou gravada — "desfeito por completo" vs "nenhuma foi executada" — porque é
    // isso que o consultor precisa saber antes de pensar em limpeza manual.
    public async Task<(int[] Rows, bool RolledBack)> MutateBatchAsync(string? tenantId,
        IReadOnlyList<(string Sql, IReadOnlyList<object?> Ps)> statements, CancellationToken ct)
    {
        var req = new MutateBatchRequest(
            statements.Select(s => new MutateStatement(s.Sql, s.Ps)).ToList());
        var res = await Invoke<MutateBatchResult>(tenantId, "RunMutateBatch", req, ct);
        if (!string.IsNullOrEmpty(res.Error))
            throw new McpBrainException(res.RolledBack
                ? $"{res.Error} — o lote foi desfeito por completo: nenhuma das {statements.Count} statements ficou gravada."
                : $"{res.Error} — nenhuma das {statements.Count} statements foi executada.");
        return (res.RowsAffected?.ToArray() ?? Array.Empty<int>(), res.RolledBack);
    }

    public async Task<SlRelayResult> RelayAsync(string? tenantId, SlRelayRequest req, CancellationToken ct)
    {
        var res = await Invoke<SlRelayResult>(tenantId, "RunSlRelay", req, ct);
        if (!string.IsNullOrEmpty(res.Error)) throw new McpBrainException(res.Error);
        return res;
    }

    // DI API: o agent devolve {Json, Error}. Error preenchido é falha — nunca lista vazia — porque o
    // consultor precisa ler que nada foi enviado (ou que o call continua em voo) em vez de concluir
    // "não existe". Json nulo sem Error também é erro: resposta oca não é resultado.
    public async Task<string> DiApiAsync(string? tenantId, DiApiRequest req, CancellationToken ct)
    {
        var res = await Invoke<DiApiResult>(tenantId, "RunDiApi", req, ct);
        if (!string.IsNullOrEmpty(res.Error)) throw new McpBrainException(res.Error);
        if (res.Json is null)
            throw new McpBrainException("O agent respondeu à DI API sem payload e sem erro; o resultado não é interpretado como vazio.");
        return res.Json;
    }

    private async Task<T> Invoke<T>(string? tenantId, string method, object payload, CancellationToken ct)
    {
        var target = Target(tenantId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultTimeout);
        try
        {
            return await target.InvokeAsync<T>(method, payload, timeout.Token);
        }        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new McpBrainException($"Timeout: agent não respondeu {method} em {DefaultTimeout.TotalMilliseconds:0}ms");
        }
    }
}

public sealed class McpBrainException : Exception
{
    public McpBrainException(string message) : base(message) { }
}
