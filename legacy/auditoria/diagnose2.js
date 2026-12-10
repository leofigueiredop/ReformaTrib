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
async function run(name, sql, limit = 60) {
  try { let r = await q(sql); if (Array.isArray(r)) r = r.slice(0, limit); out.push({ name, ok: true, rows: r }); }
  catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 160) }); }
}
(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));
  await run('tabelas_fiscais_todas', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (UPPER(TABLE_NAME) LIKE '%TAX%' OR UPPER(TABLE_NAME) LIKE '%NFE%' OR UPPER(TABLE_NAME) LIKE '%NFSE%' OR UPPER(TABLE_NAME) LIKE '%IBS%' OR UPPER(TABLE_NAME) LIKE '%CBS%' OR UPPER(TABLE_NAME) LIKE '%OVT%') ORDER BY TABLE_NAME`, 200);
  await run('ovtm_em_qualquer_schema', `SELECT SCHEMA_NAME, TABLE_NAME FROM SYS.TABLES WHERE TABLE_NAME IN ('OVTM','OSTC','OSTW','OVTG') ORDER BY SCHEMA_NAME`, 50);
  await run('ocrd_cols_fiscais', `SELECT COLUMN_NAME, DATA_TYPE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OCRD' AND (UPPER(COLUMN_NAME) LIKE '%TAX%' OR UPPER(COLUMN_NAME) LIKE '%LIC%' OR UPPER(COLUMN_NAME) LIKE '%STATE%' OR UPPER(COLUMN_NAME) LIKE '%IDNUM%' OR UPPER(COLUMN_NAME) LIKE '%VAT%') ORDER BY POSITION`, 80);
  await run('ocrd_amostra', `SELECT TOP 5 "CardCode","CardName","CardType","TaxId0","LicTradNum","State","County","TaxCode" FROM "${S}"."OCRD"`, 5);
  await run('ocrd_preenchimento', `SELECT COUNT(*) AS total, SUM(CASE WHEN "TaxId0" IS NULL OR "TaxId0"='' THEN 1 ELSE 0 END) AS sem_cnpj, SUM(CASE WHEN "TaxCode" IS NULL OR "TaxCode"='' THEN 1 ELSE 0 END) AS sem_codimposto FROM "${S}"."OCRD"`, 5);
  await run('crd12_cols', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='CRD12' ORDER BY POSITION`, 60);
  await run('crd12_amostra', `SELECT TOP 5 * FROM "${S}"."CRD12"`, 5);
  await run('oitm_cols_fiscais', `SELECT COLUMN_NAME, DATA_TYPE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OITM' AND (UPPER(COLUMN_NAME) LIKE '%NCM%' OR UPPER(COLUMN_NAME) LIKE '%TAX%' OR UPPER(COLUMN_NAME) LIKE '%VAT%' OR UPPER(COLUMN_NAME) LIKE '%CST%') ORDER BY POSITION`, 60);
  await run('oitm_lacunas', `SELECT COUNT(*) AS total, SUM(CASE WHEN "NCMCode" IS NULL OR CAST("NCMCode" AS VARCHAR)='' THEN 1 ELSE 0 END) AS sem_ncm, SUM(CASE WHEN "VatGroupSa" IS NULL OR "VatGroupSa"='' THEN 1 ELSE 0 END) AS sem_grupo_venda, SUM(CASE WHEN "VatGroupPu" IS NULL OR "VatGroupPu"='' THEN 1 ELSE 0 END) AS sem_grupo_compra FROM "${S}"."OITM"`, 5);
  await run('cufd_cols', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='CUFD' ORDER BY POSITION`, 40);
  await run('b1_version', `SELECT TOP 5 * FROM "${S}"."OADM"`, 5);
  await run('versao_tabelas', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (TABLE_NAME LIKE 'OVER%' OR TABLE_NAME LIKE 'OVRN%' OR TABLE_NAME='CSLS' OR TABLE_NAME='OADP')`, 20);
  console.log(JSON.stringify(out, null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
