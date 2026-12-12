using Microsoft.AspNetCore.SignalR;

namespace Rnv.McpBrain;

// Client-facing methods the agent implements (SignalR InvokeAsync => typed return, no ack juggling).
public sealed class AgentHub : Hub
{
    private readonly AgentRegistry _registry;
    private readonly IConfiguration _config;
    private readonly ILogger<AgentHub> _logger;

    public AgentHub(AgentRegistry registry, IConfiguration config, ILogger<AgentHub> logger)
    {
        _registry = registry;
        _config = config;
        _logger = logger;
    }

    public override Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        var token = http?.Request.Query["token"].ToString();
        var expected = _config["BRAIN_TOKEN"] ?? "dev-token-change-me";
        if (string.IsNullOrEmpty(token) || token != expected)
        {
            _logger.LogWarning("[Hub] Conexão recusada: token inválido ({Conn})", Context.ConnectionId);
            Context.Abort();
            return Task.CompletedTask;
        }
        _logger.LogInformation("[Hub] Agent conectado: {Conn}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public void Register(AgentRegistration registration)
    {
        var now = DateTimeOffset.UtcNow;
        _registry.Register(new AgentInfo(
            Context.ConnectionId,
            string.IsNullOrWhiteSpace(registration.TenantId) ? "default" : registration.TenantId,
            registration.DbType,
            registration.Schema,
            string.IsNullOrWhiteSpace(registration.AgentVersion) ? "unknown" : registration.AgentVersion,
            now, now, registration.Capabilities ?? Array.Empty<string>()));
        _logger.LogInformation("[Hub] Agent registrado: tenant={Tenant} db={Db} schema={Schema} caps={Caps}",
            registration.TenantId, registration.DbType, registration.Schema ?? "-",
            string.Join(",", registration.Capabilities ?? Array.Empty<string>()));
    }

    public void Heartbeat() => _registry.TouchHeartbeatByConnection(Context.ConnectionId);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _registry.RemoveByConnection(Context.ConnectionId);
        _logger.LogInformation("[Hub] Agent removido: {Conn}", Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
