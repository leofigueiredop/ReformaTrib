import { appendFileSync } from 'fs';
import { resolve, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const LOG_PATH = resolve(__dirname, '../../../audit-log.jsonl');

interface AuditEntry {
  timestamp: string;
  tenantId: string;
  tool: string;
  confirm: string;
  sql?: string | string[];
  params?: unknown[];
  result?: unknown;
  error?: string;
}

export function auditLog(entry: AuditEntry): void {
  const line = JSON.stringify({ ...entry, timestamp: new Date().toISOString() }) + '\n';
  appendFileSync(LOG_PATH, line, 'utf8');
}
