namespace Rnv.McpBrain.Sql;

using static Rnv.McpBrain.Sql.D;

public static class Formulas
{
    public static QuerySpec ListFormulas(DbDialect d, string? schema)
    {
        var ofml = T(d, "OFML", schema);
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "Code")}, {C(d, "Descr")}, {C(d, "SttId")}, {C(d, "FmlType")}, {C(d, "IsOrigFml")}, {C(d, "UpdateDate")} FROM {ofml} ORDER BY {C(d, "AbsId")}",
            new List<object?>());
    }

    public static QuerySpec GetFormula(DbDialect d, string? schema)
    {
        var ofml = T(d, "OFML", schema);
        return new QuerySpec(
            $"SELECT {C(d, "AbsId")}, {C(d, "Code")}, {C(d, "Descr")}, {C(d, "SttId")}, {C(d, "FmlLang")}, {C(d, "FmlType")}, {C(d, "IsOrigFml")}, {C(d, "UpdateDate")} FROM {ofml} WHERE {C(d, "AbsId")} = {d.Param(0)}",
            new List<object?>());
    }

    public static QuerySpec GetFormulaVariables(DbDialect d, string? schema)
    {
        var fml1 = T(d, "FML1", schema);
        return new QuerySpec(
            $"SELECT {C(d, "FmlId")}, {C(d, "DispOrder")}, {C(d, "VarName")}, {C(d, "Category")}, {C(d, "Parameter")}, {C(d, "DataType")} FROM {fml1} WHERE {C(d, "FmlId")} = {d.Param(0)} ORDER BY {C(d, "DispOrder")}",
            new List<object?>());
    }

    // TFC1 referencia a família por TfcId (OTFC.AbsId = f.TfcId). A versão antiga usava f."AbsId",
    // coluna que não existe em TFC1 — o read estourava em vez de retornar uso de fórmula.
    public static QuerySpec GetFormulaUsage(DbDialect d, string? schema)
    {
        var tfc1 = T(d, "TFC1", schema);
        var otfc = T(d, "OTFC", schema);
        return new QuerySpec(
            $"SELECT f.{C(d, "TfcId")} AS {C(d, "TfcId")}, o.{C(d, "Code")} AS {C(d, "FamilyCode")}, f.{C(d, "DispOrder")}, f.{C(d, "TypeId")}, f.{C(d, "FmlId")} " +
            $"FROM {tfc1} f JOIN {otfc} o ON o.{C(d, "AbsId")} = f.{C(d, "TfcId")} WHERE f.{C(d, "FmlId")} = {d.Param(0)} ORDER BY o.{C(d, "Code")}, f.{C(d, "DispOrder")}",
            new List<object?>());
    }
}
