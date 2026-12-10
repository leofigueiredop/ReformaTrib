import type { Hub } from './hub.js';

const DEFAULT_TIMEOUT_MS = 30_000;

interface PendingRequest {
  resolve: (data: any) => void;
  reject: (err: Error) => void;
  timer: NodeJS.Timeout;
}

const pending = new Map<string, PendingRequest>();

export function queryAgent(hub: Hub, tenantId: string | undefined, event: string, payload: Record<string, unknown>, timeoutMs = DEFAULT_TIMEOUT_MS): Promise<any> {
  const agent = hub.getAgent(tenantId);
  if (!agent) {
    return Promise.reject(new Error(`Nenhum agent conectado${tenantId ? ` para tenant "${tenantId}"` : ''}`));
  }

  const socket = hub.getSocket(agent.tenantId);
  if (!socket) {
    return Promise.reject(new Error('Socket do agent não encontrado'));
  }

  const requestId = `${event}_${Date.now()}_${Math.random().toString(36).slice(2, 8)}`;
  const resultEvent = event === 'QUERY' ? 'QUERY_RESULT' : event === 'MUTATE' ? 'MUTATE_RESULT' : 'SL_RELAY_RESULT';

  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => {
      pending.delete(requestId);
      reject(new Error(`Timeout: agent não respondeu ${event} em ${timeoutMs}ms`));
    }, timeoutMs);

    const handler = (data: { requestId: string; rows?: any[]; rowsAffected?: number; result?: any; error?: string }) => {
      if (data.requestId !== requestId) return;
      socket.off(resultEvent, handler);
      clearTimeout(timer);
      pending.delete(requestId);
      if (data.error) reject(new Error(data.error));
      else resolve(data.rows ?? data.result ?? { rowsAffected: data.rowsAffected });
    };

    pending.set(requestId, { resolve: handler, reject, timer });
    socket.on(resultEvent, handler);
    socket.emit(event, { ...payload, requestId });
  });
}
