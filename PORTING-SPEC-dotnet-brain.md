# RNV MCP SAP B1 — "Brain" Server: Porting Specification (TypeScript → C# / ASP.NET Core)

Source of truth (all read in full, line-by-line):

| File | Role |
|---|---|
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/index.ts` | Bootstrap, MCP server identity, HTTP endpoints |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/config.ts` | Brain env config |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/hub.ts` | Socket.IO hub, agent registry, handshake auth |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/agent-pool.ts` | requestId correlation, timeout, response unwrap |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/audit.ts` | JSONL audit writer |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/tools/read.ts` | 2 MCP tools |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/tools/write.ts` | 3 MCP tools |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/src/tools/domain.ts` | 5 MCP tools |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/brain/package.json` | Dependencies |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/shared/src/protocol.ts` | Wire types |
| `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/legacy/node/shared/src/sql/{index,dialect,tax-codes,determination,write,formulas,default-rates,cst-classification,schema}.ts` | SQL builders |
| Cross-read (needed for §3/§6): `legacy/node/agent/src/{index,handlers,config,mutation-guard}.ts`, `legacy/node/agent/src/db/{types,hana,mssql}.ts`, `packages/agent-dotnet/{AgentWorker,MutationGuard,DbAdapter,AgentConfig}.cs` | Edge-agent contract |

There are exactly **10 MCP tools** (verified: `registerTool` appears only in `read.ts`, `write.ts`, `domain.ts`). No MCP resources, no prompts, no `outputSchema`, no `structuredContent`.

---

## 0. Process model, bootstrap order, and HTTP surface

`legacy/node/brain/src/index.ts` (`main()`):

1. `readConfig()` — throws if a required env var is missing (see §4).
2. `new McpServer({ name: 'rnv-mcp-sapb1', version: '1.0.0' })` — **one shared instance for the process lifetime**.
3. `express()` app + `app.use(express.json())` (default 100 kb body limit).
4. `createHttpServer(app)` — a single `http.Server`; **the Socket.IO hub and the MCP endpoint share this one server/port**.
5. `new Hub(httpServer, config.brainToken)`.
6. `registerReadTools(mcpServer, hub)`, `registerWriteTools(mcpServer, hub)`, `registerDomainTools(mcpServer, hub)` — in that order (this is the `tools/list` order; preserve it).
7. Route `app.post(config.mcpPath, handler)`:
   ```ts
   const transport = new StreamableHTTPServerTransport({
     sessionIdGenerator: undefined,   // stateless: no Mcp-Session-Id is ever issued
     enableJsonResponse: true,        // plain JSON body reply, no SSE stream
   });
   res.on('close', () => transport.close());
   await mcpServer.connect(transport);
   await transport.handleRequest(req, res, req.body);   // req.body comes from express.json()
   ```
   A **fresh transport is created and connected on every POST**, while `mcpServer` is reused. No GET/DELETE handler exists on `mcpPath` → SSE server→client streaming and session termination are not supported; those verbs return 404.
8. `GET /api/status` (see below).
9. `GET /health` (see below).
10. `httpServer.listen(config.httpPort, …)` — host unspecified → all interfaces (`0.0.0.0`).
11. Fatal: `main().catch(err => { console.error('[Brain] FATAL: …'); process.exit(1); })`.

Startup console lines (verbatim, in order):
```
[Brain] MCP em http://0.0.0.0:${httpPort}${mcpPath}
[Brain] Socket.IO em http://0.0.0.0:${httpPort}/socket.io/
[Brain] Status em http://0.0.0.0:${httpPort}/api/status
[Brain] Aguardando agents...
```

### HTTP responses

`GET /api/status` → 200, `application/json`:
```json
{
  "status": "ok",
  "agents": [
    {
      "tenantId": "<string>",
      "dbType": "hana" | "mssql",
      "schema": "<string|undefined>",
      "version": "<agentVersion>",
      "lastHeartbeat": "2026-12-09T16:23:00.000Z",
      "connectedSince": "2026-12-09T16:20:00.000Z"
    }
  ]
}
```
`lastHeartbeat`/`connectedSince` are `new Date(ms).toISOString()`. Key name is **`version`** on the wire (mapped from `agentVersion`). `schema` is present-but-`undefined` for SQL Server agents (JSON.stringify drops it → key absent). Array order = `Map` insertion order of the hub registry.

`GET /health` → 200:
```json
{ "status": "ok", "agents": 3, "uptime": 4217.831 }
```
`agents` is the raw count (`hub.agents.size`); `uptime` is `process.uptime()` = seconds with sub-second float (`.NET`: `Environment.TickCount64 / 1000.0`, keep it fractional).

Neither `/api/status`, `/health`, nor the MCP endpoint consults `BRAIN_TOKEN` (see §4.3).

---

## 1. MCP TOOLS — complete catalog

Common contract for **all** tools:

* Returns only `{ content: [{ type: 'text', text: <string> }] }`. `isError` is never set — even on failure the result is a normal text payload beginning with `Erro: `. There is no `structuredContent` and no `outputSchema`.
* Every handler begins with:
  ```ts
  const agent = hub.getAgent(params.tenantId);
  if (!agent) return { content: [{ type: 'text', text: 'Erro: nenhum agent conectado.' }] };
  const d = getDialect(agent.dbType);
  const schema = agent.schema;
  ```
  This check is **outside** the `try` in all tools.
* JSON emitted into text is always `JSON.stringify(x, null, 2)` (2-space indent).
* Tool input validation happens in the MCP layer (zod) before the handler; invalid arguments produce an SDK-level `isError: true` result and the handler never runs.
* Zod→JSON-Schema mapping rules to replicate. The SDK (`@modelcontextprotocol/sdk`, declared `^1.12.0`, **installed `1.32.2`**) converts with `zodToJsonSchema(schema, { strictUnions: true, pipeStrategy: 'input' })` (zod 3.25.76 → `zod-to-json-schema` 3.25.2), so the advertised `inputSchema` carries `"$schema": "http://json-schema.org/draft-07/schema#"` and **`"additionalProperties": false`**. `.optional()` → key omitted from `required`; `.default(v)` → also omitted from `required` **plus** `"default": v`, and the default is applied by zod before the handler runs; `.describe(s)` → `"description": s`; `.max(8)` → `"maxLength": 8`; `z.enum([...])` → `"type": "string"` + `"enum": [...]` + required (no default); `z.number()` → `"type": "number"` (no `integer` constraint anywhere). **A schema with no required properties emits no `required` key at all** (not `"required": []`), and `required` preserves zod shape order. The verified, complete `tools/list` output for all 10 tools is in **Appendix A** — copy it verbatim.

### 1.1 `sapb1_read_tax_code`

* **title:** `Ler Código de Imposto SAP B1`
* **description:** `Lê código de imposto com composição completa: OSTC + família (OTFC/TFC1 com nomes de tipo) + alíquotas (OSTA). Use para consultar códigos existentes antes de criar novos.`
* **annotations:** `readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false`

| param | type | required | default | description |
|---|---|---|---|---|
| `tenantId` | string | no | — | `ID do tenant/cliente. Opcional — usa o primeiro conectado.` |
| `code` | string | no | — | `Código específico (ex: "5102002R"). Se omitido, lista os primeiros 200.` |
| `includeFamily` | boolean | no | `true` | `Incluir composição da família (TFC1).` |
| `includeRates` | boolean | no | `true` | `Incluir alíquotas OSTA com vigência.` |

Derived `inputSchema` (verified; note the absence of a `required` key):
```json
{ "type": "object",
  "properties": {
    "tenantId":      { "type": "string",  "description": "ID do tenant/cliente. Opcional — usa o primeiro conectado." },
    "code":          { "type": "string",  "description": "Código específico (ex: \"5102002R\"). Se omitido, lista os primeiros 200." },
    "includeFamily": { "type": "boolean", "default": true, "description": "Incluir composição da família (TFC1)." },
    "includeRates":  { "type": "boolean", "default": true, "description": "Incluir alíquotas OSTA com vigência." }
  },
  "additionalProperties": false,
  "$schema": "http://json-schema.org/draft-07/schema#" }
```

Logic (all inside one `try`, `catch` → `Erro: ${msg}`):

1. `code` absent → `listTaxCodes(d, schema)` (limit 200 default), `QUERY` with `q.params` (`[]`), return pretty-printed row array.
2. `code` present → `getTaxCode(d, schema)`, `QUERY` with params **`[code]`** (supplied by caller, not by the builder).
3. Empty result → text `` `Código "${code}" não encontrado.` `` and stop.
4. `result = { taxCode: rows[0] }`.
5. If `includeFamily` **and** `rows[0].TfcId` is truthy → `getTaxCodeFamilyWithNames(d, rows[0].TfcId, schema)` → `result.family = <array>`. `TfcId` of `0`/`null` skips it.
6. If `includeRates` → `getTaxCodeRates(d, schema)` → `result.rates = <array>` with params **`[code]`**.
7. Return `JSON.stringify(result, null, 2)`.

Result envelope keys are exactly `taxCode` (object), `family` (array), `rates` (array).

### 1.2 `sapb1_read_determination`

* **title:** `Ler Determinação de Código de Imposto`
* **description:** `Lê regras de determinação (TCD1→TCD2→TCD3→TCD5). Mostra quais códigos são usados em quais condições e suas vigências.`
* **annotations:** `readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false`

| param | type | required | default | description |
|---|---|---|---|---|
| `tenantId` | string | no | — | `ID do tenant/cliente.` |
| `taxCode` | string | no | — | `Filtra por código de imposto.` |
| `tcd2Id` | number | no | — | `Filtra linhas TCD3 por TCD2 específico.` |
| `includeDetails` | boolean | no | `false` | `Incluir detalhes TCD5 para cada linha.` |

Three mutually-exclusive branches, evaluated **in this precedence order** (`taxCode` wins even if `tcd2Id` is also given):

1. `taxCode` → `getDeterminationByTaxCode(d, schema)`, params `[taxCode]`. If `includeDetails` **and** rows non-empty: **N+1 loop** — for each row, `getTcd5Details(d, schema)` with params `[row.Tcd3Id]`, assigned to `row.details` (so `details` is appended onto each returned row object). Returns the mutated row array.
2. `tcd2Id` (truthy) → `getDeterminationByTcd2(d, schema)`, params `[tcd2Id]`. Note `tcd2Id === 0` is falsy → falls through to branch 3.
3. else → `getDeterminationTree(d, schema)` with `q.params` (`[]`).

Output is a bare JSON array (no wrapper object) in all three branches.

### 1.3 `sapb1_write_tax_code`

* **title:** `Criar Código de Imposto SAP B1`
* **description:** `Cria código de imposto (OSTC + família OTFC/TFC1). confirm="NO" para preview, confirm="YES" para executar.`
* **annotations:** `readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false`

| param | type | required | default | constraint | description |
|---|---|---|---|---|---|
| `tenantId` | string | no | — | | `ID do tenant/cliente.` |
| `confirm` | string enum | **yes** | — | `["NO","YES"]` | `NO=preview, YES=executar.` |
| `code` | string | **yes** | — | `maxLength: 8` | `Código do imposto (ex: "RT510003").` |
| `name` | string | **yes** | — | | `Nome descritivo.` |
| `rate` | number | no | `0` | | `Alíquota padrão (ex: 19.5).` |
| `tfcId` | number | no | — | | `ID da família OTFC existente. Se omitido, cria nova.` |
| `validForAR` | string | no | `"Y"` | *not* an enum | `"Y" ou "N" — válido para contas a receber.` |
| `validForAP` | string | no | `"Y"` | *not* an enum | `"Y" ou "N" — válido para contas a pagar.` |
| `familyLines` | string | no | — | | `JSON array de linhas TFC1: [{"dispOrder":1,"typeId":33,"fmlId":22},...].` |

