import type { Hub } from '../hub.js';
import { queryAgent } from '../agent-pool.js';
import {
  getDialect, listFormulas, getFormula, getFormulaVariables, getFormulaUsage,
  listDefaultRates, getDefaultRate, insertDefaultRate, updateDefaultRate,
  listCstClassifications, listCstClassificationLines, getCstClassificationLines,
  getTableColumns, getSpecificTableColumns,
} from '@rnv/shared';
import { auditLog } from '../audit.js';
import { z } from 'zod';

export function registerDomainTools(server: any, hub: Hub): void {

  server.registerTool(
    'sapb1_read_formulas',
    {
      title: 'Ler Fórmulas de Imposto SAP B1',
      description: 'Lê fórmulas OFML/FML1 com variáveis e dependências. Use para entender a cadeia de cálculo (ICMS→IPI/PIS/COFINS→CBS/IBS).',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        fmlId: z.number().optional().describe('ID da fórmula (ex: 22=ICMS, 61=CBS). Se omitido, lista todas.'),
        includeVariables: z.boolean().default(true).describe('Incluir variáveis FML1.'),
        includeUsage: z.boolean().default(false).describe('Incluir famílias que usam esta fórmula.'),
      }),
      annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async (params: { tenantId?: string; fmlId?: number; includeVariables: boolean; includeUsage: boolean }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      try {
        if (!params.fmlId) {
          const q = listFormulas(d, schema);
          const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: q.params });
          return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
        }

        const fmlQ = getFormula(d, schema);
        const fmlRows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: fmlQ.sql, params: [params.fmlId] });

        if (!fmlRows?.length) {
          return { content: [{ type: 'text', text: `Fórmula ${params.fmlId} não encontrada.` }] };
        }

        const result: any = { formula: fmlRows[0] };

        if (params.includeVariables) {
          const varQ = getFormulaVariables(d, schema);
          result.variables = await queryAgent(hub, params.tenantId, 'QUERY', { sql: varQ.sql, params: [params.fmlId] });
        }

        if (params.includeUsage) {
          const useQ = getFormulaUsage(d, schema);
          result.usedBy = await queryAgent(hub, params.tenantId, 'QUERY', { sql: useQ.sql, params: [params.fmlId] });
        }

        return { content: [{ type: 'text', text: JSON.stringify(result, null, 2) }] };
      } catch (err) {
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_read_default_rates',
    {
      title: 'Ler Alíquotas Padrão (AliquotaPadrao)',
      description: 'Lê alíquotas padrão globais com vigência (5 linhas: CBS, IBS-UF, etc). Usado na virada 2027.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        typeId: z.number().optional().describe('ID do tipo (1=Fixa, 2=Padrão, 3=Sem Alíquota, 4=Uniforme Nacional, 5=Uniforme Setorial).'),
      }),
      annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async (params: { tenantId?: string; typeId?: number }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      try {
        const q = params.typeId ? getDefaultRate(d, schema) : listDefaultRates(d, schema);
        const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: params.typeId ? [params.typeId] : [] });
        return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
      } catch (err) {
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_write_default_rate',
    {
      title: 'Criar/Atualizar Alíquota Padrão',
      description: 'Insere ou atualiza linha de AliquotaPadrao (virada 2027). confirm="NO" para preview.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        confirm: z.enum(['NO', 'YES']).describe('NO=preview, YES=executar.'),
        action: z.enum(['INSERT', 'UPDATE']).describe('INSERT para nova linha, UPDATE para alterar.'),
        typeId: z.number().describe('ID do tipo (1-5).'),
        taxCode: z.string().optional().describe('Código de imposto (obrigatório para INSERT).'),
        rate: z.number().describe('Alíquota (ex: 0.9 para 0.9%).'),
        startDate: z.string().describe('Data início vigência (YYYY-MM-DD).'),
        endDate: z.string().describe('Data fim vigência (YYYY-MM-DD).'),
      }),
      annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false },
    },
    async (params: { tenantId?: string; confirm: 'NO' | 'YES'; action: 'INSERT' | 'UPDATE'; typeId: number; taxCode?: string; rate: number; startDate: string; endDate: string }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      if (params.action === 'INSERT' && !params.taxCode) {
        return { content: [{ type: 'text', text: 'Erro: taxCode obrigatório para INSERT.' }] };
      }

      const q = params.action === 'INSERT' ? insertDefaultRate(d, schema) : updateDefaultRate(d, schema);
      const sqlParams = params.action === 'INSERT'
        ? [params.typeId, params.taxCode, params.rate, params.startDate, params.endDate]
        : [params.rate, params.startDate, params.endDate, params.typeId];

      if (params.confirm === 'NO') {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_default_rate', confirm: 'NO', sql: q.sql, params: sqlParams });
        return { content: [{ type: 'text', text: `PREVIEW (confirm=NO):\n\n-- Params: ${JSON.stringify(sqlParams)}\n${q.sql}\n\nPara executar, reenvie com confirm="YES".` }] };
      }

      try {
        const r = await queryAgent(hub, params.tenantId, 'MUTATE', { sql: q.sql, params: sqlParams });
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_default_rate', confirm: 'YES', sql: q.sql, params: sqlParams, result: r });
        return { content: [{ type: 'text', text: `${params.action} AliquotaPadrao executado. rowsAffected: ${r?.rowsAffected ?? 0}` }] };
      } catch (err) {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_default_rate', confirm: 'YES', sql: q.sql, error: err instanceof Error ? err.message : String(err) });
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_read_cst_classification',
    {
      title: 'Ler Classificação CST (TributacaoCclass)',
      description: 'Lê CST e cClassTrib com percentuais de redução (pRedIBS, pRedCBS).',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        includeLines: z.boolean().default(true).describe('Incluir linhas com cClassTrib e percentuais.'),
      }),
      annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async (params: { tenantId?: string; includeLines: boolean }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      try {
        if (!params.includeLines) {
          const q = listCstClassifications(d, schema);
          const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: q.params });
          return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
        }

        const q = getCstClassificationLines(d, schema);
        const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: q.params });
        return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
      } catch (err) {
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_inspect_schema',
    {
      title: 'Inspecionar Schema do Banco',
      description: 'Lista colunas de tabelas SAP B1 para validar nomes antes de operações. Use para verificar estrutura real.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        table: z.string().optional().describe('Nome da tabela (ex: "OSTC", "TCD3"). Se omitido, lista todas.'),
      }),
      annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async (params: { tenantId?: string; table?: string }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      try {
        const q = params.table
          ? getSpecificTableColumns(d, params.table, schema)
          : getTableColumns(d, schema);
        const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: q.params });

        if (params.table && !rows?.length) {
          return { content: [{ type: 'text', text: `Tabela "${params.table}" não encontrada ou sem colunas.` }] };
        }

        return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
      } catch (err) {
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );
}
