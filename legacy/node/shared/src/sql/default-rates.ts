import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function listDefaultRates(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const ap = t(d, 'AliquotaPadrao', schema);
  return {
    sql: `SELECT * FROM ${ap} ORDER BY ${col(d, 'TipoAliquotaId')}`,
    params: [],
  };
}

export function getDefaultRate(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const ap = t(d, 'AliquotaPadrao', schema);
  return {
    sql: `SELECT * FROM ${ap} WHERE ${col(d, 'TipoAliquotaId')} = ${d.param(0)}`,
    params: [],
  };
}

export function insertDefaultRate(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const ap = t(d, 'AliquotaPadrao', schema);
  const cols = ['TipoAliquotaId', 'TaxCode', 'Rate', 'DataInicial', 'DataFinal'].map(c => col(d, c));
  const params = cols.map((_, i) => d.param(i)).join(', ');
  return {
    sql: `INSERT INTO ${ap} (${cols.join(', ')}) VALUES (${params})`,
    paramCount: 5,
  };
}

export function updateDefaultRate(d: DbDialect, schema?: string): { sql: string; paramCount: number } {
  const ap = t(d, 'AliquotaPadrao', schema);
  return {
    sql: `UPDATE ${ap} SET ${col(d, 'Rate')} = ${d.param(0)}, ${col(d, 'DataInicial')} = ${d.param(1)}, ${col(d, 'DataFinal')} = ${d.param(2)} WHERE ${col(d, 'TipoAliquotaId')} = ${d.param(3)}`,
    paramCount: 4,
  };
}
