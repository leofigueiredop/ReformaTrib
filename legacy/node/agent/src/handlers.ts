import type { Socket } from 'socket.io-client';
import type { DbAdapter } from './db/types.js';
import { validateMutation } from './mutation-guard.js';

export function registerHandlers(socket: Socket, db: DbAdapter): void {
  socket.on('QUERY', async (data: { requestId?: unknown; sql?: unknown; params?: unknown }) => {
    if (!data || typeof data.requestId !== 'string' || typeof data.sql !== 'string') return;
    const requestId = data.requestId;
    try {
      const rows = await db.query(data.sql, Array.isArray(data.params) ? data.params : undefined);
      if (socket.connected) socket.emit('QUERY_RESULT', { requestId, rows });
    } catch (err) {
      if (socket.connected) {
        socket.emit('QUERY_RESULT', { requestId, error: err instanceof Error ? err.message : 'Query falhou' });
      }
    }
  });

  socket.on('MUTATE', async (data: { requestId?: unknown; sql?: unknown; params?: unknown }) => {
    if (!data || typeof data.requestId !== 'string' || typeof data.sql !== 'string') return;
    const requestId = data.requestId;
    try {
      const guard = validateMutation(data.sql);
      if (!guard.ok) {
        throw new Error(`MutationGuard: ${guard.reason}`);
      }
      const result = await db.mutate(data.sql, Array.isArray(data.params) ? data.params : undefined);
      if (socket.connected) socket.emit('MUTATE_RESULT', { requestId, rowsAffected: result.rowsAffected });
    } catch (err) {
      if (socket.connected) {
        socket.emit('MUTATE_RESULT', { requestId, error: err instanceof Error ? err.message : 'Mutação falhou' });
      }
    }
  });

  socket.on('SL_RELAY', async (data: { requestId?: unknown; url?: unknown; method?: unknown; headers?: unknown; body?: unknown }) => {
    if (!data || typeof data.requestId !== 'string' || typeof data.url !== 'string') return;
    const requestId = data.requestId;
    try {
      const resp = await fetch(data.url, {
        method: (typeof data.method === 'string' ? data.method : 'GET'),
        headers: (data.headers && typeof data.headers === 'object' ? data.headers as Record<string, string> : undefined),
        body: (typeof data.body === 'string' ? data.body : undefined),
      });
      const text = await resp.text();
      const setCookies = resp.headers.getSetCookie?.() ?? [];
      if (socket.connected) {
        socket.emit('SL_RELAY_RESULT', { requestId, result: { status: resp.status, text, setCookies } });
      }
    } catch (err) {
      if (socket.connected) {
        socket.emit('SL_RELAY_RESULT', { requestId, error: err instanceof Error ? err.message : 'SL relay falhou' });
      }
    }
  });
}