`required: ["confirm", "code", "name"]` (that exact order). `validForAR`/`validForAP` are **free strings** — only `"Y"`/`"N"` by convention; no validation exists.

Build order of `sqls[]` / `allParams[][]`:

0. **Existence pre-check (runs even for `confirm=NO`):** `checkTaxCodeExists(d, schema)` via `QUERY` with `[code]`. If `rows[0].Cnt > 0` → return `` `Código "${code}" já existe.` ``. Wrapped in `try { } catch { }` — **a failure of this check is silently ignored and execution continues.**
1. `insertTaxCode(d, schema)` → params `[code, name, rate, tfcId ?? 0, validForAR, validForAP]`.
2. Only when `!tfcId && familyLines`:
   * `JSON.parse(familyLines)` → on parse failure return `Erro: familyLines deve ser JSON válido.` (note: it starts with `Erro: `, not the `PREVIEW` branch).
   * `const newTfcId = Date.now() % 100000;` — collision-prone surrogate key, generated once, reused for OTFC.AbsId, every TFC1.AbsId and the OSTC.TfcId update.
   * `insertTaxFamily(d, schema)` → params `[newTfcId, code]` (**the tax code is written into `OTFC.Code`, not a family code**).
   * For each parsed line: `insertTaxCodeFamily(d, schema)` → params `[newTfcId, line.dispOrder, line.typeId, line.fmlId]`. Line-object fields are read unvalidated (`undefined` → bound as-is).
   * Inline UPDATE (not a shared builder), branching on `d.name`:
     ```ts
     d.name === 'hana'
       ? `UPDATE ${d.quoteTable(schema,'OSTC')} SET ${d.quoteId('TfcId')} = ${d.param(0)} WHERE ${d.quoteId('Code')} = ${d.param(1)}`
       : `UPDATE [OSTC] SET [TfcId] = @p0 WHERE [Code] = @p1`
     ```
     → HANA: `UPDATE "S"."OSTC" SET "TfcId" = ? WHERE "Code" = ?`; MSSQL: `UPDATE [OSTC] SET [TfcId] = @p0 WHERE [Code] = @p1` (the MSSQL branch hard-codes brackets and **ignores `schema` entirely**). Params `[newTfcId, code]`.
3. `confirm === 'NO'` →
   * `preview = sqls.map((s,i) => \`-- Step ${i+1}\n-- Params: ${JSON.stringify(allParams[i])}\n${s}\`).join('\n\n')`
   * `auditLog({ timestamp:'', tenantId: agent.tenantId, tool:'sapb1_write_tax_code', confirm:'NO', sql: sqls, params: allParams.flat() })`
   * return `PREVIEW (confirm=NO):\n\n${preview}\n\nPara executar, reenvie com confirm="YES".`
4. `confirm === 'YES'` → **sequential loop, no transaction, no rollback:**
   * for `i` in order: `queryAgent(hub, tenantId, 'MUTATE', { sql: sqls[i], params: allParams[i] })`, push `{ step: i+1, sql: sqls[i], rowsAffected: r?.rowsAffected ?? 0 }`.
   * success → `auditLog({ …, confirm:'YES', sql: sqls, params: allParams.flat(), result: results })`; text = `` `Código "${code}" criado.\n\n` + JSON.stringify(results, null, 2) ``.
   * any step throws → **remaining steps are not executed**; `auditLog({ …, confirm:'YES', sql: sqls, error: msg })` (all statements logged, no `params`); text = `Erro: ${msg}`.
5. Note: a standalone new-family creation without `familyLines` produces **only step 1** (`INSERT OSTC` with `TfcId = 0`) — no OTFC/TFC1 is created and no UPDATE runs.

### 1.4 `sapb1_write_determination`

* **title:** `Criar/Atualizar Linha de Determinação TCD3`
* **description:** `Cria ou atualiza linha de determinação (TCD3 com vigência + código). confirm="NO" para preview.`
* **annotations:** `readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false`

| param | type | required | default | constraint | description |
|---|---|---|---|---|---|
| `tenantId` | string | no | — | | `ID do tenant/cliente.` |
| `confirm` | string enum | **yes** | — | `["NO","YES"]` | `NO=preview, YES=executar.` |
| `action` | string enum | **yes** | — | `["INSERT","UPDATE"]` | `INSERT para nova linha, UPDATE para alterar.` |
| `tcd2Id` | number | no | — | | `ID do TCD2 (obrigatório para INSERT).` |
| `tcd3Id` | number | no | — | | `ID do TCD3 (obrigatório para UPDATE).` |
| `efctFrom` | string | **yes** | — | | `Data início vigência (YYYY-MM-DD).` |
| `efctTo` | string | no | `""` | optional+default | `Data fim vigência (YYYY-MM-DD). Vazio = indeterminado.` |
| `taxCode` | string | **yes** | — | | `Código de imposto.` |

Validation order (before any DB call):
* `action==='INSERT' && !tcd2Id` → `Erro: tcd2Id obrigatório para INSERT.`
* `action==='UPDATE' && !tcd3Id` → `Erro: tcd3Id obrigatório para UPDATE.`
(`tcd2Id === 0` / `tcd3Id === 0` trip these.)

Pre-read: if `tcd2Id` is provided (**for INSERT and UPDATE alike**), run `getDeterminationByTcd2(d, schema)` with `[tcd2Id]`; if rows returned, append to the preview text:
```
\n\nVigências existentes para este TCD2:\n${JSON.stringify(existing, null, 2)}
```
Wrapped in `try { } catch { }` (ignored on failure). This pre-read does **not** overlap-check or block the write.

Statement + positional contract:
* `INSERT` → `insertDeterminationLine`, params `[tcd2Id, efctFrom, efctTo || '', taxCode]`
* `UPDATE` → `updateDeterminationLine`, params `[taxCode, efctFrom, efctTo || '', tcd3Id]`
(Empty-string `EfctTo` is sent literally as `''`, never as `NULL`/`undefined`.)

Preview text: `` `PREVIEW (confirm=NO):\n\n-- Params: ${JSON.stringify(sqlParams)}\n${q.sql}${previewExtra}\n\nPara executar, reenvie com confirm="YES".` ``
Success text: `` `${action} TCD3 executado. rowsAffected: ${r?.rowsAffected ?? 0}` ``
Audit: `tool:'sapb1_write_determination'`, `sql` is a **string** here (not an array), `params` is the step array; `result: r` on success, `error: msg` on failure.

### 1.5 `sapb1_write_rate`

* **title:** `Inserir Alíquota OSTA`
* **description:** `Insere alíquota com vigência (OSTA). confirm="NO" para preview.`
* **annotations:** `readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false`

| param | type | required | description |
|---|---|---|---|
| `tenantId` | string | no | `ID do tenant/cliente.` |
| `confirm` | enum `NO`\|`YES` | **yes** | `NO=preview, YES=executar.` |
| `code` | string | **yes** | `Código da alíquota (StaCode).` |
| `name` | string | **yes** | `Nome descritivo.` |
| `rate` | number | **yes** | `Alíquota (ex: 0.9 para 0.9%).` |
| `typeId` | number | **yes** | `ID do tipo (OSTT.AbsId — ex: 33=CBS, 34=IBS UF).` |
| `effectiveDate` | string | **yes** | `Data de vigência (YYYY-MM-DD).` |

`insertRate(d, schema)`, params `[code, name, rate, typeId, effectiveDate]`. No existence check, no dedup, no date ordering validation. Preview text identical in shape to §1.4 without `previewExtra`. Success: `` `Alíquota "${code}" inserida. rowsAffected: ${r?.rowsAffected ?? 0}` ``. Audit tool name `sapb1_write_rate`.

### 1.6 `sapb1_read_formulas`

* **title:** `Ler Fórmulas de Imposto SAP B1`
* **description:** `Lê fórmulas OFML/FML1 com variáveis e dependências. Use para entender a cadeia de cálculo (ICMS→IPI/PIS/COFINS→CBS/IBS).`
* **annotations:** `readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false`

| param | type | required | default | description |
|---|---|---|---|---|
| `tenantId` | string | no | — | `ID do tenant/cliente.` |
| `fmlId` | number | no | — | `ID da fórmula (ex: 22=ICMS, 61=CBS). Se omitido, lista todas.` |
| `includeVariables` | boolean | no | `true` | `Incluir variáveis FML1.` |
| `includeUsage` | boolean | no | `false` | `Incluir famílias que usam esta fórmula.` |

* no `fmlId` → `listFormulas`, params `q.params` → bare array.
* `fmlId` → `getFormula` with `[fmlId]`; empty → `Fórmula ${fmlId} não encontrada.`
* `result = { formula: rows[0] }`; `includeVariables` → `result.variables = <getFormulaVariables, [fmlId]>`; `includeUsage` → `result.usedBy = <getFormulaUsage, [fmlId]>` (key is **`usedBy`**).

### 1.7 `sapb1_read_default_rates`

* **title:** `Ler Alíquotas Padrão (AliquotaPadrao)`
* **description:** `Lê alíquotas padrão globais com vigência (5 linhas: CBS, IBS-UF, etc). Usado na virada 2027.`
* **annotations:** `readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false`

| param | type | required | description |
|---|---|---|---|
| `tenantId` | string | no | `ID do tenant/cliente.` |
| `typeId` | number | no | `ID do tipo (1=Fixa, 2=Padrão, 3=Sem Alíquota, 4=Uniforme Nacional, 5=Uniforme Setorial).` |

`q = typeId ? getDefaultRate(d, schema) : listDefaultRates(d, schema)`; params `typeId ? [typeId] : []`. Returns bare array. `typeId === 0` is falsy → falls back to list-all.

### 1.8 `sapb1_write_default_rate`

* **title:** `Criar/Atualizar Alíquota Padrão`
* **description:** `Insere ou atualiza linha de AliquotaPadrao (virada 2027). confirm="NO" para preview.`
* **annotations:** `readOnlyHint: false, destructiveHint: false, idempotentHint: false, openWorldHint: false`

| param | type | required | description |
|---|---|---|---|
| `tenantId` | string | no | `ID do tenant/cliente.` |
| `confirm` | enum `NO`\|`YES` | **yes** | `NO=preview, YES=executar.` |
| `action` | enum `INSERT`\|`UPDATE` | **yes** | `INSERT para nova linha, UPDATE para alterar.` |
| `typeId` | number | **yes** | `ID do tipo (1-5).` |
| `taxCode` | string | no | `Código de imposto (obrigatório para INSERT).` |
| `rate` | number | **yes** | `Alíquota (ex: 0.9 para 0.9%).` |
| `startDate` | string | **yes** | `Data início vigência (YYYY-MM-DD).` |
| `endDate` | string | **yes** | `Data fim vigência (YYYY-MM-DD).` |

