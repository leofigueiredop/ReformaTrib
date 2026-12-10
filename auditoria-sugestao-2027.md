# Auditoria da sugestão "criar códigos novos 2027 + congelar os antigos"

Objeto auditado: `relatorio-editar-vs-criar.html` (executive summary, l.84-87).
Método: releitura da base de **produção** `02CDPRODUTOR` (HANA, somente leitura, 2026-12-07) + documentação SAP B1 + LC 214/2025, EC 132/2023, Ajustes CGIBS/RFB + transcrição da reunião de 2026-12-07.
Scripts/evidência: `audit-premissas.js`→`.json`, `audit-premissas2`, `audit-premissas3`, `audit-premissas4`, `audit-premissas5`→`audit5.json` — movidos para `legacy/auditoria/` (mesmo diretório entre si).

## Veredito

**A recomendação pode estar certa, mas o motivo escrito no relatório está errado.** Os três pilares que sustentam "criar códigos novos" não se sustentam:

1. TAX1 não é cadastro de código de imposto — é linha de imposto **de documento** (12.446.571 linhas).
2. A alíquota de CBS/IBS não mora por código — mora em `AliquotaPadrao`, **5 linhas globais com vigência**.
3. O bloqueador "não dá para testar no 98ONETESTE" é falso: a base de teste tem o add-on inteiro clonado (inclusive o cadastro da reforma).

Somando: a decisão foi tomada respondendo a pergunta errada ("editar 85 ou criar 85 **códigos**"), quando `OSTC` não guarda alíquota nem fórmula — a alíquota está em **`OSTA` (270 linhas)**, a combinação/ordem em **`OTFC`/`TFC1` (os 85 códigos em uso usam só **7 famílias**)** e a fórmula em **`OFML`/`FML1`**. A pergunta certa é **quais 7 famílias e quais linhas de `OSTA`/`AliquotaPadrao` viram em 01/01/2027** — e aí existe um caminho que não foi posto na mesa: criar tipo de imposto + família com `EfctDate` 2027 e reindexar os códigos, sem editar nada que o histórico referencia e sem inflar o cadastro.

**E a 4ª evidência, agora com as fórmulas lidas linha a linha**: `FML1` prova que `DispOrder` é dependência de dados — CBS (61) consome o ponteiro `1_3_10_-4` (resultado do ICMS), e **PIS/COFINS (38/40) e IPI (33) também consomem o do ICMS** (`TotalB = Total - ICMS_TaxAmt`, `TotalB = ICMS_TotalB`). A cadeia é **ICMS → IPI/PIS/COFINS → IS/CBS/IBS UF → IBS Mun**, e a fórmula do ICMS (`FmlId 22`) é usada por **24 famílias = 408 dos 587 códigos**. Então, das duas opções postas, **a de "editar a fórmula do ICMS" é a de maior alcance na base**, e a de "criar 7 famílias com a ordem certa" é a de menor — o contrário do que a mesa presumiu.

## Tabela de claims

