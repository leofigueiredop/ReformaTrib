import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function listFormulas(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const ofml = t(d, 'OFML', schema);
  return {
    sql: `SELECT ${col(d, 'AbsId')}, ${col(d, 'Code')}, ${col(d, 'Descr')}, ${col(d, 'SttId')}, ${col(d, 'FmlType')}, ${col(d, 'IsOrigFml')}, ${col(d, 'UpdateDate')} FROM ${ofml} ORDER BY ${col(d, 'AbsId')}`,
    params: [],
  };
}

export function getFormula(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const ofml = t(d, 'OFML', schema);
  return {
    sql: `SELECT ${col(d, 'AbsId')}, ${col(d, 'Code')}, ${col(d, 'Descr')}, ${col(d, 'SttId')}, ${col(d, 'FmlLang')}, ${col(d, 'FmlType')}, ${col(d, 'IsOrigFml')}, ${col(d, 'UpdateDate')} FROM ${ofml} WHERE ${col(d, 'AbsId')} = ${d.param(0)}`,
    params: [],
  };
}

export function getFormulaVariables(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const fml1 = t(d, 'FML1', schema);
  return {
    sql: `SELECT ${col(d, 'FmlId')}, ${col(d, 'DispOrder')}, ${col(d, 'VarName')}, ${col(d, 'Category')}, ${col(d, 'Parameter')}, ${col(d, 'DataType')} FROM ${fml1} WHERE ${col(d, 'FmlId')} = ${d.param(0)} ORDER BY ${col(d, 'DispOrder')}`,
    params: [],
  };
}

export function getFormulaUsage(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tfc1 = t(d, 'TFC1', schema);
  const otfc = t(d, 'OTFC', schema);
  return {
    sql: `SELECT f.${col(d, 'AbsId')} AS ${col(d, 'TfcId')}, o.${col(d, 'Code')} AS ${col(d, 'FamilyCode')}, f.${col(d, 'DispOrder')}, f.${col(d, 'TypeId')}, f.${col(d, 'FmlId')} FROM ${tfc1} f JOIN ${otfc} o ON o.${col(d, 'AbsId')} = f.${col(d, 'AbsId')} WHERE f.${col(d, 'FmlId')} = ${d.param(0)} ORDER BY o.${col(d, 'Code')}, f.${col(d, 'DispOrder')}`,
    params: [],
  };
}
