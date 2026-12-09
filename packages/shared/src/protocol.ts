export interface AgentRegistration {
  tenantId: string;
  dbType: 'hana' | 'mssql';
  agentVersion: string;
  schema?: string;
}

export interface QueryPayload {
  requestId: string;
  sql: string;
  params?: unknown[];
}

export interface QueryResult {
  requestId: string;
  rows?: any[];
  error?: string;
}

export interface MutatePayload {
  requestId: string;
  sql: string;
  params?: unknown[];
}

export interface MutateResult {
  requestId: string;
  rowsAffected?: number;
  error?: string;
}

export interface SLRelayPayload {
  requestId: string;
  url: string;
  method: string;
  headers?: Record<string, string>;
  body?: string;
}

export interface SLRelayResult {
  requestId: string;
  result?: { status: number; text: string; setCookies: string[] };
  error?: string;
}

export interface HeartbeatPayload {
  tenantId: string;
  status: 'alive';
}

export interface AgentInfo {
  id: string;
  tenantId: string;
  dbType: 'hana' | 'mssql';
  schema?: string;
  agentVersion: string;
  connectedAt: number;
  lastHeartbeat: number;
}