| # | Afirmação no relatório | Status | Evidência medida |
|---|---|---|---|
| 1 | "B1 nativo recalcula imposto pelo **TAX1**, que não tem vigência" (l.85, l.206, l.237) | **FALSO (erro de categoria)** | TAX1 não tem `DocEntry`; tem `AbsEntry`+`LineSeq`+`SrcArrType`/`SrcLineNum`/`SrcGrpNum` e `TaxAcct`/`PostStatus`. Elo é `OTAX` (`AbsEntry`,`SrcObjType`,`SrcObjAbs`) e o `SrcObjType` mede documentos: 13→701.503 (OINV=701.501), 14→**9.349 = contagem exata de ORIN**, 18→29.266, 203→47.529, 204→770. Maior `AbsEntry` tem 2.154 linhas. `OSTC` **não tem coluna `AbsEntry`** (chave é `Code`+`LogInstanc`) → não existe join TAX1→cadastro. |
| 2 | "Atualizar TAX1: linha CBS de 0,9% → alíquota plena 2027" (l.96) | **IMPOSSÍVEL como escrito** | Executar isso reescreve 12,4M de linhas de notas emitidas (histórico fiscal), não cadastro. `ValueDate` é nulo em 12.446.571/12.446.571 (100%) — não é "falta de vigência", é snapshot de documento. |
| 3 | "OSTC não tem vigência nenhuma" (memória l.31) | **FALSO** | `OSTC` tem `EfctDate` e `CheckDate` — ambas **nulas em 587/587**. Ou seja: existe campo de vigência, ninguém usa. Se o B1 BR/add-on honra `EfctDate` é a pergunta que decide editar vs. criar — e ela não foi feita. |
| 4 | "cClassTrib **no cadastro** (TAX1.U_TX_cclas); 49 códigos sem" (l.98, l.210, l.237) | **EXISTE cadastro, mas não é TAX1 nem é por código** | `OSTC` não tem nenhuma UDF de cClass. O cadastro do tipo de imposto é **`OSTA`** (270 linhas: `Code`, `Name`, `Rate`, `Type`, **`EfctDate` preenchida em 270/270**, + UDFs do add-on `U_TX_cclas`, `U_AliqDest`, `U_ReduICMS`, `U_ICMSMod`, `U_pICIn`, `U_Base`, `U_PDif`…), e **`OSTA.Code` = o `StaCode`** que aparece na linha de documento. Nela: **CBS001 "CBS 0,9%" Rate 0,9 `U_TX_cclas`="000001"**, IBSUF001 0,1 (cclas null), IBSMU001 0,0, CBSI001 0,9 (importação), IBSUFI01 0,1. **`U_TX_cclas` está preenchido em 1 de 270 linhas** (e 0 de 262 na 98ONETESTE) → o campo é do **tipo de imposto CBS**, não dos 85 códigos. Não há "49 linhas de cadastro para preencher". O domínio de cClassTrib é `TributacaoCclass` (11 CST) × `TributacaoCclassLinha` (90 cClassTrib com `pRedIBS`/`pRedCBS`). |
| 5 | "49 códigos sem cClassTrib é o gap de 2026 / preencher é UPDATE seguro" (l.86, l.98) | **O NÚMEROS ESTÁ CERTO, A CAUSA É OUTRA — e a causa é 3 linhas de cadastro** | Medido, `TFC1` dos 85 códigos em uso: **SEM CBS (TypeId 33 ausente) = famílias 63 (32 códigos) + 40 (16) + 61 (1) = 49**; **COM CBS = 74 (2) + 94 (4) + 102 (22) + 104 (8) = 36**. 49+36 = 85, bate com a contagem do relatório por outro caminho. Ou seja: os 49 "códigos sem cClassTrib" são **códigos cuja família de combinação não inclui CBS/IBS** (`IC-IP-PI-CF`, `IS-PI-CF`, `DIFAL-BS-FCP-PI-CO`). Não é campo vazio para preencher nem código novo para criar: é **6 linhas em `TFC1`** (CBS + IBS UF em 3 famílias, copiando `DispOrder`/`FmlId` das famílias que já têm). Antes de tocar, confirmar se esses itens deveriam mesmo ter CBS (pode ser RT/monofásico/imune) — por isso "UPDATE seguro" (l.86) é classificação perigosa. |
| 6 | "A alíquota de CBS fica por código de imposto" | **ERRADO — e a cadeia real muda o tamanho do problema** | A alíquota **não está no código**: está em **`OSTA.Rate`** (270 linhas, uma por tipo de imposto × variante de operação). O código só aponta para uma **combinação** via `OSTC.TfcId` → **`OTFC`** (46 famílias) → **`TFC1`** (270 linhas: `DispOrder` = **a ordem**, `TypeId` → `OSTT`, `FmlId` → **`OFML`/`FML1`** = a fórmula). **Os 587 códigos usam 20 famílias e os 85 códigos em uso em vendas usam só 7** (63→32 códigos, 102→22, 40→16, 104→8, 94→4, 74→2, 61→1). Medido nas famílias: **104** `IC-IP-PI-CF-CBS-IBSR` = ICMS(0), IPI(1), PIS(2), COFINS(3), IS(4), CBS(5), IBS UF(6); **74** `IC-IP-PI-CF-CBS-IBS` = mesma sem IS; **40** `IC-IP-PI-CF` = **sem CBS/IBS** (essa é a família dos códigos "sem CBS"); **61** `IS-PI-CF`. A fórmula "ICMS" (FmlId 22) é **compartilhada por todas as 7 famílias** → mexer nela mexe em tudo que calcula ICMS. Paralelamente, o add-on tem `AliquotaPadrao` = **5 linhas globais** por `TipoAliquotaId` (1 Fixa, 2 Padrão, 3 Sem Alíquota, 4 Uniforme Nacional, 5 Uniforme Setorial), CBS 0,9 / IBS-UF 0,1, vigência 2025-11-01→**2026-12-31**; `AliquotaNcm`/`Item`/`Nbs`/`CodigoTributacaoDia` = 0 linhas. |
| 7 | "9.349 devoluções recalculam com alíquota errada" (l.85, l.120) | **NÃO COMPROVADO, com evidência contrária** | ORIN total 9.349 = **4.939 copiadas de nota** (`BASE_OBJTYPE` 13, 5.198 linhas) + **4.410 sem documento base**. SAP KBA 3806621: ao copiar documento de venda, o sistema recalcula — **exceto nota→nota de crédito**. Ou seja, o caminho que o relatório usa como sustento é justamente o que a SAP exclui. As 4.410 devoluções sem base nem herdam código de nota antiga. |
| 8 | "Pedido aberto → nota quebra" | **REAL, mas desprezível aqui** | Medido: **41 pedidos abertos** (não 0), total **R$ 11.135,06**, mais antigo 2026-08-18, **0 com `DocDueDate` ≥ 2027-01-01**. Relatório diz "0 pedidos abertos" (l.199, l.210) — número errado, e ele foi usado para dizer que o problema não existe. |
| 9 | "BLOQUEADOR: não dá para testar no 98ONETESTE porque o add-on não roda lá" (l.121, l.178-188) | **SEM SUPORTE E CONTRADITÓRIO** | A schema de teste é clone rico: 552 códigos OSTC (última atualização 2026-07-28), 529.297 OINV, 6.963 ORIN, 54.073 ORDR, TAX1/OTAX/UTX1/RIN1 presentes, **4.456 colunas `U_TX_*`**, `AliquotaPadrao` com as **mesmas 5 linhas e mesmas vigências**, `TributacaoCclass` 11 / `TributacaoCclassLinha` 90. O que se discute é **recálculo do B1 nativo**, que não depende do add-on → é testável lá. O `relatorio-reforma-tributaria.html` anterior dizia o contrário com a mesma evidência. E a transcrição cita ambiente de emissão (FactService) + proposta de base espelho do Marlon. |
| 10 | "Plano de remapeamento: `OITM.TaxCode`, `CRD1.TaxCode`, `Templates`" (l.171-173) | **CAMPOS QUE NÃO EXISTEM / NÃO FUNCIONAM** | `OITM` **não tem coluna `TaxCode`** (erro do driver) e `VatGourpSa` está vazio em 24.474/24.474 itens. `CRD1.TaxCode` existe mas tem **1 único valor distinto em 359.084 endereços** → remapear isso não muda nada. `OVTP`=0 e `OVTG`=0 linhas. O exemplo `1102001R → 1102001R_2027` ignora que `OSTC.Name` já carrega a composição legível ("ICMS 19,5 CST00 - IPI 0 CST99 - PIS 1,65 CST50 - COFINS 7,6 CST50\|IBS-0,9\|CBS-0,1\|") e `Rate` = soma (20,5 = 19,5+0,9+0,1). |
| 11 | "2027 é ano de ajuste, retificação sem multa até 2028 (FIEP)" (l.268) | **LEGALMENTE ERRADO** | A regra é o **PNCT** (Ato Conjunto RFB/CGIBS nº 9/2026; LC 214 arts. 471-A a 471-C, incluídos pela LC 227/2026): adesão automática, afasta multa por **divergência de interpretação das obrigações acessórias**, **vigente até 31/12/2027**, não até 2028. Imposto não pago continua devido. Auditoria mensal continua boa ideia; a base jurídica do relatório não. |
| 12 | "CBS 2027 com alíquota plena" | **NÚMERO AINDA NÃO EXISTE** | LC 214 art. 347: em 2027 a CBS = **alíquota de referência menos 0,1 p.p.**, e a referência **ainda não foi fixada** (prazo do Senado: 15/12/2026; TCU Acórdão 2.933/2026 estima ~11,3468%). Logo, "aplicar os códigos de 2027 no dia 31" não tem alíquota para aplicar hoje. A janela 25-31/dez é **dependência externa**, não tarefa interna. |
| 13 | "Aplicar via MCP / Service Layer em produção" | **INVIÁVEL COMO PLANEJADO** | Service Layer: DML não permitido (p.154 do doc oficial), `TAX1`/tabelas fiscais fora da allowlist de queries (p.142-143), RecordSet não suportado, UDT exige restart do serviço, DOC12 com UDF bloqueado desde 10.0 PL02. Cálculo de imposto é feito no OBServer/DI core. Sobra UPDATE direto em tabela de add-on com cliente aberto — sem suporte SAP e sem validação de negócio. |
| 14 | Cornaglia/Mservice/Audinha (l.222-224) | **CENÁRIOS DESLOCADOS** | Só existem na transcrição (que não está no workspace junto do relatório). Correções: SQL Server são **dois** (Mservice **e Cornaglia**, "versão antiga também, igual da M-Services"); Cornaglia **provavelmente tem** Service Layer ("vou confirmar… acho que talvez tenham"); o problema de DOM/Lite8/Tomcat 686 foi no cliente **Emissário**, não na Mservice; Audinha = Inventi sem bancário, tudo via banco. |
| 15 | Acesso usado para chegar a essas conclusões | **RISCO DE GOVERNANÇA NÃO LISTADO** | Conexão feita como **SYSTEM no HANA de produção**. Para um UPDATE em massa na virada do ano isso é o oposto do controle que o relatório recomenda. E some do plano o risco que o próprio Renan nomeou: "a partir da virada do ano, mesmo mandando documentação, qualquer código de imposto errado o cliente vai falar que foi o nosso ajuste". |