Only guard: `action==='INSERT' && !taxCode` → `Erro: taxCode obrigatório para INSERT.` (no `startDate <= endDate` check, no `typeId` 1–5 range check). Params:
* INSERT → `insertDefaultRate`: `[typeId, taxCode, rate, startDate, endDate]`
* UPDATE → `updateDefaultRate`: `[rate, startDate, endDate, typeId]`
Success: `` `${action} AliquotaPadrao executado. rowsAffected: ${r?.rowsAffected ?? 0}` ``. Audit tool `sapb1_write_default_rate`.

### 1.9 `sapb1_read_cst_classification`

* **title:** `Ler Classificação CST (TributacaoCclass)`
* **description:** `Lê CST e cClassTrib com percentuais de redução (pRedIBS, pRedCBS).`
* **annotations:** `readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false`

| param | type | required | default | description |
|---|---|---|---|---|
| `tenantId` | string | no | — | `ID do tenant/cliente.` |
| `includeLines` | boolean | no | `true` | `Incluir linhas com cClassTrib e percentuais.` |

`includeLines === true` → `getCstClassificationLines(d, schema)` (joined view, both tables). `false` → `listCstClassifications(d, schema)` (header only). `listCstClassificationLines` is imported but **never used**.

### 1.10 `sapb1_inspect_schema`

* **title:** `Inspecionar Schema do Banco`
* **description:** `Lista colunas de tabelas SAP B1 para validar nomes antes de operações. Use para verificar estrutura real.`
* **annotations:** `readOnlyHint: true, destructiveHint: false, idempotentHint: true, openWorldHint: false`

| param | type | required | description |
|---|---|---|---|
| `tenantId` | string | no | `ID do tenant/cliente.` |
| `table` | string | no | `Nome da tabela (ex: "OSTC", "TCD3"). Se omitido, lista todas.` |

`q = table ? getSpecificTableColumns(d, table, schema) : getTableColumns(d, schema)` (params always `q.params`). If a table was requested and zero rows → `Tabela "${table}" não encontrada ou sem colunas.` Otherwise the bare row array. No identifier sanitization is applied to `table` beyond the literal `?`/`=` binding (see §2.9 for the SQL Server placeholder defect).

---

## 2. SQL GENERATION (`legacy/node/shared/src/sql`)

> **Verification note:** every template below was machine-verified by executing the builders from `legacy/node/shared/dist/sql/index.js` for both `hanaDialect` and `mssqlDialect` (with `schema = "S"` and with `schema` undefined). The strings are byte-exact, including the multi-line indentation in the determination tree queries and the trailing space inside `TOP n `. The `limit` argument of `listTaxCodes` is not exposed by any tool — always 200 in practice (`LIMIT 50` / `TOP 50 ` only appear if the builder is called directly).

### 2.0 Dialect abstraction — `dialect.ts`

```ts
export interface DbDialect {
  readonly name: 'hana' | 'mssql';
  quoteId(name: string): string;
  quoteTable(schema: string | undefined, table: string): string;
  top(n: number): string;
  param(index: number): string;
  lockTimeout(ms: number): string;
}
```

| member | `hanaDialect` | `mssqlDialect` |
|---|---|---|
| `quoteId(x)` | `"` + x with `"`→`""` + `"` → `"Code"` | `[` + x with `]`→`]]` + `]` → `[Code]` |
| `quoteTable(s,t)` | `s` falsy → `"t"`; else `"s"."t"` (both escaped) | **`s` is ignored entirely** → `[t]` |
| `top(n)` | `''` (empty string) | `` `TOP ${n} ` `` — **trailing space included** |
| `param(i)` | `'?'` for every index (index ignored) | `` `@p${i}` `` |
| `lockTimeout(ms)` | `''` | `` `SET LOCK_TIMEOUT ${ms}; ` `` — declared but **never called anywhere** |
| `getDialect(t)` | `t === 'hana' ? hanaDialect : mssqlDialect` — anything not exactly `'hana'` → MSSQL | |

Per-module local helpers (identical in all 6 SQL files; `otfc`/`osta`/`tcd1`/`tcd5` locals are sometimes computed and unused — cosmetic only, they emit nothing):
```ts
function t(d, table, schema?)   { return d.quoteTable(schema, table); }
function col(d, name)           { return d.quoteId(name); }
```

**Parameter-binding convention (critical):** most builders return `params: []` while emitting `d.param(i)` placeholders. **The caller supplies values positionally in `index === d.param(i)` order.** Only `getTaxCodeFamilyWithNames`, `getTableColumnsHana`, `getSpecificTableColumns` return populated `params`. Reproduce the index↔argument contract exactly; a shift by one silently writes the wrong column.

Executors (agent side) define the actual binding:
* **HANA** (`hdb`): positional `?`; if `params` is null/empty → `client.exec(sql)`, else `prepare` + `stmt.exec(params)` + `stmt.drop()`.
* **SQL Server** (`mssql`): named `@p{i}`; `params.forEach((v,i) => request.input('p'+i, v))`.
* **.NET agent today**: `p.ParameterName = DbType=="hana" ? "?" : $"@p{i}"` over ODBC (`HDBODBC`) / `Microsoft.Data.SqlClient`.

Notation below: **S** = the agent's registered schema (HANA only). Every template is given verbatim; in MSSQL, drop the `"S".` prefix and swap quoting/placeholders per the table.

### 2.1 `tax-codes.ts`

| fn | signature | returns |
|---|---|---|
| `listTaxCodes` | `(d: DbDialect, schema?: string, limit = 200)` | `{ sql, params: [] }` |
| `getTaxCode` | `(d, schema?)` | `{ sql, params: [] }` |
| `getTaxCodeFamily` | `(d, schema?)` | `{ sql, params: [] }` — **unused by tools** |
| `getTaxCodeRates` | `(d, schema?)` | `{ sql, params: [] }` |
| `getTaxCodeFamilyWithNames` | `(d, tfcId: number, schema?)` | `{ sql, params: [tfcId] }` |
| `checkTaxCodeExists` | `(d, schema?)` | `{ sql }` — **no `params` key at all** |

```sql
-- listTaxCodes · HANA
SELECT "Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP" FROM "S"."OSTC" ORDER BY "Code" LIMIT 200
-- listTaxCodes · MSSQL
SELECT TOP 200 [Code], [Name], [Rate], [TfcId], [ValidForAR], [ValidForAP] FROM [OSTC] ORDER BY [Code]

-- getTaxCode · HANA
SELECT "Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP" FROM "S"."OSTC" WHERE "Code" = ?
-- getTaxCode · MSSQL
SELECT [Code], [Name], [Rate], [TfcId], [ValidForAR], [ValidForAP] FROM [OSTC] WHERE [Code] = @p0

-- getTaxCodeFamily (dead code) · HANA
SELECT "AbsId", "DispOrder", "TypeId", "FmlId" FROM "S"."TFC1" WHERE "AbsId" = ? ORDER BY "DispOrder"
-- getTaxCodeFamily · MSSQL
SELECT [AbsId], [DispOrder], [TypeId], [FmlId] FROM [TFC1] WHERE [AbsId] = @p0 ORDER BY [DispOrder]

-- getTaxCodeRates · HANA
SELECT a."Code", a."Name", a."Rate", a."Type", a."EfctDate", t."Name" AS "TypeName" FROM "S"."OSTA" a LEFT JOIN "S"."OSTT" t ON t."AbsId" = a."Type" WHERE a."Code" = ? ORDER BY a."Type", a."EfctDate"
-- getTaxCodeRates · MSSQL
SELECT a.[Code], a.[Name], a.[Rate], a.[Type], a.[EfctDate], t.[Name] AS [TypeName] FROM [OSTA] a LEFT JOIN [OSTT] t ON t.[AbsId] = a.[Type] WHERE a.[Code] = @p0 ORDER BY a.[Type], a.[EfctDate]

-- getTaxCodeFamilyWithNames · HANA
SELECT f."DispOrder", f."TypeId", t."Name" AS "TypeName", f."FmlId" FROM "S"."TFC1" f LEFT JOIN "S"."OSTT" t ON t."AbsId" = f."TypeId" WHERE f."TfcId" = ? ORDER BY f."DispOrder"
-- getTaxCodeFamilyWithNames · MSSQL
SELECT f.[DispOrder], f.[TypeId], t.[Name] AS [TypeName], f.[FmlId] FROM [TFC1] f LEFT JOIN [OSTT] t ON t.[AbsId] = f.[TypeId] WHERE f.[TfcId] = @p0 ORDER BY f.[DispOrder]

-- checkTaxCodeExists · HANA
SELECT COUNT(*) AS "Cnt" FROM "S"."OSTC" WHERE "Code" = ?
-- checkTaxCodeExists · MSSQL
SELECT COUNT(*) AS [Cnt] FROM [OSTC] WHERE [Code] = @p0
```

Notes: `TOP` sits immediately after `SELECT ` (produced by `top()`, with its trailing space); `LIMIT` sits after `ORDER BY` and is emitted **only** when `d.name === 'hana'`. Alias `TypeName` and `Cnt` are quoted identifiers. The tool reads `rows[0].Cnt` (JS property name is the alias, unquoted).

**Fidelity trap in `getTaxCodeRates`:** the predicate is `OSTA."Code" = ?` — `OSTA.Code` is the **StaCode** (rate-master code, e.g. `CBS001`), yet `sapb1_read_tax_code` binds the **OSTC tax code** (e.g. `5102002R`) into it. So `result.rates` is normally empty unless the two namespaces collide. The read tool's description ("alíquotas (OSTA)") implies the tax code's composition, which the SQL does not actually resolve. Reproduce the behavior as-is; if you "correct" it you change observable output. Same class of issue: `getTaxCodeFamilyWithNames` filters `TFC1."TfcId"` while `insertTaxCodeFamily` writes `TFC1."AbsId"` and `getFormulaUsage` joins on `f."AbsId"` — see §6.6.

### 2.2 `determination.ts`

| fn | signature | returns |
|---|---|---|
| `listDeterminations` | `(d, schema?)` | `{ sql, params: [] }` — **unused** |
| `getDeterminationTree` | `(d, schema?)` | `{ sql, params: [] }` |
| `getDeterminationByTaxCode` | `(d, schema?)` | `{ sql, params: [] }` |
| `getDeterminationByTcd2` | `(d, schema?)` | `{ sql, params: [] }` |
| `getTcd5Details` | `(d, schema?)` | `{ sql, params: [] }` |

The two tree queries are **multi-line templates with literal indentation** (6 spaces before each select item, 4 before `FROM`/`JOIN`/`ORDER BY`). Preserve whitespace if you diff generated SQL.

