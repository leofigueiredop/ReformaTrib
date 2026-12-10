import { config } from 'dotenv';
import { resolve, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));
config({ path: resolve(__dirname, '../../.env') });

export interface BrainConfig {
  httpPort: number;
  socketPort: number;
  brainToken: string;
  mcpPath: string;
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

export function readConfig(): BrainConfig {
  return {
    httpPort: envInt('HTTP_PORT', 3010),
    socketPort: envInt('SOCKET_PORT', 3011),
    brainToken: env('BRAIN_TOKEN', 'dev-token-change-me'),
    mcpPath: env('MCP_PATH', '/mcp'),
  };
}