## A proposta do Thiago foi substituída por outra

A discussão real (transcrição) é: **manter os códigos e mudar a fórmula** — "ao invés de inverter em cada código a questão da combinação, a gente altera a fórmula. E aí dentro da fórmula do ICMS a gente coloca para ele calcular o ICMS mais o CBS… não mexeria na ordem do tipo de imposto". O relatório auditado transformou isso em "editar alíquotas no TAX1" e criticou a versão transformada. Isso não é auditoria da proposta dele.

Sobre a proposta real, o que os dados dizem:

- **A fórmula tem endereço e é compartilhada.** `TFC1.FmlId` → `OFML` (AbsId, Code, Descr, SttId, FmlLang, FmlType, IsOrigFml) → `FML1` (FmlId, DispOrder, VarName, Category, Parameter, DataType). A família 104 usa, em ordem: ICMS (FmlId 22), IPI (33), PIS (38), COFINS (40), IS (60), CBS (61), IBS UF (62). **"ICMS" = FmlId 22 é usado pelas 7 famílias em uso** → alterar a fórmula do ICMS para calcular CBS dentro não é mudança de 85 códigos, é mudança de **1 objeto global** que alimenta todo cálculo de ICMS da base, inclusive recálculo de documento antigo. Isso é o oposto de "mais seguro que inverter a ordem": o blast radius é maior, não menor.
- **A "ordem" que ele não quer mexer é `TFC1.DispOrder`** — uma coluna em 270 linhas (7 famílias em uso = ~46 linhas). Criar família nova de 2027 com a ordem certa é ~46 INSERTs; editar `OFML`/`FML1` é UPDATE em objeto global.
- **O obstáculo jurídico é de base de cálculo, não de ordem.** ADCT art. 133 / LC 214: **ICMS não integra a base de IBS/CBS**. Calcular CBS "dentro da fórmula do ICMS" pode ser artifício de resultado, mas a NF-e exige o grupo `IBSCBS` com `vBCIBSCBS` próprio e cClassTrib por item (NT 2025.002-RTC). Se a fórmula poluir a base, o erro aparece no XML, não na tela.
- **"Hoje o ICMS tá sendo deduzido do IBS-CBS" está confirmado literalmente** — as 12 fórmulas foram lidas em `OFML.FmlLang` e os ponteiros em `FML1` (seção abaixo, gate já fechado): CBS (61) declara `ICMS_TaxAmt` = `1_3_10_-4`, `PIS_TaxAmt` = `1_3_19_-4`, `COFINS_TaxAmt` = `1_3_21_-4` e faz `BaseAmt = (TotalB * Base) - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt)`. PIS (38) e COFINS (40) também: `TotalB = Total - ICMS_TaxAmt`. **Ele acertou o fato e errou na consequência** — se a dedução é um ponteiro para o resultado de outro tipo, a ordem não é um detalhe de tela: é a sequência em que os slots são preenchidos.
- A ideia tem mérito operacional: menos objetos de cadastro visíveis ao usuário. Mas em volume de risco ela é pior do que a alternativa medida (7 famílias novas), e morre na mesma pergunta do item 9 (o add-on/B1 intercepta o recálculo?), que **é testável hoje** na 98ONETESTE.

## Opção C que faltou na mesa (e ela não é "código")

A cadeia medida diz que a discussão "editar 85 vs. criar 85 **códigos**" ataca o objeto errado. Nenhum dos dois toca alíquota nem fórmula — `OSTC` só aponta para uma combinação:

```
OSTC (587 códigos, Rate = soma, TfcId)            <- o que a discussão quer copiar
  └─ TfcId → OTFC.AbsId (46 famílias; 20 em uso; 7 cobrem os 85 códigos de venda)
        └─ TFC1 (chave `TfcId`; `DispOrder` = ORDEM, `TypeId`, `FmlId`)
              ├─ TypeId → OSTT (28 tipos: ICMS 10, IPI 16, PIS 19, COFINS 21, IS 32, CBS 33, IBS UF 34…)
              ├─ FmlId  → OFML/FML1 (fórmula e variáveis; "ICMS" = FmlId 22, usado por TODAS as 7 famílias)
              └─ alíquota → OSTA (270 linhas: Code=StaCode, Rate, Type, EfctDate 270/270, U_TX_cclas em 1 linha)
AliquotaPadrao (5 linhas globais, vigência 2025-11-01→2026-12-31)  <- default do add-on p/ CBS/IBS
TributacaoCclass (11) × TributacaoCclassLinha (90)                 <- cClassTrib por CST × tipo
```

