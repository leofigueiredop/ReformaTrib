# Stage 01 — Research: client needs vs. product capability (evidence base)

**Product:** `rnv-mcp-sapb1` — MCP server ("brain", .NET 8, hosted on Coolify) + Windows edge agent installed at each client, so an AI assistant (Claude, GPT, …) can read and update SAP Business One directly.
**Stage:** research only. No code changed, nothing committed, nothing deployed, no Docker, no write tool called against any SAP base.
**Live probe date/time:** 2026-12-12T00:31–00:35Z (read-only: `/health`, `/api/status`, MCP `initialize`, `tools/list`, `prompts/list`, and two read-only `sapb1_query` SELECTs).

**Evidence labels used throughout**
- **[MEASURED]** — produced by a command, a tool output, a file read, or a dated measurement recorded in a project artifact. Source is named.
- **[INFERRED]** — a conclusion drawn from evidence; the reasoning is stated so it can be challenged.
- **[UNKNOWN]** — not verified. Never filled with a guess.

**Standing corrections applied** (from project/user memory, treated as data):
- `02CDPRODUTOR` is the **production schema** of Casa do Produtor (Melo Pet). `98ONETESTE` is the **test database**. The schema name is the same in both; the difference is the database. Never label `02CDPRODUTOR` as "test".
- `TAX1` is a **per-document tax line**, not a tax-code register. `OSTC` has no `AbsEntry` and no cClass UDF.
- The description × rate mismatch reported by Renan is a **fact**, not a hypothesis, and is a mandatory check in every client.
- Numbers that were measured only on a test base carry that label.

---

## 1. Client context

### 1.1 Who is in the room

**[MEASURED]** Granola meeting `not_aw56nx5l8fnw3f` ("Reforma tributária e automatização com MCP para clientes SAP", 2026-12-07T13:32-03:00, 86 min) lists participants as **Renan Oliveira, Thiago Rocha, Marlon Hoger, Leonardo Pickler** (Leonardo is the note creator). The clean transcript inside the note labels speakers only as `Me` (note creator) and `Them`, and states: *"Me" e "Them" são os rótulos originais quando não há identificação segura do falante.* Quotes below therefore carry the transcript label, not a personal attribution, unless a separate source attributes the statement.

**[MEASURED]** Other meetings with Renan in the same period:
- `not_eqb8aot0uw67zg` — 2026-12-01, "Planejamento de entregas, Cortex e aplicativo de logística com Renan" (71 min).
- `not_1eajppwxefml5x` — 2026-12-08, "Rejeição de notas fiscais e erros de sincronização SAP com Renan" (45 min).
- `not_wi17vkqf6wwrra` — 2026-12-09, "Auditoria AnyService e integração MCP com SAP" (10 min).

### 1.2 Companies and environments in play

| Company | Stack (as measured) | Environment status | Source |
|---|---|---|---|
| **Casa do Produtor** (MELO PET SHOP - COMERCIO DE RACOES LTDA) | SAP B1 **10.0** (`CINF` Version=1000270, LawsSet=BR); **HANA** 2.00.059 MDC; host `10.127.92.103` (`cdp-b1hana01` does **not** resolve on the VPN); port **30013 = SYSTEMDB**, **30015 = tenant `NDB`**; add-on **Invent TaxPlus** | `02CDPRODUTOR` = production schema (inside tenant NDB); `98ONETESTE` = test database (clone, rich: 552 OSTC, 529.297 OINV, 4.456 `U_TX_*` columns) | `project-base-piloto.md`; `auditoria-sugestao-2027.md` claim 9 |
| **Mservice** | SAP B1 **9.2**; **SQL Server 2008 R2 SP1 10.50.2550**; add-on **Skill Triple One**; **no Service Layer** | Only the **test** base `ZTesteMservice` was measured (2026-12-09, by the user in SSMS). **Production was not measured.** Ports 1433/1434 do not answer from outside the client network | `project-base-piloto.md`; `diagnostico-mservice.sql` |
| **Cornaglia** | SQL Server, "versão antiga"; Service Layer **unconfirmed** ("vou confirmar… acho que talvez tenham") | Not measured | Granola 12/07 summary; `auditoria-sugestao-2027.md` claim 14 |
| **Odin** | Add-on Invent, **~500 tax codes**; signed | Not measured; Thiago to release access | Granola 12/07 summary |
| **Equimatec / Vasilina** | In negotiation | Not measured | Granola 12/07 summary |
| **FertiCarga / FertiService** | Service Layer `https://10.0.100.1:50000/b1s/v1/`, CompanyDb `02DBFS_TESTE`, user `manager`; HANA `10.0.100.1:30015` reachable over VPN | Login 200 measured; **HANA credential for FertiService does not exist with us**; Service Layer certificate **measured self-signed** (verify_code 18, subject=issuer `fertiservice-b1hana0…`, validity 2026-06-19 → 2028-09-20) | `task_plan.md` §Fatos medidos, §P6 |

**[MEASURED]** Deadline framing: "As mudanças precisam estar prontas até 4 de janeiro" (Granola 12/01 summary); "Definições finais da Receita saem por volta de 20-22 de dezembro, deixando apenas ~10 dias úteis para configurar" (Granola 12/07 summary). **[MEASURED]** The 12/07 meeting records a ~90% chance of a 90-day extension (FIESP request) but the team decided not to depend on it.

### 1.3 What Renan and the team actually asked for (verbatim, Portuguese preserved)

Speaker label `Them` = a participant other than the note creator; the transcript does not identify which of Renan/Thiago/Marlon is speaking.

