namespace Rnv.McpBrain.Sql;

public sealed record QuerySpec(string Sql, List<object?> Params);

public abstract class DbDialect
{
    public abstract string Name { get; }
    public abstract string QuoteId(string name);
    public abstract string QuoteTable(string? schema, string table);
    public abstract string Top(int n);
    public abstract string Param(int index);
    public abstract string LockTimeout(int ms);

    public static DbDialect Get(string dbType) => dbType == "hana" ? Hana.Instance : Mssql.Instance;
}

public sealed class Hana : DbDialect
{
    public static readonly Hana Instance = new();
    public override string Name => "hana";
    public override string QuoteId(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
    public override string QuoteTable(string? schema, string table)
    {
        var t = "\"" + table.Replace("\"", "\"\"") + "\"";
        return schema is null || schema.Length == 0 ? t : "\"" + schema.Replace("\"", "\"\"") + "\"." + t;
    }
    public override string Top(int n) => "";
    public override string Param(int index) => "?";
    public override string LockTimeout(int ms) => "";
}

public sealed class Mssql : DbDialect
{
    public static readonly Mssql Instance = new();
    public override string Name => "mssql";
    public override string QuoteId(string name) => "[" + name.Replace("]", "]]") + "]";
    public override string QuoteTable(string? schema, string table) => "[" + table.Replace("]", "]]") + "]";
    public override string Top(int n) => $"TOP {n} ";
    public override string Param(int index) => $"@p{index}";
    public override string LockTimeout(int ms) => $"SET LOCK_TIMEOUT {ms}; ";
}
