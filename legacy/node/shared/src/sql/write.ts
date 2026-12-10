import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function insertTaxCode(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const ostc = t(d, 'OSTC', schema);
  const cols = ['Code', 'Name', 'Rate', 'TfcId', 'ValidForAR', 'ValidForAP'].map(c => col(d, c));
  const params = cols.map((_, i) => d.param(i)).join(', ');
  return {
    sql: `INSERT INTO ${ostc} (${cols.join(', ')}) VALUES (${params})`,
    paramCount: 6,
  };
}

export function insertTaxCodeFamily(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const tfc1 = t(d, 'TFC1', schema);
  const cols = ['AbsId', 'DispOrder', 'TypeId', 'FmlId'].map(c => col(d, c));
  const params = cols.map((_, i) => d.param(i)).join(', ');
  return {
    sql: `INSERT INTO ${tfc1} (${cols.join(', ')}) VALUES (${params})`,
    paramCount: 4,
  };
}

export function insertTaxFamily(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const otfc = t(d, 'OTFC', schema);
  const cols = ['AbsId', 'Code'].map(c => col(d, c));
  const params = cols.map((_, i) => d.param(i)).join(', ');
  return {
    sql: `INSERT INTO ${otfc} (${cols.join(', ')}) VALUES (${params})`,
    paramCount: 2,
  };
}

export function insertDeterminationLine(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const tcd3 = t(d, 'TCD3', schema);
  const cols = ['Tcd2Id', 'EfctFrom', 'EfctTo', 'TaxCode'].map(c => col(d, c));
  const params = cols.map((_, i) => d.param(i)).join(', ');
  return {
    sql: `INSERT INTO ${tcd3} (${cols.join(', ')}) VALUES (${params})`,
    paramCount: 4,
  };
}

export function updateDeterminationLine(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const tcd3 = t(d, 'TCD3', schema);
  return {
    sql: `UPDATE ${tcd3} SET ${col(d, 'TaxCode')} = ${d.param(0)}, ${col(d, 'EfctFrom')} = ${d.param(1)}, ${col(d, 'EfctTo')} = ${d.param(2)} WHERE ${col(d, 'AbsId')} = ${d.param(3)}`,
    paramCount: 4,
  };
}

export function insertRate(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const osta = t(d, 'OSTA', schema);
  const cols = ['Code', 'Name', 'Rate', 'Type', 'EfctDate'].map(c => col(d, c));
  const params = cols.map((_, i) => d.param(i)).join(', ');
  return {
    sql: `INSERT INTO ${osta} (${cols.join(', ')}) VALUES (${params})`,
    paramCount: 5,
  };
}

export const MUTATION_TABLES = ['OSTC', 'OTFC', 'TFC1', 'OSTA', 'TCD3', 'AliquotaPadrao', 'TributacaoCclass'] as const;
export type MutationTable = typeof MUTATION_TABLES[number];
