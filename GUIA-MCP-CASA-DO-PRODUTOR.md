# Conectar e usar o MCP da Casa do Produtor no Claude

Guia para consultor. Sem jargão de programação.
Estado medido em 12/12/2026, contra o endpoint no ar.

---

## 1. O que é isso

É uma ponte entre o Claude e o banco SAP Business One da Casa do Produtor.

Você conversa em linguagem de negócio — "os códigos de IBS estão certos?", "qual alíquota padrão
vale em 2027?" — e o MCP transforma isso em consulta no banco e devolve o resultado.

O que você precisa entender de entrada:

- O MCP **não é o Córtex** e não é uma tela. Ele não mostra relatório nem gráfico. Ele responde à IA.
- Quem faz a consulta não é o Claude: é um pequeno programa (o "agente") rodando dentro da rede da
  Casa do Produtor. Se esse programa estiver desligado, nenhuma consulta funciona — e a mensagem de
  erro é sempre do tipo "nenhum agent conectado".
- O MCP enxerga o **cadastro** da Reforma Tributária e os **documentos** gravados no banco. Ele não
  reprocessa cálculo, não simula nota e não substitui a opinião do consultor.

---

## 2. Conectar no Claude

### Claude Desktop / Claude.ai (arquivo de configuração)

Adicione este bloco na configuração de MCP do Claude:

```json
{
  "mcpServers": {
    "rnv-sapb1-casa-do-produtor": {
      "type": "http",
      "url": "http://hqdrc49m9ee85psebn5wpdjw.212.28.181.231.sslip.io/mcp/casa-do-produtor",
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
  http://hqdrc49m9ee85psebn5wpdjw.212.28.181.231.sslip.io/mcp/casa-do-produtor
```

### Depois de conectar

Confirme em uma conversa: *"liste as tools do servidor rnv-sapb1-casa-do-produtor"*.
Tem que aparecer **14 tools**. Se aparecer zero, a configuração não carregou — reinicie o Claude.

### As duas coisas que mais quebram a conexão

1. **Use a URL com `/mcp/casa-do-produtor` no final.** A URL sem essa parte é a rota genérica: ela
   funciona, mas não trava o cliente. Com a rota do nome, o servidor amarra cada chamada à Casa do
   Produtor e recusa pedido que aponte para outro cliente. Um token só vale para um cliente.
2. **A URL é `http`, não `https`.** É o estado atual do serviço no ar. Na prática isso quer dizer que
   o token viaja sem criptografia entre o seu computador e o servidor. Por enquanto é aceitável
   porque o serviço está atrás de rota e token próprios; não use essa configuração em rede pública
   nem distribua o bloco pronto para fora da equipe.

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

**Na Casa do Produtor, hoje, as duas não funcionam.** Medido em 12/12: o agente instalado lá não tem
Service Layer configurada, e a resposta é um erro de `BaseAddress`. Não é pane — é função não ligada
naquele cliente. Continue tudo pelo `sapb1_query`.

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
  mesma cara de "nenhum agent conectado".

---

## 8. As travas de hoje (leia antes de gravar qualquer coisa)

Medidas em 12/12/2026. Isto não é opinião, é estado:

1. **O banco atendido hoje é o de TESTE** — schema `98ONETESTE`. A base de produção é outra
   (`02CDPRODUTOR`). Em cada resposta, o campo `schema` diz onde aquilo foi lido. Nunca apresente
   número como vindo de produção sem conferir esse campo.
2. **A trava de confirmação real das escritas ainda não está no ar.** O código com o mecanismo de
   preview/token existe no repositório (commit de 12/12 12:19), mas o serviço em execução é anterior
   a ele — deduzido do tempo de atividade do processo (~14,6 h, iniciado na noite de 11/12).
   Consequência prática: hoje uma escrita pode executar sem a etapa de confirmação. **Regra para a
   equipe: nenhuma escrita neste cliente sem alguém acompanhando a chamada e conferindo o antes/depois.**
3. **O limite de linhas está decorativo.** O agente instalado é o build antigo e ignora o parâmetro de
   teto: medido com `maxRows=10` retornando 555 linhas. Ou seja: coloque `WHERE` e `COUNT` nas
   consultas. Consulta ampla demais não é bloqueada — é ela que derruba a conexão com o agente.
4. **Service Layer não configurada** neste cliente (item 3 da seção anterior).

Resolver 2, 3 e 4 depende de: republicar/deployar o build atual e reinstalar o agente na máquina da
Casa do Produtor com Service Layer apontando para o servidor deles. Isso é tarefa de infraestrutura,
com seu aval, não do consultor.

---

## 9. Erro apareceu — o que significa

| Mensagem | O que é | O que fazer |
|---|---|---|
| `nenhum agent conectado` | O programa dentro da rede do cliente está desligado ou sem VPN. | Avisar quem administra; não é erro seu. |
| `invalid column name: XXX` | Nome de coluna errado. É resposta normal, não pane. | Pedir `sapb1_inspect_schema` na tabela e refazer. |
| `consulta recusada — aceita apenas SELECT ou WITH` | O guard bloqueou escrita por SQL. | Correto: seguir por leitura ou pela Service Layer. |
| `BaseAddress must be set` | Service Layer não configurada neste cliente. | Usar `sapb1_query`. |
| Resposta enorme / conexão cai | Consulta sem filtro estourou o transporte. | Reduzir com `WHERE`, `COUNT` ou agregação. |
| `401` no token | Token errado, de outro cliente, ou rota trocada. | Conferir URL com `/mcp/casa-do-produtor` e o token da chave certa. |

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