As 7 famílias em uso, medidas linha a linha em `TFC1` (`ordem:tipoId:fórmula`):

| `TfcId` | `OTFC.Code` | códigos em uso em notas | códigos no cadastro | composição medida | CBS? |
|---|---|---|---|---|---|
| 63 | `DIFAL-BS-FCP-PI-CO` | 32 | 73 | FCP-ST(25) FCP-ICMS(26) FDP-ST(27) IS(28) PIS(19) COFINS(21) | **não** |
| 102 | `DIF-BS-FCP-PI-CO-R3` | 22 | 73 | idem + IS(32/69) **CBS(33/66)** IBS UF(34/67) IBS Mun(35/68) | sim |
| 40 | `IC-IP-PI-CF` | 16 | 156 | ICMS(10/22) IPI(16/33) PIS(19/38) COFINS(21/40) | **não** |
| 104 | `IC-IP-PI-CF-CBS-IBSR` | 8 | 20 | ICMS IPI PIS COFINS IS(32/60) **CBS(33/61)** IBS UF(34/62) | sim |
| 94 | `ICIPPICFCBSIBS` | 4 | 4 | 104 + IBS Mun(35/63) | sim |
| 74 | `IC-IP-PI-CF-CBS-IBS` | 2 | 140 | ICMS IPI PIS COFINS **CBS(33/61)** IBS UF(34/62) | sim |
| 61 | `IS-PI-CF` | 1 | 9 | ISS(24) PIS(19) COFINS(21) | **não** |

Consequência direta: **a "ordem com CBS" já existe, já está em produção e já é usada por 36 códigos** (74/94/102/104). Não há "inverter a ordem do ICMS" a inventar — há **3 famílias (49 códigos) que ainda não receberam as 2 linhas de CBS/IBS UF**. É o oposto de um projeto de 85 códigos: é uma mudança de 6 linhas em `TFC1`, com o `DispOrder` e o `FmlId` copiados de famílias que já funcionam. E a fórmula "ICMS" é a mesma (`FmlId` 22) nas famílias com e sem CBS → **o cálculo de ICMS não precisa mudar para CBS existir**, o que derruba a premissa de que é preciso mexer na fórmula.

A virada 2027 nesse modelo é, no mínimo tamanho:

1. **`OSTA`**: inserir as linhas de 2027 (CBS com a alíquota que o Senado publicar, IBS, e PIS/COFINS zeradas ou inativas) com `EfctDate` = 2027-01-01 — **5 a 10 linhas**, não 85. As de 2026 ficam intactas → histórico e estorno preservados.
2. **`OTFC`/`TFC1`**: criar as famílias de 2027 apontando para os tipos novos — **7 famílias** (as em uso), não 85 códigos. Ordem definida por `DispOrder`, sem tocar nas famílias antigas.
3. **`OSTC`**: só então reindexar os códigos para a família nova. Medido: as 7 famílias em uso somam **475 códigos distintos no cadastro** (40→156, 74→140, 63→73, 102→73, 104→20, 61→9, 94→4) dos 587 totais; **85** deles aparecem em notas (`INV1`). Se a virada tem que valer para qualquer código futuro, o reindexe é nos 475 — se vale só para o que está em uso hoje, são 85. **Essa é uma pergunta de escopo que ninguém colocou na mesa com número.**
4. **`AliquotaPadrao`**: fechar vigência 2026 e abrir 2027 (5 linhas).
5. **`TributacaoCclass`/`Linha`**: conferir se os 90 cClassTrib de 2026 cobrem os cenários de 2027 (monofásico/combustíveis entram no roadmap do fornecedor).

Dimensionamento que os dados já dão: **15 famílias já têm o tipo CBS (TypeId 33) em `TFC1`** (98, 97, 76, 96, 81, 94, 77, 99, 92, 102, 95, 78, 75, 74, 104) — das quais só 4 têm códigos em uso em notas. O cadastro de reforma não está vazio; está **parcialmente ligado**, e o padrão de 2027 pode ser ligado no mesmo lugar.

Ou seja: **dá para ter as duas vantagens** — não editar nada que o histórico referencia (argumento do Renan) **e** não inflar o cadastro em 85 códigos novos (argumento do Marlon/Thiago contra a responsabilidade). O trabalho real é ~7 famílias + ~10 linhas de tipo de imposto, e é reversível linha a linha.

Isso é coerente com o roadmap do fornecedor (Invent TaxPlus KB 608393, 17/11/2026: 01/01/2027 = importação + combustíveis monofásicos + parâmetro **TXPDE-8310** para *deixar de gerar os grupos de PIS/COFINS* no XML; Simples Nacional move para 01/03/2027): a virada é **parameterização do cadastro**, não engenharia em OSTC. O "Zerar PIS e COFINS, atribuir a líquida de CBS e IBS e inverter a ordem do ICMS" que o Renan listou como os 3 pontos mapeia em: (1)+(3) para PIS/COFINS, (4) para a líquida CBS/IBS, (2) para a ordem — e **"inverter a ordem" é `TFC1.DispOrder`, uma coluna de 7 linhas**, não uma reengenharia de 85 códigos.

## O que sobra de válido na recomendação

- **Directional**: em ano de substituição (PIS/COFINS morrem, CBS assume), criar código novo é de fato a via que **não depende** de presumir comportamento de recálculo. Continua sendo o plano B legítimo.
- **Auditoria mensal** (l.268): correta na intenção; trocar a justificativa para PNCT/31/12/2027.
- **Diagnóstico cliente por cliente** (l.214-240): o item mais sólido do relatório. Manter, com a tabela corrigida (item 14) e com "qual add-on/versão e onde ele guarda a composição" como primeiro item.
- **Volume de devolução como risco de negócio**: o número (9.349) está certo; a mecânica atribuída a ele está errada.

## A fórmula está em `OFML.FmlLang` — código-fonte legível, e ela resolve a discussão

`OFML` tem **47 linhas**, `FmlLang` é um BLOB UTF-8 com o **código da fórmula**, `SttId` aponta para o tipo (`OSTT.AbsId`) e `FML1` declara as variáveis (`VarName`, `Category`, `Parameter`, `DataType`). Decodificado da produção (texto literal, 12 fórmulas):

