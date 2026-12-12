namespace Rnv.McpAgent;

public sealed record QueryRequest(string Sql, List<object?>? Params = null, int? MaxRows = null);
public sealed record MutateRequest(string Sql, List<object?>? Params = null);
public sealed record MutateStatement(string Sql, List<object?>? Params = null);
public sealed record MutateBatchRequest(IReadOnlyList<MutateStatement> Statements);
public sealed record SlRelayRequest(string Url, string Method, Dictionary<string, string>? Headers, string? Body);

public sealed record QueryResult(List<Dictionary<string, object?>>? Rows, string? Error);
public sealed record MutateResult(int? RowsAffected, string? Error);
// RolledBack diz ao brain o que desfazer significa para o cliente: true = a transação chegou a
// abrir e foi desfeita (nada ficou); false = falhou antes de executar qualquer statement.
public sealed record MutateBatchResult(List<int>? RowsAffected, string? Error, bool RolledBack);
public sealed record RelayStatus(int Status, string? Text, List<string>? SetCookies);
public sealed record SlRelayResult(RelayStatus? Result, string? Error);
