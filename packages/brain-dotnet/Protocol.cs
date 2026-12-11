namespace Rnv.McpBrain;

public enum DbType { hana, mssql }

public sealed record AgentRegistration(string TenantId, DbType DbType, string AgentVersion, string? Schema);

public sealed record AgentInfo(
    string ConnectionId,
    string TenantId,
    DbType DbType,
    string? Schema,
    string AgentVersion,
    DateTimeOffset ConnectedAt,
    DateTimeOffset LastHeartbeat);

// Requests sent brain -> agent over SignalR (agent returns the *Result directly).
public sealed record QueryRequest(string Sql, IReadOnlyList<object?>? Params = null, int? MaxRows = null);
public sealed record MutateRequest(string Sql, IReadOnlyList<object?>? Params = null);
public sealed record SlRelayRequest(string Url, string Method, IReadOnlyDictionary<string, string>? Headers, string? Body);

// Results returned agent -> brain.
public sealed record QueryResult(IReadOnlyList<Dictionary<string, object?>>? Rows, string? Error);
public sealed record MutateResult(int? RowsAffected, string? Error);
public sealed record RelayStatus(int Status, string? Text, IReadOnlyList<string>? SetCookies);
public sealed record SlRelayResult(RelayStatus? Result, string? Error);