| `OFML.AbsId` | Code | SttId | fórmula (texto real na base) |
|---|---|---|---|
| 22 | `ICMS` | 10 | `TotalB = Total; BaseAmt = TotalB * Base; ExcAmt = TotalB * Isento; OthAmt = TotalB * Outros; TaxAmt = Rate * BaseAmt;` |
| 33 | `IPI - BC ICMS` | 16 | **`TotalB = ICMS_TotalB;`** …`TaxAmt = Rate * BaseAmt;` — base do IPI é a base do ICMS |
| 38 | `PIS` | 19 | **`TotalB = Total - ICMS_TaxAmt;`** …`TaxAmt = Rate * BaseAmt;` |
| 40 | `COFINS` | 21 | idêntica à 38 |
| 61 | `CBS` | 33 | `TotalB = Total; BaseAmt = (TotalB * Base) - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt); … if (BaseAmt < 0) {BaseAmt = 0} TaxAmt = Rate * BaseAmt;` |
| 62 | `IBSUF` | 34 | idêntica à 61 (deduz `ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt`) |
| 60 | `IS` | 32 | idêntica à 61 |
| 63 | `IBSMun` | 35 | `BaseAmt = (TotalB * Base) + IS_TaxAmt - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt)` |
| 66 | `CBS_DIF` | 33 | `BaseAmt = (TotalB * Base) - (ICMS_DIFAL_TaxAmt - PIS_TaxAmt - COFINS_TaxAmt)` |
| 67 | `IBSUF_DIF` | 34 | `BaseAmt = (TotalB * Base) - ICMS_DIFAL_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt` **e `TaxAmt = Round(Rate * BaseAmt, 2)`** |
| 68 | `IBSMUN_DIF` | 35 | `BaseAmt = (TotalB * Base) + IS_TaxAmt - (ICMS_DIFAL_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt)` |
| 69 | `IS_DIF` | 32 | como 66 |

Todas com `IsOrigFml = 'Y'` (objeto original, não criado pelo cliente).

<details>
<summary><b>Despejo literal de <code>OFML.FmlLang</code> (12 fórmulas, BLOB decodificado, lidas 2026-12-08)</b></summary>

```
22 | ICMS      | SttId=10 | TotalB = Total;  BaseAmt = TotalB * Base;  ExcAmt = TotalB * Isento;  OthAmt = TotalB * Outros;  TaxAmt = Rate * BaseAmt;
33 | IPI-BC-ICMS| SttId=16 | TotalB = ICMS_TotalB;  BaseAmt = TotalB * Base;  ExcAmt = TotalB * Isento;  OthAmt = TotalB * Outros;  TaxAmt = Rate * BaseAmt;
38 | PIS       | SttId=19 | TotalB = Total - ICMS_TaxAmt;  BaseAmt=TotalB * Base;  ExcAmt= TotalB*Isento;  OthAmt= TotalB*Outros;  TaxAmt= Rate*BaseAmt;
40 | COFINS    | SttId=21 | TotalB = Total - ICMS_TaxAmt;  BaseAmt=TotalB * Base;  ExcAmt= TotalB*Isento;  OthAmt= TotalB*Outros;  TaxAmt= Rate*BaseAmt;
60 | IS        | SttId=32 | TotalB = Total;BaseAmt = (TotalB * Base)  - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) {BaseAmt = 0}TaxAmt = Rate * BaseAmt;
61 | CBS       | SttId=33 | TotalB = Total;BaseAmt = (TotalB * Base)  - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) {BaseAmt = 0}TaxAmt = Rate * BaseAmt;
62 | IBSUF     | SttId=34 | TotalB = Total;BaseAmt = (TotalB * Base)  - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) {BaseAmt = 0}TaxAmt = Rate * BaseAmt;
63 | IBSMun    | SttId=35 | TotalB = Total;BaseAmt = (TotalB * Base) + IS_TaxAmt  - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) {BaseAmt = 0}TaxAmt = Rate * BaseAmt;
66 | CBS_DIF   | SttId=33 | TotalB = Total;BaseAmt = (TotalB * Base) - (ICMS_DIFAL_TaxAmt - PIS_TaxAmt - COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) { BaseAmt = 0; }TaxAmt = Rate * BaseAmt;
67 | IBSUF_DIF | SttId=34 | TotalB = Total;BaseAmt = (TotalB * Base) - ICMS_DIFAL_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt;if (BaseAmt < 0) { BaseAmt = 0; }ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;TaxAmt = Round(Rate * BaseAmt, 2);
68 | IBSMUN_DIF| SttId=35 | TotalB = Total;BaseAmt = (TotalB * Base) + IS_TaxAmt  - (ICMS_DIFAL_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) {BaseAmt = 0}TaxAmt = Rate * BaseAmt;
69 | IS_DIF    | SttId=32 | TotalB = Total;BaseAmt = (TotalB * Base) - (ICMS_DIFAL_TaxAmt - PIS_TaxAmt - COFINS_TaxAmt);ExcAmt = TotalB * Isento;OthAmt = TotalB * Outros;if (BaseAmt < 0) { BaseAmt = 0; }TaxAmt = Rate * BaseAmt;
```

### `FML1` fecha a discussão: a dedução é endereçada por tipo de imposto

`FML1.Parameter` é BLOB UTF-8 com o **endereço da variável** no formato **`<Categoria>_<tipo>_<slot>`**, medido nas 12 fórmulas (164 linhas). Categoria **1** = entrada (1_2_* = cadastro do próprio tipo; 1_3_* = resultado calculado de **outro** tipo), **2** = saída gravada no tipo da fórmula, **3** = campo do documento. Exemplos literais:

| fórmula | variável | `Parameter` | leitura |
|---|---|---|---|
| 22 ICMS (SttId 10) | `TaxAmt` | `2_10_-4` | escreve o imposto no tipo 10 |
| 61 CBS (SttId 33) | `TaxAmt` | `2_33_-4` | escreve no tipo 33 — **slot separado** |
| 61 CBS | `ICMS_TaxAmt` | `1_3_10_-4` | **lê o resultado do tipo 10** |
| 61 CBS | `PIS_TaxAmt` / `COFINS_TaxAmt` | `1_3_19_-4` / `1_3_21_-4` | lê tipos 19/21 |
| 61 CBS | `Rate` | `1_2_33_-1` | alíquota vem do cadastro **do tipo 33** |
| 22/60/61 | `Total` | `3_1_3` | valor do documento |

