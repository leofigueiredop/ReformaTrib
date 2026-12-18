using Rnv.McpBrain.Sql;

var failures = 0;
Check("MSSQL table metadata does not filter dbo by company database", () =>
{
    var q = Schema.GetSpecificTableColumns(Mssql.Instance, "TCD5", "ZTesteMService");
    Require(q.Params.SequenceEqual(new object?[] { "TCD5" }), "Only the table name must be bound");
    Require(q.Sql.Contains("WHERE t.name = @p0 ORDER BY c.column_id"), "Table predicate must remain parameterized without an object-schema filter");
});
Check("MSSQL catalog uses the connected database and retains its row cap", () =>
{
    var q = Schema.GetTableColumns(Mssql.Instance, "ZTesteMService", 17);
    Require(q.Params.Count == 0, "Company database must not become an object-schema parameter");
    Require(q.Sql.Contains("SELECT TOP 17 "), "Catalog row cap must remain in SQL");
    Require(q.Sql.Contains("WHERE t.is_ms_shipped = 0 ORDER BY"), "System-table exclusion must remain without an object-schema filter");
});
Check("HANA table metadata remains scoped to the requested company schema", () =>
{
    var q = Schema.GetSpecificTableColumns(Hana.Instance, "TCD5", "98ONETESTE");
    Require(q.Params.SequenceEqual(new object?[] { "98ONETESTE", "TCD5" }), "Schema and table must both be bound in order");
    Require(q.Sql.Contains("WHERE SCHEMA_NAME = ? AND TABLE_NAME = ? ORDER BY POSITION"), "HANA schema predicate must remain");
});
Check("HANA catalog retains company isolation and row cap", () =>
{
    var q = Schema.GetTableColumns(Hana.Instance, "98ONETESTE", 17);
    Require(q.Params.SequenceEqual(new object?[] { "98ONETESTE" }), "HANA schema must remain bound");
    Require(q.Sql.Contains("WHERE SCHEMA_NAME = ? "), "HANA schema predicate must remain");
    Require(q.Sql.EndsWith("LIMIT 17"), "HANA row cap must remain in SQL");
});
Check("MSSQL table names are values rather than SQL fragments", () =>
{
    const string table = "TCD5' OR 1=1 --";
    var q = Schema.GetSpecificTableColumns(Mssql.Instance, table, "ZTesteMService");
    Require(!q.Sql.Contains(table), "Table input must not be interpolated");
    Require(q.Params.SequenceEqual(new object?[] { table }), "Table input must remain the only bound value");
});
Check("Unscoped metadata does not invent schema predicates", () =>
{
    foreach (var d in new DbDialect[] { Mssql.Instance, Hana.Instance })
    {
        var q = Schema.GetSpecificTableColumns(d, "TCD5", null);
        Require(q.Params.SequenceEqual(new object?[] { "TCD5" }), "Unscoped lookup must bind only table");
        var all = Schema.GetTableColumns(d, null, 17);
        Require(all.Params.Count == 0, "Unscoped catalog must bind no schema");
    }
});
return failures == 0 ? 0 : 1;

void Check(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FAIL {name}: {ex.Message}");
    }
}

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