- Virada scope, per client: *"Vai ser os atributos, né, de impostos lá. A gente vai ter que mudar ele, colocar lá para alíquota, para mudar. Aí vai ser IPI, PIS, COFINS, CBS, IPS, todos esses a gente vai ter que alterar, só configurar ali para ele fazer a virada no início do ano."* — `not_aw56nx5l8fnw3f`, `Them`
- The one item that cannot be done early: *"Hoje o imposto do CBS, ele tá incluso no preço. A gente vai ter que colocar ele Fora, como se fosse o IPI. Só que essa marcação, essa flag, a gente só é uma flagzinha, uma coisa simples, mas a gente só pode virar ela quando a empresa parar ou lá no dia 31"*, *"a gente só pode virar ela quando a empresa parar"*. — same meeting, `Them`
- Checklist as an MCP capability: *"isso daí serve como tipo um checklist que a gente poderia colocar dentro do MCP, porque daí a gente conectaria ele no cliente e baseado nesse checklist que a gente ensinou ele a fazer, Ele faria no banco, então ele já retornaria para nós, ó, nesse cliente tá feito isso, não tá feito isso, tá pendente aquilo e tal"*. — same meeting, `Them`
- Scope discipline: *"E a gente pode até diminuir, tipo assim, ah, eu quero analisar todos os códigos impostos que o cliente movimentou em 2026. O anterior a gente ignora, mas os de 2026 a gente teria que tratar"*. — same meeting, `Them`
- Mservice access and the no-Service-Layer path: *"Eu vou te passar o acesso então da MService, do SQL da MService. Lá tá a base de teste atualizada, né? Aí você consegue conectar lá e rodar o diagnóstico lá"* (transcript chunk 18, 14:51:47) and *"É tipo direto via banco, entendeu? E aí o MCP cria as ferramentas para ele fazer via bancos."* (chunk 15, 14:37:51).
- Per-client context layer: *"o produto em si ele tem que ter a padrão e uma personalizada que seria algo que o consultor cria … esse daí, por exemplo, poderia se chamar regras do ambiente ou regras do cliente … Aqui na casa do produtor eles usam o sistema AUS, que é um sistema que faz a parte de inspeção, inventário, transferência de mercadoria. Também tem o portal Smart One, que é o portal onde se faz a nota de entrada."* — same meeting, `Them`
- The end user cannot drive the tool: *"o cliente não sabe o que que ele quer, cliente não sabe o que que ele tem que pedir"*. — same meeting, `Them`
- Accountability: *"a partir da virada do ano, mesmo mandando documentação, qualquer código de imposto errado o cliente vai falar que foi o nosso ajuste"*. — same meeting, `Them`; the same sentence is attributed to Renan in `auditoria-sugestao-2027.md` claim 15 and in `feedback-reforma-interpretacao.md`.
- Description × rate, attributed to Renan by the user: *"fiz na mão"*, and the user's own instruction: *"o renan falou que ja teve esse problema, entao isso eh fato e nao achismo"* — `feedback-reforma-interpretacao.md` (Correção 3). **[MEASURED]** The check was run on Casa do Produtor production: **34 codes with IBS/CBS swapped in the name**, 37 with "FCP 2%" in the name and FCP calculated at 0%, 3 that calculate CBS/IBS without naming it — `project-base-piloto.md` §Medições de 2026-12-09.

**The product owner's own ask** (Qoder session `a7c6b108-279f-8c34-afe2-c2ef12adbe97`, 2026-12-12T00:27Z): *"atender as necessidades do renan + reform + consultas e atualizacoes gerais no sap direto da ia (CLAUDE, GPT etc) pelo nosso mcp"*.

**Direction change recorded on 2026-12-09** (Granola `not_wi17vkqf6wwrra`, summary): priority was redirected to the MCP entering SAP and performing exactly two operations — create a tax code, and read/alter a tax-code determination; queries/extractions are "base de apoio, não prioridade agora". The same meeting records that the earlier AI-generated reports were "longe de ser úteis na prática" because the model mixed subjects and was not trained on the team's day-to-day.

---

## 2. Requirement inventory

Each requirement is traceable to at least one source. "Client value" is used later for ranking.

| # | Requirement | Source(s) |
|---|---|---|
| **R1** | **Reforma cadastral**: read and write the tax-code register chain `OSTC` → `OTFC`/`TFC1` → `OSTT`/`OFML`+`FML1` + `OSTA`, and the determination chain `TCD1`→`TCD2`→`TCD3`→`TCD5` with validity (`EfctFrom`/`EfctTo`) | `project-base-piloto.md`; `auditoria-sugestao-2027.md` §Opção C; `packages/brain-dotnet/Tools.cs`; `Catalog.cs` |
| **R2** | **Virada 2027**: close 2026 validity and open 2027 in `AliquotaPadrao` (5 global rows by `TipoAliquotaId` × validity), insert 2027 `OSTA` rows with `EfctDate` 2027-01-01, create the 2027 families in `OTFC`/`TFC1`, reindex codes, zero PIS/COFINS, flip the CBS "fora do preço" flag only when the company stops, and leave the accounting decision to the accountant | Granola 12/07 (`Them` quotes above); `auditoria-sugestao-2027.md` §Opção C (steps 1–5) |
| **R3** | **Auditoria de alíquotas — descrição × alíquota**: compare what the code's `Name` claims against what the family/formula actually calculates and against what was written in `TAX1`. Mandatory in **every** client | `feedback-reforma-interpretacao.md` (Correção 3); `project-base-piloto.md` (34/37/3 findings); `ConsultorPrompts.cs` `consultor_codigo_nome_trocado` |
| **R4** | **CST / cClassTrib review**: `TributacaoCclass` (11 CST) × `TributacaoCclassLinha` (90 rows: `cClassTrib`, `pRedIBS`, `pRedCBS`) vs. what documents actually wrote (`TAX1.U_TX_cclas`) | `project-base-piloto.md`; `feedback-reforma-interpretacao.md` (Correção 1); `Tools.cs:486` `sapb1_read_cst_classification` |
| **R5** | **Duplicated / reversed documents**: investigate a suspected duplicate or estorno without changing anything | `ConsultorPrompts.cs` `consultor_documento_duplicado`; session `bc78c966` (the "por que que a nota 1245 tá travada" example). **[UNKNOWN]** no client meeting records an explicit request for this — it appears in the product surface, not in a transcript |
| **R6** | **nota → NC (devolução) behaviour**: the team needs to know whether a credit note copied from an invoice recalculates tax, because that decides "edit the code" vs "create a new code" | Granola 12/07 (`Them`: *"quando virar o ano Se o cliente precisar fazer qualquer devolução, ele não vai poder copiar para, ele vai ter que fazer uma devolução avulsa"*); `auditoria-sugestao-2027.md` claim 7; SAP KBA 3806621 |
| **R7** | **General queries**: the AI must be able to read anything in the client's SAP (documents, items, partners, entries), not only the reforma register | Owner's ask (session `a7c6b108`); Granola 12/07 (`Them`: *"a gente tem um problema grande com a SEPS Leia que ela não aceita consultas"* — the calculation-view pain); `GeneralTools.cs:14` `sapb1_query` |
| **R8** | **Updates in SAP straight from the AI**: create/alter tax codes, determinations, rates and default rates; create/alter documents through the Service Layer | Owner's ask; Granola 12/07 (`Them`: *"a gente conseguiria chegar até o nível de mandar ele criar os códigos de imposto de forma automatizada"*); Granola 12/09 summary ("Criar um código de imposto", "Ler e alterar uma determinação de código de imposto") |
| **R9** | **Multi-tenant isolation**: each client's token must only reach that client's agent and data | `Program.cs:56-109`; `TenantContext.cs`; `AgentRegistry.cs:35`; measured 401 on `task_plan.md` §P7 |
| **R10** | **Safety and audit**: human-in-the-loop (`confirm=NO` preview before `confirm=YES`), read-only guard, write whitelist, audit trail, LGPD posture ("ela não faz nenhum select direto lá dentro") | Granola 12/07 (`Me`: *"A gente chama de human in the loop, né? Então ele pode gerar, por exemplo, uma tabela do que que ele vai fazer, e aí você aprova, tira as linhas"*); `Sql/QueryGuard.cs`; `MutationGuard.cs`; `Audit.cs` |
| **R11** | **Installer and operation by the client**: a single Windows artifact that installs and runs the agent as a service, no separate scripts, no manual steps | `dist/ferticarga-installer.nsi`; `task_plan.md` §P6; user memory `feedback-entrega-autonomica.md` |
| **R12** | **Per-client context layer** ("regras do cliente"): the AI must know client-specific systems and rules (e.g. AUS for inventory, Smart One portal for entry invoices) so it does not propose actions the client does not do in SAP | Granola 12/07, `Them` (quote in §1.3) |
| **R13** | **Virada checklist inside the MCP**: connect to a client and get back "done / not done / pending" per item | Granola 12/07, `Them` (quote in §1.3) |
| **R14** | **Monthly audit / credit recovery**: run a recurring audit to catch errors while rectification is still penalty-free, and later a product to recover credits | Granola 12/07 (`Me`: *"talvez entra a ideia de uma auditoria mensal ali para rodar"*); Granola 12/01 summary; `auditoria-sugestao-2027.md` §O que sobra de válido |
| **R15** | **Mservice path without Service Layer**: B1 9.2 + SQL Server + Skill add-on; automation must work over the database, and diagnostics that cannot be automated must be delivered as SQL the consultant pastes into SSMS | Granola chunk 15; `diagnostico-mservice.sql` (Parte A ran, Parte B not run); user memory `feedback-diagnostico-sql-por-ssms.md` |
| **R16** | **Mirror/test base + diff before production**: prepare the new configuration on a copy, validate, and only then apply; the MCP should be able to connect to both bases | Granola 12/07 (`Them`: *"Tendo essa base no mesmo servidor, cara, na hora que a gente quiser aplicar isso para produção … o MCP consegue conectar nas duas, entendeu? E ele fazer esse depar ali"*) |
| **R17** | **Service Layer where it exists**: FertiCarga (measured), Cornaglia (unconfirmed) | `task_plan.md` §P6; `GeneralTools.cs:71,84` |
| **R18** | **Client-facing reports**: the deliverable the client reads is a report, and the team judged earlier AI reports "longe de ser úteis na prática" | `relatorio-casa-do-produtor.html`, `relatorio-mservice.html`, `relatorio-editar-vs-criar.html`; Granola 12/09 summary |

