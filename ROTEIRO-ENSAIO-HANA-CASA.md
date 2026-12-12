# Ensaio HANA — Casa do Produtor (base de teste `98ONETESTE`)

Objetivo: provar na base real do cliente, **antes** de qualquer gravação de consultor, que
(a) a trava de confirmação (`56a8aeb`) está no ar, (b) o lote atômico (`187f5e7`) abre **uma**
transação e desfaz tudo quando uma statement do meio falha, e (c) nenhuma chamada cai no schema
errado.

Escrito 2026-12-12. Base alvo: **`98ONETESTE` (company de TESTE da Casa do Produtor)**.
Nunca apontar nada deste roteiro para `02CDPRODUTOR` — esse é o schema de produção.

---

## 0. Pré-requisito que decide tudo

**Estado medido 2026-12-12 15:25:** o brain no ar roda **`f53342a`** (deploy `wvbstwz3bui3oxaizbgekaqe`,
`status=finished`, commit confirmado no registro do Coolify). A guarda de tenant está nos dois caminhos
e a falha de leitura já vem `isError`. **Só repita este passo se o uptime do `/health` for menor que a
idade do último deploy** — uptime maior significa brain velho e aí a etapa 4 não prova nada.

```bash
curl -sS https://mcp-sapb1.seafeetlabs.tech/health
curl -sS https://mcp-sapb1.seafeetlabs.tech/api/status
```

