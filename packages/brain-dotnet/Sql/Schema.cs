namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class Schema
{
    // O teto de linhas vai DENTRO do SQL (TOP/LIMIT), não só no maxRows do agente: sem ele o servidor
    // materializa o catálogo inteiro (medido na Mservice: 97 mil linhas de coluna) e o relay estoura o
    // prazo antes de qualquer truncagem.
    public static QuerySpec GetTableColumns(DbDialect d, string? schema, int maxRows)
    {
        var ps = new List<object?>();

        if (d.Name == "hana")
        {
            var where = schema is { Length: > 0 } ? "WHERE SCHEMA_NAME = " + Bind(d, ps, schema) : "";
            return new QuerySpec(
                "SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE, DEFAULT_VALUE " +
                "FROM SYS.TABLE_COLUMNS " + where + " ORDER BY TABLE_NAME, POSITION LIMIT " + maxRows,
                ps);
        }

        var preds = new List<string> { "t.is_ms_shipped = 0" };
        if (schema is { Length: > 0 })
            preds.Add("OBJECT_SCHEMA_NAME(t.object_id) = " + Bind(d, ps, schema));
        return new QuerySpec(
            "SELECT " + d.Top(maxRows) + "t.name AS TABLE_NAME, c.name AS COLUMN_NAME, ty.name AS DATA_TYPE, " +
            "c.max_length AS LENGTH, c.is_nullable AS IS_NULLABLE, OBJECT_DEFINITION(c.default_object_id) AS DEFAULT_VALUE " +
            "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id " +
            "JOIN sys.types ty ON ty.user_type_id = c.user_type_id " +
            "WHERE " + string.Join(" AND ", preds) + " ORDER BY t.name, c.column_id",
            ps);
    }

    // Sem teto dentro do SQL aqui: uma tabela cabe no teto que o agente aplica (medido 752 colunas em
    // OINV no HANA da Casa — "poucas centenas" era falso por causa dos campos de add-on).
    public static QuerySpec GetSpecificTableColumns(DbDialect d, string tableName, string? schema)
    {
        var ps = new List<object?>();

        if (d.Name == "hana")
        {
            var preds = new List<string>();
            if (schema is { Length: > 0 }) preds.Add("SCHEMA_NAME = " + Bind(d, ps, schema));
            preds.Add("TABLE_NAME = " + Bind(d, ps, tableName));
            return new QuerySpec(
                "SELECT COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE FROM SYS.TABLE_COLUMNS WHERE " +
                string.Join(" AND ", preds) + " ORDER BY POSITION",
                ps);
        }

        var mssql = new List<string> { "t.name = " + Bind(d, ps, tableName) };
        if (schema is { Length: > 0 })
            mssql.Add("OBJECT_SCHEMA_NAME(t.object_id) = " + Bind(d, ps, schema));
        return new QuerySpec(
            "SELECT c.name AS COLUMN_NAME, ty.name AS DATA_TYPE, c.max_length AS LENGTH, c.is_nullable AS IS_NULLABLE " +
            "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id " +
            "JOIN sys.types ty ON ty.user_type_id = c.user_type_id WHERE " +
            string.Join(" AND ", mssql) + " ORDER BY c.column_id",
            ps);
    }

    // Marcador e valor têm de sair juntos: o índice é a posição no momento do bind, e um "@p1" sem o
    // valor correspondente (ou vice-versa) é exatamente o defeito que quebrou esta tool no SQL Server.
    private static string Bind(DbDialect d, List<object?> ps, object? value)
    {
        var marker = d.Param(ps.Count);
        ps.Add(value);
        return marker;
    }
}
