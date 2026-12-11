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
    // not be able to resolve another client's agent. Without a pin, mirrors the Node hub: exact
    // tenant match, else the first connected agent.
    public AgentInfo? Resolve(string? tenantId)
    {
        var pinned = TenantContext.Current;
        if (!string.IsNullOrEmpty(pinned))
            return _byTenant.TryGetValue(pinned, out var byPin) ? byPin : null;

        if (!string.IsNullOrEmpty(tenantId) && _byTenant.TryGetValue(tenantId, out var exact))
            return exact;
        foreach (var v in _byTenant.Values) return v;
        return null;
    }

    public IReadOnlyCollection<AgentInfo> List() => _byTenant.Values.ToList();
    public int Count => _byTenant.Count;
}
