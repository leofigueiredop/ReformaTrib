// Auditoria das premissas da sugestao "editar vs criar codigo novo" — SOMENTE LEITURA
const fs = require('fs');
const hdb = require('hdb');
const env = {};
for (const l of fs.readFileSync(__dirname + '/.env', 'utf8').split('\n')) {
  const m = l.match(/^([A-Z_]+)=(.*)$/); if (m) env[m[1]] = m[2].trim();
}
const S = env.HANA_SCHEMA;
const client = hdb.createClient({ host: env.HANA_HOST, port: +env.HANA_PORT, user: env.HANA_USER, password: env.HANA_PASSWORD });
const q = (sql) => new Promise((res, rej) => client.exec(sql, (e, r) => (e ? rej(e) : res(r))));
const out = [];
async function run(name, sql, limit = 30) {
  try { let r = await q(sql); if (Array.isArray(r)) r = r.slice(0, limit); out.push({ name, ok: true, rows: r }); }
  catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 200) }); }
}
const clean = (rows) => (rows || []).map(r => Object.fromEntries(Object.entries(r).map(([k, v]) => [k, (v && v.type === 'Buffer') ? '<blob>' : v])));

(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));

  // 0) Schemas disponiveis (a base de teste e um schema neste mesmo tenant?)
  await run('schemas', `SELECT SCHEMA_NAME FROM SYS.SCHEMAS WHERE SCHEMA_NAME NOT IN ('SYS','SYSTEM','_SYS_BIC','_SYS_BI','PUBLIC','SAP_XSA','SAP_XS_APPLICATIONUSER') ORDER BY SCHEMA_NAME`, 60);

  // 1) Onde esta a aliquota: colunas de OSTC / TAX1 / OTAX / OVTB / OVTG / OVTP
  await run('cols_ostc', `SELECT COLUMN_NAME, DATA_TYPE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OSTC' ORDER BY POSITION`, 80);
  await run('cols_tax1', `SELECT COLUMN_NAME, DATA_TYPE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='TAX1' ORDER BY POSITION`, 60);
  await run('cols_otax', `SELECT COLUMN_NAME, DATA_TYPE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OTAX' ORDER BY POSITION`, 40);
  await run('tabelas_de_imposto', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (TABLE_NAME LIKE 'TAX%' OR TABLE_NAME IN ('OSTC','OTAX','OVTB','OVTG','OVTP','OVAT','OSAL')) ORDER BY TABLE_NAME`, 40);

  // 2) TAX1 eh por codigo OU por codigo x item? (premissa de custo do "editar")
  await run('tax1_amostra', `SELECT TOP 8 * FROM "${S}"."TAX1"`, 8);
  await run('tax1_linhas_por_codigo', `SELECT COUNT(*) AS linhas, COUNT(DISTINCT "TaxCode") AS codigos, COUNT(DISTINCT "ItemCode") AS itens FROM "${S}"."TAX1"`, 3);
  await run('tax1_top_codigos', `SELECT "TaxCode", COUNT(*) AS linhas, COUNT(DISTINCT "ItemCode") AS itens FROM "${S}"."TAX1" GROUP BY "TaxCode" ORDER BY linhas DESC`, 10);
  await run('tax1_sem_item', `SELECT COUNT(*) AS linhas_sem_item FROM "${S}"."TAX1" WHERE "ItemCode" IS NULL OR "ItemCode"=''`, 3);

  // 3) A aliquota historica esta gravada no documento? (tabela de linhas de imposto do documento)
  await run('tabelas_com_taxcode_e_rate', `SELECT TABLE_NAME, LISTAGG(COLUMN_NAME, ', ') COLS FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME IN ('INV4','INV5','P19','PCH4','DLN4','POR4','INV6','OVAT','OVTM') GROUP BY TABLE_NAME ORDER BY TABLE_NAME`, 30);
  await run('inv_all_tables', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (TABLE_NAME LIKE 'INV%' OR TABLE_NAME LIKE 'P1%' OR TABLE_NAME LIKE 'PCH%') ORDER BY TABLE_NAME`, 40);

  // 4) Como as DEVOLUCOES (ORIN) sao criadas — premissa do "recalcula errado"
  await run('orin_total', `SELECT COUNT(*) AS orin_2025_plus FROM "${S}"."ORIN" WHERE "DocDate" >= '2025-01-01'`, 3);
  await run('orin_base_tipo', `SELECT V."ObjType" AS base_objtype, COUNT(DISTINCT V."DocEntry") AS orin, COUNT(*) AS linhas FROM "${S}"."ORIN" H JOIN "${S}"."INV6" V ON V."DocEntry"=H."DocEntry" WHERE H."DocDate" >= '2025-01-01' GROUP BY V."ObjType" ORDER BY orin DESC`, 20);
  await run('orin_sem_base', `SELECT COUNT(*) AS orin_sem_base FROM "${S}"."ORIN" H WHERE H."DocDate" >= '2025-01-01' AND NOT EXISTS (SELECT 1 FROM "${S}"."INV6" V WHERE V."DocEntry"=H."DocEntry")`, 3);
  await run('inv6_objtype_label', `SELECT 'OINV' T, COUNT(*) N FROM "${S}"."OINV" UNION ALL SELECT 'ORIN', COUNT(*) FROM "${S}"."ORIN" UNION ALL SELECT 'ORDR', COUNT(*) FROM "${S}"."ORDR" UNION ALL SELECT 'ODLN', COUNT(*) FROM "${S}"."ODLN" UNION ALL SELECT 'OSHP', COUNT(*) FROM "${S}"."OSHP"`, 8);

  // 5) Pedidos abertos e pedidos que viram nota depois de virar o ano (risco real de recalc)
  await run('pedidos_abertos', `SELECT COUNT(*) AS abertos FROM "${S}"."ORDR" WHERE "DocStatus"='O'`, 3);
  await run('pedidos_abertos_com_data_futura', `SELECT COUNT(*) AS abertos, MIN("DocDate") AS mais_antigo, MAX("DocDeliveryDate") AS entrega_max FROM "${S}"."ORDR" WHERE "DocStatus"='O'`, 3);
  await run('entregas_abertas', `SELECT COUNT(*) AS entregas_abertas FROM "${S}"."ODLN" WHERE "DocStatus"='O'`, 3);

  // 6) Cadastro do add-on: aliquotas com vigencia e a chave usada (codigo de imposto?)
  await run('cols_aliquotapadrao', `SELECT COLUMN_NAME, DATA_TYPE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='AliquotaPadrao' ORDER BY POSITION`, 60);
  await run('aliquotapadrao_amostra', `SELECT TOP 6 * FROM "${S}"."AliquotaPadrao"`, 6);
  await run('aliquotapadrao_vigencia', `SELECT COUNT(*) AS linhas, MIN("DataInicial") AS di_min, MAX("DataFinal") AS df_max, COUNT(DISTINCT "TaxCode") AS codigos FROM "${S}"."AliquotaPadrao"`, 3);

  // 7) Escala do remapeamento (opcao B) e dos itens/parceiros por codigo
  await run('oitm_taxcode_dist', `SELECT COUNT(*) AS itens, COUNT(DISTINCT "TaxCode") AS codigos_distintos, SUM(CASE WHEN "TaxCode" IS NULL OR "TaxCode"='' THEN 1 ELSE 0 END) AS sem_cod FROM "${S}"."OITM"`, 3);
  await run('crd1_taxcode_dist', `SELECT COUNT(*) AS enderecos, COUNT(DISTINCT "TaxCode") AS codigos_distintos FROM "${S}"."CRD1"`, 3);

  // 8) Codigo invalidado (ValidForAR=N) — quantos ja existem hoje e como o sistema usa
  await run('ostc_validfor', `SELECT "ValidForAR", "ValidForAP", COUNT(*) AS n FROM "${S}"."OSTC" GROUP BY "ValidForAR","ValidForAP" ORDER BY n DESC`, 10);
  await run('cufd_ostc_flags', `SELECT "TableID","FieldID","AliasID","Descr" FROM "${S}"."CUFD" WHERE "TableID" IN ('@OSTC','OSTC','@TAX1','TAX1','AliquotaPadrao') ORDER BY "TableID","FieldID"`, 60);

  console.log(JSON.stringify(out.map(r => r.ok ? { ...r, rows: clean(r.rows) } : r), null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
