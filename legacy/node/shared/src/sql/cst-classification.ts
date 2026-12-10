import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function listCstClassifications(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tc = t(d, 'TributacaoCclass', schema);
  return {
    sql: `SELECT ${col(d, 'Id')}, ${col(d, 'CST')}, ${col(d, 'DescricaoCST')} FROM ${tc} ORDER BY ${col(d, 'Id')}`,
    params: [],
  };
}

export function listCstClassificationLines(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcl = t(d, 'TributacaoCclassLinha', schema);
  return {
    sql: `SELECT ${col(d, 'Id')}, ${col(d, 'TributacaoId')}, ${col(d, 'cClassTrib')}, ${col(d, 'DescricaoClassTrib')}, ${col(d, 'pRedIBS')}, ${col(d, 'pRedCBS')} FROM ${tcl} ORDER BY ${col(d, 'cClassTrib')}`,
    params: [],
  };
}

export function getCstClassificationLines(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcl = t(d, 'TributacaoCclassLinha', schema);
  const tc = t(d, 'TributacaoCclass', schema);
  return {
    sql: `SELECT l.${col(d, 'Id')}, l.${col(d, 'TributacaoId')}, l.${col(d, 'cClassTrib')}, l.${col(d, 'DescricaoClassTrib')}, l.${col(d, 'pRedIBS')}, l.${col(d, 'pRedCBS')}, c.${col(d, 'CST')}, c.${col(d, 'DescricaoCST')} AS ${col(d, 'CstName')} FROM ${tcl} l LEFT JOIN ${tc} c ON c.${col(d, 'Id')} = l.${col(d, 'TributacaoId')} ORDER BY l.${col(d, 'cClassTrib')}`,
    params: [],
  };
}
