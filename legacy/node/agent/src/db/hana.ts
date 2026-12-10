import hdb from 'hdb';
import type { DbAdapter } from './types.js';

interface HanaConfig {
  host: string;
  port: number;
  user: string;
  password: string;
  schema: string;
  database?: string;
}

const CONNECT_TIMEOUT_MS = 8_000;
const QUERY_TIMEOUT_MS = 75_000;

function decodeBlobs(rows: any[]): any[] {
  return rows.map(row => {
    const decoded: Record<string, any> = {};
    for (const [k, v] of Object.entries(row)) {
      if (Buffer.isBuffer(v)) {
        decoded[k] = v.toString('utf8');
      } else {
        decoded[k] = v;
      }
    }
    return decoded;
  });
}

export class HanaAdapter implements DbAdapter {
  private client: any = null;
  private connectPromise: Promise<any> | null = null;
  private schema: string;
  private config: HanaConfig;

  constructor(config: HanaConfig) {
    this.config = config;
    this.schema = config.schema;
  }

  private async connect(): Promise<any> {
    if (this.client) return this.client;
    if (this.connectPromise) return this.connectPromise;

    this.connectPromise = new Promise<any>((resolve, reject) => {
      const client = hdb.createClient({
        host: this.config.host,
        port: this.config.port,
        user: this.config.user,
        password: this.config.password,
        ...(this.config.database ? { dbName: this.config.database } : {}),
      });

      const timer = setTimeout(() => {
        try { client.destroy(); } catch {}
        reject(new Error('HANA: timeout na conexão'));
      }, CONNECT_TIMEOUT_MS);

      client.on('error', () => { this.client = null; });
      client.on('close', () => { this.client = null; });

      client.connect((err: Error | null) => {
        clearTimeout(timer);
        if (err) {
          this.connectPromise = null;
          return reject(new Error(`HANA: falha ao conectar: ${err.message}`));
        }
        client.exec(`SET SCHEMA "${this.schema.replace(/"/g, '""')}"`, (schemaErr: Error | null) => {
          if (schemaErr) {
            this.connectPromise = null;
            try { client.end(); } catch {}
            return reject(new Error('HANA: falha ao selecionar schema'));
          }
          this.client = client;
          this.connectPromise = null;
          resolve(client);
        });
      });
    });

    return this.connectPromise;
  }

  async query(sql: string, params?: unknown[]): Promise<any[]> {
    const client = await this.connect();
    return new Promise<any[]>((resolve, reject) => {
      const timer = setTimeout(() => {
        reject(new Error('HANA: timeout na query'));
      }, QUERY_TIMEOUT_MS);

      const cb = (err: Error | null, rows: any[]) => {
        clearTimeout(timer);
        if (err) return reject(new Error(`HANA: query falhou: ${err.message}`));
        resolve(decodeBlobs(rows || []));
      };

      if (!params || params.length === 0) {
        client.exec(sql, cb);
      } else {
        client.prepare(sql, (prepErr: Error | null, stmt: any) => {
          if (prepErr) {
            clearTimeout(timer);
            return reject(new Error(`HANA: prepare falhou: ${prepErr.message}`));
          }
          stmt.exec(params, (execErr: Error | null, result: any[]) => {
            try { stmt.drop(); } catch {}
            cb(execErr, result);
          });
        });
      }
    });
  }

  async mutate(sql: string, params?: unknown[]): Promise<{ rowsAffected: number }> {
    const client = await this.connect();
    return new Promise<{ rowsAffected: number }>((resolve, reject) => {
      const timer = setTimeout(() => {
        reject(new Error('HANA: timeout na mutação'));
      }, QUERY_TIMEOUT_MS);

      const cb = (err: Error | null, affected: number) => {
        clearTimeout(timer);
        if (err) return reject(new Error(`HANA: mutação falhou: ${err.message}`));
        resolve({ rowsAffected: affected || 0 });
      };

      if (!params || params.length === 0) {
        client.exec(sql, (err: Error | null, affected: number) => cb(err, affected));
      } else {
        client.prepare(sql, (prepErr: Error | null, stmt: any) => {
          if (prepErr) {
            clearTimeout(timer);
            return reject(new Error(`HANA: prepare falhou: ${prepErr.message}`));
          }
          stmt.exec(params, (execErr: Error | null, affected: number) => {
            try { stmt.drop(); } catch {}
            cb(execErr, affected);
          });
        });
      }
    });
  }

  async close(): Promise<void> {
    if (this.client) {
      try { this.client.end(); } catch {}
      this.client = null;
    }
  }
}
