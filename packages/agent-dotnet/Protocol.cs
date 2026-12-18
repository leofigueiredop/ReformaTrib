namespace Rnv.McpAgent;

public sealed record QueryRequest(string Sql, List<object?>? Params = null, int? MaxRows = null);
public sealed record MutateRequest(string Sql, List<object?>? Params = null);
public sealed record MutateStatement(string Sql, List<object?>? Params = null);
public sealed record MutateBatchRequest(IReadOnlyList<MutateStatement> Statements);
public sealed record SlRelayRequest(string Url, string Method, Dictionary<string, string>? Headers, string? Body);
// DI API: um comando do executor + payload JSON dele. A resposta volta como JSON já serializado no
// agent (valores "plain" do COM), porque o grafo tem tipos VARIANT que o SignalR não atravessaria
// tipado. Error != null significa "não execute de novo sem olhar no SAP": é o caso de timeout com
// call COM em voo.
public sealed record DiApiRequest(string Command, string? PayloadJson, int? TimeoutMs);

public sealed record QueryResult(List<Dictionary<string, object?>>? Rows, string? Error);
public sealed record MutateResult(int? RowsAffected, string? Error);
// RolledBack diz ao brain o que desfazer significa para o cliente: true = a transação chegou a
// abrir e foi desfeita (nada ficou); false = falhou antes de executar qualquer statement.
public sealed record MutateBatchResult(List<int>? RowsAffected, string? Error, bool RolledBack);
public sealed record RelayStatus(int Status, string? Text, List<string>? SetCookies);
public sealed record SlRelayResult(RelayStatus? Result, string? Error);
public sealed record DiApiResult(string? Json, string? Error);
