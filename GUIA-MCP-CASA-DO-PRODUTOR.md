# Conectar e usar o MCP da Casa do Produtor no Claude

Guia para consultor. Sem jargão de programação.
Estado re-medido em 12/12/2026 às ~15:45, contra o endpoint no ar (build `f53342a`, 14 tools,
certificado válido, agente da Casa reconectado).

---

## 1. O que é isso

É uma ponte entre o Claude e o banco SAP Business One da Casa do Produtor.

Você conversa em linguagem de negócio — "os códigos de IBS estão certos?", "qual alíquota padrão
vale em 2027?" — e o MCP transforma isso em consulta no banco e devolve o resultado.

O que você precisa entender de entrada:

- O MCP **não é o Córtex** e não é uma tela. Ele não mostra relatório nem gráfico. Ele responde à IA.
- Quem faz a consulta não é o Claude: é um pequeno programa (o "agente") rodando dentro da rede da
  Casa do Produtor. Se esse programa estiver desligado, nenhuma consulta funciona — e a mensagem de
  erro é sempre do tipo "Consulta não realizada — Nenhum agent conectado…".
- O MCP enxerga o **cadastro** da Reforma Tributária e os **documentos** gravados no banco. Ele não
  reprocessa cálculo, não simula nota e não substitui a opinião do consultor.

---

## 2. Conectar no Claude

### Claude Desktop e claude.ai (conector personalizado — não é arquivo)