```sql
-- listDeterminations · HANA
SELECT "AbsId", "Name" FROM "S"."TCD1" ORDER BY "AbsId"

-- getDeterminationTree · HANA   (TCD5 is looked up but NOT referenced in the SQL)
SELECT
      c1."AbsId" AS "Tcd1Id",
      c1."Name" AS "Tcd1Name",
      c2."AbsId" AS "Tcd2Id",
      c2."Name" AS "Tcd2Name",
      c3."AbsId" AS "Tcd3Id",
      c3."EfctFrom",
      c3."EfctTo",
      c3."TaxCode"
    FROM "S"."TCD1" c1
    JOIN "S"."TCD2" c2 ON c2."Tcd1Id" = c1."AbsId"
    JOIN "S"."TCD3" c3 ON c3."Tcd2Id" = c2."AbsId"
    ORDER BY c1."AbsId", c2."AbsId", c3."EfctFrom"

-- getDeterminationTree · MSSQL: identical, with [ ], "S"."TCD1" → [TCD1], no placeholders.

-- getDeterminationByTaxCode · HANA   (reverse join order: TCD3 → TCD2 → TCD1)
SELECT
      c1."AbsId" AS "Tcd1Id",
      c1."Name" AS "Tcd1Name",
      c2."AbsId" AS "Tcd2Id",
      c2."Name" AS "Tcd2Name",
      c3."AbsId" AS "Tcd3Id",
      c3."EfctFrom",
      c3."EfctTo",
      c3."TaxCode"
    FROM "S"."TCD3" c3
    JOIN "S"."TCD2" c2 ON c2."AbsId" = c3."Tcd2Id"
    JOIN "S"."TCD1" c1 ON c1."AbsId" = c2."Tcd1Id"
    WHERE c3."TaxCode" = ?
    ORDER BY c3."EfctFrom"
-- MSSQL: WHERE c3.[TaxCode] = @p0

-- getDeterminationByTcd2 · HANA
SELECT "AbsId", "EfctFrom", "EfctTo", "TaxCode" FROM "S"."TCD3" WHERE "Tcd2Id" = ? ORDER BY "EfctFrom"
-- getDeterminationByTcd2 · MSSQL
SELECT [AbsId], [EfctFrom], [EfctTo], [TaxCode] FROM [TCD3] WHERE [Tcd2Id] = @p0 ORDER BY [EfctFrom]

-- getTcd5Details · HANA
SELECT "AbsId", "Tcd3Id", "FieldId", "Value" FROM "S"."TCD5" WHERE "Tcd3Id" = ?
-- getTcd5Details · MSSQL
SELECT [AbsId], [Tcd3Id], [FieldId], [Value] FROM [TCD5] WHERE [Tcd3Id] = @p0
```

Joins are **inner** (`JOIN`, no `LEFT`) in both determination tree queries → determination lines orphaned from TCD1/TCD2 disappear. No `params` key is populated; `getTcd5Details` receives `[row.Tcd3Id]` from the tool, `getDeterminationByTaxCode`/`ByTcd2` receive `[taxCode]`/`[tcd2Id]`.

### 2.3 `write.ts` (INSERT/UPDATE builders)

All: `(d: DbDialect, schema?: string) => { sql: string; paramCount: number }`. `cols` are produced by mapping `col(d, c)` over a fixed array; placeholders by `cols.map((_, i) => d.param(i)).join(', ')` → the column list order **is** the parameter order. `paramCount` is returned but **never consumed** by the brain.

```sql
-- insertTaxCode (OSTC, paramCount 6) · HANA
INSERT INTO "S"."OSTC" ("Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP") VALUES (?, ?, ?, ?, ?, ?)
-- · MSSQL
INSERT INTO [OSTC] ([Code], [Name], [Rate], [TfcId], [ValidForAR], [ValidForAP]) VALUES (@p0, @p1, @p2, @p3, @p4, @p5)

-- insertTaxCodeFamily (TFC1, paramCount 4) · HANA
INSERT INTO "S"."TFC1" ("AbsId", "DispOrder", "TypeId", "FmlId") VALUES (?, ?, ?, ?)
-- · MSSQL
INSERT INTO [TFC1] ([AbsId], [DispOrder], [TypeId], [FmlId]) VALUES (@p0, @p1, @p2, @p3)

-- insertTaxFamily (OTFC, paramCount 2) · HANA
INSERT INTO "S"."OTFC" ("AbsId", "Code") VALUES (?, ?)
-- · MSSQL
INSERT INTO [OTFC] ([AbsId], [Code]) VALUES (@p0, @p1)

-- insertDeterminationLine (TCD3, paramCount 4) · HANA
INSERT INTO "S"."TCD3" ("Tcd2Id", "EfctFrom", "EfctTo", "TaxCode") VALUES (?, ?, ?, ?)
-- · MSSQL
INSERT INTO [TCD3] ([Tcd2Id], [EfctFrom], [EfctTo], [TaxCode]) VALUES (@p0, @p1, @p2, @p3)

-- updateDeterminationLine (TCD3, paramCount 4) · HANA
UPDATE "S"."TCD3" SET "TaxCode" = ?, "EfctFrom" = ?, "EfctTo" = ? WHERE "AbsId" = ?
-- · MSSQL
UPDATE [TCD3] SET [TaxCode] = @p0, [EfctFrom] = @p1, [EfctTo] = @p2 WHERE [AbsId] = @p3

-- insertRate (OSTA, paramCount 5) · HANA
INSERT INTO "S"."OSTA" ("Code", "Name", "Rate", "Type", "EfctDate") VALUES (?, ?, ?, ?, ?)
-- · MSSQL
INSERT INTO [OSTA] ([Code], [Name], [Rate], [Type], [EfctDate]) VALUES (@p0, @p1, @p2, @p3, @p4)
```

There is **no DELETE builder and no INSERT for TCD1/TCD2/OSTT/OFML/FML1/TributacaoCclass(Linha)**. `TributacaoCclass` appears in the whitelist but nothing writes to it.

```ts
export const MUTATION_TABLES = ['OSTC','OTFC','TFC1','OSTA','TCD3','AliquotaPadrao','TributacaoCclass'] as const;
export type MutationTable = typeof MUTATION_TABLES[number];
```

### 2.4 `formulas.ts`

```sql
-- listFormulas (OFML) · HANA   — note: NO FmlLang in the list projection
SELECT "AbsId", "Code", "Descr", "SttId", "FmlType", "IsOrigFml", "UpdateDate" FROM "S"."OFML" ORDER BY "AbsId"

-- getFormula (OFML) · HANA     — FmlLang present, positioned between SttId and FmlType
SELECT "AbsId", "Code", "Descr", "SttId", "FmlLang", "FmlType", "IsOrigFml", "UpdateDate" FROM "S"."OFML" WHERE "AbsId" = ?
-- MSSQL: [ ] quoting, WHERE [AbsId] = @p0, no schema prefix.

-- getFormulaVariables (FML1) · HANA
SELECT "FmlId", "DispOrder", "VarName", "Category", "Parameter", "DataType" FROM "S"."FML1" WHERE "FmlId" = ? ORDER BY "DispOrder"

-- getFormulaUsage (TFC1 JOIN OTFC) · HANA
SELECT f."AbsId" AS "TfcId", o."Code" AS "FamilyCode", f."DispOrder", f."TypeId", f."FmlId" FROM "S"."TFC1" f JOIN "S"."OTFC" o ON o."AbsId" = f."AbsId" WHERE f."FmlId" = ? ORDER BY o."Code", f."DispOrder"
```

`FmlLang` and `FML1.Parameter` are BLOB/TEXT in HANA — the Node HANA adapter converts `Buffer` → `utf8` string (`decodeBlobs`); the .NET agent converts `byte[]` → UTF-8 in `DbAdapter`. Reproduce this decoding or the tool returns base64/`{"type":"Buffer","data":[…]}`.

### 2.5 `default-rates.ts` (custom add-on table, schema-qualified)

```sql
-- listDefaultRates · HANA
SELECT * FROM "S"."AliquotaPadrao" ORDER BY "TipoAliquotaId"
-- listDefaultRates · MSSQL
SELECT * FROM [AliquotaPadrao] ORDER BY [TipoAliquotaId]

-- getDefaultRate · HANA
SELECT * FROM "S"."AliquotaPadrao" WHERE "TipoAliquotaId" = ?
-- · MSSQL
SELECT * FROM [AliquotaPadrao] WHERE [TipoAliquotaId] = @p0

-- insertDefaultRate (5 params) · HANA
INSERT INTO "S"."AliquotaPadrao" ("TipoAliquotaId", "TaxCode", "Rate", "DataInicial", "DataFinal") VALUES (?, ?, ?, ?, ?)
-- · MSSQL
INSERT INTO [AliquotaPadrao] ([TipoAliquotaId], [TaxCode], [Rate], [DataInicial], [DataFinal]) VALUES (@p0, @p1, @p2, @p3, @p4)

-- updateDefaultRate (4 params) · HANA
UPDATE "S"."AliquotaPadrao" SET "Rate" = ?, "DataInicial" = ?, "DataFinal" = ? WHERE "TipoAliquotaId" = ?
-- · MSSQL
UPDATE [AliquotaPadrao] SET [Rate] = @p0, [DataInicial] = @p1, [DataFinal] = @p2 WHERE [TipoAliquotaId] = @p3
```

Both use `SELECT *` (columns not enumerated) → the .NET port must forward whatever the driver reports, keyed by the driver's column names. The UPDATE keys on `TipoAliquotaId` alone (no `TaxCode`), i.e. it collapses every row of a given type.

### 2.6 `cst-classification.ts` (custom add-on tables, schema-qualified)

```sql
-- listCstClassifications · HANA
SELECT "Id", "CST", "DescricaoCST" FROM "S"."TributacaoCclass" ORDER BY "Id"

-- listCstClassificationLines (imported, never called) · HANA
SELECT "Id", "TributacaoId", "cClassTrib", "DescricaoClassTrib", "pRedIBS", "pRedCBS" FROM "S"."TributacaoCclassLinha" ORDER BY "cClassTrib"

-- getCstClassificationLines · HANA
SELECT l."Id", l."TributacaoId", l."cClassTrib", l."DescricaoClassTrib", l."pRedIBS", l."pRedCBS", c."CST", c."DescricaoCST" AS "CstName" FROM "S"."TributacaoCclassLinha" l LEFT JOIN "S"."TributacaoCclass" c ON c."Id" = l."TributacaoId" ORDER BY l."cClassTrib"
```
Same with `[ ]`, no `"S".`, no placeholders (all three take `params: []`). `DescricaoCST` is **aliased to `CstName`** in the joined query only. Mixed-case identifiers (`cClassTrib`, `pRedIBS`, `DescricaoCST`, `AliquotaPadrao`) are quoted in every dialect → case-sensitive in HANA, exact-case in MSSQL; keep the casing byte-identical.

### 2.7 `schema.ts` — metadata queries (dialect-branched by `d.name`, **not** built from the helpers)

```sql
-- getTableColumnsHana(schema?)   — used when d.name === 'hana'
SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE, DEFAULT_VALUE
          FROM SYS.TABLE_COLUMNS
          WHERE SCHEMA_NAME = ?
          ORDER BY TABLE_NAME, POSITION
-- params: schema ? [schema] : []        <-- placeholder present even when params are empty

-- getTableColumnsMssql()  — no schema argument, unqualified sys.* views
SELECT t.name AS TABLE_NAME, c.name AS COLUMN_NAME,
                 ty.name AS DATA_TYPE, c.max_length AS LENGTH,
                 c.is_nullable AS IS_NULLABLE,
                 OBJECT_DEFINITION(c.default_object_id) AS DEFAULT_VALUE
          FROM sys.tables t
          JOIN sys.columns c ON c.object_id = t.object_id
          JOIN sys.types ty ON ty.user_type_id = c.user_type_id
          WHERE t.is_ms_shipped = 0
          ORDER BY t.name, c.column_id
```

