import type { Hub } from '../hub.js';
import { queryAgent } from '../agent-pool.js';
import {
  getDialect, checkTaxCodeExists, insertTaxCode, insertTaxFamily,
  insertTaxCodeFamily, insertDeterminationLine, updateDeterminationLine,
  insertRate, getDeterminationByTcd2,
} from '@rnv/shared';
import { auditLog } from '../audit.js';
import { z } from 'zod';

export function registerWriteTools(server: any, hub: Hub): void {

  server.registerTool(
    'sapb1_write_tax_code',
    {
      title: 'Criar Código de Imposto SAP B1',
      description: 'Cria código de imposto (OSTC + família OTFC/TFC1). confirm="NO" para preview, confirm="YES" para executar.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        confirm: z.enum(['NO', 'YES']).describe('NO=preview, YES=executar.'),
        code: z.string().max(8).describe('Código do imposto (ex: "RT510003").'),
        name: z.string().describe('Nome descritivo.'),
        rate: z.number().default(0).describe('Alíquota padrão (ex: 19.5).'),
        tfcId: z.number().optional().describe('ID da família OTFC existente. Se omitido, cria nova.'),
        validForAR: z.string().default('Y').describe('"Y" ou "N" — válido para contas a receber.'),
        validForAP: z.string().default('Y').describe('"Y" ou "N" — válido para contas a pagar.'),
        familyLines: z.string().optional().describe('JSON array de linhas TFC1: [{"dispOrder":1,"typeId":33,"fmlId":22},...].'),
      }),
      annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false },
    },
    async (params: { tenantId?: string; confirm: 'NO' | 'YES'; code: string; name: string; rate: number; tfcId?: number; validForAR: string; validForAP: string; familyLines?: string }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;
      const sqls: string[] = [];
      const allParams: unknown[][] = [];

      try {
        const existsQ = checkTaxCodeExists(d, schema);
        const existsCheck = await queryAgent(hub, params.tenantId, 'QUERY', { sql: existsQ.sql, params: [params.code] });
        if (existsCheck?.[0]?.Cnt > 0) {
          return { content: [{ type: 'text', text: `Código "${params.code}" já existe.` }] };
        }
      } catch {}

      const insQ = insertTaxCode(d, schema);
      sqls.push(insQ.sql);
      allParams.push([params.code, params.name, params.rate, params.tfcId ?? 0, params.validForAR, params.validForAP]);

      if (!params.tfcId && params.familyLines) {
        let lines: { dispOrder: number; typeId: number; fmlId: number }[];
        try { lines = JSON.parse(params.familyLines); } catch { return { content: [{ type: 'text', text: 'Erro: familyLines deve ser JSON válido.' }] }; }

        const newTfcId = Date.now() % 100000;
        const famQ = insertTaxFamily(d, schema);
        sqls.push(famQ.sql);
        allParams.push([newTfcId, params.code]);

        for (const line of lines) {
          const lineQ = insertTaxCodeFamily(d, schema);
          sqls.push(lineQ.sql);
          allParams.push([newTfcId, line.dispOrder, line.typeId, line.fmlId]);
        }

        const updSql = d.name === 'hana'
          ? `UPDATE ${d.quoteTable(schema, 'OSTC')} SET ${d.quoteId('TfcId')} = ${d.param(0)} WHERE ${d.quoteId('Code')} = ${d.param(1)}`
          : `UPDATE [OSTC] SET [TfcId] = @p0 WHERE [Code] = @p1`;
        sqls.push(updSql);
        allParams.push([newTfcId, params.code]);
      }

      if (params.confirm === 'NO') {
        const preview = sqls.map((s, i) => `-- Step ${i + 1}\n-- Params: ${JSON.stringify(allParams[i])}\n${s}`).join('\n\n');
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_tax_code', confirm: 'NO', sql: sqls, params: allParams.flat() });
        return { content: [{ type: 'text', text: `PREVIEW (confirm=NO):\n\n${preview}\n\nPara executar, reenvie com confirm="YES".` }] };
      }

      const results: any[] = [];
      try {
        for (let i = 0; i < sqls.length; i++) {
          const r = await queryAgent(hub, params.tenantId, 'MUTATE', { sql: sqls[i], params: allParams[i] });
          results.push({ step: i + 1, sql: sqls[i], rowsAffected: r?.rowsAffected ?? 0 });
        }
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_tax_code', confirm: 'YES', sql: sqls, params: allParams.flat(), result: results });
        return { content: [{ type: 'text', text: `Código "${params.code}" criado.\n\n${JSON.stringify(results, null, 2)}` }] };
      } catch (err) {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_tax_code', confirm: 'YES', sql: sqls, error: err instanceof Error ? err.message : String(err) });
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_write_determination',
    {
      title: 'Criar/Atualizar Linha de Determinação TCD3',
      description: 'Cria ou atualiza linha de determinação (TCD3 com vigência + código). confirm="NO" para preview.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        confirm: z.enum(['NO', 'YES']).describe('NO=preview, YES=executar.'),
        action: z.enum(['INSERT', 'UPDATE']).describe('INSERT para nova linha, UPDATE para alterar.'),
        tcd2Id: z.number().optional().describe('ID do TCD2 (obrigatório para INSERT).'),
        tcd3Id: z.number().optional().describe('ID do TCD3 (obrigatório para UPDATE).'),
        efctFrom: z.string().describe('Data início vigência (YYYY-MM-DD).'),
        efctTo: z.string().optional().default('').describe('Data fim vigência (YYYY-MM-DD). Vazio = indeterminado.'),
        taxCode: z.string().describe('Código de imposto.'),
      }),
      annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false },
    },
    async (params: { tenantId?: string; confirm: 'NO' | 'YES'; action: 'INSERT' | 'UPDATE'; tcd2Id?: number; tcd3Id?: number; efctFrom: string; efctTo: string; taxCode: string }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;

      if (params.action === 'INSERT' && !params.tcd2Id) {
        return { content: [{ type: 'text', text: 'Erro: tcd2Id obrigatório para INSERT.' }] };
      }
      if (params.action === 'UPDATE' && !params.tcd3Id) {
        return { content: [{ type: 'text', text: 'Erro: tcd3Id obrigatório para UPDATE.' }] };
      }

      let previewExtra = '';
      if (params.tcd2Id) {
        try {
          const existingQ = getDeterminationByTcd2(d, schema);
          const existing = await queryAgent(hub, params.tenantId, 'QUERY', { sql: existingQ.sql, params: [params.tcd2Id] });
          if (existing?.length) {
            previewExtra = `\n\nVigências existentes para este TCD2:\n${JSON.stringify(existing, null, 2)}`;
          }
        } catch {}
      }

      const q = params.action === 'INSERT' ? insertDeterminationLine(d, schema) : updateDeterminationLine(d, schema);
      const sqlParams = params.action === 'INSERT'
        ? [params.tcd2Id, params.efctFrom, params.efctTo || '', params.taxCode]
        : [params.taxCode, params.efctFrom, params.efctTo || '', params.tcd3Id];

      if (params.confirm === 'NO') {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_determination', confirm: 'NO', sql: q.sql, params: sqlParams });
        return { content: [{ type: 'text', text: `PREVIEW (confirm=NO):\n\n-- Params: ${JSON.stringify(sqlParams)}\n${q.sql}${previewExtra}\n\nPara executar, reenvie com confirm="YES".` }] };
      }

      try {
        const r = await queryAgent(hub, params.tenantId, 'MUTATE', { sql: q.sql, params: sqlParams });
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_determination', confirm: 'YES', sql: q.sql, params: sqlParams, result: r });
        return { content: [{ type: 'text', text: `${params.action} TCD3 executado. rowsAffected: ${r?.rowsAffected ?? 0}` }] };
      } catch (err) {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_determination', confirm: 'YES', sql: q.sql, error: err instanceof Error ? err.message : String(err) });
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );

  server.registerTool(
    'sapb1_write_rate',
    {
      title: 'Inserir Alíquota OSTA',
      description: 'Insere alíquota com vigência (OSTA). confirm="NO" para preview.',
      inputSchema: z.object({
        tenantId: z.string().optional().describe('ID do tenant/cliente.'),
        confirm: z.enum(['NO', 'YES']).describe('NO=preview, YES=executar.'),
        code: z.string().describe('Código da alíquota (StaCode).'),
        name: z.string().describe('Nome descritivo.'),
        rate: z.number().describe('Alíquota (ex: 0.9 para 0.9%).'),
        typeId: z.number().describe('ID do tipo (OSTT.AbsId — ex: 33=CBS, 34=IBS UF).'),
        effectiveDate: z.string().describe('Data de vigência (YYYY-MM-DD).'),
      }),
      annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false },
    },
    async (params: { tenantId?: string; confirm: 'NO' | 'YES'; code: string; name: string; rate: number; typeId: number; effectiveDate: string }) => {
      const agent = hub.getAgent(params.tenantId);
      if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };

      const d = getDialect(agent.dbType);
      const schema = agent.schema;
      const q = insertRate(d, schema);
      const sqlParams = [params.code, params.name, params.rate, params.typeId, params.effectiveDate];

      if (params.confirm === 'NO') {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_rate', confirm: 'NO', sql: q.sql, params: sqlParams });
        return { content: [{ type: 'text', text: `PREVIEW (confirm=NO):\n\n-- Params: ${JSON.stringify(sqlParams)}\n${q.sql}\n\nPara executar, reenvie com confirm="YES".` }] };
      }

      try {
        const r = await queryAgent(hub, params.tenantId, 'MUTATE', { sql: q.sql, params: sqlParams });
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_rate', confirm: 'YES', sql: q.sql, params: sqlParams, result: r });
        return { content: [{ type: 'text', text: `Alíquota "${params.code}" inserida. rowsAffected: ${r?.rowsAffected ?? 0}` }] };
      } catch (err) {
        auditLog({ timestamp: '', tenantId: agent.tenantId, tool: 'sapb1_write_rate', confirm: 'YES', sql: q.sql, error: err instanceof Error ? err.message : String(err) });
        return { content: [{ type: 'text', text: `Erro: ${err instanceof Error ? err.message : err}` }] };
      }
    },
  );
}
