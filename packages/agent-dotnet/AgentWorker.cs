using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rnv.McpAgent;

public class AgentWorker : BackgroundService
{
    private readonly AgentConfig _config;
    private readonly DbAdapter _db;
    private readonly ILogger<AgentWorker> _logger;
    private HubConnection? _conn;

    public AgentWorker(IOptions<AgentConfig> config, DbAdapter db, ILogger<AgentWorker> logger)
    {
        _config = config.Value;
        _db = db;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MCP-Agent v1.0.0 iniciado. Tenant: {Tenant}", _config.TenantId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConnectAsync(stoppingToken);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Falha na conexão com o brain. Retry em 10s...");
                try { if (_conn != null) await _conn.DisposeAsync(); } catch { }
                _conn = null;
                try { await Task.Delay(10_000, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        var url = $"{_config.BrainUrl.TrimEnd('/')}/hubs/agents?token={Uri.EscapeDataString(_config.BrainToken)}";
        _conn = new HubConnectionBuilder()
            .WithUrl(url)
            .WithKeepAliveInterval(TimeSpan.FromSeconds(15))
            .WithServerTimeout(TimeSpan.FromSeconds(60))
            .AddJsonProtocol(o =>
            {
                o.PayloadSerializerOptions.PropertyNameCaseInsensitive = true;
                o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            })
            .WithAutomaticReconnect(new[] { TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30) })
            .Build();

        _conn.Reconnected += async (_) => await RegisterAsync();

        _conn.On<QueryRequest, QueryResult>("RunQuery", async req =>
        {
            try
            {
                var rows = await _db.QueryAsync(req.Sql, req.Params);
                return new QueryResult(rows, null);
            }
            catch (Exception ex) { _logger.LogError(ex, "RunQuery falhou"); return new QueryResult(null, ex.Message); }
        });

        _conn.On<MutateRequest, MutateResult>("RunMutate", async req =>
        {
            try
            {
                var guard = MutationGuard.Validate(req.Sql);
                if (!guard.Ok) return new MutateResult(null, $"MutationGuard: {guard.Reason}");
                var n = await _db.MutateAsync(req.Sql, req.Params);
                return new MutateResult(n, null);
            }
            catch (Exception ex) { _logger.LogError(ex, "RunMutate falhou"); return new MutateResult(null, ex.Message); }
        });

        _conn.On<SlRelayRequest, SlRelayResult>("RunSlRelay", async req =>
        {
            try { return await RelayAsync(req); }
            catch (Exception ex) { _logger.LogError(ex, "RunSlRelay falhou"); return new SlRelayResult(null, ex.Message); }
        });

        await _conn.StartAsync(ct);
        await RegisterAsync();
        _logger.LogInformation("Conectado ao brain: {Url}", url);

        _ = HeartbeatLoop(ct);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _conn.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        using var reg = ct.Register(() => { closed.TrySetResult(); try { _conn.DisposeAsync(); } catch { } });
        await closed.Task;
    }

    private async Task RegisterAsync()
    {
        if (_conn == null) return;
        await _conn.InvokeAsync("Register", new
        {
            tenantId = _config.TenantId,
            dbType = _config.DbType,
            agentVersion = "1.0.0",
            schema = _config.HanaSchema,
        });
    }

    private async Task HeartbeatLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _conn?.State == HubConnectionState.Connected)
        {
            try { await Task.Delay(30_000, ct); } catch (OperationCanceledException) { return; }
            try { await _conn!.InvokeAsync("Heartbeat"); } catch { /* reconnect handles it */ }
        }
    }

    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false });

    private async Task<SlRelayResult> RelayAsync(SlRelayRequest req)
    {
        using var msg = new HttpRequestMessage(new HttpMethod(string.IsNullOrWhiteSpace(req.Method) ? "GET" : req.Method), req.Url);
        if (req.Headers != null)
            foreach (var h in req.Headers)
                if (!msg.Headers.TryAddWithoutValidation(h.Key, h.Value))
                    msg.Content ??= new StringContent("");
        if (!string.IsNullOrEmpty(req.Body))
            msg.Content = new StringContent(req.Body, Encoding.UTF8, "application/json");

        using var resp = await Http.SendAsync(msg, HttpCompletionOption.ResponseContentRead);
        var text = await resp.Content.ReadAsStringAsync();
        var cookies = resp.Headers.TryGetValues("Set-Cookie", out var sc) ? sc.ToList() : new List<string>();
        return new SlRelayResult(new RelayStatus((int)resp.StatusCode, text, cookies), null);
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        if (_conn != null) await _conn.DisposeAsync();
        await _db.CloseAsync();
        await base.StopAsync(ct);
    }
}
