import type { DbDialect } from './dialect.js';

function t(d: DbDialect, table: string, schema?: string): string {
  return d.quoteTable(schema, table);
}

function col(d: DbDialect, name: string): string {
  return d.quoteId(name);
}

export function getTableColumnsHana(schema?: string): { sql: string; params: unknown[] } {
  return {
    sql: `SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE, DEFAULT_VALUE
          FROM SYS.TABLE_COLUMNS
          WHERE SCHEMA_NAME = ?
          ORDER BY TABLE_NAME, POSITION`,
    params: schema ? [schema] : [],
  };
}

export function getTableColumnsMssql(): { sql: string; params: unknown[] } {
  return {
    sql: `SELECT t.name AS TABLE_NAME, c.name AS COLUMN_NAME,
                 ty.name AS DATA_TYPE, c.max_length AS LENGTH,
                 c.is_nullable AS IS_NULLABLE,
                 OBJECT_DEFINITION(c.default_object_id) AS DEFAULT_VALUE
          FROM sys.tables t
          JOIN sys.columns c ON c.object_id = t.object_id
          JOIN sys.types ty ON ty.user_type_id = c.user_type_id
          WHERE t.is_ms_shipped = 0
          ORDER BY t.name, c.column_id`,
    params: [],
  };
}

export function getTableColumns(d: DbDialect, schema?: string): { sql: string; params: unknown[] } {
  if (d.name === 'hana') return getTableColumnsHana(schema);
  return getTableColumnsMssql();
}

export function getSpecificTableColumns(d: DbDialect, tableName: string, schema?: string): { sql: string; params: unknown[] } {
  if (d.name === 'hana') {
    return {
      sql: `SELECT COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE
            FROM SYS.TABLE_COLUMNS
            WHERE SCHEMA_NAME = ? AND TABLE_NAME = ?
            ORDER BY POSITION`,
      params: [schema, tableName],
    };
  }
  return {
    sql: `SELECT c.name AS COLUMN_NAME, ty.name AS DATA_TYPE,
                 c.max_length AS LENGTH, c.is_nullable AS IS_NULLABLE
          FROM sys.tables t
          JOIN sys.columns c ON c.object_id = t.object_id
          JOIN sys.types ty ON ty.user_type_id = c.user_type_id
          WHERE t.name = ?
          ORDER BY c.column_id`,
    params: [tableName],
  };
}
