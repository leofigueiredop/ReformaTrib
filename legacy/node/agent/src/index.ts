import { io } from 'socket.io-client';
import { readConfig } from './config.js';
import { HanaAdapter } from './db/hana.js';
import { SqlServerAdapter } from './db/mssql.js';
import { registerHandlers } from './handlers.js';
import type { DbAdapter } from './db/types.js';

const AGENT_VERSION = '1.0.0';

async function main() {
  const config = readConfig();

  let db: DbAdapter;
  if (config.dbType === 'hana' && config.hana) {
    db = new HanaAdapter(config.hana);
    console.log(`[Agent] DB: HANA ${config.hana.host}:${config.hana.port} schema=${config.hana.schema}`);
  } else if (config.dbType === 'mssql' && config.mssql) {
    db = new SqlServerAdapter(config.mssql);
    console.log(`[Agent] DB: SQL Server ${config.mssql.server}:${config.mssql.port} db=${config.mssql.database}`);
  } else {
    console.error('[Agent] Configuração de banco inválida. DB_TYPE deve ser "hana" ou "mssql".');
    process.exit(1);
  }

  const socket = io(config.brainUrl, {
    auth: { token: config.brainToken, tenantId: config.tenantId },
    reconnection: true,
    reconnectionAttempts: Infinity,
    reconnectionDelay: 1000,
    reconnectionDelayMax: 30_000,
    timeout: 20_000,
  });

  socket.on('connect', () => {
    console.log(`[Agent] Conectado ao brain: ${socket.id}`);
    socket.emit('register', {
      tenantId: config.tenantId,
      dbType: config.dbType,
      agentVersion: AGENT_VERSION,
      schema: config.hana?.schema,
    });
  });

  socket.on('disconnect', (reason: string) => {
    console.warn(`[Agent] Desconectado do brain (${reason})`);
  });

  socket.on('connect_error', (err: Error) => {
    console.error(`[Agent] Erro de conexão com brain: ${err.message}`);
  });

  registerHandlers(socket, db);

  const heartbeat = setInterval(() => {
    if (socket.connected) {
      socket.emit('HEARTBEAT', { tenantId: config.tenantId, status: 'alive' });
    }
  }, 30_000);

  const shutdown = async () => {
    console.log('[Agent] Encerrando...');
    clearInterval(heartbeat);
    socket.disconnect();
    await db.close();
    process.exit(0);
  };

  process.on('SIGTERM', shutdown);
  process.on('SIGINT', shutdown);

  console.log(`[Agent] v${AGENT_VERSION} iniciado. Tenant: ${config.tenantId}. Aguardando comandos.`);
}

main().catch(err => {
  console.error(`[Agent] FATAL: ${err instanceof Error ? err.message : err}`);
  process.exit(1);
});
