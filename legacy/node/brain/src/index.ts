import { createServer as createHttpServer } from 'http';
import express from 'express';
import { McpServer } from '@modelcontextprotocol/sdk/server/mcp.js';
import { StreamableHTTPServerTransport } from '@modelcontextprotocol/sdk/server/streamableHttp.js';
import { readConfig } from './config.js';
import { Hub } from './hub.js';
import { registerReadTools } from './tools/read.js';
import { registerWriteTools } from './tools/write.js';
import { registerDomainTools } from './tools/domain.js';

async function main() {
  const config = readConfig();

  const mcpServer = new McpServer({
    name: 'rnv-mcp-sapb1',
    version: '1.0.0',
  });

  const app = express();
  app.use(express.json());

  const httpServer = createHttpServer(app);
  const hub = new Hub(httpServer, config.brainToken);

  registerReadTools(mcpServer, hub);
  registerWriteTools(mcpServer, hub);
  registerDomainTools(mcpServer, hub);

  app.post(config.mcpPath, async (req, res) => {
    const transport = new StreamableHTTPServerTransport({
      sessionIdGenerator: undefined,
      enableJsonResponse: true,
    });
    res.on('close', () => transport.close());
    await mcpServer.connect(transport);
    await transport.handleRequest(req, res, req.body);
  });

  app.get('/api/status', (_req, res) => {
    const agents = hub.listAgents();
    res.json({
      status: 'ok',
      agents: agents.map(a => ({
        tenantId: a.tenantId,
        dbType: a.dbType,
        schema: a.schema,
        version: a.agentVersion,
        lastHeartbeat: new Date(a.lastHeartbeat).toISOString(),
        connectedSince: new Date(a.connectedAt).toISOString(),
      })),
    });
  });

  app.get('/health', (_req, res) => {
    res.json({ status: 'ok', agents: hub.agents.size, uptime: process.uptime() });
  });

  httpServer.listen(config.httpPort, () => {
    console.log(`[Brain] MCP em http://0.0.0.0:${config.httpPort}${config.mcpPath}`);
    console.log(`[Brain] Socket.IO em http://0.0.0.0:${config.httpPort}/socket.io/`);
    console.log(`[Brain] Status em http://0.0.0.0:${config.httpPort}/api/status`);
    console.log(`[Brain] Aguardando agents...`);
  });
}

main().catch(err => {
  console.error(`[Brain] FATAL: ${err instanceof Error ? err.message : err}`);
  process.exit(1);
});
