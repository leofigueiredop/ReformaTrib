import { config } from 'dotenv';
import { resolve, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));

config({ path: resolve(__dirname, '../../.env') });

export interface AgentConfig {
  brainUrl: string;
  brainToken: string;
  tenantId: string;
  dbType: 'hana' | 'mssql';
  hana?: {
    host: string;
    port: number;
    user: string;
    password: string;
    schema: string;
    database?: string;
  };
  mssql?: {
    server: string;
    port: number;
    user: string;
    password: string;
    database: string;
  };
}

function env(key: string, fallback?: string): string {
  const v = process.env[key];
  if (v !== undefined && v !== '') return v;
  if (fallback !== undefined) return fallback;
  throw new Error(`Variável de ambiente ${key} não configurada`);
}

function envInt(key: string, fallback: number): number {
  const v = process.env[key];
  if (v !== undefined && v !== '') return parseInt(v, 10);
  return fallback;
}

export function readConfig(): AgentConfig {
  const dbType = env('DB_TYPE', 'hana') as 'hana' | 'mssql';

  const cfg: AgentConfig = {
    brainUrl: env('BRAIN_URL'),
    brainToken: env('BRAIN_TOKEN'),
    tenantId: env('TENANT_ID', 'default'),
    dbType,
  };

  if (dbType === 'hana') {
    cfg.hana = {
      host: env('HANA_HOST'),
      port: envInt('HANA_PORT', 30015),
      user: env('HANA_USER'),
      password: env('HANA_PASSWORD'),
      schema: env('HANA_SCHEMA'),
      database: process.env.HANA_DATABASE || undefined,
    };
  } else {
    cfg.mssql = {
      server: env('MSSQL_SERVER'),
      port: envInt('MSSQL_PORT', 1433),
      user: env('MSSQL_USER'),
      password: env('MSSQL_PASSWORD'),
      database: env('MSSQL_DATABASE'),
    };
  }

  return cfg;
}
