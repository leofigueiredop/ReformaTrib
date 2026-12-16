namespace Rnv.McpBrain;

public enum DbType { hana, mssql }

public sealed record AgentRegistration(
    string TenantId, DbType DbType, string AgentVersion, string? Schema,
    // Agent antigo não manda este campo → null → brain usa o laço statement-a-statement.
    IReadOnlyList<string>? Capabilities = null);

public sealed record AgentInfo(
    string ConnectionId,
    string TenantId,
    DbType DbType,
    string? Schema,
    string AgentVersion,
    DateTimeOffset ConnectedAt,
    DateTimeOffset LastHeartbeat,
    IReadOnlyList<string>? Capabilities = null);

// Requests sent brain -> agent over SignalR (agent returns the *Result directly).
public sealed record QueryRequest(string Sql, IReadOnlyList<object?>? Params = null, int? MaxRows = null);
public sealed record MutateRequest(string Sql, IReadOnlyList<object?>? Params = null);
public sealed record MutateStatement(string Sql, IReadOnlyList<object?>? Params = null);
public sealed record MutateBatchRequest(IReadOnlyList<MutateStatement> Statements);
public sealed record SlRelayRequest(string Url, string Method, IReadOnlyDictionary<string, string>? Headers, string? Body);
// Espelho do agent (Protocol.cs dos dois lados): comando DI API + payload JSON. Ver
// packages/agent-dotnet/Protocol.cs.
public sealed record DiApiRequest(string Command, string? PayloadJson, int? TimeoutMs);

// Results returned agent -> brain.
public sealed record QueryResult(IReadOnlyList<Dictionary<string, object?>>? Rows, string? Error);
public sealed record MutateResult(int? RowsAffected, string? Error);
// RolledBack: true = a transação abriu e foi desfeita; false = falhou antes de executar algo.
public sealed record MutateBatchResult(IReadOnlyList<int>? RowsAffected, string? Error, bool RolledBack);
public sealed record RelayStatus(int Status, string? Text, IReadOnlyList<string>? SetCookies);
public sealed record SlRelayResult(RelayStatus? Result, string? Error);
public sealed record DiApiResult(string? Json, string? Error);