---

## 3. Capability map of today

### 3.1 What is live in production (measured 2026-12-12T00:31–00:35Z)

| Probe | Result |
|---|---|
| `GET /health` | `{"status":"ok","agents":1,"uptime":32500.9}` |
| `GET /api/status` | `mcpRoutes`: `/mcp/casa-do-produtor` → `casa-do-produtor`, `/mcp/ferticarga` → `ferticarga`. `agents`: one — `casa-do-produtor`, `hana`, schema `98ONETESTE`, `version 1.0.0`, `lastHeartbeat` and `connectedSince` **both** `2026-12-11T15:30:21.0369157+00:00` |
| `POST /mcp` without bearer | **401** |
| `initialize` with global bearer | 200; `serverInfo.name="Rnv.McpBrain"`, `version 1.0.0.0`, protocol `2025-06-18`; `capabilities` = `logging` + `tools` **only** (no `prompts`); `instructions` = the **old** two-sentence text (*"Consultas e escrita são despachas ao agent do tenant escolhido…"*) |
| `tools/list` | **13 tools** (list below) |
| `prompts/list` | JSON-RPC error `-32601 "Method 'prompts/list' is not available."` |
| `tools/call sapb1_query` `SELECT COUNT(*) AS TotalCodigos FROM OSTC` | `rowCount 1`, `TOTALCODIGOS: 555`, `schema 98ONETESTE`, `truncated false` — end-to-end IA→MCP→brain→agent→ODBC→HANA works **right now** |
| `tools/call sapb1_query` `SELECT * FROM OSTC` with `maxRows=10` | `rowCount 555`, `truncated true` — **the row cap is not enforced by the live agent** |
| `tools/call sapb1_sl_read` `CompanyInfo` | `Erro: An invalid request URI was provided. Either the request URI must be an absolute URI or BaseAddress must be set.` — raw `HttpClient` error, i.e. the **old agent build** |

**Live tool surface (13, measured):** `sapb1_read_tax_code`, `sapb1_read_determination`, `sapb1_read_formulas`, `sapb1_read_default_rates`, `sapb1_read_cst_classification`, `sapb1_inspect_schema`, `sapb1_query` (all `readOnlyHint=true`); `sapb1_write_tax_code`, `sapb1_write_determination`, `sapb1_write_rate`, `sapb1_write_default_rate`, `sapb1_sl_write` (`readOnlyHint=false`). `sapb1_sl_read` is present and read-only.

**Not deployed:** `sapb1_catalog` (exists in `packages/brain-dotnet/Catalog.cs`, untracked in git) and the 5 consultant prompts (`packages/brain-dotnet/ConsultorPrompts.cs`, untracked). **[MEASURED]** `git status` shows `packages/brain-dotnet/Program.cs` modified and `Catalog.cs` + `ConsultorPrompts.cs` untracked; the `git diff` of `Program.cs` is exactly the wiring of `WithTools<CatalogTools>()`, `WithPrompts<ConsultorPrompts>()` and the new `ServerInstructions`. The live brain serves the pre-diff version — consistent with the probe.

### 3.2 Brain — what the code actually does