Consequências medidas:

- **A alíquota é endereçada por tipo, não por código** (`Rate` = `1_2_<tipo>_-1` em todas as 12). Fecha o item 6 da tabela de claims no nível da variável: não existe "alíquota de CBS por código de imposto" no motor.
- **`ICMS_TaxAmt` não é convenção de nome, é ponteiro** (`1_3_10_-4`). Se o tipo 10 não foi calculado antes, a entrada está vazia — **a ordem em `TFC1.DispOrder` é dependência de dados, e isso agora está provado no cadastro, não inferido**.
- **`Total` é campo de documento** (`3_1_3`): a fórmula não cria base do nada. "Calcular ICMS + CBS dentro da mesma fórmula" teria que escrever dois slots de saída (`2_10_-4` e `2_33_-4`) a partir de um `TaxAmt` só — o motor grava a saída no tipo da fórmula (Category 2), então o CBS calculado dentro do ICMS **não tem para onde ser gravado**.

#### A cadeia de dependência tem 4 níveis (não 1)

Lidas as 12 fórmulas, o grafo real extraído de `FML1` + `FmlLang`:

| nível | tipo | fórmula | o que consome de outro tipo |
|---|---|---|---|
| 0 | ICMS | 22 | — (`Total` do documento) |
| 1 | IPI | 33 `IPI - BC ICMS` | **`TotalB = ICMS_TotalB`** (`1_3_10_4`) — a base do IPI *é* a base do ICMS |
| 1 | PIS | 38 | **`TotalB = Total - ICMS_TaxAmt`** (`1_3_10_-4`) |
| 1 | COFINS | 40 | **`TotalB = Total - ICMS_TaxAmt`** (`1_3_10_-4`) |
| 2 | IS | 60 | `- (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt)` |
| 2 | CBS | 61 | idem |
| 2 | IBS UF | 62 | idem |
| 3 | IBS Mun | 63 | idem **+ `IS_TaxAmt`** (`1_3_32_-4`) |
| DIFAL | CBS/IS DIF | 66 / 69 | `- (ICMS_DIFAL_TaxAmt − PIS − COFINS)` (`1_3_25_-4`) |
| DIFAL | IBS UF/Mun DIF | 67 / 68 | idem; 68 soma `IS_TaxAmt` |

Ou seja: **ICMS → IPI/PIS/COFINS → IS/CBS/IBS UF → IBS Mun**. Descoberta nova e relevante: **PIS e COFINS já deduzem o ICMS da própria base hoje** (`TotalB = Total - ICMS_TaxAmt`, fórmulas 38/40) — o padrão "deduzir o antecedente" é a arquitetura do add-on, não um remendo do CBS. Inverter a ordem não é trocar duas linhas: é refazer 4 fórmulas que consomem slot de tipo anterior.

#### Duas variáveis declaradas e mortas (achei de graça)

- **`TX_cclas` (`1_2_<tipo>_26`)** está declarada em 60 (IS), 61 (CBS), 66 (CBS_DIF), 69 (IS_DIF) — e **não aparece no texto de nenhuma delas**. Não declarada em 62/63/67/68 (IBS UF/Mun). Logo o cClassTrib **não entra no cálculo**: é carregado do cadastro por tipo e usado na montagem do XML. Pergunta concreta para a Invent: *de onde vem o `cClassTrib` de IBS-UF/IBS-Mun se a fórmula do IBS não declara a variável?*
- **`Reducao1` (`1_2_<tipo>_10`)** está declarada em **todas** as fórmulas de reforma (60–69) e **usada em nenhuma**. O gancho de redução percentual existe no cadastro e está morto na fórmula — relevante porque 2027 tem alíquota reduzida de setor (LC 214, arts. 144+). Se a virada for por `Reducao1`, hoje ela não calcula nada.

#### As fórmulas já foram editadas nesta base

`OFML.UpdateDate` medido: 38/40 (PIS/COFINS) = **2025-06-25**; 22 (ICMS) = **2025-08-13**; 33 (IPI) = **2026-01-15**; 63 (IBSMun) = **2025-12-30**; 60 (IS) = **2026-07-17**; 61/62 (CBS/IBS UF) = **2026-07-29**; 66/69 = **2026-02-23**; 67/68 = **2026-07-30**. Todas com `IsOrigFml='Y'`.

Leitura honesta dos dois lados: `IsOrigFml='Y'` **não** significa "intocável" — alguém (add-on em upgrade ou consultor) já mexeu nelas em 2026. Mas isso também significa que **o texto de CBS que está em produção hoje não é necessariamente o texto-padrão da Invent**, então qualquer plano que presuma comportamento "de estoque" do motor precisa da confirmação por escrito do fornecedor (e da versão aplicada).

### O que isso prova

