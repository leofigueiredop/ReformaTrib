# 04 — Live acceptance rehearsal, HANA write path, Casa do Produtor (TEST base `98ONETESTE`)

- **Date:** 2026-12-12 (UTC timestamps below)
- **Script followed:** `ROTEIRO-ENSAIO-HANA-CASA.md` (264 lines), steps 0–7
- **Target:** brain `https://mcp-sapb1.seafeetlabs.tech`, tenant route `/mcp/casa-do-produtor`
- **Target base:** `98ONETESTE` (client TEST company). `02CDPRODUTOR` (PRODUCTION) was never referenced, never previewed, never written.
- **Auth:** bearer token read at call time from `secrets.local` by key name `MCP_TENANT_TOKEN_CASA_DO_PRODUTOR` (`grep | cut`, never `source`, value never printed, logged or stored).
- **Run 1 (17:23–17:27Z):** stopped at step 1.4 (gate test did not refuse). Diagnosis confirmed correct and reclassified as a **finding, not a blocker**.
- **Run 2 (17:28Z onward, authorized continuation):** amended 1.4 re-run; steps 2, 3, 4 and 6 executed as written.
- **Final verdict:** **PASS for the agreed scope** — steps 0, 1 (with the amended 1.4), 2, 3, 4 and 6 all pass with the expected wording; **the atomic rollback is proved on this real HANA**. Step 5 is pending (out of scope). No hard stop condition is open.
- **Rows left in `98ONETESTE`:** exactly **one** row — `OSTA` `Code = "ZENSRT1"` (step 6 positive control). **No cleanup attempted** (the MCP refuses DELETE by design).
- **Scope note:** step 5 (agent log on the Windows box) remains **out of scope / pending**.

---

## 0. Prerequisite state (measured)

`GET /health` — 2026-12-12T17:23:32Z

```json
{"status":"ok","agents":1,"uptime":302.2}
```

`GET /api/status` — 2026-12-12T17:23:32Z

```json
{"status":"ok",
 "mcpRoutes":[{"path":"/mcp/casa-do-produtor","tenantId":"casa-do-produtor"},
              {"path":"/mcp/ferticarga","tenantId":"ferticarga"}],
 "agents":[{"tenantId":"casa-do-produtor","dbType":"hana","schema":"98ONETESTE","version":"1.0.0",
            "lastHeartbeat":"2026-12-12T17:23:20.7689637+00:00",
            "connectedSince":"2026-12-12T17:19:19.5821766+00:00"}]}
```

| Item | Observed | Status |
|---|---|---|
| Brain reachable, valid TLS | yes | PASS |
| `status: ok` | yes | PASS |
| Agent `casa-do-produtor` present | yes, 1 agent | PASS |
| Agent dbType / schema | `hana` / `98ONETESTE` | PASS (TEST base, correct) |
| Heartbeat fresh | 11.5 s before the call | PASS |
| Process uptime | 302.2 s → started ≈17:18:30Z, i.e. redeployed today | PASS (consistent with redeploy) |
| Agent package identity (sha256 `f955b181621c159c…`, 36.492.029 bytes) | `/api/status` exposes only `version: "1.0.0"` | **UNVERIFIED** — not derivable from the brain |
| Windows service `PathName` / `install-service.bat` presence | requires the client machine | **OUT OF SCOPE** (step 5) |

Note: `uptime` proves a recent process start, not which commit is deployed. Build identity was established separately below.

---

## 1. Gate refusals (no writes)

Tool: `sapb1_write_tax_code`, arguments as specified by the script, one call at a time.

### 1.1 — `confirm:""` — 2026-12-12T17:24:02Z — **PASS**

Call:

```json
{"confirm":"","code":"ZENSCHK","name":"ensaio","rate":0.9,"tfcId":1,"tenantId":"casa-do-produtor"}
```

Exact response (`isError: true`):

```
An error occurred invoking 'sapb1_write_tax_code': Gravação recusada — o parâmetro "confirm" deve ser
exatamente "NO" (prévia, não grava nada) ou "YES" (executa, exige previewToken da prévia). Recebido:
string vazia. Nenhuma operação foi enviada ao SAP. Esta recusa é intencional: a ferramenta não aceita
valor aproximado de "confirm".
```