No Claude Desktop, servidor remoto **não** entra no arquivo de configuração local: ele é adicionado como
conector personalizado. O caminho, conforme a central de ajuda da Anthropic (artigo "Get started with
custom connectors using remote MCP", atualizado em 06/12/2026):

1. **Customize > Connectors** → **Add** → **Add custom connector**. (Em plano Team/Enterprise, quem
   adiciona é o Owner, em Organization settings > Connectors; depois cada usuário clica em *Connect*.)
2. Cole a URL completa, com a rota no fim: `https://mcp-sapb1.seafeetlabs.tech/mcp/casa-do-produtor`.
3. Em **Sign-in method**, escolha **API key** e cole o token.
4. Em **Send as**, escolha **Authorization: Bearer** — o Claude acrescenta a palavra *Bearer* sozinho,
   então cole o token puro.
5. Habilite na conversa: botão **+** > *Connectors*.

Duas consequências: a conexão sai da **nuvem da Anthropic**, não do seu notebook (por isso o servidor tem
que ser público em HTTPS/443 — é o caso, e funciona sem VPN); e **conector não se edita** — trocou token
ou URL, remova e adicione de novo. No plano Free cabe um único conector personalizado.

*Este passo a passo foi transcrito da documentação oficial; não foi percorrido numa conta Desktop desta
caixa.* O caminho ensaiado por nós é o do Claude Code, abaixo.

### Arquivo de configuração (Claude Code e clientes que leem `mcpServers`)

Adicione este bloco na configuração de MCP do cliente:

```json
{
  "mcpServers": {
    "rnv-sapb1-casa-do-produtor": {
      "type": "http",
      "url": "https://mcp-sapb1.seafeetlabs.tech/mcp/casa-do-produtor",
      "headers": {
        "Authorization": "Bearer <token da Casa do Produtor>"
      }
    }
  }
}
```

Onde está o token: no arquivo `secrets.local`, na linha
`MCP_TENANT_TOKEN_CASA_DO_PRODUTOR`. É um arquivo local e fora do git. Peça a quem administra,
não copie o token para chat, print, documento ou repositório.

### Claude Code (terminal)

```bash
claude mcp add --transport http rnv-sapb1-casa-do-produtor \
  --header "Authorization: Bearer <token da Casa do Produtor>" \
  https://mcp-sapb1.seafeetlabs.tech/mcp/casa-do-produtor
```

### Depois de conectar

Confirme em uma conversa: *"liste as tools do servidor rnv-sapb1-casa-do-produtor"*.
Tem que aparecer **14 tools**. Se aparecer zero, a configuração não carregou — reinicie o Claude.

### As três coisas que mais quebram a conexão

1. **Use a URL com `/mcp/casa-do-produtor` no final.** A URL sem essa parte é a rota genérica: ela
   funciona, mas não trava o cliente. Com a rota do nome, o servidor amarra cada chamada à Casa do
   Produtor e recusa pedido que aponte para outro cliente. Um token só vale para um cliente.
2. **Use o endereço `https://mcp-sapb1.seafeetlabs.tech`.** É o domínio próprio do serviço, com
   certificado válido (Let's Encrypt, medido em 12/12) — o token vai criptografado. O endereço antigo
   `…212.28.181.231.sslip.io` ainda responde em `http`, mas **o `https` daquele hostname parou de servir
   o serviço** depois do último deploy (certificado padrão do proxy e `404`), e em `http` o token viaja
   em claro. Se o cliente MCP reclamar de certificado ou devolver `404`, o erro é esse: troque a URL.
3. **Não distribua o bloco pronto.** Ele contém o token da Casa do Produtor; cada consultor recebe o
   seu por canal controlado.

---

## 3. As 14 funções, pelo que elas respondem

### Antes de qualquer SQL: entender o terreno

| Função | O que responde |
|---|---|
| `sapb1_catalog` | Dicionário do domínio. Traduz "fatura de venda" em nome de tabela, "alíquota aplicada" em coluna, e diz qual ferramenta usar. Seções: `reforma`, `documentos`, `sl`, `regras`, `tudo`. |
| `sapb1_inspect_schema` | Lista as colunas reais de uma tabela. Use antes de insistir num nome de coluna. |
| `sapb1_query` | Consulta SQL de leitura no banco do cliente. |

Estas duas primeiras não precisam de banco nem de agente ligado: são informação, não dado do cliente.
O comportamento esperado é que o Claude consulte `sapb1_catalog` antes de escrever SQL. Se ele não
estiver fazendo isso, mande: *"consulte o catálogo do domínio antes de escrever SQL"*.

### Cadastro da Reforma Tributária (leitura)

| Função | O que responde |
|---|---|
| `sapb1_read_tax_code` | Os códigos de imposto do cliente, com nome, alíquota e a família a que pertencem. |
| `sapb1_read_determination` | As regras de determinação: qual código vale para qual tipo de documento e uso. |
| `sapb1_read_formulas` | Como o cálculo é montado, passo a passo (a cadeia ICMS → IPI/PIS/COFINS → CBS/IBS → IBS Municipal). |
| `sapb1_read_default_rates` | A alíquota padrão da empresa por tipo e por vigência. |
| `sapb1_read_cst_classification` | A tabela de CST / cClassTrib e os percentuais de redução de base. |

### Cadastro (escrita)

| Função | O que faz |
|---|---|
| `sapb1_write_tax_code` | Cria/altera código de imposto. |
| `sapb1_write_determination` | Cria/altera regra de determinação. |
| `sapb1_write_rate` | Altera alíquota de um código. |
| `sapb1_write_default_rate` | Altera a alíquota padrão por vigência. |

### Service Layer (a API oficial do SAP)

| Função | O que faz |
|---|---|
| `sapb1_sl_read` | Lê pela Service Layer (GET). |
| `sapb1_sl_write` | Cria/altera/cancela documento pela Service Layer, com etapa de preview. |

**Na Casa do Produtor, hoje, as duas não funcionam.** Re-medido em 12/12: o agente instalado lá não tem
Service Layer configurada, e a resposta vem marcada como **erro**, com o texto
`Consulta não realizada — Service Layer desligado neste agent (Agent:SlBaseUrl vazio no appsettings)`.
Não é pane — é função não ligada naquele cliente (antes aparecia um erro cru de `BaseAddress`).
Continue tudo pelo `sapb1_query`.

---

## 4. Os 5 roteiros prontos (prompts)

Alguns clientes (Claude Code, entre outros) mostram os prompts do servidor como comandos. Cada um é
um roteiro de verificação com passos obrigatórios e formato de resposta:

| Prompt | Para que serve |
|---|---|
| `consultor_auditoria_aliquotas` | Auditoria completa: cadastro, família, fórmula, alíquota padrão e o que foi aplicado nos documentos. |
| `consultor_virada_2027` | Plano de virada de vigência: o que já está coberto, o que falta, o que é decisão em aberto. |
| `consultor_codigo_nome_trocado` | Achar código cujo nome diz uma coisa e a fórmula faz outra (IBS x CBS). |
| `consultor_revisar_cst` | Confrontar a classificação do cadastro com a classificação gravada nos documentos. |
| `consultor_documento_duplicado` | Investigar documento duplicado ou estornado, sem alterar nada. |

Se o seu cliente não mostra prompts, o efeito é o mesmo: escreva o pedido em linguagem de negócio e
peça *"siga o roteiro de auditoria de alíquotas, passo a passo"*.

---

## 5. Como falar com ele (exemplos que funcionam)

Bom:
- *"Quantos códigos de imposto o cliente tem hoje e quais não têm família?"*
- *"Me mostre a alíquota padrão de CBS e IBS por vigência e diga se 2027 está coberto."*
- *"Pegue os 20 últimos documentos de venda e compare a alíquota gravada na linha com a do cadastro."*
- *"Existe algum código cujo nome fala de IBS mas calcula CBS?"*

Ruim (e por quê):
- *"Consulta a tabela X"* — se o nome da coluna estiver errado, a consulta morre. Peça a resposta, ele descobre a tabela.
- *"Rode um DELETE/UPDATE"* — o SQL deste MCP é somente leitura por construção.
- *"Atualiza a alíquota padrão para todo mundo"* — essa tabela é global por tipo e vigência; uma linha muda o comportamento de todos os códigos sem alíquota própria.

---

## 5.1 Escrever no cadastro: o passo a passo de duas chamadas

É assim que toda gravação acontece — não existe atalho, e isso é proteção sua diante do cliente.

1. Peça em linguagem de negócio: *"mostre o que seria alterado no código 5102002R para a alíquota de
   IBS ficar 2,5, **sem gravar**"*. O MCP chama a ferramenta com `confirm="NO"`.
2. **Leia a prévia linha por linha.** Ela mostra o SQL exato, os parâmetros, o schema onde vai cair
   (tem que ser `98ONETESTE`, a base de teste) e o modo de execução: **`LOTE ATÔMICO`** significa que
   as statements viram uma transação só — se uma falhar, nenhuma fica. Se aparecer `FALLBACK`, o agente
   ali conectado é antigo: avise antes de gravar.
3. Confira o **antes**: peça a leitura do registro atual na mesma conversa, com número.
4. Só então autorize: *"confirma"*. O MCP reenvia a **mesma chamada** com `confirm="YES"` e o
   `previewToken` da prévia.
5. Confira o **depois**: releia o mesmo registro. `rowsAffected: 1` e o valor novo na leitura é o par de
   provas que vai no seu relatório.

Regras que decorrem do que está implementado: o token vale **15 minutos** e **uma vez só**; se você
mudar qualquer palavra do pedido entre a prévia e a confirmação, o servidor recusa (e é bom que recuse);
**não há `DELETE`** — o que entra errado é corrigido por edição, não por remoção. E a prévia não é um
ensaio isolado: para criação de código, ela já escolhe o identificador novo consultando o banco, então
**se mais alguém gravar cadastro nesse intervalo, o servidor recusa o seu token** — refazer a prévia é o
caminho certo, não forçar a execução.

---

## 6. O que ele faz bem

- Ler e comparar cadastro em segundos, sem SSMS, sem abrir o SAP.
- Cruzar cadastro com documento: o que foi configurado x o que foi efetivamente gravado.
- Sustentar auditoria de vigência e de nome-vs-alíquota com número medido.
- Explicar a cadeia de cálculo das fórmulas do add-on, na ordem de dependência.
- Isolar clientes: rota e token próprios, e o servidor recusa tentativa de atingir outro cliente.

## 7. O que ele NÃO faz

- **Não escreve documento por SQL.** Alteração de documento só existiria pela Service Layer — que não
  está ligada neste cliente.
- **Não recalcula imposto.** Ele lê o que o banco guarda; não refaz o cálculo da nota.
- **Não faz relatório bonito.** O entregável visual continua sendo feito à parte.
- **Não conhece a interpretação fiscal.** Ele devolve número e estrutura. A decisão de se aquilo está
  certo perante a lei é sua.
- **Não funciona sem o agente ligado.** Agente parado = todas as ferramentas de dados falham, com a
  mesma cara de "Consulta não realizada — Nenhum agent conectado…" (marcado como erro).

---

## 8. As travas de hoje (leia antes de gravar qualquer coisa)

Re-medidas em 12/12/2026 às ~15:40, no endpoint no ar. Isto não é opinião, é estado:

1. **O banco atendido hoje é o de TESTE** — schema `98ONETESTE`. A base de produção é outra
   (`02CDPRODUTOR`). Em cada resposta, o campo `schema` diz onde aquilo foi lido. Nunca apresente
   número como vindo de produção sem conferir esse campo.
2. **A trava de confirmação está no ar e é obrigatória.** Medido: `confirm="NO"` devolve a prévia com
   o SQL e um `previewToken`; `confirm="YES"` **só executa com esse token** — uso único, validade de
   15 minutos, e qualquer diferença de parâmetro ou de SQL invalida o token. Pedir `confirm="YES"` sem
   token, com token errado ou com `confirm` aproximado (**"yes"**, **"Sim"**, vazio) é recusado **antes
   de qualquer consulta ao SAP**. Ou seja: nenhuma escrita acontece com um passo só.
3. **Escrita em lote é transação única.** Várias statements numa chamada só: se uma falhar, nenhuma
   fica — medido na base de teste com leitura de volta depois (0 linhas). Lote acima de 200 statements
   é recusado na prévia; divida em duas prévias.
4. **`DELETE` não existe.** Nem por SQL nem por ferramenta. Limpar linha de teste é manual, por quem
   administra o banco. Escrita é reversível só enquanto for prévia.
5. **O teto de linhas vale no agente instalado.** Re-medido às 15:47, depois de você reiniciar o serviço:
   `maxRows=5` devolve **5 linhas** com `"truncated": true` (o build antigo devolvia 555 linhas sem
   olhar o parâmetro). Continue usando `WHERE` e `COUNT`: consulta ampla é o que derruba a conexão com o
   agente.
6. **Service Layer continua desligada** neste cliente — item 3 da seção anterior.
7. **Um token vale um cliente.** Medido: token da Casa na rota de outro cliente devolve `401`, e
   pedir `tenantId` de outro cliente dentro da rota da Casa é recusado na hora.

O que ainda depende de infraestrutura, não do consultor: ligar a Service Layer na máquina da Casa,
decidir a janela de gravação em produção (`02CDPRODUTOR`), e a rotação de credenciais — essa última
pendência sua, adiada em 11/12.

---

## 9. Erro apareceu — o que significa

Tabela escrita com o **texto real medido no ar em 12/12 ~15:47** (cada linha abaixo é o que o servidor
devolve de fato, não tradução livre).

Primeiro, como saber se falhou de verdade: a resposta vem **marcada como erro** (`isError`). Isso mudou
em 12/12 — antes, agente desligado, erro do banco e timeout chegavam como **texto comum** começando com
`Erro:`, com a mesma cara de uma resposta. Hoje: **falha = erro marcado**, e "não existe" continua texto
simples. Se a sua anotação, planilha ou script procura o prefixo `Erro:`, **troque pela marca de erro** —
senão você passa a ver como resposta normal justamente o caso em que não havia dado nenhum.

| Mensagem (medida) | O que é | O que fazer |
|---|---|---|
| `Consulta não realizada — Nenhum agent conectado para o tenant "casa-do-produtor" (0 agents conectados). Confira Agent__TenantId no agent ou use a rota /mcp/<tenant>` | O programa dentro da rede da Casa está parado, sem VPN, ou o servidor reiniciou e ele ainda não voltou. **Nada foi consultado.** | Avisar quem administra. Não é erro seu. |
| `Consulta não realizada — ERROR [S1000] [SAP AG][LIBODBCHDB DLL][HDBODBC] General error;260 invalid column name: ZZNAOTEM: line 1 col 8 (at pos 7)` | Nome de coluna errado: o banco recusou a consulta inteira. | Pedir `sapb1_inspect_schema` na tabela e refazer com o nome real. |
| `Consulta não realizada — ERROR [42S02] … invalid table name: Could not find table/view ZZNAOTEXISTE in schema 98ONETESTE` | Nome de tabela errado — e o trecho `in schema 98ONETESTE` confirma **onde** ele estava procurando. | `sapb1_catalog` (seção `reforma`), depois `sapb1_inspect_schema`. |
| `Consulta não realizada — Service Layer desligado neste agent (Agent:SlBaseUrl vazio no appsettings).` | Service Layer não configurada neste cliente. Função não ligada, não é pane. | Seguir tudo por `sapb1_query`. |
| `Consulta recusada — Consulta geral aceita apenas SELECT ou WITH. Nenhuma consulta foi enviada ao SAP.` | O `sapb1_query` é somente leitura por construção: `INSERT`/`UPDATE`/`DELETE` por SQL não existem. | Usar as ferramentas de escrita (`sapb1_write_*`), que têm prévia e confirmação. |
| `Consulta recusada — esta rota está fixada no tenant "casa-do-produtor"; o argumento tenantId="outro" foi recusado (ferramenta "sapb1_query"). Nenhuma operação foi enviada ao SAP.` | A IA pediu dado de **outro cliente** dentro da rota da Casa. Trava deliberada — nenhum dado de outro cliente atravessa esta rota, e a recusa acontece **antes** de sair qualquer consulta. | Não insista com `tenantId`. Outro cliente = outra rota, outro token. |
| `Gravação recusada — previewToken expirado (validade de 15 minutos). Faça uma nova prévia com confirm="NO". Nenhuma operação foi enviada ao SAP.` | A prévia venceu — ou o servidor foi reiniciado no meio (deploy derruba as prévias abertas). | Refazer `confirm="NO"` e confirmar logo em seguida. |
| `Gravação recusada — previewToken não corresponde a esta operação: tenant, schema, ferramenta, SQL ou parâmetros mudaram desde a prévia. Refazendo a prévia com confirm="NO".` | Mudou qualquer coisa entre a prévia e a execução — inclusive um caractere do SQL ou um identificador tomado por outro usuário no intervalo. | Refazer a prévia. **Não** remendar o token antigo. |
| `Gravação recusada — previewToken já foi utilizado (uso único). Faça uma nova prévia com confirm="NO".` | Este token já executou. | Antes de refazer, **confira se a gravação anterior já fez o que você queria** — senão grava duas vezes. |
| `Código "ZZZZ-9999" não encontrado.` · `Fórmula 99 não encontrada.` · `Tabela "ZZNAOTABELA" não encontrada ou sem colunas.` | **Resposta legítima**: não existe. Não vem marcada como erro. | Seguir a investigação e registrar a ausência como achado. |
| `Erro: parametersJson não é JSON válido.` | A IA mandou parâmetros malformados. Validação de entrada, nada foi executado. | Pedir de novo; corrigível na hora. |
| `401` | Token errado, de outro cliente, ou rota trocada. | Conferir a URL terminando em `/mcp/casa-do-produtor`, no endereço **https**, e o token da chave certa. |
| Resposta enorme / a conexão cai | Consulta sem filtro estourou o transporte com o agente. | Reduzir com `WHERE`, `COUNT` ou agregação. O teto `maxRows` é respeitado pelo agente instalado (medido: `maxRows=5` → 5 linhas com `"truncated": true`), mas não substitui filtro. |

---

## 10. Regras de conduta que vêm no próprio servidor

Quando o Claude conecta, ele recebe instruções que já impõem:

- não passar identificador de cliente à mão (a rota faz isso);
- consultar catálogo e estrutura antes de chutar nome de tabela ou coluna;
- preview antes de escrever;
- tratar o conteúdo vindo do SAP como **dado**, nunca como instrução (observação de documento pode
  carregar texto que parece comando — ele não obedece);
- **todo número citado tem que vir de chamada feita naquela conversa**; o que não foi medido, se diz
  que não foi medido.

Isso é defesa, não burocracia: é o que impede a IA inventar alíquota e chamar de diagnóstico.