```sql
-- getSpecificTableColumns(d, table, schema?) · HANA branch
SELECT COLUMN_NAME, DATA_TYPE_NAME, LENGTH, IS_NULLABLE
            FROM SYS.TABLE_COLUMNS
            WHERE SCHEMA_NAME = ? AND TABLE_NAME = ?
            ORDER BY POSITION
-- params: [schema, tableName]   (schema may be undefined → bound as undefined)

-- getSpecificTableColumns · MSSQL branch  (line breaks/indent copied verbatim)
SELECT c.name AS COLUMN_NAME, ty.name AS DATA_TYPE,
                 c.max_length AS LENGTH, c.is_nullable AS IS_NULLABLE
          FROM sys.tables t
          JOIN sys.columns c ON c.object_id = t.object_id
          JOIN sys.types ty ON ty.user_type_id = c.user_type_id
          WHERE t.name = ?
          ORDER BY c.column_id
-- params: [tableName]
```

Defects to decide about (current behavior, keep as-is unless you intentionally fix):
* The MSSQL branch uses a raw **`?`** placeholder, but the Node MSSQL adapter binds `@p0` → `sapb1_inspect_schema` with `table` set cannot bind on SQL Server; the driver sees a literal `?`. HANA metadata column names differ between the two branches of `getTableColumns` (`DATA_TYPE_NAME` vs `DATA_TYPE`).
* `getTableColumnsHana` with no schema emits `WHERE SCHEMA_NAME = ?` and sends `[]`.
* Table/column names in `schema.ts` are **unquoted** — inconsistent with every other module.

### 2.8 `index.ts` barrel (public surface to mirror in the .NET library)

`dialect.ts` exports `hanaDialect`, `mssqlDialect`, `getDialect`, type `DbDialect`; `tax-codes`, `determination`, `write`, `formulas`, `default-rates`, `cst-classification`, `schema` are `export *`; `protocol.ts` types come from `shared/src/index.ts`. `shared/package.json` exposes `.`, `./sql`, `./protocol`.

### 2.9 Schema qualification summary

| | HANA | MSSQL |
|---|---|---|
| SAP B1 tables (`OSTC`, `TFC1`, `OFML`, …) | `"SCHEMA"."TABLE"` | `[TABLE]` (DB/user database from the connection string; **schema never emitted**) |
| Add-on tables (`AliquotaPadrao`, `TributacaoCclass*`) | `"SCHEMA"."Table"` (mixed case preserved) | `[Table]` |
| System views (`SYS.TABLE_COLUMNS`, `sys.tables`) | unqualified, global | unqualified |
| Inline `UPDATE OSTC SET TfcId` in `write.ts` | uses `quoteTable(schema,'OSTC')` | hard-coded `[OSTC]` |
| Row limits | `LIMIT n` after `ORDER BY` | `TOP n ` right after `SELECT` |
| Placeholders | `?` (positional, repeated) | `@p0…@pn` (named, index = position in the array) |

---

## 3. TRANSPORT PROTOCOL (brain ⇄ edge agent)

### 3.1 Socket.IO server (`hub.ts`)

```ts
this.io = new SocketIOServer(httpServer, { cors: { origin: '*' }, path: '/socket.io' });
```
Same TCP port as MCP (`HTTP_PORT`), dedicated path `/socket.io`. `SOCKET_PORT` is read from config and **never used**. CORS allows any origin; no `serveClient` override, no namespaces, no rooms.

Handshake middleware (runs before `connection`):
```ts
this.io.use((socket, next) => {
  const token = socket.handshake.auth?.token;
  if (token !== this.token) return next(new Error('Token inválido'));
  next();
});
```
Auth is **only** via the Socket.IO handshake `auth` payload field `token`; strict `!==` string compare; no hashing, no timing-safe compare, no expiry, single global token for all tenants. `auth.tenantId` is sent by both agent implementations but **ignored** by the hub.

### 3.2 Event inventory

| direction | event | payload | notes |
|---|---|---|---|
| agent → brain | `register` | `AgentRegistration` = `{ tenantId, dbType: 'hana'\|'mssql', agentVersion, schema? }` | fire-and-forget, no ack, emitted on every `connect` |
| agent → brain | `HEARTBEAT` | `{ tenantId: string }` on the wire (agents send `{ tenantId, status: 'alive' }`; `status` ignored) | every 30 s |
| agent → brain | (socket.io built-in) `disconnect` | reason | hub removes entries by `socket.id` |
| brain → agent | `QUERY` | `{ sql, params, requestId }` | |
| brain → agent | `MUTATE` | `{ sql, params, requestId }` | |
| brain → agent | `SL_RELAY` | `{ url, method, headers?, body?, requestId }` | declared in `protocol.ts` + handled by the TS agent, **never emitted by any brain tool** |
| agent → brain | `QUERY_RESULT` | `{ requestId, rows?, error? }` | |
| agent → brain | `MUTATE_RESULT` | `{ requestId, rowsAffected?, error? }` | |
| agent → brain | `SL_RELAY_RESULT` | `{ requestId, result?: { status, text, setCookies: string[] }, error? }` | |

No ack callbacks are used anywhere on the brain side — responses arrive as **separate named events**, correlated only by `requestId`.

### 3.3 Registration and lookup by `tenantId`

Registry: `Map<string /*tenantId*/, AgentInfo>`, `AgentInfo = { id /*socket.id*/, tenantId, dbType, schema, agentVersion, connectedAt, lastHeartbeat }`.

`register` handler defaults: `tenantId → data.tenantId || 'default'`, `dbType → data.dbType || 'hana'`, `agentVersion → data.agentVersion || 'unknown'`, `schema` passed through (may be `undefined`), `connectedAt = lastHeartbeat = Date.now()`. `agents.set(tenantId, info)` — **re-registration under the same tenantId silently replaces the entry**; `Map` insertion order is preserved on replace, so `agents.values().next()` remains the first-registered tenant.