1. **O Thiago está certo no fato que ele citou** — "hoje o ICMS tá sendo deduzido do IBS-CBS" está escrito na fórmula: `BaseAmt = (TotalB * Base) - (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt)` em CBS (61), IBS UF (62) e IS (60). Não é comportamento obscuro do add-on: é texto editável em `OFML`.
2. **…e ele está errado sobre a ordem ser opcional — agora provado em `FML1`.** A ordem em `TFC1.DispOrder` é **dependência de dados endereçada por ponteiro**: CBS (61) declara `ICMS_TaxAmt` = `1_3_10_-4`, `PIS_TaxAmt` = `1_3_19_-4`, `COFINS_TaxAmt` = `1_3_21_-4`; IBS Mun (63) acrescenta `IS_TaxAmt` = `1_3_32_-4`; IPI (33) usa a base do ICMS (`ICMS_TotalB` = `1_3_10_4`); PIS/COFINS (38/40) já subtraem `ICMS_TaxAmt` da própria base. Na família 104 a ordem medida é exatamente ICMS(0) → IPI(1) → PIS(2) → COFINS(3) → IS(4) → CBS(5) → IBS UF(6). "Calcular o CBS dentro da fórmula do ICMS" esbarra em dois fatos: inverte a dependência e **não tem onde gravar** — Category 2 grava `TaxAmt` no tipo da fórmula (`2_10_-4` para ICMS), então o valor de CBS não seria escrito em `2_33_-4`. Além disso o resultado teria que continuar segregado no grupo `IBSCBS` da NF-e (NT 2025.002-RTC).
3. **A mudança real de 2027 está nesse termo de subtração, não no cadastro de códigos.** PIS/COFINS extintos em 01/01/2027 fazem `PIS_TaxAmt`/`COFINS_TaxAmt` virarem 0 → a base de CBS/IBS **muda automaticamente** pela fórmula (e a do próprio PIS/COFINS, que hoje é `Total - ICMS_TaxAmt`). Consequência prática crítica: **zerar o `Rate` em `OSTA` mantém a variável definida; tirar o tipo da família (`TFC1`) deixa o ponteiro `1_3_19_-4` sem produtor.** A regra de segurança que os dados mostram: onde a fórmula **usa** uma variável de outro tipo, a família **tem** o tipo — verificado em 94 (usa `IS_TaxAmt` na fórmula 63 e tem IS na ordem) e em 40/104/74. O único "AUSENTE" que apareceu ao cruzar é **declaração não usada**: 74 (`IC-IP-PI-CF-CBS-IBS`, sem IS) chama 61/62, que **declaram** `IS_TaxAmt` mas não a usam no texto — ou seja, declarado-but-unused é tolerado pelo motor; *usar* sem o tipo na família é que é o risco. Conclusão: o caminho seguro para 2027 é **linha nova de `OSTA` com PIS 0 / COFINS 0 mantendo os tipos na família**, e não "tirar PIS/COFINS do código". Isso não está em nenhuma das duas opções do relatório.
4. **Blast radius medido — editar a fórmula do ICMS atinge 408 dos 587 códigos.** `FmlId 22` é usado por **24 famílias** (`TFC1`) que somam **408 códigos `OSTC` distintos (69,5% do cadastro)**; `FmlId 38`/`40` (PIS/COFINS) por **35 famílias** cada; `61` (CBS) por **13**; `62` por 13; `60` por 7; `63` por 6; as variantes DIFAL (`66`/`67`/`68`/`69`) por **2** cada. Linhas `TFC1` por tipo: ICMS 33, IPI 24, PIS 41, COFINS 41, IS 9, CBS 15, IBS UF 15, IBS Mun 8. Comparado com "criar 7 famílias novas de 2027" (≈46 INSERTs em `TFC1`, reversíveis linha a linha), a proposta de mexer na fórmula do ICMS é **a de maior alcance na base**, não a de menor. Some-se que `FmlLang` é campo de objeto original (`IsOrigFml='Y'`) — sujeito a sobrescrita em upgrade do add-on.
5. **Achei uma inconsistência que a auditoria mensal deveria vigiar:** a fórmula 67 (`IBSUF_DIF`) é a única com `Round(...,2)` e a única que **soma** PIS/COFINS em vez de subtrair do bloco DIFAL (66/69 subtraem `ICMS_DIFAL_TaxAmt - PIS - COFINS`). Diferença de arredondamento e de sinal entre variantes da mesma operação = fonte de divergência de centavos em nota com DIFAL. Medido, não presumido.

### Onde isso muda a recomendação

A alavanca de 2027 tem três objetos, e nenhum é `OSTC`: **`OSTA`** (a alíquota, com `EfctDate`), **`TFC1`** (quais tipos e em que ordem, 7 famílias em uso) e **`OFML`** (a fórmula que define a base). Qualquer plano — editar, criar código novo, mudar a fórmula — tem que dizer primeiro o que faz com o termo `- (ICMS_TaxAmt + PIS_TaxAmt + COFINS_TaxAmt)`, porque é ele que decide se a base de CBS em 2027 fica certa. **Essa é a pergunta que deveria abrir a conversa com a Invent, junto do `TXPDE-8310`.**



## Como fechar a decisão em 1 dia (sem depender de opinião)

Tudo na **98ONETESTE** (clone com add-on), e depois uma nota fiscal de homologação no ambiente da FactService:

1. Copiar uma nota de dezembro/2026 para devolução (ORIN) **sem** tocar em nada → ler as linhas CBS/IBS de `TAX1` do documento gerado. Regenerou? Com qual vigência?
2. Repetir com a vigência de `AliquotaPadrao` estendida para 2027 (5 linhas) → se a devolução continuar 0,9/2026 e a nota nova sair com a alíquota nova, **a virada é por vigência do add-on e a Opção A/C vence sem criar 85 códigos**.
3. Converter 1 pedido aberto em nota cruzando a virada (o risco real, medido: 41 pedidos / R$ 11.135,06).
4. **Teste da vigência nativa (o mais barato e o mais decisivo):** em `98ONETESTE`, criar **1 linha em `OSTA`** "CBS 2027" (`Rate` = 1,00% fictício, `Type` 33, `EfctDate` = 2027-01-01) + **1 família em `OTFC`/`TFC1`** apontando para ela (`DispOrder` igual ao da família 104) e reindexar **1 código de teste**. Depois emitir/copiar documentos com data 2026 e com data 2027 e ler `TAX1.VatPercent`/`StaCode`. Se a data do documento escolher a linha certa, **a virada é cadastro com vigência e não precisa de código novo nenhum**. (`OSTA.EfctDate` está preenchida em 270/270 na produção, inclusive nas linhas CBS/IBS criadas em 2026 com `EfctDate` 2026-01-01 — ou seja, o add-on já usa esse mecanismo. `OSTC.EfctDate` está nula em 587/587.)
5. ~~Completar `FML1` das fórmulas 61/62~~ **FEITO (2026-12-08)** — 164 linhas lidas nas 12 fórmulas; CBS (61) declara `ICMS_TaxAmt` = `1_3_10_-4`, `PIS_TaxAmt` = `1_3_19_-4`, `COFINS_TaxAmt` = `1_3_21_-4`, `Rate` = `1_2_33_-1`. Dependência de ordem provada. Evidência crua em `evidencia-fml1.txt`, `evidencia-fml2.txt`, `evidencia-fmlang-atual.txt`, `evidencia-familias.txt` (scripts `audit-fml1.js`/`audit-fml2.js`, leitura only).
6. Emitir 1 NF-e de teste e abrir o XML: confirmar se `cClassTrib` de CBS/IBS sai, **de onde vem o de IBS-UF/IBS-Mun** (as fórmulas 62/63/67/68 **não declaram** `TX_cclas`, enquanto 60/61/66/69 declaram e não usam), e se PIS/COFINS são gerados.
7. **Teste do `Reducao1`**: as fórmulas 60–69 declaram `Reducao1` = `1_2_<tipo>_10` e **nenhuma usa**. Se a redução de base de 2027 (setor favorecido) for esperada via esse campo, hoje ela não calcula nada — confirmar com a Invent antes de prometer ao cliente.
8. Pergunta escrita para a Invent (gate real): roteiro 2027 do TaxPlus, `TXPDE-8310`, se o motor honra `OSTA.EfctDate`/`OSTC.EfctDate` na determinação, **qual foi a mudança feita em `OFML` 60/61/62/67/68 em jun–jul/2026** (UpdateDate medido) e se é patch do produto ou ajuste local, qual versão é mínima para 01/01/2027, e se eles aplicam a virada via cadastro (famílias) ou esperam o cliente criar códigos.

