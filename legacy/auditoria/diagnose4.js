const fs = require('fs');
const hdb = require('hdb');
const env = {};
for (const line of fs.readFileSync(__dirname + '/.env', 'utf8').split('\n')) {
  const m = line.match(/^([A-Z_]+)=(.*)$/); if (m) env[m[1]] = m[2].trim();
}
const S = env.HANA_SCHEMA;
const client = hdb.createClient({ host: env.HANA_HOST, port: +env.HANA_PORT, user: env.HANA_USER, password: env.HANA_PASSWORD });
const q = (sql) => new Promise((res, rej) => client.exec(sql, (e, r) => (e ? rej(e) : res(r))));
const out = [];
async function run(name, sql, limit = 30) {
  try { let r = await q(sql); if (Array.isArray(r)) r = r.slice(0, limit); out.push({ name, ok: true, rows: r }); }
  catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 160) }); }
}
(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));
  await run('ostc_reforma', `SELECT COUNT(*) AS total, SUM(CASE WHEN UPPER("Name") LIKE '%IBS%' OR UPPER("Name") LIKE '%CBS%' THEN 1 ELSE 0 END) AS com_ibscbs, SUM(CASE WHEN "UpdateDate" >= '2025-07-01' THEN 1 ELSE 0 END) AS tocados_apos_jul25 FROM "${S}"."OSTC"`, 3);
  await run('ostc_cfops', `SELECT COUNT(DISTINCT "CfopOut") AS cfops_saida, COUNT(DISTINCT "CfopIn") AS cfops_entrada FROM "${S}"."OSTC"`, 3);
  await run('cols_ibscbs_tabelas', `SELECT TABLE_NAME, COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND (UPPER(COLUMN_NAME) LIKE '%IBS%' OR UPPER(COLUMN_NAME) LIKE '%CBS%') ORDER BY TABLE_NAME, COLUMN_NAME`, 80);
  await run('crd7_cols', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='CRD7' ORDER BY POSITION`, 40);
  await run('crd7_lacunas', `SELECT COUNT(*) AS total, SUM(CASE WHEN "TaxId0" IS NULL OR "TaxId0"='' THEN 1 ELSE 0 END) AS sem_cnpj FROM "${S}"."CRD7"`, 3);
  await run('crd1_lacunas', `SELECT COUNT(*) AS total, SUM(CASE WHEN "State" IS NULL OR "State"='' THEN 1 ELSE 0 END) AS sem_uf, SUM(CASE WHEN "LicTradNum" IS NULL OR "LicTradNum"='' THEN 1 ELSE 0 END) AS sem_ie, SUM(CASE WHEN "TaxCode" IS NULL OR "TaxCode"='' THEN 1 ELSE 0 END) AS sem_codimp FROM "${S}"."CRD1"`, 3);
  await run('cclasstr_preenchido_2026', `SELECT COUNT(*) AS linhas_2026, SUM(CASE WHEN i."U_TX_cclasstr" IS NULL OR i."U_TX_cclasstr"='' THEN 1 ELSE 0 END) AS sem_cclasstr FROM "${S}"."INV1" i JOIN "${S}"."OINV" d ON i."DocEntry"=d."DocEntry" WHERE d."DocDate" >= '2026-01-01'`, 3);
  await run('cclasstr_valores', `SELECT i."U_TX_cclasstr" AS cclasstr, COUNT(*) AS n FROM "${S}"."INV1" i JOIN "${S}"."OINV" d ON i."DocEntry"=d."DocEntry" WHERE d."DocDate" >= '2026-08-01' GROUP BY i."U_TX_cclasstr" ORDER BY n DESC`, 30);
  await run('b1_version_cinf', `SELECT TOP 3 * FROM "${S}"."CINF"`, 3);
  await run('add-ons_tabelas_tx', `SELECT COUNT(*) AS n FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (TABLE_NAME LIKE 'TX\\_%' OR TABLE_NAME LIKE '@TX%')`, 3);
  await run('tabelas_tx_lista', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (TABLE_NAME LIKE 'TX\\_%' OR TABLE_NAME LIKE '@TX%') ORDER BY TABLE_NAME`, 60);
  console.log(JSON.stringify(out, null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
