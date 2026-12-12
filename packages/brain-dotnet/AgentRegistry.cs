using System.Collections.Concurrent;

namespace Rnv.McpBrain;

public sealed class AgentRegistry
{
    private readonly ConcurrentDictionary<string, AgentInfo> _byTenant = new(StringComparer.OrdinalIgnoreCase);

    public void Register(AgentInfo info) => _byTenant[info.TenantId] = info;

    public bool RemoveByConnection(string connectionId)
    {
        foreach (var kv in _byTenant)
            if (kv.Value.ConnectionId == connectionId)
                return _byTenant.TryRemove(kv.Key, out _);
        return false;
    }

    public void TouchHeartbeat(string tenantId)
    {
        if (_byTenant.TryGetValue(tenantId, out var info))
            _byTenant[tenantId] = info with { LastHeartbeat = DateTimeOffset.UtcNow };
    }

    public void TouchHeartbeatByConnection(string connectionId)
    {
        foreach (var kv in _byTenant)
            if (kv.Value.ConnectionId == connectionId)
                _byTenant[kv.Key] = kv.Value with { LastHeartbeat = DateTimeOffset.UtcNow };
    }

    // Pinned route (/mcp/<tenant>) wins and never falls back: a token issued for one client must
    // not be able to resolve another client's agent. Sem pin: um tenantId EXPLICITO só aceita match
    // exato; o fallback "primeiro agent" existe só para quem não informa tenant (instância única,
    // como no Node). Antes disto, tenantId="X" inexistente caía no agent de OUTRO cliente — que é
    // exatamente como uma escrita acabaria no ERP errado com dois tenants no mesmo brain.
    public AgentInfo? Resolve(string? tenantId)
    {
        var pinned = TenantContext.Current;
        if (!string.IsNullOrEmpty(pinned))
            return _byTenant.TryGetValue(pinned, out var byPin) ? byPin : null;

        if (!string.IsNullOrEmpty(tenantId))
            return _byTenant.TryGetValue(tenantId, out var exact) ? exact : null;

        foreach (var v in _byTenant.Values) return v;
        return null;
    }

    // Mensagem única para "não há agent para este tenant": diz o pedido e quantos há, sem expor os
    // ids dos outros clientes. Sem ponto final de propósito: quem chama completa a frase.
    public string UnreachableMessage(string? tenantId)
    {
        var n = _byTenant.Count;
        if (string.IsNullOrEmpty(tenantId))
            return "Nenhum agent conectado a este brain";
        return $"Nenhum agent conectado para o tenant \"{tenantId}\" ({n} agent{(n == 1 ? "" : "s")} conectado{(n == 1 ? "" : "s")}). " +
               "Confira Agent__TenantId no agent ou use a rota /mcp/<tenant>";
    }

    public IReadOnlyCollection<AgentInfo> List() => _byTenant.Values.ToList();
    public int Count => _byTenant.Count;
}
