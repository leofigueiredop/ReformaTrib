import type { Hub } from '../hub.js';
import { queryAgent } from '../agent-pool.js';
import {
  getDialect, listTaxCodes, getTaxCode, getTaxCodeFamilyWithNames,
  getTaxCodeRates, getDeterminationTree, getDeterminationByTaxCode,
  getDeterminationByTcd2, getTcd5Details,
} from '@rnv/shared';
import { z } from 'zod';

export function registerReadTools(server: any, hub: Hub): void {

  server.registerTool(
    'sapb1_read_tax_code',
    {
      title: 'Ler Código de Imposto SAP B1',
      description: 'Lê código de imposto com composição completa: OSTC + família (OTFC/TFC1 com nomes de tipo) + alíquotas (OSTA). Use para consultar códigos existentes antes de criar novos.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente. Opcional — usa o primeiro conectado.'),
        code: z.string().optional().describe('Código específico (ex: "5102002R"). Se omitido, lista os primeiros 200.'),
        includeFamily: z.boolean().default(true).describe('Incluir composição da família (TFC1).'),
        includeRates: z.boolean().default(true).describe('Incluir alíquotas OSTA com vigência.'),
      }),
      annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async (params: { tenantId?: string; code?: string; includeFamily: boolean; includeRates: boolean }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      try {
        if (!params.code) {
          const q = listTaxCodes(d, schema);
          const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: q.params });
          return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
        }

        const codeQ = getTaxCode(d, schema);
        const codeRows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: codeQ.sql, params: [params.code] });

        if (!codeRows?.length) {
          return { content: [{ type: 'text', text: `Código "${params.code}" não encontrado.` }] };
        }

        const result: any = { taxCode: codeRows[0] };

        if (params.includeFamily && codeRows[0].TfcId) {
          const famQ = getTaxCodeFamilyWithNames(d, codeRows[0].TfcId, schema);
          result.family = await queryAgent(hub, params.tenantId, 'QUERY', { sql: famQ.sql, params: famQ.params });
        }

        if (params.includeRates) {
          const rateQ = getTaxCodeRates(d, schema);
          result.rates = await queryAgent(hub, params.tenantId, 'QUERY', { sql: rateQ.sql, params: [params.code] });
        }

        return { content: [{ type: 'text', text: JSON.stringify(result, null, 2) }] };
      } catch (err) {
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_read_determination',
    {
      title: 'Ler Determinação de Código de Imposto',
      description: 'Lê regras de determinação (TCD1→TCD2→TCD3→TCD5). Mostra quais códigos são usados em quais condições e suas vigências.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        taxCode: z.string().optional().describe('Filtra por código de imposto.'),
        tcd2Id: z.number().optional().describe('Filtra linhas TCD3 por TCD2 específico.'),
        includeDetails: z.boolean().default(false).describe('Incluir detalhes TCD5 para cada linha.'),
      }),
      annotations: { readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async (params: { tenantId?: string; taxCode?: string; tcd2Id?: number; includeDetails: boolean }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      try {
        if (params.taxCode) {
          const q = getDeterminationByTaxCode(d, schema);
          const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: [params.taxCode] });

          if (params.includeDetails && rows?.length) {
            for (const row of rows) {
              const detQ = getTcd5Details(d, schema);
              row.details = await queryAgent(hub, params.tenantId, 'QUERY', { sql: detQ.sql, params: [row.Tcd3Id] });
            }
          }
          return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
        }

        if (params.tcd2Id) {
          const q = getDeterminationByTcd2(d, schema);
          const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: [params.tcd2Id] });
          return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
        }

        const q = getDeterminationTree(d, schema);
        const rows = await queryAgent(hub, params.tenantId, 'QUERY', { sql: q.sql, params: q.params });
        return { content: [{ type: 'text', text: JSON.stringify(rows, null, 2) }] };
      } catch (err) {
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );
}
