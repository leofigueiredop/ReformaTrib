import { MUTATION_TABLES } from '@rnv/shared';

const ALLOWED_OPS = /^\s*(INSERT\s+INTO|UPDATE)\s/i;
const FORBIDDEN_OPS = /\b(DROP|DELETE|TRUNCATE|ALTER|GRANT|REVOKE|EXEC|EXECUTE|CALL|MERGE|UPSERT)\b/i;

export function validateMutation(sql: string): { ok: boolean; reason?: string } {
  if (typeof sql !== 'string' || !sql.trim()) {
    return { ok: false, reason: 'SQL vazio' };
  }

  if (FORBIDDEN_OPS.test(sql)) {
    return { ok: false, reason: `Operação proibida detectada` };
  }

  if (!ALLOWED_OPS.test(sql)) {
    return { ok: false, reason: 'Apenas INSERT INTO e UPDATE são permitidos' };
  }

  const tableMatch = sql.match(/(?:INSERT\s+INTO|UPDATE)\s+("([^"]+)"|`([^`]+)`|\[([^\]]+)\]|(\w+))/i);
  if (!tableMatch) {
    return { ok: false, reason: 'Não foi possível identificar a tabela alvo' };
  }

  const tableName = (tableMatch[2] || tableMatch[3] || tableMatch[4] || tableMatch[5] || '').toUpperCase();
  const allowed = MUTATION_TABLES as readonly string[];
  if (!allowed.includes(tableName)) {
    return { ok: false, reason: `Tabela "${tableName}" não está na whitelist (${allowed.join(', ')})` };
  }

  return { ok: true };
}