Sem os passos 1-4, "editar vs. criar" é opinião. Com eles, é medição — e o passo 4 é reversível (2 INSERTs no schema de teste).

## Correções factuais que valem para o discurso com cliente

- CBS 2027 ainda **não publicada** (Senado até 15/12/2026); TCU estima ~11,3468% — não existe "alíquota plena 2027" para configurar agora.
- **Não há redução de ICMS/ISS em 2027** (a redução de alíquota própria é 2029-2032; extinção em 2033). Quem prometer mudança de ICMS no dia 31 está criando trabalho falso.
- cClassTrib vem da **NT 2025.002-RTC** (não 2025.004), e a rejeição por IBS/CBS ausente ainda está como "implementação futura" na produção → o gap de 2026 é risco de conformidade, não nota rejeitada hoje.
- **Simples Nacional**: NF-e com IBS/CBS a partir de **01/03/2027** (Ato Conjunto nº 7/2026). Se algum dos 4 clientes é Simples, o prazo dele não é 04/01. (`OCRD` não tem coluna de regime; o regime está em `TaxRegime` do cadastro de imposto — 0 Não informado, 1 Simples, 2 Simples-excesso de sublimite, 3 Normal, 4 MEI.)
- SAP Notes **3561376 / 3637775** citadas como fonte são de **ERP/S4 Brasil**, não Business One.
- Calculadora RTC da Receita cobre CBS/IBS/IS do regime regular — **não calcula ICMS**; não é o motor da "fórmula do ICMS+CBS".

## Números: conferido × errado

| Número do relatório | Medido agora | Veredito |
|---|---|---|
| 587 códigos OSTC | 587 | ✅ |
| 85 códigos usados em vendas | 85 (1.934.091 linhas, não 1.933.908) | ✅ (com correção de 183) |
| 9.349 devoluções ORIN | 9.349 (4.939 com base / 4.410 sem) | ✅ volume, ❌ mecânica |
| 42 códigos em devoluções | 42 (11.176 linhas em `RIN1`) | ✅ |
| 195 códigos com cClassTrib | 195 | ✅ (mas em linha de documento) |
| 36 com CBS / 49 sem | 36 / 49 | ✅ (reinterpretado, item 5) |
| 12,4M linhas TAX1 | 12.446.571 | ✅ (é documento, não cadastro) |
| **0 pedidos abertos** | **41** (R$ 11.135,06; 0 cruzando 2027) | ❌ |
| 24.464 itens / 159.030 parceiros | 24.474 itens / 359.084 endereços `CRD1` | ⚠️ base do remapeamento errada |
| "Service Layer disponível na Casa do Produtor" | sem fonte; acesso real = HANA SYSTEM | ❌ não demonstrado |

## Fontes

Produção `02CDPRODUTOR` e teste `98ONETESTE` via HANA somente leitura (2026-12-07, scripts `audit-premissas*.js` + saídas `.json`) · SAP Business One 10.0 (build 1000270, LawsSet BR) · documentação oficial SAP B1 (Service Layer, US Localization, Compatibility: p.6, p.137, p.142-143, p.154, p.199) · SAP KBA 3806621 (recálculo de imposto na cópia de documento, com a exclusão nota→nota de crédito) · EC 132/2023, LC 214/2025 (compilada c/ LC 227/2026) arts. 343-347 e 471-A a 471-C, ADCT arts. 125-129 e 133 · Ato Conjunto RFB/CGIBS nº 4/2026, nº 7/2026, nº 9/2026 · NT 2025.002-RTC · Invent TaxPlus KB 608393 (17/11/2026) · transcrição da reunião de 2026-12-07 (Renan Oliveira, Thiago Rocha, Marlon Hoger).

**Limitações**: 1) a localização BR não está na documentação SAP disponível, então **a semântica de `OSTA.EfctDate`/`OSTC.EfctDate` no momento do cálculo não foi confirmada** (gate = passo 4); 2) ~~`FML1` de 61/62~~ **lido em 2026-12-08** — 164 linhas nas 12 fórmulas (`evidencia-fml1.txt`, `evidencia-fmlang-atual.txt`); o que ficou de leitura pendente é a **semântica do slot numérico** de `Parameter` (`1_2_<tipo>_<n>`: n = coluna do cadastro do tipo — inferred from `TX_cclas` = 26 vs `OSTA.U_TX_cclas`, mas não mapeado coluna a coluna) e **nenhum teste de escrita** foi feito; 3) `TipoAliquotaId` de `AliquotaPadrao` foi lido pelo domínio `TipoDeAliquota`, mas a semântica de "Fixa/Uniforme Nacional/Uniforme Setorial" no cálculo não foi confirmada com o fornecedor; 4) KBA 3806621 é artigo geral da SAP (acesso completo requer login) e localização BR pode diferir — por isso o teste 1 é obrigatório; 5) `OFML.UpdateDate` prova que as fórmulas foram alteradas em 2026, mas **não diz por quem** (upgrade do add-on vs. consultor) — pergunta 8.