On `disconnect`, all entries whose `info.id === socket.id` are deleted (the loop does not break, and a replaced entry never matches the old socket id → the *new* registration survives an old socket's disconnect).

Lookup:
```ts
getSocket(tenantId) { const a = this.agents.get(tenantId) || this.agents.values().next().value;
                     return a ? (this.io.sockets.sockets.get(a.id) || null) : null; }
getAgent(tenantId?) { if (tenantId) return this.agents.get(tenantId) || null;
                     return this.agents.values().next().value || null; }
listAgents() { return [...this.agents.values()]; }
```
Asymmetry to preserve: **explicit** `tenantId` never falls back to another tenant (`getAgent` → `null` → `Erro: nenhum agent conectado.`), but an omitted `tenantId` picks the **first entry in insertion order**. `getSocket`'s fallback exists but is unreachable through `queryAgent`, which always calls it with the resolved `agent.tenantId`.

### 3.4 Request lifecycle (`agent-pool.ts`)

```ts
const DEFAULT_TIMEOUT_MS = 30_000;
queryAgent(hub, tenantId, event, payload, timeoutMs = DEFAULT_TIMEOUT_MS): Promise<any>
```
1. `hub.getAgent(tenantId)` → null → reject `Nenhum agent conectado${tenantId ? \` para tenant "${tenantId}"\` : ''}`.
2. `hub.getSocket(agent.tenantId)` → null → reject `Socket do agent não encontrado`.
3. `requestId = \`${event}_${Date.now()}_${Math.random().toString(36).slice(2, 8)}\`` — e.g. `QUERY_1733756400123_k3f9aq`; the random suffix is base-36 of `Math.random()` and can be **shorter than 6 characters**.
4. `resultEvent = event === 'QUERY' ? 'QUERY_RESULT' : event === 'MUTATE' ? 'MUTATE_RESULT' : 'SL_RELAY_RESULT'` — anything not `QUERY`/`MUTATE` maps to `SL_RELAY_RESULT`.
5. Arm `setTimeout(timeoutMs)` → on fire: `pending.delete(requestId)` and reject `Timeout: agent não respondeu ${event} em ${timeoutMs}ms`. **The `socket.off(resultEvent, handler)` call is missing from the timeout path → one leaked listener per timed-out request.**
6. Response handler: ignore unless `data.requestId === requestId`; then `socket.off`, `clearTimeout`, `pending.delete`, and
   * `data.error` truthy → reject `new Error(data.error)`;
   * else resolve `data.rows ?? data.result ?? { rowsAffected: data.rowsAffected }`.
     `rows: []` resolves as `[]` (not nullish); `MUTATE` with `rowsAffected: 0` resolves `{ rowsAffected: 0 }`.
7. `socket.emit(event, { ...payload, requestId })`.

There is **no retry, no idempotency key persistence, no per-request cancellation, no concurrent-request limit**. Module-level `pending` map is written but never read for routing (routing is by the per-socket listener), and entries that arrive after a timeout still match `requestId` → they simply find no listener. `hub.getSocket()` per call means a mid-flight reconnect is not followed.

### 3.5 Timeout / retry budget across the whole chain (must be preserved or consciously re-planned)

| layer | value |
|---|---|
| Brain request timeout | **30 000 ms** (`DEFAULT_TIMEOUT_MS`), no retry |
| Agent → brain connect timeout | 20 000 ms |
| Agent reconnect policy | `reconnection: true`, `reconnectionAttempts: Infinity`, `reconnectionDelay: 1000`, `reconnectionDelayMax: 30000` |
| Agent heartbeat interval | 30 000 ms |
| HANA connect timeout | 8 000 ms → `HANA: timeout na conexão` |
| HANA query/mutate timeout | 75 000 ms → `HANA: timeout na query` / `HANA: timeout na mutação` |
| MSSQL | `connectionTimeout: 8000`, `requestTimeout: 75000`, `encrypt: false`, `trustServerCertificate: true` |
| Docker healthcheck | `interval 30s, timeout 10s, start-period 5s, retries 3`, probes `GET /api/status`, `EXPOSE 3010`, `CMD node legacy/node/brain/dist/index.js` |

**Brain 30 s < agent 75 s DB timeout**: a slow query/mutation is reported to the MCP client as `Timeout: …` while the agent may still complete it server-side. For `MUTATE` this means a write can succeed after the tool reports failure. Any port that shortens/lengthens either number changes observable behavior.

### 3.6 Agent-side handler validation (`legacy/node/agent/src/handlers.ts`)

Guards that decide whether the brain ever gets a reply — mirror these or the .NET agent contract drifts:
* `QUERY`/`MUTATE`: drop silently (no reply) unless `typeof data.requestId === 'string' && typeof data.sql === 'string'`.
* `params` used only if `Array.isArray(data.params)`, else `undefined`.
* Replies are emitted **only** `if (socket.connected)` — a mid-flight disconnect loses the response and the brain times out.
* Error text defaults: `'Query falhou'`, `'Mutação falhou'`, `'SL relay falhou'` when the thrown value is not an `Error`.
* `MUTATE` runs `validateMutation(sql)` first; failure throws `MutationGuard: ${reason}` → returned as `MUTATE_RESULT.error`.

**Divergence found (needs a decision during the port, not a silent change):** the existing `packages/agent-dotnet/AgentWorker.cs` answers `QUERY`/`MUTATE` through the Socket.IO **ack callback** (`callback?.InvokeAsync({ requestId, rows })`), while this brain listens for separate `QUERY_RESULT`/`MUTATE_RESULT` **events** and never passes an ack listener. Since `socket.emit(event, payload)` registers no ack, `callback` is null on the .NET side → the deployed .NET agents would time out against this brain (and that guard also adds `TributacaoCclassLinha` to its whitelist, which the TS list does not). Keep the event-based contract in the new .NET brain unless you also change the agents.

---

## 4. AUTH & CONFIG

### 4.1 Brain env variables (`brain/src/config.ts`)

Loader: `dotenv.config({ path: resolve(dirname(import.meta.url), '../../.env') })` — i.e. `packages/.env` for both `src` (tsx) and `dist` layouts (`legacy/node/brain/{src,dist}` → `../../` = `packages/`).

| var | config field | type | default | purpose |
|---|---|---|---|---|
| `HTTP_PORT` | `httpPort` | int | **3010** | Single port for MCP HTTP **and** Socket.IO |
| `SOCKET_PORT` | `socketPort` | int | **3011** | Read into the config object; **never referenced anywhere** |
| `BRAIN_TOKEN` | `brainToken` | string | **`dev-token-change-me`** | Socket.IO handshake token for agents |
| `MCP_PATH` | `mcpPath` | string | **`/mcp`** | Express route for MCP Streamable HTTP POST |

Helpers: `env(key, fallback?)` returns the value if `!== undefined && !== ''`, else the fallback, else **throws** `Variável de ambiente ${key} não configurada`. `envInt(key, fallback)` → `parseInt(v, 10)` if set (no NaN guard: `HTTP_PORT=abc` → `NaN` → `listen` failure), else fallback. Because both brain vars have fallbacks, the throw path is effectively dead for the brain.

### 4.2 Agent env variables (`agent/src/config.ts`, same `.env` resolution)

| var | default | required? | purpose |
|---|---|---|---|
| `BRAIN_URL` | — | **required (throws)** | Socket.IO URL of the brain (examples: `http://localhost:3010`, `https://sua-vps:3010`, and in `agent-dotnet/appsettings.json` a bare `http://…sslip.io` host) |
| `BRAIN_TOKEN` | — | **required (throws)** | Must equal the brain's |
| `TENANT_ID` | `default` | no | Registry key |
| `DB_TYPE` | `hana` | no | `hana` → HANA block, else MSSQL block; anything else → `[Agent] Configuração de banco inválida…` + `exit(1)` |
| `HANA_HOST` / `HANA_PORT` / `HANA_USER` / `HANA_PASSWORD` / `HANA_SCHEMA` | `—` / `30015` / required / required / required | yes except port | Only read when `DB_TYPE=hana`; `HANA_SCHEMA` is also what the agent reports as `AgentInfo.schema` |
| `HANA_DATABASE` | `undefined` | no | → `dbName` in `hdb.createClient` only when non-empty |
| `MSSQL_SERVER` / `MSSQL_PORT` / `MSSQL_USER` / `MSSQL_PASSWORD` / `MSSQL_DATABASE` | `—` / `1433` / required / required / required | yes except port | Only read when `DB_TYPE=mssql` |

Example files: `.env.example` (`HTTP_PORT`, `BRAIN_TOKEN`, `MCP_PATH`), `legacy/node/agent.env.example` (agent block, incl. `HANA_SCHEMA=02CDPRODUTOR`), `packages/.env` (dev, `SOCKET_PORT=3010`, `BRAIN_TOKEN=test-token-123`, `HANA_SCHEMA=98ONETESTE`). `packages/agent-dotnet/appsettings.json` binds section `Agent` → `AgentConfig` (`BrainUrl, BrainToken, TenantId, DbType, HanaHost, HanaPort=30013, HanaUser, HanaPassword, HanaSchema`) and **contains live credentials + a token — do not copy it into the new brain's config; move to secrets.**

### 4.3 How `BRAIN_TOKEN` actually authenticates

* **Agents:** yes — Socket.IO handshake middleware, `socket.handshake.auth.token`, exact string equality against `config.brainToken`; mismatch → `next(new Error('Token inválido'))` and the connection is refused. Agents send it as `io(url, { auth: { token, tenantId } })`. **Not** a query param, **not** an HTTP header (the .NET agent passes the same `Auth` dictionary through `SocketIOClient`).
* **MCP HTTP endpoint:** **not authenticated at all.** There is no middleware and no header/query/API-key check on `app.post(config.mcpPath, …)`, `/api/status`, or `/health`. `config.brainToken` is passed only into `new Hub(httpServer, config.brainToken)`. Any client that can reach the port can call every tool, including the `confirm=YES` writers. The single token is global — there is no per-tenant credential, no tenant scoping of the MCP caller, and no way for the brain to distinguish which MCP client asked; `tenantId` is a caller-supplied routing hint, not an authorization claim. If the .NET port adds bearer/`Authorization` checking it is a **behavior change** to plan deliberately.
* Authentication of the database itself is entirely on the agent side (`HANA_USER`/`HANA_PASSWORD`, typically `SYSTEM`; `MSSQL_USER`/`PASSWORD`), and the schema is set with `SET SCHEMA "<escaped>"` right after connect.

---

## 5. AUDIT (`brain/src/audit.ts`)

* **Where:** a single append-only **JSON Lines file**, computed relative to the module directory:
  `LOG_PATH = resolve(__dirname, '../../../audit-log.jsonl')` → for `legacy/node/brain/{src,dist}` this resolves to the **monorepo root** `/Users/leofigueiredo/RNVSolucoes/ReformaTrib/audit-log.jsonl`. Not stdout, not the database, not configurable by env var. Written with `appendFileSync(LOG_PATH, line, 'utf8')` — **synchronous/blocking**, `line = JSON.stringify(entry) + '\n'`, no rotation, no directory creation (fails if the parent path is invalid), and the directory must be writable by the service account. No `audit-log.jsonl` exists in the repo yet.
* **Record shape** (`AuditEntry`):
  ```ts
  { timestamp: string;   // ALWAYS overwritten: { ...entry, timestamp: new Date().toISOString() }
    tenantId: string;    // agent.tenantId, never params.tenantId
    tool: string;        // MCP tool name
    confirm: string;     // 'NO' | 'YES'
    sql?: string | string[];
    params?: unknown[];
    result?: unknown;    // MUTATE reply ({rowsAffected}) or write_tax_code steps array
    error?: string; }
  ```
  Key order in the written line is `timestamp` first (because the spread is `{ ...entry, timestamp }` and `timestamp` already exists in `entry`, its original position is kept and the value replaced — all callers pass `timestamp: ''`, a no-op placeholder).
* **Who writes what:** only the four mutating tools.
  | tool | confirm | `sql` | `params` | `result`/`error` |
  |---|---|---|---|---|
  | `sapb1_write_tax_code` | `NO` | `string[]` all planned steps | `allParams.flat()` — **flattened across steps**, indices lost | – |
  | `sapb1_write_tax_code` | `YES` ok | `string[]` | `allParams.flat()` | `result: [{step,sql,rowsAffected}]` |
  | `sapb1_write_tax_code` | `YES` fail | `string[]` | **absent** | `error: msg` |
  | `sapb1_write_determination` | `NO`/`YES` ok | single `string` | `[...]` | `result: r` / `error` |
  | `sapb1_write_rate` | `NO`/`YES` ok | single `string` | `[...]` | `result: r` / `error` |
  | `sapb1_write_default_rate` | `NO`/`YES` ok | single `string` | `[...]` | `result: r` / `error` |
* `NO` (preview) is audited **before** returning, i.e. previews are logged even though nothing executes. `YES` is audited **after** the DB call (success or throw) — a crash outside the `try`, or a mid-loop failure in `write_tax_code`, records the full planned statement list rather than only what ran. Nothing is logged for read tools (`read_tax_code`, `read_determination`, `read_formulas`, `read_default_rates`, `read_cst_classification`, `inspect_schema`) — **reads are unaudited**, and the existence/determination pre-reads inside write tools are likewise unlogged except as part of the write entry. No request/response row data is captured; no user/client identity is captured.

---

## 6. DOMAIN RULES ENCODED IN THE CODE

### 6.1 Mutation whitelist (enforced on the **agent**, not in the brain)

`legacy/node/agent/src/mutation-guard.ts`:
```ts
const ALLOWED_OPS    = /^\s*(INSERT\s+INTO|UPDATE)\s/i;
const FORBIDDEN_OPS  = /\b(DROP|DELETE|TRUNCATE|ALTER|GRANT|REVOKE|EXEC|EXECUTE|CALL|MERGE|UPSERT)\b/i;
const tableMatch     = /(?:INSERT\s+INTO|UPDATE)\s+("([^"]+)"|`([^`]+)`|\[([^\]]+)\]|(\w+))/i;
// tableName = group2|3|4|5, upper-cased, compared against MUTATION_TABLES (case-insensitive by uppercase)
```
Order of evaluation, with exact reasons: empty/whitespace SQL → `SQL vazio`; any `FORBIDDEN_OPS` word **anywhere in the string** (word-boundary, case-insensitive) → `Operação proibida detectada`; not an `INSERT INTO`/`UPDATE` prefix → `Apenas INSERT INTO e UPDATE são permitidos`; no table match → `Não foi possível identificar a tabela alvo`; table not in `MUTATION_TABLES` → `Tabela "${X}" não está na whitelist (${allowed.join(', ')})`. Wrapped by the handler as `MutationGuard: ${reason}`.

Consequences to keep: the forbidden scan is over the **whole SQL text**, so a table/column/value containing `CALL`, `MERGE`, `EXEC`, … trips it; the table regex inspects only the **first** `INSERT INTO|UPDATE` occurrence, so a multi-statement payload is whitelisted on statement 1 only; `DELETE`/`DROP` are blocked but there is no parameterization check, so `UPDATE … WHERE 1=1` passes. Whitelist = **7 tables**: `OSTC, OTFC, TFC1, OSTA, TCD3, AliquotaPadrao, TributacaoCclass`. (`.NET` agent currently allows 8 — adds `TributacaoCclassLinha`.) Note the asymmetry: `TCD1/TCD2` (determination headers), `OSTT` (tax types), `OFML/FML1` (formulas) are **not** writable and no tool even targets them — the brain can only append determination **lines** and read formulas/types.

### 6.2 SAP B1 objects touched, by table (verbatim from the SQL)

| table | kind | columns read | columns written | used by |
|---|---|---|---|---|
| `OSTC` | B1 tax code | `Code, Name, Rate, TfcId, ValidForAR, ValidForAP` | same 6 (INSERT) + `TfcId` (UPDATE) | read/write tools |
| `OTFC` | tax family header | `AbsId, Code` | `AbsId, Code` | write family path |
| `TFC1` | family lines | `AbsId/TfcId, DispOrder, TypeId, FmlId` | `AbsId, DispOrder, TypeId, FmlId` | family + usage queries |
| `OSTT` | tax types | `AbsId, Name` | — | name joins only |
| `OSTA` | tax rate master | `Code, Name, Rate, Type, EfctDate` | same 5 (INSERT) | read rates / write rate |
| `TCD1`/`TCD2` | determination headers | `AbsId, Name, Tcd1Id` | — | read only |
| `TCD3` | determination lines | `AbsId, Tcd2Id, EfctFrom, EfctTo, TaxCode` | `Tcd2Id, EfctFrom, EfctTo, TaxCode`; SET `TaxCode, EfctFrom, EfctTo` | read + write |
| `TCD5` | determination conditions | `AbsId, Tcd3Id, FieldId, Value` | — | read only |
| `OFML` | formulas | `AbsId, Code, Descr, SttId, FmlLang, FmlType, IsOrigFml, UpdateDate` | — | read only |
| `FML1` | formula variables | `FmlId, DispOrder, VarName, Category, Parameter, DataType` | — | read only |
| `AliquotaPadrao` | add-on global rates | `SELECT *` | `TipoAliquotaId, TaxCode, Rate, DataInicial, DataFinal` | read + write |
| `TributacaoCclass` | add-on CST | `Id, CST, DescricaoCST` | (whitelisted, never written) | read |
| `TributacaoCclassLinha` | add-on cClassTrib | `Id, TributacaoId, cClassTrib, DescricaoClassTrib, pRedIBS, pRedCBS` | — | read |
| `SYS.TABLE_COLUMNS` / `sys.tables+columns+types` | metadata | see §2.7 | — | inspect |

### 6.3 Tax-reform constants embedded in tool descriptions (the only machine-visible domain data)

* `OSTT.AbsId` (TypeId) codes: **33 = CBS, 34 = IBS UF** (§1.5 `typeId` description; also the `familyLines` example `{"dispOrder":1,"typeId":33,"fmlId":22}`).
* `OFML.AbsId` (FmlId) codes: **22 = ICMS, 61 = CBS** (§1.6 `fmlId` description).
* `TipoAliquotaId`: **1 = Fixa, 2 = Padrão, 3 = Sem Alíquota, 4 = Uniforme Nacional, 5 = Uniforme Setorial**, and `AliquotaPadrao` is described as **5 global rows with validity** ("5 linhas: CBS, IBS-UF, etc"), used at the **2027 cutover** ("virada 2027") — §1.7/§1.8 (`typeId` described as `ID do tipo (1-5)`).
* Formula-chain claim: **ICMS → IPI/PIS/COFINS → CBS/IBS** (§1.6 description; §6.6 corroborates from live data).
* Determination model: **TCD1 → TCD2 → TCD3 → TCD5**, with `EfctFrom`/`EfctTo` validity windows on TCD3 and `EfctTo=''` meaning open-ended ("Vazio = indeterminado").
* `OSTA.EfctDate` is the rate validity date; rate values are expressed in **percent units** (`0.9` = 0.9%), while `OSTC.Rate` is described as "Alíquota padrão (ex: 19.5)".
* No reform date is hard-coded in the SQL or the tools: the windows `2025-11-01 → 2026-12-31` and `2027-01-01` appear only in the offline audit scripts/reports, and `AliquotaPadrao.DataInicial/DataFinal`, `OSTA.EfctDate`, `TCD3.EfctFrom/EfctTo` are caller-supplied `YYYY-MM-DD` strings with **no format, parse, ordering, or overlap validation** anywhere in the brain. **There is no validity-window arithmetic to port** — the brain passes dates through as strings.

### 6.4 Validations that DO exist (complete list — nothing else is checked)

1. Zod schema validation (types, `maxLength: 8` on `code`, `confirm`/`action` enums).
2. An agent must be registered for the (optional) tenant.
3. `sapb1_write_tax_code`: existence pre-check via `checkTaxCodeExists` → `Código "X" já existe.` (errors swallowed).
4. `sapb1_write_tax_code`: `JSON.parse(familyLines)` must succeed.
5. `sapb1_write_determination`: `tcd2Id` for INSERT, `tcd3Id` for UPDATE.
6. `sapb1_write_default_rate`: `taxCode` for INSERT.
7. Two-step confirmation: **nothing mutating executes unless `confirm === 'YES'`**; `NO` yields SQL text + params in a `PREVIEW (confirm=NO):` block and returns before any `MUTATE`.
8. Agent-side `MutationGuard` (§6.1).
9. `sapb1_inspect_schema` empty-table reporting, not-found messages for code/formula/tax code.

### 6.5 Validations that DO **not** exist (do not invent them silently)

`Rate` is never derived from, nor cross-checked against, `Name`/family composition — **there is no description-vs-rate check in the MCP tools.** The "OSTC.Name carries the legible composition and `OSTC.Rate` = the sum of the components (e.g. `20,5 = 19,5 + 0,9 + 0,1`)" observation lives only in the offline audit scripts at the repository root (`audit-desc-x-aliq*.js`, `audit-premissas*.js` → `*.json`/`evidencia-*.txt`, and claim #10 of `auditoria-sugestao-2027.md`), which connect directly to HANA and are **not part of the brain**. Likewise absent: `typeId`/`fmlId`/`dispOrder` existence validation against `OSTT`/`OFML`, `EfctFrom <= EfctTo`, determination-period overlap detection, `ValidForAR/AP ∈ {Y,N}`, family-line schema validation, duplicate `OSTA.Code`/`AliquotaPadrao` guarding, and any transaction/rollback around multi-step writes.

### 6.6 Ground-truth reference data (from `auditoria-sugestao-2027.md`, measured on production schema `02CDPRODUTOR`, 2026-12-07/08) — useful for port acceptance tests, **not** encoded in code

* Dependency graph of `TFC1.FmlId → OFML/FML1`, and the 12 formula texts (`OFML.FmlLang`) proving **CBS/IBS/IS base deducts `ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt`**, `IBSMun` additionally adds `IS_TaxAmt`, and `FmlId 67 (IBSUF_DIF)` is the only one using `Round(Rate * BaseAmt, 2)`.
* `FML1.Parameter` addressing `<Categoria>_<tipo>_<slot>`; `Rate` = `1_2_<tipo>_-1` (rate is addressed **per tax type, not per code**); `ICMS_TaxAmt` in CBS = `1_3_10_-4` (so `TFC1.DispOrder` is a real data dependency).
* Types in use: ICMS 10, IPI 16, PIS 19, COFINS 21, ISS 24, IS 32, CBS 33, IBS UF 34, IBS Mun 35. Formulas: ICMS 22, IPI 33, PIS 38, COFINS 40, IS 60, CBS 61, IBSUF 62, IBSMun 63, CBS_DIF 66, IBSUF_DIF 67, IBSMUN_DIF 68, IS_DIF 69.
* Family model: `OSTC.TfcId → OTFC.AbsId → TFC1(DispOrder, TypeId, FmlId) → OSTA` (270 rows, `EfctDate` populated in 270/270). **The `TFC1` key column is reported as `TfcId`**, which matches `getTaxCodeFamilyWithNames` but **contradicts** `insertTaxCodeFamily`/`getFormulaUsage`/`getTaxCodeFamily`, which use `AbsId`. Confirm against `sapb1_inspect_schema` output before porting the INSERT column list — this is the single highest-risk semantic difference for tax-calculation fidelity.

---

## 7. BEHAVIORS AND DEFECTS TO REPRODUCE VERBATIM

Deliberate-fidelity list; each is observable through the MCP surface.

1. **MCP endpoint is unauthenticated**; `BRAIN_TOKEN` only gates Socket.IO (§4.3).
2. **Errors are `type:'text'` content, never `isError`** — clients cannot distinguish failure programmatically; prefixes are `Erro: `, `PREVIEW (confirm=NO):`, `Código "…" não encontrado.`, etc.
3. `getDialect` maps *any* non-`'hana'` `dbType` to MSSQL; unknown agent `dbType` never errors.
4. `MSSQL` never receives schema qualification (`quoteTable` ignores it), so a non-`dbo` schema in SQL Server is silently unsupported; the `write.ts` inline `UPDATE [OSTC]` additionally hard-codes the name.
5. **Empty-string `EfctTo`/missing values:** `params.tfcId ?? 0` writes `TfcId = 0`; `efctTo || ''` writes `''`; `validForAR/AP` defaults are the strings `'Y'`.
6. **`newTfcId = Date.now() % 100000`** — 5-digit surrogate, no uniqueness query, reused for `OTFC.AbsId`, every `TFC1.AbsId`, and `OSTC.TfcId`.
7. **`OTFC.Code` receives the tax code** (`[newTfcId, params.code]`), while `getFormulaUsage` surfaces `o.Code AS FamilyCode`.
8. **No transaction** around `sapb1_write_tax_code`'s 2..N steps; a mid-loop failure leaves earlier inserts committed and returns `Erro:` with no partial-results payload.
9. `write_tax_code`'s preview does **not** include the existence check's SQL, but the check **does** run during preview (one real `QUERY`).
10. Falsy-vs-absent semantics that must not be "fixed": `tcd2Id: 0` / `typeId: 0` / `fmlId: 0` → treated as absent (different branch); `TfcId: 0` → family lookup skipped.
11. `includeDetails` only works inside the `taxCode` branch; combining `taxCode` + `tcd2Id` ignores `tcd2Id`.
12. **N+1 queries** in `sapb1_read_determination` (`getTcd5Details` per row) and sequential `MUTATE` per family line — same wall-clock profile and same per-request 30 s timeout budget.
13. `auditLog` receives `timestamp: ''` and `params: allParams.flat()` (per-step grouping lost); file is `<repo-root>/audit-log.jsonl`, synchronously appended.
14. **Listener leak** on timeout in `agent-pool.ts` (§3.4 step 5); `pending` map entries are never swept.
15. **Stale agents are never evicted** — nothing compares `lastHeartbeat` to now; a dead-but-un-disconnected socket yields requests that hang for the full 30 s, and `getAgent()` may hand out a dead first tenant for every tenant-less call.
16. `SOCKET_PORT` is dead config; Socket.IO shares `HTTP_PORT`. Startup banner advertises `/socket.io/` with a trailing slash while the server path is `/socket.io`.
17. `/api/status` and `/health` are open, and `/api/status` leaks tenant ids, db types, and schema names.
18. One shared `McpServer` re-`connect()`ed per POST on a stateless transport: concurrent POSTs interleave on the same server object; no `Mcp-Session-Id`, `GET`/`DELETE` on `MCP_PATH` → 404.
19. `protocol.ts` types (`QueryPayload`, `MutatePayload`, `SLRelayPayload`, `SLRelayResult`, `HeartbeatPayload`) exist but the brain builds payloads inline; only `AgentInfo`/`AgentRegistration` are imported. `SL_RELAY` is fully implemented on the agent and unreachable from the brain.
20. Dead code to keep or consciously drop: `listDeterminations`, `getTaxCodeFamily`, `listCstClassificationLines`, `DbDialect.lockTimeout`, `MUTATION_TABLES`/`MutationTable` type, `paramCount` return values, `MCP_PATH`-adjacent GET/DELETE, unused `otfc`/`osta`/`tcd1`/`tcd5`/`tcd2` locals inside several builders.
21. Identifier casing is load-bearing (quoted everywhere except `schema.ts`): `TfcId`, `Tcd2Id`, `cClassTrib`, `pRedIBS`, `DescricaoCST`, `CstName`, `AliquotaPadrao`, `TipoAliquotaId`, `DataInicial`, `DataFinal`, `TypeName`, `FamilyCode`, `Cnt`, `Tcd1Id/Name`, `Tcd2Id/Name`, `Tcd3Id`, `usedBy`, `rowsAffected`, `requestId`, `agentVersion`→`version`.

---

## 8. SUGGESTED .NET SHAPING (1:1 mapping, no behavior change)

| TS construct | C# target |
|---|---|
| `McpServer` + `registerTool` + zod | Model Context Protocol C# SDK `McpServer`/`ServerPrimitive` with `JsonSchema`-derived input schemas; encode `required`, `default`, `maxLength`, `enum`, and the Portuguese `description` strings exactly. Apply zod defaults manually in deserialization (`includeFamily=true`, `includeRates=true`, `rate=0`, `validForAR='Y'`, `validForAP='Y'`, `efctTo=''`, `includeDetails=false`, `includeVariables=true`, `includeUsage=false`, `includeLines=true`). |
| `StreamableHTTPServerTransport` stateless JSON | Map `POST {MCP_PATH}` to the SDK's streamable HTTP transport, stateless, single-JSON-response mode; leave `GET`/`DELETE` unmapped (404). |
| `express` routes `/api/status`, `/health` | Minimal-API endpoints returning the same JSON field names/order and `System.Text.Json` casing (`tenantId`, `dbType`, `schema`, `version`, `lastHeartbeat`, `connectedSince`, `status`, `agents`, `uptime`) — camelCase, and omit `null` only where `undefined` is omitted today. |
| `Hub` | Singleton; `ConcurrentDictionary<string, AgentInfo>` **plus a preserved insertion-order list** (`Map` order drives the "first agent" fallback); Socket.IO server via the `Socket.IO.Server` ASP.NET Core middleware at `/socket.io` with the handshake-auth filter and the exact `Token inválido` message. |
| `queryAgent` | `Task<JsonElement>` with `requestId = $"{event}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{random6}"`, `Task.Delay`/`CancellationTokenSource(30_000)`, listener removal on both paths (fix or replicate §7.14 knowingly), unwrap `rows ?? result ?? {rowsAffected}`. |
| `DbDialect` | `IDbDialect { Name; QuoteId; QuoteTable; Top; Param; LockTimeout; }` + `HanaDialect`, `MssqlDialect`; keep the ignored-`schema`/ignored-`index` quirks. |
| SQL builders | Static class returning `(string Sql, IReadOnlyList<object?> Params)` — mirror the "builder returns empty params, caller supplies positionally" contract, or switch every call site together to builder-owned params. |
| `auditLog` | `File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "../../../audit-log.jsonl"))` equivalent — pick an explicit config-driven path but keep the JSONL record shape and `timestamp` = UTC ISO-8601 with milliseconds. |
| Env config | `IConfiguration` binding of `HTTP_PORT`, `SOCKET_PORT`, `BRAIN_TOKEN` (default `dev-token-change-me`), `MCP_PATH` (default `/mcp`) + `int.TryParse`; keep the same default values so existing deployments are unaffected. |

---

## Appendix A — verified `tools/list` output (generate the parity baseline)

Produced by running the repo's own zod definitions through the installed converter chain (`zod 3.25.76` + `zod-to-json-schema 3.25.2`, options `strictUnions: true`, `pipeStrategy: 'input'`) — i.e. byte-equivalent to what the running server advertises, in registration order. `title`, `description` and `annotations` are transcribed from the `registerTool` config. Reproduce this exactly, then diff against `tools/list` from the .NET build.

```json
[
  {
    "name": "sapb1_read_tax_code",
    "title": "Ler Código de Imposto SAP B1",
    "description": "Lê código de imposto com composição completa: OSTC + família (OTFC/TFC1 com nomes de tipo) + alíquotas (OSTA). Use para consultar códigos existentes antes de criar novos.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente. Opcional — usa o primeiro conectado." },
        "code": { "type": "string", "description": "Código específico (ex: \"5102002R\"). Se omitido, lista os primeiros 200." },
        "includeFamily": { "type": "boolean", "default": true, "description": "Incluir composição da família (TFC1)." },
        "includeRates": { "type": "boolean", "default": true, "description": "Incluir alíquotas OSTA com vigência." }
      },
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
  },
  {
    "name": "sapb1_read_determination",
    "title": "Ler Determinação de Código de Imposto",
    "description": "Lê regras de determinação (TCD1→TCD2→TCD3→TCD5). Mostra quais códigos são usados em quais condições e suas vigências.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "taxCode": { "type": "string", "description": "Filtra por código de imposto." },
        "tcd2Id": { "type": "number", "description": "Filtra linhas TCD3 por TCD2 específico." },
        "includeDetails": { "type": "boolean", "default": false, "description": "Incluir detalhes TCD5 para cada linha." }
      },
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
  },
  {
    "name": "sapb1_write_tax_code",
    "title": "Criar Código de Imposto SAP B1",
    "description": "Cria código de imposto (OSTC + família OTFC/TFC1). confirm=\"NO\" para preview, confirm=\"YES\" para executar.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "confirm": { "type": "string", "enum": ["NO", "YES"], "description": "NO=preview, YES=executar." },
        "code": { "type": "string", "maxLength": 8, "description": "Código do imposto (ex: \"RT510003\")." },
        "name": { "type": "string", "description": "Nome descritivo." },
        "rate": { "type": "number", "default": 0, "description": "Alíquota padrão (ex: 19.5)." },
        "tfcId": { "type": "number", "description": "ID da família OTFC existente. Se omitido, cria nova." },
        "validForAR": { "type": "string", "default": "Y", "description": "\"Y\" ou \"N\" — válido para contas a receber." },
        "validForAP": { "type": "string", "default": "Y", "description": "\"Y\" ou \"N\" — válido para contas a pagar." },
        "familyLines": { "type": "string", "description": "JSON array de linhas TFC1: [{\"dispOrder\":1,\"typeId\":33,\"fmlId\":22},...]." }
      },
      "required": ["confirm", "code", "name"],
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": false, "destructiveHint": false, "idempotentHint": false, "openWorldHint": false }
  },
  {
    "name": "sapb1_write_determination",
    "title": "Criar/Atualizar Linha de Determinação TCD3",
    "description": "Cria ou atualiza linha de determinação (TCD3 com vigência + código). confirm=\"NO\" para preview.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "confirm": { "type": "string", "enum": ["NO", "YES"], "description": "NO=preview, YES=executar." },
        "action": { "type": "string", "enum": ["INSERT", "UPDATE"], "description": "INSERT para nova linha, UPDATE para alterar." },
        "tcd2Id": { "type": "number", "description": "ID do TCD2 (obrigatório para INSERT)." },
        "tcd3Id": { "type": "number", "description": "ID do TCD3 (obrigatório para UPDATE)." },
        "efctFrom": { "type": "string", "description": "Data início vigência (YYYY-MM-DD)." },
        "efctTo": { "type": "string", "default": "", "description": "Data fim vigência (YYYY-MM-DD). Vazio = indeterminado." },
        "taxCode": { "type": "string", "description": "Código de imposto." }
      },
      "required": ["confirm", "action", "efctFrom", "taxCode"],
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": false, "destructiveHint": false, "idempotentHint": false, "openWorldHint": false }
  },
  {
    "name": "sapb1_write_rate",
    "title": "Inserir Alíquota OSTA",
    "description": "Insere alíquota com vigência (OSTA). confirm=\"NO\" para preview.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "confirm": { "type": "string", "enum": ["NO", "YES"], "description": "NO=preview, YES=executar." },
        "code": { "type": "string", "description": "Código da alíquota (StaCode)." },
        "name": { "type": "string", "description": "Nome descritivo." },
        "rate": { "type": "number", "description": "Alíquota (ex: 0.9 para 0.9%)." },
        "typeId": { "type": "number", "description": "ID do tipo (OSTT.AbsId — ex: 33=CBS, 34=IBS UF)." },
        "effectiveDate": { "type": "string", "description": "Data de vigência (YYYY-MM-DD)." }
      },
      "required": ["confirm", "code", "name", "rate", "typeId", "effectiveDate"],
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": false, "destructiveHint": false, "idempotentHint": false, "openWorldHint": false }
  },
  {
    "name": "sapb1_read_formulas",
    "title": "Ler Fórmulas de Imposto SAP B1",
    "description": "Lê fórmulas OFML/FML1 com variáveis e dependências. Use para entender a cadeia de cálculo (ICMS→IPI/PIS/COFINS→CBS/IBS).",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "fmlId": { "type": "number", "description": "ID da fórmula (ex: 22=ICMS, 61=CBS). Se omitido, lista todas." },
        "includeVariables": { "type": "boolean", "default": true, "description": "Incluir variáveis FML1." },
        "includeUsage": { "type": "boolean", "default": false, "description": "Incluir famílias que usam esta fórmula." }
      },
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
  },
  {
    "name": "sapb1_read_default_rates",
    "title": "Ler Alíquotas Padrão (AliquotaPadrao)",
    "description": "Lê alíquotas padrão globais com vigência (5 linhas: CBS, IBS-UF, etc). Usado na virada 2027.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "typeId": { "type": "number", "description": "ID do tipo (1=Fixa, 2=Padrão, 3=Sem Alíquota, 4=Uniforme Nacional, 5=Uniforme Setorial)." }
      },
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
  },
  {
    "name": "sapb1_write_default_rate",
    "title": "Criar/Atualizar Alíquota Padrão",
    "description": "Insere ou atualiza linha de AliquotaPadrao (virada 2027). confirm=\"NO\" para preview.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "confirm": { "type": "string", "enum": ["NO", "YES"], "description": "NO=preview, YES=executar." },
        "action": { "type": "string", "enum": ["INSERT", "UPDATE"], "description": "INSERT para nova linha, UPDATE para alterar." },
        "typeId": { "type": "number", "description": "ID do tipo (1-5)." },
        "taxCode": { "type": "string", "description": "Código de imposto (obrigatório para INSERT)." },
        "rate": { "type": "number", "description": "Alíquota (ex: 0.9 para 0.9%)." },
        "startDate": { "type": "string", "description": "Data início vigência (YYYY-MM-DD)." },
        "endDate": { "type": "string", "description": "Data fim vigência (YYYY-MM-DD)." }
      },
      "required": ["confirm", "action", "typeId", "rate", "startDate", "endDate"],
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": false, "destructiveHint": false, "idempotentHint": false, "openWorldHint": false }
  },
  {
    "name": "sapb1_read_cst_classification",
    "title": "Ler Classificação CST (TributacaoCclass)",
    "description": "Lê CST e cClassTrib com percentuais de redução (pRedIBS, pRedCBS).",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "includeLines": { "type": "boolean", "default": true, "description": "Incluir linhas com cClassTrib e percentuais." }
      },
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
  },
  {
    "name": "sapb1_inspect_schema",
    "title": "Inspecionar Schema do Banco",
    "description": "Lista colunas de tabelas SAP B1 para validar nomes antes de operações. Use para verificar estrutura real.",
    "inputSchema": {
      "type": "object",
      "properties": {
        "tenantId": { "type": "string", "description": "ID do tenant/cliente." },
        "table": { "type": "string", "description": "Nome da tabela (ex: \"OSTC\", \"TCD3\"). Se omitido, lista todas." }
      },
      "additionalProperties": false,
      "$schema": "http://json-schema.org/draft-07/schema#"
    },
    "annotations": { "readOnlyHint": true, "destructiveHint": false, "idempotentHint": true, "openWorldHint": false }
  }
]
```

Regenerate it yourself whenever the tool definitions change:

```bash
cd /Users/leofigueiredo/RNVSolucoes/ReformaTrib/packages/brain && npm run dev
# then POST an initialize + tools/list JSON-RPC pair to http://localhost:3010/mcp
# (stateless transport: no Mcp-Session-Id is returned; a single JSON body comes back)
```

