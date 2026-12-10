export interface DbDialect {
  readonly name: 'hana' | 'mssql';
  quoteId(name: string): string;
  quoteTable(schema: string | undefined, table: string): string;
  top(n: number): string;
  param(index: number): string;
  lockTimeout(ms: number): string;
}

export const hanaDialect: DbDialect = {
  name: 'hana',
  quoteId(name: string): string {
    return `"${name.replace(/"/g, '""')}"`;
  },
  quoteTable(schema: string | undefined, table: string): string {
    const t = `"${table.replace(/"/g, '""')}"`;
    if (!schema) return t;
    return `"${schema.replace(/"/g, '""')}".${t}`;
  },
  top(_n: number): string {
    return '';
  },
  param(_index: number): string {
    return '?';
  },
  lockTimeout(_ms: number): string {
    return '';
  },
};

export const mssqlDialect: DbDialect = {
  name: 'mssql',
  quoteId(name: string): string {
    return `[${name.replace(/]/g, ']]')}]`;
  },
  quoteTable(_schema: string | undefined, table: string): string {
    return `[${table.replace(/]/g, ']]')}]`;
  },
  top(n: number): string {
    return `TOP ${n} `;
  },
  param(index: number): string {
    return `@p${index}`;
  },
  lockTimeout(ms: number): string {
    return `SET LOCK_TIMEOUT ${ms}; `;
  },
};

export function getDialect(dbType: 'hana' | 'mssql'): DbDialect {
  return dbType === 'hana' ? hanaDialect : mssqlDialect;
}
