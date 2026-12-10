import { createServer as createHttpServer } from 'http';
import { Server as SocketIOServer } from 'socket.io';
import type { AgentInfo, AgentRegistration } from '@rnv/shared';

export class Hub {
  readonly agents = new Map<string, AgentInfo>();
  private io: SocketIOServer;
  private token: string;

  constructor(httpServer: ReturnType<typeof createHttpServer>, token: string) {
    this.token = token;
    this.io = new SocketIOServer(httpServer, {
      cors: { origin: '*' },
      path: '/socket.io',
    });
    this.setupHandlers();
  }

  private setupHandlers(): void {
    this.io.use((socket, next) => {
      const token = socket.handshake.auth?.token;
      if (token !== this.token) {
        return next(new Error('Token inválido'));
      }
      next();
    });

    this.io.on('connection', (socket) => {
      console.log(`[Hub] Agent conectado: ${socket.id}`);

      socket.on('register', (data: AgentRegistration) => {
        const info: AgentInfo = {
          id: socket.id,
          tenantId: data.tenantId || 'default',
          dbType: data.dbType || 'hana',
          schema: data.schema,
          agentVersion: data.agentVersion || 'unknown',
          connectedAt: Date.now(),
          lastHeartbeat: Date.now(),
        };
        this.agents.set(info.tenantId, info);
        console.log(`[Hub] Agent registrado: tenant=${info.tenantId} db=${info.dbType} schema=${info.schema || '-'}`);
      });

      socket.on('HEARTBEAT', (data: { tenantId: string }) => {
        const agent = this.agents.get(data.tenantId);
        if (agent) agent.lastHeartbeat = Date.now();
      });

      socket.on('disconnect', () => {
        for (const [tenantId, info] of this.agents.entries()) {
          if (info.id === socket.id) {
            this.agents.delete(tenantId);
            console.log(`[Hub] Agent removido: tenant=${tenantId}`);
          }
        }
      });
    });
  }

  getSocket(tenantId: string) {
    const agent = this.agents.get(tenantId) || this.agents.values().next().value;
    if (!agent) return null;
    return this.io.sockets.sockets.get(agent.id) || null;
  }

  getAgent(tenantId?: string): AgentInfo | null {
    if (tenantId) return this.agents.get(tenantId) || null;
    return this.agents.values().next().value || null;
  }

  listAgents(): AgentInfo[] {
    return [...this.agents.values()];
  }
}