**Não use o hostname `sslip.io` para estas chamadas:** depois do redeploy, **`https://<uuid>.212.28.181.231.sslip.io`
parou de servir a app** (cert `TRAFIK DEFAULT CERT`, `404 page not found`), enquanto o **HTTP** do mesmo sslip
ainda serve a instância. O FQDN acima é o caminho HTTPS válido (Let's Encrypt, até 2027-03-12).

Leia: `status`, `agents[]` (deve conter `casa-do-produtor` com `schema` = `98ONETESTE`), `version` dos agents.
O `version` do agent é literal `"1.0.0"` e **não identifica o build instalado** — a prova de agent novo é o
`Modo de execução: LOTE ATÔMICO` na prévia da etapa 2. O token fica na chave nomeada do cliente MCP — **não**
cole valor de token em lugar nenhum, nem aqui.

Depois de reinstalar a caixa, o `agents[]` tem que mostrar `connectedSince` **posterior** à reinstalação, com o
pacote de hoje (`rnv-mcp-agent-setup.exe`, sha256 `089f7de87795a42b6d9ecc00…`, 36.492.008 bytes, gerado 12/12
às 15:27, já com `Agent.BrainUrl=https://mcp-sapb1.seafeetlabs.tech`). Agent velho continua funcionando — só
não faz lote atômico, e se ainda apontar para o sslip **HTTP** está mandando token em claro.

**Defeito de empacotamento corrigido hoje (meça antes de confiar na instalação atual):** os
instaladores .NET chamavam `"$INSTDIR\install-service.bat"`, mas esse arquivo **não estava** no
payload (`find dist/agent-pub -name '*.bat'` → nada; o `.bat` que existia em `dist/mcp-agent/` era o
antigo de Node/NSSM). Ou seja: o instalador copiava os arquivos e o passo de criar o serviço não
tinha o que executar. Agora o `install-service.bat` do agente .NET (`sc create`, sem NSSM) vai dentro
dos dois payloads. Confira na máquina como o agent está rodando hoje:

```powershell
Get-CimInstance Win32_Service -Filter "Name='RNV-MCP-Agent'" |
  Select-Object Name, State, StartMode, PathName | Format-List
```

O `PathName` diz qual executável está registrado — se aparecer `node.exe` ou um caminho antigo, o
serviço é do pacote Node e não do agente .NET. Se não vier nada, o serviço não existe: o agent está
de console aberto (ou de outro jeito) e **não sobrevive a reboot** — reinstale com o exe novo antes
de continuar.

---

## 1. Travas primeiro (nenhuma grava, nenhuma round-trip de escrita)

Cole cada chamada no cliente MCP, **uma por vez**, e confira a resposta esperada.

| # | Chamada | Resposta esperada |
|---|---------|-------------------|
| 1.1 | `sapb1_write_tax_code` com `confirm:""`, `code:"ZENSCHK"`, `name:"ensaio"`, `rate:0.9`, `tfcId:1`, `tenantId:"casa-do-produtor"` | erro com `isError:true`: `Gravação recusada — o parâmetro "confirm" deve ser exatamente "NO"…` |
| 1.2 | mesma chamada com `confirm:"YES"` e **sem** `previewToken` | `Gravação recusada — confirm="YES" exige o previewToken devolvido pela prévia…` |
| 1.3 | mesma chamada com `confirm:"YES"` e `previewToken:"00000000000000000000000000000000"` | `Gravação recusada — previewToken inválido: desconhecido, já utilizado ou expirado…` |
| 1.4 | `sapb1_write_tax_code` com `confirm:"NO"` e `tenantId:"naoexiste"` | `Gravação recusada — Nenhum agent conectado para o tenant "naoexiste" (N agents conectados)…` |
| 1.5 | `sapb1_read_tax_code` com `tenantId:"ferticarga"` (qualquer tenant que não seja o da rota) | erro com `isError:true`: `Consulta recusada — esta rota está fixada no tenant "casa-do-produtor"; o argumento tenantId="ferticarga" foi recusado (ferramenta "sapb1_read_tax_code"). Nenhuma operação foi enviada ao SAP.` |

**1.4 é o teste que evita escrever no ERP errado.** Medido localmente em 12/12: antes da correção,
um `tenantId` inexistente caía no agent de **outro** cliente e a prévia saía com o schema errado.
Se aparecer qualquer SQL com `"02CDPRODUTOR"` ou com schema de outro cliente em 1.4 → **pare**.

**1.5 é a mesma guarda no caminho de leitura.** A frase cita a ferramenta pelo nome — é como você
distingue a recusa do topo da tool (sem round-trip) da recusa antiga, que saía do relay sem o nome da
ferramenta. Se a 1.5 devolver dados, o brain ainda é o build anterior: interrompa e faça o redeploy.

Se 1.1–1.3 vierem como texto simples (sem marca de erro) ou passarem direto, o brain ainda é o
build antigo: interrompa e faça o redeploy.

**O que mudou na leitura (P0-10, fechado em 12/12):** falha de leitura agora chega com `isError:true`
e mensagem `Consulta não realizada — …`: banco/driver inacessível, timeout do relay, `Service Layer`
desligado no agent e "nenhum agent conectado" (inclusive `tenantId` de cliente que não tem agent). A
mensagem continua dizendo o tenant pedido e quantos agents há (`Nenhum agent conectado para o tenant
"x" (2 agents conectados)`), então "não achei dado" e "não há conexão com este cliente" seguem casos
visivelmente diferentes — mas agora a IA não pode ler o segundo como o primeiro.

**O que fica como texto, de propósito:** `Código "X" não encontrado.`, `Fórmula N não encontrada.`,
`Tabela "X" não encontrada ou sem colunas.`, lista vazia — resposta legítima, sem `isError`. E os dois
`Erro: parametersJson deve ser um array JSON…` / `Erro: parametersJson não é JSON válido.`, que são
validação de entrada. Estes sim continuam `Erro:` em texto plano; se aparecer um deles, o problema é o
argumento da chamada, não a conexão.

---

## 2. Prévia de 1 statement: confirme o modo e o schema

```json
{"tool":"sapb1_write_tax_code",
 "arguments":{"confirm":"NO","code":"ZENSMODE","name":"ensaio modo","rate":0.9,
              "tfcId":1,"tenantId":"casa-do-produtor"}}
```

Na prévia leia duas coisas — nenhuma escrita acontece aqui:

- `INSERT INTO "98ONETESTE"."OSTC"` → schema certo. Se aparecer outro nome, pare (item 0).
- **não** há linha "Modo de execução" nesta chamada (1 statement só), então o modo aparece no
  ensaio real da etapa 4. Não confunda.

Anote o `previewToken` (32 hex). Ele é de uso único e vale 15 minutos. Para não gravar nada,
simplesmente **não** reenvie com `confirm:"YES"` — o token expira sozinho.

---

## 3. Medir o DDL antes de escolher a falha (spike `S2`)

O lote falha de propósito no meio. Para escolher **onde**, meça as constraints reais desta company:

```sql
SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE_NAME, LENGTH, POSITION
FROM SYS.TABLE_COLUMNS
WHERE SCHEMA_NAME = '98ONETESTE' AND TABLE_NAME IN ('OSTC','OTFC','TFC1')
ORDER BY TABLE_NAME, POSITION;
```

```sql
SELECT * FROM SYS.INDEXES
WHERE SCHEMA_NAME = '98ONETESTE' AND TABLE_NAME = 'TFC1';
```

`SYS.INDEXES` é `SELECT *` de propósito: **não medi o nome exato das colunas nesta view contra esta
caixa**, e listar coluna errada dá erro inútil. No resultado, procure `IS_UNIQUE` e `CONSTRAINT` e
responda:

- **Existe índice único cobrindo (`TfcId`,`DispOrder`)?** → alavanca **A** na etapa 4.
- **Não existe, mas `TFC1.FmlId` é `INTEGER`/`SMALLINT`?** → alavanca **B**.
- Nem uma nem outra → o ensaio de rollback não é possível assim; me avise antes de eu inventar uma
  terceira.

Consulte também quantos códigos `ZENS` já existem (de um ensaio anterior):

```sql
SELECT COUNT(*) AS C FROM "98ONETESTE"."OSTC" WHERE "Code" LIKE 'ZENS%';
```

Rode as três consultas pela ferramenta `sapb1_query` (aceita só SELECT) ou pelo Database Explorer.
Pelo MCP é melhor: prova conexões na mesma hora.

---

## 4. Ensaio do rollback (o P1-1 de verdade)

### 4a. Prévia — 5 statements, falha garantida no meio

Alavanca **A** (dispOrder repetido — viola o índice único do TFC1):

```json
{"tool":"sapb1_write_tax_code",
 "arguments":{"confirm":"NO","code":"ZENSROLL","name":"ensaio rollback","rate":0.9,
   "familyLines":"[{\"dispOrder\":1,\"typeId\":33,\"fmlId\":22},{\"dispOrder\":1,\"typeId\":34,\"fmlId\":22}]",
   "tenantId":"casa-do-produtor"}}
```

Alavanca **B** (fmlId fora da faixa do `INTEGER`; falha no **segundo** INSERT do TFC1 = step 4 de 5,
com o step 3 tendo inserido de verdade):

```json
{"tool":"sapb1_write_tax_code",
 "arguments":{"confirm":"NO","code":"ZENSROLL","name":"ensaio rollback","rate":0.9,
   "familyLines":"[{\"dispOrder\":1,\"typeId\":33,\"fmlId\":22},{\"dispOrder\":2,\"typeId\":34,\"fmlId\":9999999999}]",
   "tenantId":"casa-do-produtor"}}
```

Na prévia, confira **antes** de dar o YES:

- 5 blocos `-- Step 1..5` (OSTC, OTFC, TFC1, TFC1, UPDATE OSTC) — se vierem 4, um `dispOrder` foi
  perdido na transcrição.
- A linha `Modo de execução: LOTE ATÔMICO — 5 statements numa transação só`.
  Se vier `FALLBACK`, o agent instalado não declara `mutate_batch`: reinstale com o exe da etapa 0
  e refaça. Com FALLBACK este ensaio **não** prova rollback — e ainda deixa metades gravadas.
- Todos os SQLs em `"98ONETESTE"`.

### 4b. Executar

Reenvie a **mesma** chamada com `"confirm":"YES"` e `"previewToken":"<token da 4a>"`.
Qualquer diferença de parâmetro invalida o token (isso é recurso, não bug).

### 4c. Mensagem esperada (uma destas duas)

- transação aberta e desfeita → `… — o lote foi desfeito por completo: nenhuma das 5 statements
  ficou gravada.`
- transação nunca abriu (rejeição/erro antes do primeiro bind) → `… — nenhuma das 5 statements foi
  executada.`

`isError` tem que vir `true`. Se vier texto plano, é o brain antigo (etapa 0).

### 4d. Read-back: as 5 statements não podem ter deixado nada

```sql
SELECT 'OSTC' AS T, COUNT(*) AS N FROM "98ONETESTE"."OSTC" WHERE "Code" = 'ZENSROLL'
UNION ALL
SELECT 'OTFC', COUNT(*) FROM "98ONETESTE"."OTFC" WHERE "Code" = 'ZENSROLL'
UNION ALL
SELECT 'TFC1', COUNT(*) FROM "98ONETESTE"."TFC1" T
  JOIN "98ONETESTE"."OTFC" F ON F."AbsId" = T."TfcId" WHERE F."Code" = 'ZENSROLL';
```

**Todos os três = 0 ⇒ lote atômico provado nesta base.** Se OSTC=1 e os outros 0, o rollback não
aconteceu: pare, anote a mensagem exata e o horário, e me mande os dois (etapa 5).

Atenção ao `OTFC`: o `AbsId` é `MAX+1` no momento da prévia, então a contagem vale para o token que
você usou; se rodou a prévia duas vezes, use o `ZENSROLL` da última.

---

## 5. Log do agente (a prova do lado do Windows)

A linha que importa sai de `ILogger.LogWarning` no `DbAdapter` (`RunMutateBatch: lote de {Count}
statements sem commit ({State})`). **Onde esse log aterrassa depende de como o processo está rodando**
— o agente usa `CreateApplicationBuilder` + `AddWindowsService`, e eu não medi esta caixa, então
estabeleça isto por sonda:

```powershell
Get-WinEvent -LogName Application -MaxEvents 300 |
  Where-Object { $_.ProviderName -like '*RNV*' -or $_.Message -like '*RunMutateBatch*' } |
  Select-Object TimeCreated, ProviderName, LevelDisplayName, Message -First 10 | Format-List
```

Vazio? Então o serviço não escreve no Event Log. Capture pelo console, com o serviço parado
(elevado), e repita a etapa 4 com o processo na tela:

```powershell
Get-Service RNV-MCP-Agent | Stop-Service -Force
$exe = (Get-CimInstance Win32_Service -Filter "Name='RNV-MCP-Agent'")
& "$($exe.PathName.Trim('"'))" 2>&1 | Tee-Object -FilePath "$env:TEMP\rnv-agent.log"
```

O que procurar depois do 4b:

- `RunMutateBatch: lote de 5 statements sem commit (rollback)` → transação abriu e desfez.
- `… (rollback não confirmado, conexão descartada)` → o driver não confirmou o desfazimento e a
  conexão foi descartada (o agente reabre com `SET SCHEMA` na chamada seguinte); nesse caso a
  mensagem da etapa 4c vem com a ressalva correspondente.
- `lote de N statements acima do teto de 200` → teto de lote funcionando (já provado em local).

Nunca deve aparecer token nem string de conexão na saída (verificação `P0-2a`, medida em local
12/12: 0 ocorrências nos logs de brain e agent).

---

## 6. Controle positivo e limpeza

Escrita válida de 1 statement (caminho `RunMutate` normal, sem lote):

```json
{"tool":"sapb1_write_rate",
 "arguments":{"confirm":"NO","code":"ZENSRT1","name":"ensaio alíquota","rate":0.9,
              "typeId":33,"effectiveDate":"2027-01-01","tenantId":"casa-do-produtor"}}
```

Depois repita com `confirm:"YES"` + token. Esperado: `Alíquota "ZENSRT1" inserida. rowsAffected: 1`.

O MCP **não** faz DELETE — de propósito. Limpeza no Database Explorer:

```sql
DELETE FROM "98ONETESTE"."OSTC" WHERE "Code" LIKE 'ZENS%';
```

Antes de apagar, confira em qual tela/conexão você está: o filtro é `98ONETESTE`. Se quiser apagar
as famílias do ensaio também, liste antes:
`SELECT * FROM "98ONETESTE"."OTFC" WHERE "Code" LIKE 'ZENS%';` e apague por `AbsId` explícito.

---

## 7. O que este roteiro prova e o que não prova

| Afirmação | Estado depois do ensaio |
|-----------|------------------------|
| `confirm` exato, token de uso único, vínculo parâmetro↔SQL, blindagem cross-tenant | provado localmente 12/12; no Casa só depois da etapa 1 |
| `RunMutateBatch` é despachado quando o agent declara `mutate_batch` | provado localmente (pilha do agent); no Casa = etapa 4 |
| **1 lote que falha no meio desfaz TODAS as statements num HANA real** | **não provado até a etapa 4d** |
| Teto de 200 statements recusado antes de qualquer round-trip | provado localmente 12/12 |
| Isolamento sob concorrência, deadlock, comportamento com dois agentes no mesmo tenant | fora deste corte |
| Escrita em `02CDPRODUTOR` | não faz parte de nada aqui |