- **Routes and auth** — `Program.cs:48-113`. `MCP_PATH ?? "/mcp"`; per-tenant routes parsed from `MCP_TENANT_ROUTES` and per-tenant tokens from `MCP_TOKENS` (`TenantContext.cs:29-53`). Middleware pins `TenantContext` for the matched route and accepts `Authorization: Bearer` or `x-api-key`. `MCP_REQUIRE_AUTH=true` in production (measured 401). `MapHub<AgentHub>("/hubs/agents")` (`Program.cs:113`).
- **Agent registration auth** — `AgentHub.cs:19-32`: query-string `token` compared against `BRAIN_TOKEN`; mismatch → `Context.Abort()`. MCP bearer is a separate secret (`MCP_TOKEN`), so a consultant's MCP client cannot register a rogue agent (`Program.cs:50-53`).
- **Tenant resolution** — `AgentRegistry.Resolve` (`AgentRegistry.cs:35-45`): a pinned route **never falls back**; unpinned resolves exact `tenantId`, else **the first connected agent**.
- **Relay** — `AgentRelay.cs`: `RunQuery` / `RunMutate` / `RunSlRelay`, `DefaultTimeout = 70 s`, `McpBrainException` on agent error or timeout. A pinned route rejects a conflicting `tenantId` argument (`AgentRelay.cs:20-30`).
- **SignalR limits** — `Program.cs:14-23`: `MaximumReceiveMessageSize = 33_554_432` (32 MB), `KeepAliveInterval 15 s`, `ClientTimeoutInterval 90 s`.
- **Read guard (brain)** — `Sql/QueryGuard.cs`: one statement, no `;`, must start with `SELECT`/`WITH`, forbidden keywords `INTO|EXEC|EXECUTE|CALL|MERGE|GRANT|REVOKE|DROP|CREATE|ALTER|TRUNCATE|DELETE|INSERT|UPDATE`; `ClampRows` 1–2000, default 200.
- **Write path** — `Tools.cs` `WriteTools`: `sapb1_write_tax_code` (INSERT `OSTC` + optional new `OTFC`/`TFC1` family + `UpdateTaxCodeFamilyRef`), `sapb1_write_determination` (INSERT/UPDATE `TCD3`), `sapb1_write_rate` (INSERT `OSTA`), `sapb1_write_default_rate` (INSERT/UPDATE `AliquotaPadrao` keyed by `Id`). All require `confirm` (`NO` = preview with SQL + params, anything else executes). PKs without sequence are allocated as `MAX+1` via `Writes.NextId` (`Tools.cs:175-177, 265-267, 367-369`).
- **Audit** — `Audit.cs`: one JSONL line per call (timestamp, tenant, tool, confirm, sql, params, result, error) appended to `AUDIT_LOG_PATH` or `AppContext.BaseDirectory/audit-log.jsonl`; failures are swallowed (`Audit.cs:32`).
- **Domain catalogue (local only)** — `Catalog.cs`: static tool `sapb1_catalog` with sections `reforma` / `documentos` / `sl` / `regras` / `tudo`; no agent needed, no client data.
- **Consultant prompts (local only)** — `ConsultorPrompts.cs`: `consultor_auditoria_aliquotas`, `consultor_virada_2027`, `consultor_codigo_nome_trocado`, `consultor_revisar_cst`, `consultor_documento_duplicado`.
- **Service Layer tools** — `GeneralTools.cs:71-134`: `sapb1_sl_read` (GET) and `sapb1_sl_write` (POST/PATCH/PUT/DELETE, `confirm=NO` returns the preview JSON, `confirm=YES` executes).

### 3.3 Agent — what the code actually does

