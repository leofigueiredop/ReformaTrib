namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class Schema
{
    public static QuerySpec GetTableColumns(DbDialect d, string? schema)
    {
        if (d.Name == "hana")
        {
            return new QuerySpec(
                "SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE, DEFAULT_VALUE " +
                "FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME = ? ORDER BY TABLE_NAME, POSITION",
                schema is { Length: > 0 } ? new List<object?> { schema } : new List<object?>());
        }
        return new QuerySpec(
            "SELECT t.name AS TABLE_NAME, c.name AS COLUMN_NAME, ty.name AS DATA_TYPE, c.max_length AS LENGTH, " +
            "c.is_nullable AS IS_NULLABLE, OBJECT_DEFINITION(c.default_object_id) AS DEFAULT_VALUE " +
            "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id " +
            "JOIN sys.types ty ON ty.user_type_id = c.user_type_id WHERE t.is_ms_shipped = 0 " +
            "ORDER BY t.name, c.column_id",
            new List<object?>());
    }

    // Fidelity: MSSQL branch keeps raw `?` though the dialect binds @p0 (documented defect — broken on MSSQL, reproduced).
    public static QuerySpec GetSpecificTableColumns(DbDialect d, string tableName, string? schema)
    {
        if (d.Name == "hana")
        {
            return new QuerySpec(
                "SELECT COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE FROM SYS.TABLE_COLUMNS " +
                "WHERE SCHEMA_NAME = ? AND TABLE_NAME = ? ORDER BY POSITION",
                new List<object?> { schema, tableName });
        }
        return new QuerySpec(
            "SELECT c.name AS COLUMN_NAME, ty.name AS DATA_TYPE, c.max_length AS LENGTH, c.is_nullable AS IS_NULLABLE " +
            "FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id " +
            "JOIN sys.types ty ON ty.user_type_id = c.user_type_id WHERE t.name = ? ORDER BY c.column_id",
            new List<object?> { tableName });
    }
}
