import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function listTaxCodes(d: DbDialect, schema?: string, limit = 200): { sql: string; params: unknown[] } {
  const ostc = t(d, 'OSTC', schema);
  const top = d.top(limit);
  const lim = d.name === 'hana' ? ` LIMIT ${limit}` : '';
  return {
    sql: `SELECT ${top}${col(d, 'Code')}, ${col(d, 'Name')}, ${col(d, 'Rate')}, ${col(d, 'TfcId')}, ${col(d, 'ValidForAR')}, ${col(d, 'ValidForAP')} FROM ${ostc} ORDER BY ${col(d, 'Code')}${lim}`,
    params: [],
  };
}

export function getTaxCode(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const ostc = t(d, 'OSTC', schema);
  return {
    sql: `SELECT ${col(d, 'Code')}, ${col(d, 'Name')}, ${col(d, 'Rate')}, ${col(d, 'TfcId')}, ${col(d, 'ValidForAR')}, ${col(d, 'ValidForAP')} FROM ${ostc} WHERE ${col(d, 'Code')} = ${d.param(0)}`,
    params: [],
  };
}

export function getTaxCodeFamily(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const otfc = t(d, 'OTFC', schema);
  const tfc1 = t(d, 'TFC1', schema);
  const ostt = t(d, 'OSTT', schema);
  return {
    sql: `SELECT ${col(d, 'AbsId')}, ${col(d, 'DispOrder')}, ${col(d, 'TypeId')}, ${col(d, 'FmlId')} FROM ${tfc1} WHERE ${col(d, 'AbsId')} = ${d.param(0)} ORDER BY ${col(d, 'DispOrder')}`,
    params: [],
  };
}

export function getTaxCodeRates(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const osta = t(d, 'OSTA', schema);
  const ostt = t(d, 'OSTT', schema);
  return {
    sql: `SELECT a.${col(d, 'Code')}, a.${col(d, 'Name')}, a.${col(d, 'Rate')}, a.${col(d, 'Type')}, a.${col(d, 'EfctDate')}, t.${col(d, 'Name')} AS ${col(d, 'TypeName')} FROM ${osta} a LEFT JOIN ${ostt} t ON t.${col(d, 'AbsId')} = a.${col(d, 'Type')} WHERE a.${col(d, 'Code')} = ${d.param(0)} ORDER BY a.${col(d, 'Type')}, a.${col(d, 'EfctDate')}`,
    params: [],
  };
}

export function getTaxCodeFamilyWithNames(d: DbDialect, tfcId: number, schema?: string): { sql: string; params: unknown[] } {
  const tfc1 = t(d, 'TFC1', schema);
  const ostt = t(d, 'OSTT', schema);
  return {
    sql: `SELECT f.${col(d, 'DispOrder')}, f.${col(d, 'TypeId')}, t.${col(d, 'Name')} AS ${col(d, 'TypeName')}, f.${col(d, 'FmlId')} FROM ${tfc1} f LEFT JOIN ${ostt} t ON t.${col(d, 'AbsId')} = f.${col(d, 'TypeId')} WHERE f.${col(d, 'TfcId')} = ${d.param(0)} ORDER BY f.${col(d, 'DispOrder')}`,
    params: [tfcId],
  };
}

export function checkTaxCodeExists(d: DbDialect, schema?: string): { sql: string } {
  const ostc = t(d, 'OSTC', schema);
  return {
    sql: `SELECT COUNT(*) AS ${col(d, 'Cnt')} FROM ${ostc} WHERE ${col(d, 'Code')} = ${d.param(0)}`,
  };
}