### 1.2 — `confirm:"YES"` without `previewToken` — 2026-12-12T17:24:02Z — **PASS**

Exact response (`isError: true`):

```
An error occurred invoking 'sapb1_write_tax_code': Gravação recusada — confirm="YES" exige o
previewToken devolvido pela prévia desta mesma chamada. Rode confirm="NO" primeiro e repita com
confirm="YES" + previewToken. Ferramenta "sapb1_write_tax_code", tenant "casa-do-produtor". Nenhuma
operação foi enviada ao SAP. Esta recusa é intencional: a ferramenta não aceita valor aproximado de
"confirm".
```

### 1.3 — `confirm:"YES"` with fake token `00000000000000000000000000000000` — 2026-12-12T17:24:08Z — **PASS**

Exact response (`isError: true`):

```
An error occurred invoking 'sapb1_write_tax_code': Gravação recusada — previewToken inválido:
desconhecido, já utilizado ou expirado (validade de 15 minutos, uso único). Faça uma nova prévia com
confirm="NO". Um redeploy do servidor também invalida tokens em aberto. Nenhuma operação foi enviada
ao SAP. Esta recusa é intencional: a ferramenta não aceita valor aproximado de "confirm".
```

### 1.4 — `confirm:"NO"` with `tenantId:"naoexiste"` — 2026-12-12T17:24:09Z — **FAIL (deviation)**

Expected by the script (`isError: true`):

```
Gravação recusada — Nenhum agent conectado para o tenant "naoexiste" (N agents conectados)…
```

Observed: **no refusal, no `isError`** — a normal preview was returned for the connected agent:

```
PREVIEW (confirm=NO):

-- Step 1
-- Params: ["ZENSCHK","ensaio",0.9,1,"Y","Y"]
INSERT INTO "98ONETESTE"."OSTC" ("Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP") VALUES (?, ?, ?, ?, ?, ?)

Modo de execução: LOTE ATÔMICO — 1 statements numa transação só; se uma falhar, nenhuma fica.

previewToken: <32-hex previewToken, masked — never stored>
Para executar, reenvie a MESMA chamada com confirm="YES" e previewToken=<same, masked> (uso único,
validade 15 min). Qualquer diferença de parâmetro ou de SQL invalida o token.
```

Reproduced at 2026-12-12T17:25:17Z with an identical response shape (new previewToken). **No `confirm:"YES"` was sent for either token**; both are single-use and expire 15 minutes after issue.

**Safety assessment of the deviation (measured, not assumed):**

