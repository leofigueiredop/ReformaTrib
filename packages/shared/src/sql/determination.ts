import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function listDeterminations(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcd1 = t(d, 'TCD1', schema);
  return {
    sql: `SELECT ${col(d, 'AbsId')}, ${col(d, 'Name')} FROM ${tcd1} ORDER BY ${col(d, 'AbsId')}`,
    params: [],
  };
}

export function getDeterminationTree(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcd1 = t(d, 'TCD1', schema);
  const tcd2 = t(d, 'TCD2', schema);
  const tcd3 = t(d, 'TCD3', schema);
  const tcd5 = t(d, 'TCD5', schema);
  return {
    sql: `SELECT
      c1.${col(d, 'AbsId')} AS ${col(d, 'Tcd1Id')},
      c1.${col(d, 'Name')} AS ${col(d, 'Tcd1Name')},
      c2.${col(d, 'AbsId')} AS ${col(d, 'Tcd2Id')},
      c2.${col(d, 'Name')} AS ${col(d, 'Tcd2Name')},
      c3.${col(d, 'AbsId')} AS ${col(d, 'Tcd3Id')},
      c3.${col(d, 'EfctFrom')},
      c3.${col(d, 'EfctTo')},
      c3.${col(d, 'TaxCode')}
    FROM ${tcd1} c1
    JOIN ${tcd2} c2 ON c2.${col(d, 'Tcd1Id')} = c1.${col(d, 'AbsId')}
    JOIN ${tcd3} c3 ON c3.${col(d, 'Tcd2Id')} = c2.${col(d, 'AbsId')}
    ORDER BY c1.${col(d, 'AbsId')}, c2.${col(d, 'AbsId')}, c3.${col(d, 'EfctFrom')}`,
    params: [],
  };
}

export function getDeterminationByTaxCode(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcd1 = t(d, 'TCD1', schema);
  const tcd2 = t(d, 'TCD2', schema);
  const tcd3 = t(d, 'TCD3', schema);
  return {
    sql: `SELECT
      c1.${col(d, 'AbsId')} AS ${col(d, 'Tcd1Id')},
      c1.${col(d, 'Name')} AS ${col(d, 'Tcd1Name')},
      c2.${col(d, 'AbsId')} AS ${col(d, 'Tcd2Id')},
      c2.${col(d, 'Name')} AS ${col(d, 'Tcd2Name')},
      c3.${col(d, 'AbsId')} AS ${col(d, 'Tcd3Id')},
      c3.${col(d, 'EfctFrom')},
      c3.${col(d, 'EfctTo')},
      c3.${col(d, 'TaxCode')}
    FROM ${tcd3} c3
    JOIN ${tcd2} c2 ON c2.${col(d, 'AbsId')} = c3.${col(d, 'Tcd2Id')}
    JOIN ${tcd1} c1 ON c1.${col(d, 'AbsId')} = c2.${col(d, 'Tcd1Id')}
    WHERE c3.${col(d, 'TaxCode')} = ${d.param(0)}
    ORDER BY c3.${col(d, 'EfctFrom')}`,
    params: [],
  };
}

export function getDeterminationByTcd2(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcd3 = t(d, 'TCD3', schema);
  return {
    sql: `SELECT ${col(d, 'AbsId')}, ${col(d, 'EfctFrom')}, ${col(d, 'EfctTo')}, ${col(d, 'TaxCode')} FROM ${tcd3} WHERE ${col(d, 'Tcd2Id')} = ${d.param(0)} ORDER BY ${col(d, 'EfctFrom')}`,
    params: [],
  };
}

export function getTcd5Details(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  const tcd5 = t(d, 'TCD5', schema);
  return {
    sql: `SELECT ${col(d, 'AbsId')}, ${col(d, 'Tcd3Id')}, ${col(d, 'FieldId')}, ${col(d, 'Value')} FROM ${tcd5} WHERE ${col(d, 'Tcd3Id')} = ${d.param(0)}`,
    params: [],
  };
}
