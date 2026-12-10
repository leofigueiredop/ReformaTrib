import sql from 'mssql';
import type { DbAdapter } from './types.js';

interface MssqlConfig {
  server: string;
  port: number;
  user: string;
  password: string;
  database: string;
}

const QUERY_TIMEOUT_MS = 75_000;

export class SqlServerAdapter implements DbAdapter {
  private pool: sql.ConnectionPool | null = null;
  private config: MssqlConfig;

  constructor(config: MssqlConfig) {
    this.config = config;
  }

  private async getPool(): Promise<sql.ConnectionPool> {
    if (this.pool && this.pool.connected) return this.pool;
    this.pool = await sql.connect({
      server: this.config.server,
      port: this.config.port,
      user: this.config.user,
      password: this.config.password,
      database: this.config.database,
      options: { encrypt: false, trustServerCertificate: true },
      requestTimeout: QUERY_TIMEOUT_MS,
      connectionTimeout: 8_000,
    });
    return this.pool;
  }

  async query(sqlText: string, params?: unknown[]): Promise<any[]> {
    const pool = await this.getPool();
    const request = pool.request();
    if (params) {
      params.forEach((v, i) => request.input(`p${i}`, v));
    }
    const result = await request.query(sqlText);
    return result.recordset || [];
  }

  async mutate(sqlText: string, params?: unknown[]): Promise<{ rowsAffected: number }> {
    const pool = await this.getPool();
    const request = pool.request();
    if (params) {
      params.forEach((v, i) => request.input(`p${i}`, v));
    }
    const result = await request.query(sqlText);
    return { rowsAffected: result.rowsAffected?.[0] ?? 0 };
  }

  async close(): Promise<void> {
    if (this.pool) {
      await this.pool.close();
      this.pool = null;
    }
  }
}