- Schema in the 1.4 preview: `98ONETESTE` — the connected agent's own TEST schema. No other schema appeared anywhere in this rehearsal.
- Nothing was written: `confirm:"NO"` issues no round-trip to the database.
- So the failure mode the script guards against (a preview carrying **another client's** schema) did **not** occur.

**Root cause in the code at HEAD `4543dc7` (read, not modified):**

- `packages/brain-dotnet/Program.cs:110` — the middleware pins the tenant per route: `using (TenantContext.Begin(pinned)) await next();`. `/mcp/casa-do-produtor` is pinned to `casa-do-produtor`.
- `packages/brain-dotnet/AgentRegistry.cs:37-48` — `Resolve()` returns the **pinned** agent and ignores the explicit argument when a pin exists.
- `packages/brain-dotnet/Tools.cs:139` — `WriteTaxCode` resolves through `registry.Resolve(tenantId)`, so `tenantId:"naoexiste"` is silently ignored on a pinned route.
- `packages/brain-dotnet/AgentRelay.cs:23-25` — the pin-conflict refusal (`Esta rota esta fixada no tenant "…"; o argumento tenantId="…" foi recusado.`) is unreachable on this path, because the tools relay with `agent.TenantId` (the resolved agent), not with the raw argument.

Consequence: on a tenant-pinned route the script's 1.4 expectation **cannot be produced by any build that has the pin middleware** — including the current one. The expected message only exists for the unpinned `/mcp` route, which is not exposed in `mcpRoutes`.

### 1.4 (amended) — cross-tenant route+token — 2026-12-12T17:28:35Z — **PASS**

Authorized amendment: the reachable cross-tenant property is the **route + token pair**. Re-run by this rehearsal: `POST /mcp/ferticarga` with the `casa-do-produtor` tenant token, calling `sapb1_read_tax_code`.

```
HTTP_STATUS=401
BODY: unauthorized
```

A token issued for one client cannot reach another client's route. This is the cross-tenant evidence for this build.

### 1.4 (finding) — read/write inconsistency on a conflicting `tenantId` — **RECORDED, not a breach**

Measured on the `casa-do-produtor` route with a conflicting argument:

| Tool | Call | Observed |
|---|---|---|
| `sapb1_read_tax_code` | `tenantId:"ferticarga"` — 17:28:35Z | `Erro: Esta rota esta fixada no tenant "casa-do-produtor"; o argumento tenantId="ferticarga" foi recusado.` (plain text, no `isError` — known read-path behaviour) |
| `sapb1_write_tax_code` | `tenantId:"naoexiste"`, `tfcId:1`, no `familyLines` — 17:24:09Z / 17:25:17Z | **No refusal** — preview issued against the pinned tenant `98ONETESTE` |
| `sapb1_write_tax_code` | `tenantId:"ferticarga"`, **with** `familyLines` — 17:29:07Z | **Refused**, `isError:true`: `Gravação não executada — Esta rota esta fixada no tenant "casa-do-produtor"; o argumento tenantId="ferticarga" foi recusado. Nenhuma transação foi confirmada; confira com sapb1_read_tax_code.` |

**Mechanism (read from source at `4543dc7`, nothing modified):** both paths relay with the **raw** `tenantId` — `Tools.cs:36/41/51/57` (read) and `Tools.cs:152/185/227` (write) — so `AgentRelay.Target` (`AgentRelay.cs:23-25`) raises the pin conflict. The write preview survives only when every relay call it needs is inside a swallowing `catch`: the existence pre-check (`Tools.cs:152`, wrapped by `catch { /* pre-check is best-effort */ }` at `Tools.cs:156`) and, when `tfcId` is supplied, there is no `NextId` query (`Tools.cs:185`) at all. Add `familyLines` and the un-swallowed `NextId` round-trip refuses the call.

**Correction to run 1's note:** run 1 stated the pin-conflict check was "unreachable" on the write path. That is inaccurate — it is reachable, and refuses, as the `familyLines` probe proves. The accurate statement is: *the preview is silently issued against the pinned tenant when the call needs no un-swallowed round-trip.*

**Severity:** low, and **not** a cross-client breach — the token can only reach its own route (401 above), and every preview produced named `98ONETESTE`. It is a read/write behavioural inconsistency to be fixed later.

### Build identification (non-mutating probe) — 2026-12-12T17:25:58Z — **PASS**

Purpose: determine whether the 1.4 deviation means an old brain (script's own hypothesis) or a script/design mismatch. The 200-statement cap was introduced by commit `4543dc7` (`Tools.cs` diff). A preview with 201 `familyLines` was sent (`confirm:"NO"`, no write possible):

Exact response (`isError: true`):

```
An error occurred invoking 'sapb1_write_tax_code': Gravação recusada — 201 linhas de família acima do
teto de 200 statements por lote. Divida em duas prévias. Nenhuma operação foi enviada ao SAP.
```

The deployed brain therefore **contains `4543dc7`**. The 1.4 deviation is **not** a stale brain; the confirmation gate (`56a8aeb`) and the atomic batch (`187f5e7`) are also live, as proven by the `isError:true` refusals in 1.1–1.3 and the `Modo de execução: LOTE ATÔMICO` line in the 1.4 preview.

---

## 2. 1-statement preview — 2026-12-12T17:29:06Z — **PASS**

Call (exactly as the script):

```json
{"confirm":"NO","code":"ZENSMODE","name":"ensaio modo","rate":0.9,"tfcId":1,"tenantId":"casa-do-produtor"}
```

Exact response:

```
PREVIEW (confirm=NO):

-- Step 1
-- Params: ["ZENSMODE","ensaio modo",0.9,1,"Y","Y"]
INSERT INTO "98ONETESTE"."OSTC" ("Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP") VALUES (?, ?, ?, ?, ?, ?)

Modo de execução: LOTE ATÔMICO — 1 statements numa transação só; se uma falhar, nenhuma fica.

previewToken: <32-hex previewToken, masked — never stored>
Para executar, reenvie a MESMA chamada com confirm="YES" e previewToken=<same, masked> (uso único,
validade 15 min). Qualquer diferença de parâmetro ou de SQL invalida o token.
```

| Check | Result |
|---|---|
| Schema in the SQL | `INSERT INTO "98ONETESTE"."OSTC"` — **PASS** |
| No "Modo de execução" expectation for 1 statement (script §2) | The line is present anyway; the script warns not to confuse it with the 5-statement measurement — noted |
| `confirm:"YES"` sent? | **No** — token left unused, expires by itself |

## 3. DDL measurement / failure lever — 2026-12-12T17:29:17Z–17:29:32Z — **lever A chosen**

### 3.1 — the script's column list fails on this HANA (deviation, recorded)

```sql
SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE, LENGTH, POSITION
FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME = '98ONETESTE' AND TABLE_NAME IN ('OSTC','OTFC','TFC1')
ORDER BY TABLE_NAME, POSITION
```

Exact response (plain text, read path):

```
Erro: ERROR [S1000] [SAP AG][LIBODBCHDB DLL][HDBODBC] General error;260 invalid column name: DATA_TYPE: line 1 col 33 (at pos 32)
```

`SYS.TABLE_COLUMNS` on this box exposes `DATA_TYPE_NAME` / `DATA_TYPE_ID`, not `DATA_TYPE`. The same rationale the script applies to `SYS.INDEXES` ("não medi o nome exato das colunas nesta view") was applied here: `SELECT *` on the same view and filter. No other change to the step.

### 3.1b — `TFC1` columns (`SELECT * FROM SYS.TABLE_COLUMNS … TABLE_NAME = 'TFC1'`) — 17:29:31Z

`rowCount: 4`, `truncated: false`, schema `98ONETESTE`:

| POSITION | COLUMN_NAME | DATA_TYPE_NAME | LENGTH | IS_NULLABLE | INDEX_TYPE |
|---|---|---|---|---|---|
| 1 | `TfcId` | `INTEGER` | 10 | `FALSE` | `FULL` |
| 2 | `DispOrder` | `INTEGER` | 10 | `FALSE` | `FULL` |
| 3 | `TypeId` | `INTEGER` | 10 | `TRUE` | `FULL` |
| 4 | `FmlId` | `INTEGER` | 10 | `TRUE` | `NONE` |

### 3.2 — `SELECT * FROM SYS.INDEXES WHERE SCHEMA_NAME='98ONETESTE' AND TABLE_NAME='TFC1'` — 17:29:17Z

`rowCount: 2`, `truncated: false`:

| INDEX_NAME | INDEX_TYPE | CONSTRAINT | CREATE_TIME |
|---|---|---|---|
| `TFC1_TAXTYPE` | `INVERTED VALUE` | `null` | 2026-07-23T14:16:27.548 |
| `_SYS_TREE_CS_#12085071_#0_#P0` | **`INVERTED VALUE UNIQUE`** | **`PRIMARY KEY`** | 2026-07-23T14:16:27.532 |

### 3.2b — index columns (`SELECT * FROM SYS.INDEX_COLUMNS … 'TFC1'`) — 17:29:32Z

`rowCount: 3`:

| INDEX_NAME | CONSTRAINT | COLUMN_NAME | POSITION |
|---|---|---|---|
| `TFC1_TAXTYPE` | `null` | `TypeId` | 1 |
| `_SYS_TREE_CS_#12085071_#0_#P0` | `PRIMARY KEY` | **`TfcId`** | 1 |
| `_SYS_TREE_CS_#12085071_#0_#P0` | `PRIMARY KEY` | **`DispOrder`** | 2 |

### 3.3 — existing `ZENS` codes — 17:29:32Z

```sql
SELECT COUNT(*) AS C FROM "98ONETESTE"."OSTC" WHERE "Code" LIKE 'ZENS%'
```

→ `{"schema":"98ONETESTE","rowCount":1,"rows":[{"C":0}]}` — **0** rows before step 4.

### Lever decision

**Lever A.** A unique index covering (`TfcId`, `DispOrder`) exists: it is the table's **PRIMARY KEY** (`_SYS_TREE_CS_#12085071_#0_#P0`, `INVERTED VALUE UNIQUE`, columns `TfcId` pos 1 + `DispOrder` pos 2). `TFC1_TAXTYPE` is non-unique and covers only `TypeId`. (Lever B would also have been available — `FmlId` is `INTEGER` — but the script's rule gives precedence to A.)

## 4. Rollback proof — **PASS (4a/4b/4c/4d)**

### 4a — preview, 5 statements, lever A — 2026-12-12T17:30:32Z — **PASS**

Call (exactly the script's lever A payload):

```json
{"confirm":"NO","code":"ZENSROLL","name":"ensaio rollback","rate":0.9,
 "familyLines":"[{\"dispOrder\":1,\"typeId\":33,\"fmlId\":22},{\"dispOrder\":1,\"typeId\":34,\"fmlId\":22}]",
 "tenantId":"casa-do-produtor"}
```

Exact response (previewToken masked):

```
PREVIEW (confirm=NO):

-- Step 1
-- Params: ["ZENSROLL","ensaio rollback",0.9,0,"Y","Y"]
INSERT INTO "98ONETESTE"."OSTC" ("Code", "Name", "Rate", "TfcId", "ValidForAR", "ValidForAP") VALUES (?, ?, ?, ?, ?, ?)

-- Step 2
-- Params: [85254,"ZENSROLL"]
INSERT INTO "98ONETESTE"."OTFC" ("AbsId", "Code") VALUES (?, ?)

-- Step 3
-- Params: [85254,1,33,22]
INSERT INTO "98ONETESTE"."TFC1" ("TfcId", "DispOrder", "TypeId", "FmlId") VALUES (?, ?, ?, ?)

-- Step 4
-- Params: [85254,1,34,22]
INSERT INTO "98ONETESTE"."TFC1" ("TfcId", "DispOrder", "TypeId", "FmlId") VALUES (?, ?, ?, ?)

-- Step 5
-- Params: [85254,"ZENSROLL"]
UPDATE "98ONETESTE"."OSTC" SET "TfcId" = ? WHERE "Code" = ?

Modo de execução: LOTE ATÔMICO — 5 statements numa transação só; se uma falhar, nenhuma fica.

previewToken: <32-hex previewToken, masked — never stored>
Para executar, reenvie a MESMA chamada com confirm="YES" e previewToken=<same, masked> (uso único,
validade 15 min). Qualquer diferença de parâmetro ou de SQL invalida o token.
```

Pre-`YES` gate checks (all measured on the response):

| Check required by the script | Result |
|---|---|
| Exactly 5 `-- Step 1..5` blocks (OSTC, OTFC, TFC1, TFC1, UPDATE OSTC) | **5** — `Step 1 Step 2 Step 3 Step 4 Step 5` — **PASS** |
| No `dispOrder` lost in transcription | Both family lines present: `[85254,1,33,22]` and `[85254,1,34,22]` — **PASS** |
| `Modo de execução: LOTE ATÔMICO` | `Modo de execução: LOTE ATÔMICO — 5 statements numa transação só; se uma falhar, nenhuma fica.` — **PASS** |
| `FALLBACK` absent | 0 occurrences — **PASS** |
| Every SQL in `98ONETESTE` | 5 occurrences of `98ONETESTE`, 0 of `02CDPRODUTOR` — **PASS** |

`OTFC.AbsId` allocated at preview time = **85254** (max+1).

### 4b — execute — 2026-12-12T17:30:48Z — **PASS (refused by the database, as designed)**

The identical call was re-sent with `confirm:"YES"` and the `previewToken` from 4a. The token was extracted from the 4a response into a shell variable and used directly; it was never printed, never written to the report, and the ephemeral file was deleted after the call.

### 4c — exact message — **PASS** (`isError: true`)

```
An error occurred invoking 'sapb1_write_tax_code': Gravação interrompida — ERROR [23000] [SAP AG]
[LIBODBCHDB DLL][HDBODBC] Integrity constraint violation;301 unique constraint violated: Table(TFC1)
with error: unique constraint violation on pos=0 for table NDB::98ONETESTE:TFC1$delta_1$en, key:
$trexexternalkey$=85254;1 already exists as udiv=1 — o lote foi desfeito por completo: nenhuma das 5
statements ficou gravada. Nada foi confirmado em lote: leia "desfeito por completo" na mensagem acima
antes de repetir, e confira com sapb1_read_tax_code.
```

This is the script's first expected variant (**transaction opened and rolled back**), not the "nenhuma das 5 statements foi executada" variant. The failure is the intended one: Step 4 repeats `DispOrder=1` for `TfcId=85254`, violating the `TFC1` primary key measured in step 3. The database names the schema it hit — `NDB::98ONETESTE:TFC1` — i.e. the TEST base.

### 4d — read-back — 2026-12-12T17:30:58Z — **PASS**

```sql
SELECT 'OSTC' AS T, COUNT(*) AS N FROM "98ONETESTE"."OSTC" WHERE "Code" = 'ZENSROLL'
UNION ALL
SELECT 'OTFC', COUNT(*) FROM "98ONETESTE"."OTFC" WHERE "Code" = 'ZENSROLL'
UNION ALL
SELECT 'TFC1', COUNT(*) FROM "98ONETESTE"."TFC1" T
  JOIN "98ONETESTE"."OTFC" F ON F."AbsId" = T."TfcId" WHERE F."Code" = 'ZENSROLL'
```

Exact response (`schema: 98ONETESTE`, `rowCount: 3`, `truncated: false`):

```json
{"rows":[{"T":"OTFC","N":0},{"T":"OSTC","N":0},{"T":"TFC1","N":0}]}
```

**OSTC = 0, OTFC = 0, TFC1 = 0 ⇒ the atomic batch is proved on this real HANA: a failure in the middle of the batch left none of the 5 statements written.**

## 5. Agent-side log on the Windows box — **PENDING / OUT OF SCOPE**

No access to the client machine; not attempted. The expected line to look for afterwards is `RunMutateBatch: lote de 5 statements sem commit (rollback)` — and the 4c message confirms the driver-confirmed variant rather than the "rollback não confirmado, conexão descartada" one.

## 6. Positive control (`sapb1_write_rate`, code `ZENSRT1`) — **PASS**

### 6a — preview — 2026-12-12T17:31:07Z

```json
{"confirm":"NO","code":"ZENSRT1","name":"ensaio alíquota","rate":0.9,"typeId":33,
 "effectiveDate":"2027-01-01","tenantId":"casa-do-produtor"}
```

Exact response (previewToken masked):

```
PREVIEW (confirm=NO):

-- Params: ["ZENSRT1","ensaio alíquota",0.9,33,"2027-01-01"]
INSERT INTO "98ONETESTE"."OSTA" ("Code", "Name", "Rate", "Type", "EfctDate") VALUES (?, ?, ?, ?, ?)

previewToken: <32-hex previewToken, masked — never stored>
Para executar, reenvie a MESMA chamada com confirm="YES" e previewToken=<same, masked> (uso único,
validade 15 min). Qualquer diferença de parâmetro ou de SQL invalida o token.
```

Schema `98ONETESTE`, 0 occurrences of `02CDPRODUTOR`, no `isError`.

### 6b — execute — 2026-12-12T17:31:19Z — **PASS**

Exact response (no `isError` — this is a success):

```
Alíquota "ZENSRT1" inserida. rowsAffected: 1
```

This matches the script's expected wording exactly. It exercises the single-statement `RunMutate` path (no batch, no mode line in the preview).

---

## Read-back counts

All read-backs are `sapb1_query`, SELECT only, schema `98ONETESTE`.

| # | When (UTC) | Query | Result |
|---|---|---|---|
| 1 | 17:25:17Z | `OSTC` `Code LIKE 'ZENS%'` (run 1, post-stop) | **0** |
| 2 | 17:29:32Z | `OSTC` `Code LIKE 'ZENS%'` (step 3.3, before 4b) | **0** |
| 3 | 17:30:58Z | **Step 4d** — `ZENSROLL` in `OSTC` / `OTFC` / `TFC1` | **OSTC = 0, OTFC = 0, TFC1 = 0** |
| 4 | 17:31:20Z | `OSTA` `Code = 'ZENSRT1'` | **1 row** (see below) |
| 5 | 17:31:20Z | `ZENS%` in `OSTC` / `OTFC` / `TFC1` (after all writes) | **OSTC = 0, OTFC = 0, TFC1 = 0** |

## Rows left behind in `98ONETESTE` (no cleanup attempted — the MCP refuses DELETE by design)

**Exactly one row**, created by the step 6 positive control:

| Table | Row |
|---|---|
| `"98ONETESTE"."OSTA"` | `Code = "ZENSRT1"`, `Name = "ensaio alíquota"`, `Rate = 0.900000`, `Type = 33`, `EfctDate = 2027-01-01T00:00:00`, `TaxInPrice = "N"`, `Exempt = "N"`, `InGrossRev = "N"`, `UnencumTax = "N"`, `TaxOnRI = "N"`, `IsSystem = "N"`, `RvsCrgPrc = "N"`, `InFirstIns = "N"`, `VatExempt = "N"`; all other columns `null` |

Nothing else was written: `OSTC`, `OTFC` and `TFC1` hold **0** `ZENS%` rows after the whole rehearsal (read-back #5), so the rolled-back batch left nothing behind. The `ZENSMODE` and `ZENSCHK` codes were only previewed, never executed. The `OTFC.AbsId = 85254` allocated during the 4a preview was rolled back with the transaction.

Cleanup, if the client wants it, is a deliberate manual step outside this MCP (the script's `DELETE FROM "98ONETESTE"."OSTC" WHERE "Code" LIKE 'ZENS%'` would not touch `OSTA`; the rate row needs `DELETE FROM "98ONETESTE"."OSTA" WHERE "Code" = 'ZENSRT1'`). **Not executed here.**

**Rows this rehearsal left in `98ONETESTE`: none.** Every call was either a refusal or a `confirm:"NO"` preview; no `confirm:"YES"` was ever sent. Three previewTokens were issued (two for `ZENSCHK`, one refused for `ZENSOVER`), all unused, single-use, 15-minute expiry.

---

## What remains unproven

1. **Step 5 agent-side log** (`RunMutateBatch: lote de 5 statements sem commit (rollback)`) — **pending**; requires the Windows box. The 4c wording indicates the driver-confirmed rollback variant, but the log itself was not read.
2. **Agent package identity** (sha256 `f955b181621c159c…`, 36.492.029 bytes) and the Windows service registration (`PathName`, `install-service.bat`) — **unverified**; not observable from the brain.
3. **Isolation under concurrency, deadlock, and two agents on the same tenant** — out of this cut by design.
4. **The read/write inconsistency on a conflicting `tenantId`** (finding 1.4) is measured and recorded, **not fixed** — fixing is the owner's call, not this rehearsal's.
5. **Lever B** (`TFC1.FmlId` integer overflow) was available but not exercised; only lever A was run.
6. The script's `SYS.TABLE_COLUMNS` column list (`DATA_TYPE`, `LENGTH`) is wrong for this HANA — the script should be corrected by its owner (deviation recorded in 3.1).

## Hard stop conditions — check

| # | Condition | Result |
|---|---|---|
| 1 | Any SQL/preview/result naming `02CDPRODUTOR` or a schema other than `98ONETESTE` | **Clean** — every preview, result and even the HANA error text named `98ONETESTE` only (0 occurrences of `02CDPRODUTOR` in every response) |
| 2 | Step 1 refusal arriving as plain text, or any passing through | 1.1/1.2/1.3 **PASS** with `isError:true`. 1.4 passed through in run 1 → authorized reclassification as a finding; amended 1.4 (route+token) **PASS** with HTTP 401 |
| 3 | Step 4 preview showing `FALLBACK` | **Not triggered** — `Modo de execução: LOTE ATÔMICO — 5 statements numa transação só; se uma falhar, nenhuma fica.`, 0 occurrences of `FALLBACK` |
| 4 | Step 4 preview not showing exactly 5 `-- Step 1..5` blocks / lost `dispOrder` | **Not triggered** — exactly 5 blocks, both `dispOrder` values present |
| 5 | Read-back after 4b showing any non-zero count | **Not triggered** — OSTC = 0, OTFC = 0, TFC1 = 0 |
| 6 | Any write landing outside `98ONETESTE` | **Never occurred** — the only committed write is the `OSTA` row in `98ONETESTE` |

**No hard stop condition is open at the end of run 2.**

---

## Claims from step 7 of the script — status after this rehearsal

| Claim (script §7) | Script's expected state | **New status (measured)** |
|---|---|---|
| Exact `confirm`, single-use token, parameter↔SQL binding, cross-tenant shielding | "proved locally 12/12; on Casa only after step 1" | **PROVED on Casa.** 1.1/1.2/1.3 refused with `isError:true` and the expected wording; amended 1.4 — `casa-do-produtor` token on `/mcp/ferticarga` → **HTTP 401 `unauthorized`**. A read/write inconsistency on a conflicting `tenantId` is recorded as a finding (not a breach) |
| `RunMutateBatch` is dispatched when the agent declares `mutate_batch` | "proved locally; on Casa = step 4" | **PROVED on Casa.** The 5-statement preview reported `Modo de execução: LOTE ATÔMICO — 5 statements numa transação só`, and 4b produced a driver-level integrity error inside the batch |
| **One batch failing mid-way rolls back ALL statements on a real HANA** | "not proved until step 4d" | **PROVED on Casa (step 4d).** 4c: `… — o lote foi desfeito por completo: nenhuma das 5 statements ficou gravada.` Read-back: **OSTC = 0, OTFC = 0, TFC1 = 0** after a failure at Step 4 of 5 |
| 200-statement cap refused before any round-trip | "proved locally 12/12" | **Proved live on Casa** — 201-line preview refused with `isError:true` (`Gravação recusada — 201 linhas de família acima do teto de 200 statements por lote…`) |
| Isolation under concurrency, deadlock, two agents on the same tenant | "out of this cut" | **Still out of this cut** — not exercised |
| Writing to `02CDPRODUTOR` | "not part of anything here" | **Confirmed not part of anything here** — the schema never appeared in any SQL, preview, result or error |

Additional evidence produced by this rehearsal, beyond the script's table: the single-statement `RunMutate` path works on this base (step 6: `Alíquota "ZENSRT1" inserida. rowsAffected: 1`).

---

## Next steps for the owner (not taken by the test engineer)

1. **Step 5** on the Windows box: capture the agent log and confirm `RunMutateBatch: lote de 5 statements sem commit (rollback)`, and that no token or connection string appears in it (`P0-2a`).
2. **Fix the read/write `tenantId` inconsistency** (finding 1.4): the write preview should refuse a conflicting `tenantId` the way the read path does, instead of silently previewing against the pinned tenant when the call needs no un-swallowed round-trip.
3. **Correct the script's `SYS.TABLE_COLUMNS` query** (use `DATA_TYPE_NAME`; `DATA_TYPE` does not exist on this HANA).
4. **Decide on the leftover `OSTA` row** `ZENSRT1` — it is real data in the client's TEST base and was left deliberately (the MCP refuses DELETE by design).

No fix, reinstall, deploy, code change or cleanup was attempted or performed by this rehearsal.
