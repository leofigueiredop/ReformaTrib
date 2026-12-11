using Microsoft.Data.SqlClient;
using System.Data.Odbc;
using System.Text.Json;

namespace Rnv.McpAgent;

public class DbAdapter
{
    private readonly AgentConfig _config;
    private readonly ILogger<DbAdapter> _logger;
    private OdbcConnection? _hanaConn;
    private SqlConnection? _mssqlConn;
    // Single reusable connection is not thread-safe; SignalR dispatches each RunQuery/RunMutate on
    // its own thread-pool task, so serialize all DB access through one gate to avoid collisions.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public DbAdapter(Microsoft.Extensions.Options.IOptions<AgentConfig> config, ILogger<DbAdapter> logger)
    {
        _config = config.Value;
        _logger = logger;
    }

    private async Task EnsureHanaConnectionAsync()
    {
        if (_hanaConn?.State == System.Data.ConnectionState.Open) return;
        var cs = $"Driver={{HDBODBC}};ServerNode={_config.HanaHost}:{_config.HanaPort};UID={_config.HanaUser};PWD={_config.HanaPassword};";
        _hanaConn = new OdbcConnection(cs);
        await _hanaConn.OpenAsync();
        using var cmd = _hanaConn.CreateCommand();
        cmd.CommandText = $"SET SCHEMA \"{_config.HanaSchema}\"";
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task EnsureMssqlConnectionAsync()
    {
        if (_mssqlConn?.State == System.Data.ConnectionState.Open) return;
        var cs = $"Server={_config.HanaHost},{_config.HanaPort};Database={_config.HanaSchema};User Id={_config.HanaUser};Password={_config.HanaPassword};TrustServerCertificate=True;";
        _mssqlConn = new SqlConnection(cs);
        await _mssqlConn.OpenAsync();
    }

    public async Task<List<Dictionary<string, object?>>> QueryAsync(string sql, List<object?>? parameters, int? maxRows = null)
    {
        await _gate.WaitAsync();
        try
        {
        if (_config.DbType == "hana")
            await EnsureHanaConnectionAsync();
        else
            await EnsureMssqlConnectionAsync();

        var results = new List<Dictionary<string, object?>>();
        var conn = _config.DbType == "hana" ? (System.Data.Common.DbConnection)_hanaConn! : _mssqlConn!;
        
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (parameters != null)
        {
            for (int i = 0; i < parameters.Count; i++)
            {
                var p = cmd.CreateParameter();
                if (_config.DbType != "hana") p.ParameterName = $"@p{i}";
                p.Value = ToDbValue(parameters[i]);
                cmd.Parameters.Add(p);
            }
        }

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, object?>();
            for (int i = 0; i < reader.FieldCount; i++)
            {
                var val = reader.IsDBNull(i) ? null : reader.GetValue(i);
                if (val is byte[] bytes) val = System.Text.Encoding.UTF8.GetString(bytes);
                row[reader.GetName(i)] = val;
            }
            results.Add(row);
            // Cap the rows leaving this process: an unbounded read over a large table blows the
            // brain's 32MB SignalR inbound limit and drops the agent connection.
            if (maxRows is > 0 && results.Count >= maxRows.Value) break;
        }
        return results;
        }
        finally { _gate.Release(); }
    }

    public async Task<int> MutateAsync(string sql, List<object?>? parameters)
    {
        await _gate.WaitAsync();
        try
        {
        if (_config.DbType == "hana")
            await EnsureHanaConnectionAsync();
        else
            await EnsureMssqlConnectionAsync();

        var conn = _config.DbType == "hana" ? (System.Data.Common.DbConnection)_hanaConn! : _mssqlConn!;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (parameters != null)
        {
            for (int i = 0; i < parameters.Count; i++)
            {
                var p = cmd.CreateParameter();
                if (_config.DbType != "hana") p.ParameterName = $"@p{i}";
                p.Value = ToDbValue(parameters[i]);
                cmd.Parameters.Add(p);
            }
        }
        return await cmd.ExecuteNonQueryAsync();
        }
        finally { _gate.Release(); }
    }

    private static object ToDbValue(object? v)
    {
        if (v is null) return DBNull.Value;
        if (v is JsonElement je)
        {
            switch (je.ValueKind)
            {
                case JsonValueKind.String: return je.GetString()!;
                case JsonValueKind.Number:
                    if (je.TryGetInt64(out var l)) return l;
                    if (je.TryGetDecimal(out var m)) return m;
                    return je.GetDouble();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Null:
                case JsonValueKind.Undefined: return DBNull.Value;
                default: return je.GetRawText();
            }
        }
        return v;
    }

    public async Task CloseAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_hanaConn?.State == System.Data.ConnectionState.Open) await _hanaConn.CloseAsync();
            if (_mssqlConn?.State == System.Data.ConnectionState.Open) await _mssqlConn.CloseAsync();
        }
        finally { _gate.Release(); }
    }
}