- **Transport** — `AgentWorker.cs:68-125`: outbound SignalR to `{BrainUrl}/hubs/agents?token=…`, keep-alive 15 s, server timeout 60 s, automatic reconnect (0/2/5/10/30 s), `Reconnected` → re-`Register`.
- **Handlers** — `RunQuery` (validated by the agent's own `QueryGuard`, then `_db.QueryAsync(sql, params, maxRows)`), `RunMutate` (`MutationGuard.Validate` then `MutateAsync`), `RunSlRelay`.
- **Agent-side read guard** — `QueryGuard.cs`: `;` rejected, must start with `SELECT`/`WITH`. It does **not** apply the forbidden-keyword list or the row cap; the comment says the full policy lives in the brain.
- **Agent-side write guard** — `MutationGuard.cs:5-8`: whitelist `OSTC, OTFC, TFC1, OSTA, TCD3, AliquotaPadrao, TributacaoCclass, TributacaoCclassLinha`; only `INSERT`/`UPDATE`; `DROP/DELETE/TRUNCATE/ALTER/GRANT/REVOKE` refused; the target table is the **last dotted segment** (fix from commit `2e40365`).
- **Row cap** — `DbAdapter.cs:79-81`: the reader stops at `maxRows` **only if the field is present**; an older build ignores the field entirely.
- **DB access** — `DbAdapter.cs:23-40`: HANA via `Driver={HDBODBC};ServerNode={host}:{port}` (the `ServerNode=` keyword was the measured fix) then `SET SCHEMA "{HanaSchema}"`; MSSQL via `Server=host,port;Database={HanaSchema};…;TrustServerCertificate=True`. All DB access is serialized by `SemaphoreSlim(1,1)` (`DbAdapter.cs:15`). MSSQL parameters are named `@p{i}`; HANA uses positional `?`.
- **Service Layer relay** — `AgentWorker.cs:148-251`: host allowlist (`SlBaseUrl` authority + `SlAllowedHosts`), lazy login with `B1SESSION` cookie reuse and one re-login on 401, cookie never returned to the brain, response capped at `SlMaxResponseChars` (default 200.000), `SlIgnoreCertValidation` per tenant.
- **Config** — `AgentConfig.cs`: `BrainUrl`, `BrainToken`, `TenantId`, `DbType`, `HanaHost/Port/User/Password/Schema` (reused as generic MSSQL fields), and the `Sl*` block.
- **Version reporting** — `AgentWorker.cs:134`: `agentVersion = "1.0.0"` is **hardcoded**.
- **Heartbeat** — `AgentWorker.cs:119` starts `_ = HeartbeatLoop(ct)` once; the loop exits when `_conn.State != Connected` and is **not restarted** after an automatic reconnect (`AgentWorker.cs:83` only re-registers).

### 3.4 Installers and payload

- `dist/agent-dotnet-installer.nsi` and `dist/ferticarga-installer.nsi` (read, not executed). The FertiCarga installer: NSIS 3 non-MUI2, `$PROGRAMFILES64\RNV\MCP-Agent-FertiCarga`, service `RNV-MCP-Agent-FertiCarga` (coexists with `RNV-MCP-Agent`), upgrade path = `sc stop` / `sc delete` / `install-service.bat`, uninstaller written. Payload `appsettings.json` contains only `PASTE_*` placeholders (grep for the Casa do Produtor token, `casa-do-produtor` and `98ONETESTE` returned no match — `task_plan.md` §P6).
- Artifacts: `dist/rnv-mcp-agent-setup.exe` (34.8 MB) and `dist/rnv-mcp-agent-ferticarga-setup.exe` (34.8 MB) exist on disk. **[UNKNOWN]** whether the Casa do Produtor box is running the version that produced the currently installed agent — the probe proves it is an **old build** by behaviour, not by version.

### 3.5 Known stale / divergent state (all measured)

1. **Casa do Produtor agent = old build.** Two independent proofs in this probe: `maxRows=10` returned 555 rows; `sapb1_sl_read` returned the raw `HttpClient` "BaseAddress must be set" error instead of the new agent's own message `"Service Layer desligado neste agent"`.
2. **Catalog + prompts not deployed** (§3.1).
3. **Heartbeat frozen while the agent serves traffic.** `lastHeartbeat == connectedSince == 2026-12-11T15:30:21Z` (≈9 h before the probe) and unchanged after a successful query at 00:33Z. **[INFERRED]** consistent with `AgentWorker.cs:139-146`: the loop exits permanently once the connection state leaves `Connected`, and the `Reconnected` handler (`AgentWorker.cs:83`) re-registers but does not restart it. Consequence: `lastHeartbeat` in `/api/status` is **not** a liveness signal today.
4. **Legacy Node stack** is archived under `legacy/`; the TS SQL still contains the same wrong column names as the pre-fix .NET port (`findings.md:80`).
5. **Old agent bundle** `dist/mcp-agent-v1.0.0.zip` (socket.io) is obsolete and cannot talk to the SignalR hub.

---

## 4. Gap list

Status legend: **MET** / **PARTIAL** / **NOT MET**. Ranked by client value (what moves Renan's 4-January work), not by engineering elegance.

### G1 — Catalog + consultant prompts are built but not in production (R1, R3, R4, R5, R13)
**Status: PARTIAL (built, not deployed).** Evidence: `tools/list` = 13 (no `sapb1_catalog`); `prompts/list` = `-32601`; live `instructions` is the old text; `Catalog.cs`/`ConsultorPrompts.cs` untracked, `Program.cs` modified (`git status`). Why it matters: without the catalogue, a generic AI sees 13 well-described tools but has no map from "alíquota do IBS municipal em 2027" to `AliquotaPadrao.AliquotaIBSMun` + `sapb1_write_default_rate(tipoAliquotaId=…)` — the exact class of error that already produced two false claims in this project (`mcp-escrita-certificada.md`). Blocking dependency: **Leo's explicit go for a Coolify deploy** (no deploy performed in this stage).

### G2 — The only connected agent is an old build (R1, R7, R10, R17)
**Status: NOT MET for row cap and Service Layer on Casa do Produtor.** Evidence: `maxRows=10` → 555 rows, `truncated true`; `sapb1_sl_read` → raw `HttpClient` error. Why it matters: the brain labels the overflow but the agent has already read the whole table, so a wide query can still blow the 32 MB SignalR inbound limit and drop the connection (`findings.md` §2026-12-10 10:07), and the Service Layer path is unusable on the one client that is live. Blocking dependency: **someone with access to the client box must reinstall** `dist/rnv-mcp-agent-setup.exe`; the agent version string cannot confirm it (`AgentWorker.cs:134` hardcodes `1.0.0`).

### G3 — No UPDATE tools for the objects the 2027 virada actually needs (R2)
**Status: NOT MET.** Evidence: `Tools.cs` `WriteTools` offers INSERT for `OSTC`/`OTFC`/`TFC1` (via `write_tax_code`) and `OSTA` (`write_rate`), INSERT/UPDATE for `TCD3` and `AliquotaPadrao`. There is **no** tool to (a) point an existing `OSTC` code at a different family (`OSTC.TfcId`), (b) change an existing `OSTA.Rate` or close an `OSTA` validity, (c) edit `TFC1` lines of an existing family, (d) close the 2026 `AliquotaPadrao` validity and open 2027 in one operation. The measured minimal 2027 path (`auditoria-sugestao-2027.md` §Opção C) is: ~10 `OSTA` rows + 7 families in `OTFC`/`TFC1` + reindex 85 (or 475) codes + 5 `AliquotaPadrao` rows — the reindex step has **no tool at all**. Why it matters: this is the whole client deliverable.

### G4 — Description × rate audit exists only as prose, not as a repeatable check (R3)
**Status: PARTIAL.** Evidence: the 34/37/3 findings were produced by ad-hoc measurement scripts and hand-written reports (`relatorio-casa-do-produtor.html`); the product ships only the (undeployed) prompt `consultor_codigo_nome_trocado`, which tells the model to write its own `sapb1_query` joins against `TAX1`. Why it matters: Renan reported this as a **fact** that already cost "umas 5, 6 notas"; the check must be repeatable per client in minutes, not re-derived per session. No measured SQL for it exists in the repo.

### G5 — Mservice path (SQL Server, B1 9.2, no Service Layer) has never been executed (R15, R7, R8)
**Status: NOT MET.** Evidence: `progress.md` §Next lists "Test MSSQL agent against real SQL Server base (Mservice/Cornaglia)" as outstanding; `findings.md:13-14` records that the MSSQL `getSpecificTableColumns` SQL uses raw `?` placeholders although the dialect style is `@p0` (**broken on MSSQL**) and that MSSQL never schema-qualifies tables; the agent reuses `Hana*` fields for MSSQL (`DbAdapter.cs:34-40`, `AgentConfig.cs`). Also: no agent exists for Mservice, and the client network does not answer on 1433/1434 from outside. Why it matters: Mservice is one of the four clients that must be delivered; today its only working path is a consultant pasting `diagnostico-mservice.sql` into SSMS (Parte B still unrun). Blocking dependency: **credentials and network access from Renan** (SQL access was promised in the 12/07 meeting, chunk 18).

### G6 — No multi-step safety: writes are sequential, non-transactional, and cannot be rolled back (R10, R2)
**Status: PARTIAL.** Evidence: `Tools.cs:204-210` executes the steps of `write_tax_code` one after another with no transaction (`findings.md:6` — "No transaction across the multi-step write_tax_code"); `MutationGuard` blocks `DELETE`, so cleanup of a partial write is **manual** (`limpeza-teste-98onetest.sql` is a hand-written script with a `COMMIT`); `Audit.cs` is best-effort and local to the container. Why it matters: on 31 December the team will run writes across several bases; a partial family insert leaves orphans (the script documents exactly that: *"orfaos da tentativa anterior (ZZTEST02) que inseriu a familia e falhou no TFC1"*). Also **[INFERRED]** the audit JSONL lives in the container filesystem with no volume evidenced, so a redeploy can lose the trail.

### G7 — No per-client context layer (R12)
**Status: NOT MET.** Evidence: nothing in `packages/brain-dotnet/` carries client-specific rules; `Catalog.cs` deliberately contains **no** client or schema names (verified in `task_plan.md` §P8: `98ONETESTE`, `02CDPRODUTOR`, `casa-do-produtor`, `ferticarga`, `02DBFS` → no match). Why it matters: the client explicitly asked for "regras do cliente" so the AI does not propose, e.g., an inventory in SAP when the client does it in AUS. This is a product-shape decision (where per-client text lives, who edits it), not an implementation detail.

### G8 — No virada checklist artifact (R13, R18)
**Status: NOT MET.** Evidence: no tool or prompt emits a per-client "done / not done / pending" checklist; the checklists and reports were hand-authored HTML (`relatorio-*.html`). The 12/07 meeting asked for exactly this as an MCP capability. Why it matters: it is the artifact the consultancy would reuse across 4–5 clients, and the 12/09 meeting says the earlier AI reports were "longe de ser úteis na prática".

### G9 — No test-vs-production comparison workflow (R16)
**Status: NOT MET.** Evidence: a tenant is pinned by the route and one agent is one schema (`AgentRegistry`, `TenantContext`); the same tenant cannot be reached twice with different schemas, and there is no diff tool. The meeting asked for the MCP to connect to both the mirror and production and "fazer esse depar". Why it matters: it is the mechanism the team chose to buy time before the 25–31 December window.

### G10 — Document-level capabilities are raw SQL/OData only (R5, R8)
**Status: PARTIAL.** Evidence: no tool wraps "find duplicated invoices" or "why is note N stuck"; the only paths are `sapb1_query` and `sapb1_sl_read`/`sapb1_sl_write`, plus the undeployed prompt. `sapb1_sl_write` has never been exercised end to end (`task_plan.md` §P5: "relay Service Layer ponta a ponta" listed as skipped; §P6: relay not run). Why it matters: the owner's ask explicitly includes "atualizacoes gerais no sap direto da ia".

### G11 — Operations cannot see agent health or version (R11)
**Status: NOT MET.** Evidence: hardcoded `agentVersion = "1.0.0"` (`AgentWorker.cs:134`); frozen heartbeat while traffic flows (§3.5 item 3); the agent logs to console only, with no EventLog provider, so as a Windows service its logs are lost (`progress.md` §GATES NAO EXECUTADOS). Why it matters: the reinstall in G2 cannot be verified from the brain, and a dead agent looks alive in `/api/status`.

### G12 — The global `/mcp` token is a cross-tenant credential, and unknown sub-paths fall back (R9)
**Status: PARTIAL.** Evidence: **[MEASURED]** `/mcp` + global token → 200 with 13 tools; `/mcp/ferticarga` + tenant token → 200; `/mcp/ferticarga` + global token → **401** (`task_plan.md` §P7). **[INFERRED from code]** `AgentRegistry.Resolve` falls back to *the first connected agent* when unpinned and no `tenantId` is given (`AgentRegistry.cs:43`), and the middleware matches any path under `MCP_PATH` that is not a configured tenant route (`Program.cs:83-87`), so a holder of the global token can reach any connected tenant via `tenantId`. That is a deliberate compatibility choice for the existing consultant config, not a bug — but it should be a conscious decision.

### G13 — Brain is served over plain HTTP (R10)
**Status: NOT MET.** Evidence: the live domain is `http://hqdrc49m9ee85psebn5wpdjw.212.28.181.231.sslip.io` (no TLS); `progress.md:34` records "HTTP only, no TLS" and that the agent's `BrainUrl` is http, so the bearer travels in clear. Why it matters: MCP tokens, tenant tokens and the agent registration token cross the public internet unencrypted. **[UNKNOWN]** whether Coolify can terminate TLS on this app — not checked in this stage.

### G14 — Secret exposure in git history is still open (R10)
**Status: NOT MET (pending owner decision).** Evidence: the tracked `simple-installer.nsi` contained `BRAIN_TOKEN` and a HANA password in plaintext and is in the pushed history (main `054bef6`); the working tree was neutralized but the history retains the values (`progress.md` §ACHADO DE SEGURANÇA; `reference-coolify-deploy.md`). Scrubbing needs a force-push, which is destructive and requires explicit authorization; rotating `BRAIN_TOKEN` would break the live agent registration and must be coordinated.

### G15 — No tool for the "9 codes with 9 distinct rates" class of finding (R3)
**Status: NOT MET.** Evidence: `project-base-piloto.md` records, on the Mservice **test** base, code `6108068R` with **9 distinct rates across 3.757 lines**, and `diagnostico-mservice.sql` blocks 10.6/11.6 were written to investigate it (Parte B not run). No product tool aggregates "same tax code, several rates actually emitted". Why it matters: it is the same family of defect as G4 but detectable purely from `TAX1`, without reading names.

### G16 — Requirements that are met today (for completeness)
- **R1 read side: MET** — 6 read tools + `sapb1_inspect_schema`, certified against real HANA (`mcp-escrita-certificada.md`, `findings.md` §2026-12-10).
- **R1 write side: PARTIAL** — certified on `98ONETESTE` on 2026-12-10 (commit `c1293b5`), but see G3 and G6; and the residual risk that inserting `AbsId`/`TfcId` by hand bypasses SAP object generation is explicitly unresolved (`mcp-escrita-certificada.md`).
- **R7: MET with a caveat** — `sapb1_query` works end to end (measured today), subject to G2 (cap not enforced) and G5 (MSSQL untested).
- **R9: MET for the configured routes** — measured 401 on cross-token use.
- **R11: PARTIAL** — installers build and are upgrade-safe; never executed on a real Windows box (`task_plan.md` §P6 "Pulado: execução do instalador").
- **R17: PARTIAL** — relay is plumbed and allowlisted but works on **no** client today (FertiCarga agent not installed; Casa do Produtor agent is the old build).

---

## 5. Constraints and risks already measured

1. **Credentials we do not hold** — FertiService HANA credential ("Credencial HANA da FertiService não existe comigo", `task_plan.md`); Mservice production SQL; Cornaglia access; Odin access (Thiago to release). Secrets on disk are referenced by key name only: `secrets.local` holds `COOLIFY_APP_UUID`, `BRAIN_TOKEN`, `MCP_TOKEN`, `MCP_TENANT_TOKEN_CASA_DO_PRODUTOR`, `MCP_TENANT_TOKEN_FERTICARGA`; `.env.coolify` holds `COOLIFY_URL`, `COOLIFY_TOKEN`.
2. **No Docker on the owner's machine** — the local Docker build gate is permanently skipped (`task_plan.md` §P5); the brain runs locally only with `DOTNET_ROLL_FORWARD=Major` (target net8.0, installed runtime 10.0.5).
3. **Deploy only with the owner's explicit go** — Coolify deploy is `POST /api/v1/deploy?uuid=hqdrc49m9ee85psebn5wpdjw` with the base URL **without** a trailing slash; auto-deploy from a push may not fire.
4. **Secrets exposure history** — see G14.
5. **The Casa do Produtor installer payload carries live credentials** — `dist/agent-dotnet-installer.nsi:2` states the payload `agent-pub` *"contem appsettings.json com credenciais reais"*, and `dist/agent-pub/appsettings.json` exists on disk. The FertiCarga payload is the clean one (`PASTE_*` only). `dist/` is gitignored, so nothing is committed, but the EXE that is copied to a client box is a credential-bearing artifact: whoever holds `rnv-mcp-agent-setup.exe` holds the HANA credentials and the brain registration token. **[UNKNOWN]** how that artifact is transported and stored today.
5. **Old agent builds** — see G2 and G11.
6. **HANA vs SQL Server differences** — HANA needs `ServerNode=` and `SET SCHEMA` on port **30015** (tenant), never 30013 (SYSTEMDB rejects tenant schemas); MSSQL reuses the `Hana*` fields, uses `@p{i}` parameters, `TrustServerCertificate=True`, and the ported `getSpecificTableColumns` SQL is broken on MSSQL (`findings.md:13`). MSSQL never schema-qualifies tables.
7. **Service Layer self-signed certificate** — measured on FertiService `10.0.100.1:50000`; `SlIgnoreCertValidation: true` in the FertiCarga payload is a measured necessity, not a preference.
8. **Service Layer cannot do what the plan assumed** — DML is not allowed, `TAX1`/fiscal tables are outside the query allowlist, RecordSet is unsupported, UDT changes require a service restart, `DOC12` with UDF is blocked since 10.0 PL02 (`auditoria-sugestao-2027.md` claim 13, citing the official B1 documentation pages). Tax calculation happens in the OBServer/DI core. Consequence: cadastro writes go **directly to add-on tables**, which is unsupported by SAP and carries no business validation.
9. **Timing and legal dependencies** — the CBS 2027 rate was **not fixed** as of the last check (Senate deadline 15/12/2026; TCU estimate ~11,3468%); Simples Nacional moves to 01/03/2027; the penalty-free rectification window is the PNCT, **valid until 31/12/2027** (not 2028 — `auditoria-sugestao-2027.md` claim 11). There is no ICMS/ISS reduction in 2027.
10. **Version requirement is documentary, not a measured blocker** — the Skill partner guide asks for B1 9.3+ and PL284+; the installed Triple One was confirmed by the user to have the reforma options (`project-base-piloto.md`).
11. **Installer never executed on Windows**; agent service logs go to console and are lost.
12. **Brain↔agent payload limit** — 32 MB inbound on the brain (`Program.cs:16`); before that fix a 200-row result aborted the connection.

---

## 6. Open questions (for Leo to forward)

**To Renan / the consultancy**
1. Which of the 2027 paths is decided per client — keep the current code with validity, or create new codes? The measured data says the decision is not about 85 codes but about **7 families + ~10 `OSTA` rows + 5 `AliquotaPadrao` rows**; does the team accept that framing?
2. Will someone at Casa do Produtor reinstall the agent (`dist/rnv-mcp-agent-setup.exe`) so the row cap and the Service Layer relay become real? Who, and when?
3. Mservice: can we get SQL credentials and network access for **production** (not only `ZTesteMservice`)? Does Mservice have any Service Layer at all, or is the database the only path?
4. Cornaglia: does it have Service Layer? (12/07: "vou confirmar… acho que talvez tenham".)
5. Odin: when does Thiago release access, and is the ~500 tax-code figure confirmed?
6. For the CBS "fora do preço" flag: on which date does each client stop emitting, and who flips it?
7. Accounting decision per client: does CBS/IBS credit only the liability account, or also debit a deduction account (conta 3)? The accountant decides.
8. Which clients are Simples Nacional? Their deadline is 01/03/2027, not 04/01.
9. Per-client context ("regras do cliente"): who writes it, where does it live, and does it include AUS and Smart One for Casa do Produtor?

**To the add-on vendor (Invent) — the real gate on the virada**
10. Does the engine honour `OSTA.EfctDate` / `OSTC.EfctDate` at determination time? (`OSTA.EfctDate` is filled in 270/270 rows; `OSTC.EfctDate` is null in 587/587.) This single answer decides "edit vs. create".
11. What changed in `OFML` 60/61/62/67/68 in June–July 2026 (`UpdateDate` measured) — vendor patch or local adjustment?
12. What is the 2027 roadmap for TaxPlus and the `TXPDE-8310` parameter? Which minimum version is required for 01/01/2027?
13. The formulas 60–69 declare `Reducao1` and never use it — if 2027 base reduction is expected through that field, it currently calculates nothing. Confirm.
14. Where does the cClassTrib for IBS-UF / IBS-Mun come from? Formulas 62/63/67/68 do not declare `TX_cclas`, while 60/61/66/69 declare it and do not use it.

**To Leo (product decisions)**
15. Go for the Coolify deploy that puts `sapb1_catalog` + 5 prompts in production?
16. Is the global `/mcp` token allowed to remain a cross-tenant credential, or should every consultant move to a tenant route?
17. Should the brain terminate TLS? (Today it is plain HTTP.)
18. Force-push to scrub the exposed secrets from history, and/or rotate `BRAIN_TOKEN` (which breaks agent registration until the agent is reconfigured)?

**Only a future measurement can answer**
19. Does a credit note copied from an invoice recalculate tax after the 2027 validity is opened? (Test 1–2 of `auditoria-sugestao-2027.md` §Como fechar a decisão.)
20. Does the document date select the right `OSTA` row? (Test 4 — 2 INSERTs on `98ONETESTE`, reversible.)
21. Does an authorized XML actually carry `cClassTrib` for CBS/IBS, and are PIS/COFINS groups still generated?
22. Is the Mservice **production** base different from `ZTesteMservice`? (`diagnostico-mservice.sql` Parte B has never been run.)

---

## 7. Sources index

**Repo artifacts (read)**
- `task_plan.md` — last phase state, live measurements of 2026-12-11, P6/P7/P8 results, risks.
- `findings.md` — port fidelity quirks, HANA topology, ODBC `ServerNode` bug, 32 KB SignalR root cause, write-guard bug, real DDL of the add-on tables.
- `progress.md` — port history, cutover, security finding, skipped gates, write suite of 2026-12-10.
- `auditoria-sugestao-2027.md` — verdict, 15-claim table, Option C, "how to close the decision in one day", corrected numbers, sources and limitations.
- `diagnostico-mservice.sql` — read-only SSMS script; Parte A ran on the test base, Parte B not run.
- `limpeza-teste-98onetest.sql` — manual cleanup of write-test residue on `98ONETESTE`.
- `PORTING-SPEC-dotnet-brain.md` — referenced by `findings.md` (not re-read in this stage).
- `relatorio-casa-do-produtor.html`, `relatorio-mservice.html`, `relatorio-editar-vs-criar.html`, `relatorio-reforma-tributaria.html`, `relatorio-reforma-mservice.html` — client reports. **Not opened in this stage**: their content is cited here only through `project-base-piloto.md`, `auditoria-sugestao-2027.md` and the delivery session `f4231b5f`.
- `.qoder/repowiki/knowledge/en/**` — generated module/repository cards (overview, architecture, error handling, configuration, build system, tech stack, logging); consulted as navigation, not as a source of measurement.

**Code (read, file:line cited in §3)**
- Brain: `packages/brain-dotnet/Program.cs`, `Tools.cs`, `GeneralTools.cs`, `Catalog.cs`, `ConsultorPrompts.cs`, `TenantContext.cs`, `AgentRegistry.cs`, `AgentRelay.cs`, `AgentHub.cs`, `Audit.cs`, `Sql/QueryGuard.cs`.
- Agent: `packages/agent-dotnet/AgentWorker.cs`, `DbAdapter.cs`, `QueryGuard.cs`, `MutationGuard.cs`, `AgentConfig.cs`, `Protocol.cs`.
- Installers: `dist/agent-dotnet-installer.nsi`, `dist/ferticarga-installer.nsi` (read only, not executed).

**Memory (treated as data)**
- Project memory, read in full: `project-base-piloto.md`, `mcp-escrita-certificada.md`, `feedback-nao-confundir-teste-producao.md`.
- User memory, read in full: `feedback-reforma-interpretacao.md`, `reference-coolify-deploy.md`.
- User memory consulted through the auto-memory index summary only (**not** opened in full this stage): `feedback-numeros-medidos.md`, `feedback-collaboration.md`, `feedback-segredos.md`, `feedback-sem-docker-local.md`, `reference-macos-toolchain-quirks.md`, `feedback-diagnostico-sql-por-ssms.md`, `feedback-entrega-autonomica.md`. Claims in this document that rest on them are limited to what the index states.

**Qoder conversations**
- `a7c6b108-279f-8c34-afe2-c2ef12adbe97` — the current request (owner's ask, verbatim).
- `bc78c966-6102-4127-90e8-1d0d96a9de00` — "Criar MCP SAP B1 Reforma": live measurements of 2026-12-11, the catalog/prompts design discussion, "quais as possibilidades hj do mcp entao?".
- `f4231b5f-2c81-4365-8705-6a3bbae2104f` — "Automatizar reforma tributária SAP": delivery of the two client reports and the SSMS script.
- **Limitation:** `read_chat_session` returns only the most recent turns (cap ~20, `hasMoreBefore: true`) with no backward pagination. Earlier turns of these sessions were **not** read; no claim in this document depends on them.
- Sessions listed but not read: `f618b756-4ed0-447b-a15b-ee109e54c382` (different workspace, `/Users/leofigueiredo/DynamikOS`), `adeb05cd-…` ("Estimativa de tempo e complexidade do MCP", FertiService workspace), `cbc25cae-…`.

**Granola meetings**
- `not_aw56nx5l8fnw3f` (2026-12-07, 86 min) — full clean transcript in `private_notes` + summary; transcript search for "Mservice Cornaglia Service Layer credenciais SQL acesso base de teste" returned chunks 1, 2, 3, 4, 5, 10, 13, 14, 15, 18.
- `not_eqb8aot0uw67zg` (2026-12-01), `not_1eajppwxefml5x` (2026-12-08), `not_wi17vkqf6wwrra` (2026-12-09) — summaries read.
- Tool issue: one `get_meetings` call with three meeting IDs failed with a socket error; retried per meeting successfully; `give_feedback` submitted once for that problem.

**Live probe (read-only, 2026-12-12T00:31–00:35Z)**
- `GET /health`, `GET /api/status`, MCP `initialize` (with and without bearer), `tools/list`, `prompts/list`, `tools/call sapb1_query` × 2 (SELECT only), `tools/call sapb1_sl_read` (GET). No write tool, no deploy, no restart, no Coolify env change.

---

## 8. What this stage could not verify

- The **installed agent version** on the Casa do Produtor box (hardcoded `1.0.0`; only behaviour distinguishes builds).
- Whether the **FertiCarga agent** was ever installed (no agent registered for that tenant; installer not executed here).
- **Mservice production**, Cornaglia, Odin, Equimatec: no measurement at all beyond the 12/07 meeting statements.
- **Mservice MSSQL path** in the product: never executed against a real SQL Server.
- **`sapb1_sl_write` end to end**: never exercised; no entity/path restrictions beyond the host allowlist were observed in the code.
- **Service Layer DML limits** were read from the audit document's citation of the official B1 documentation, not re-verified against the PDF in this stage.
- **Heartbeat root cause**: the frozen heartbeat is a measured fact; the `HeartbeatLoop` explanation is an inference from code, not an observed failure.
- **TLS feasibility** on the Coolify app: not checked.
- **Audit log persistence** across redeploys: inferred from `Audit.cs` writing to `AppContext.BaseDirectory`; no volume configuration was inspected.
- **Earlier turns** of the prior Qoder sessions (pagination limit).
- Any claim about **what the client will decide** for 2027 — the CBS rate, the flag date and the accounting choice are all open.
