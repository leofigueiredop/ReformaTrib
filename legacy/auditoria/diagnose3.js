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
const clean = (rows) => (rows || []).map(r => Object.fromEntries(Object.entries(r).map(([k, v]) => [k, (v && v.type === 'Buffer') ? '<blob>' : v])));
(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));
  await run('onde_estao_taxid_state', `SELECT TABLE_NAME, COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND (COLUMN_NAME LIKE 'TaxId%' OR COLUMN_NAME IN ('State','County') OR UPPER(COLUMN_NAME) LIKE '%CCLASS%' OR UPPER(COLUMN_NAME) LIKE '%CLASSTRIB%') ORDER BY TABLE_NAME, COLUMN_NAME`, 120);
  await run('ostc_count', `SELECT COUNT(*) AS n FROM "${S}"."OSTC"`, 3);
  await run('ostc_amostra', `SELECT TOP 15 * FROM "${S}"."OSTC"`, 15);
  await run('ovtg_amostra', `SELECT TOP 10 * FROM "${S}"."OVTG"`, 10);
  await run('ovtp_amostra', `SELECT TOP 10 * FROM "${S}"."OVTP"`, 10);
  await run('codtribdia', `SELECT COUNT(*) AS n FROM "${S}"."TaxCodeCodigoTributacaoDia"`, 3);
  await run('codtribdia_amostra', `SELECT TOP 15 * FROM "${S}"."TaxCodeCodigoTributacaoDia"`, 15);
  await run('taxregime', `SELECT TOP 10 * FROM "${S}"."TaxRegime"`, 10);
  await run('taxregimenfe', `SELECT TOP 10 * FROM "${S}"."TaxRegimeNfe"`, 10);
  await run('crd1_cols', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='CRD1' ORDER BY POSITION`, 60);
  await run('crd1_lacunas', `SELECT COUNT(*) AS total, SUM(CASE WHEN "State" IS NULL OR "State"='' THEN 1 ELSE 0 END) AS sem_uf, SUM(CASE WHEN "TaxId0" IS NULL OR "TaxId0"='' THEN 1 ELSE 0 END) AS sem_cnpj FROM "${S}"."CRD1"`, 3);
  await run('ocrd_amostra2', `SELECT TOP 5 "CardCode","CardName","CardType","VatIDNum","LicTradNum","State1","State2","TaxCode","GroupCode" FROM "${S}"."OCRD"`, 5);
  await run('ocrd_lacunas2', `SELECT COUNT(*) AS total, SUM(CASE WHEN "VatIDNum" IS NULL OR "VatIDNum"='' THEN 1 ELSE 0 END) AS sem_vatid, SUM(CASE WHEN "LicTradNum" IS NULL OR "LicTradNum"='' THEN 1 ELSE 0 END) AS sem_lictrad, SUM(CASE WHEN "TaxCode" IS NULL OR "TaxCode"='' THEN 1 ELSE 0 END) AS sem_codimp FROM "${S}"."OCRD"`, 3);
  await run('oitm_lacunas2', `SELECT COUNT(*) AS total, SUM(CASE WHEN "NCMCode" IS NULL OR "NCMCode"=0 THEN 1 ELSE 0 END) AS sem_ncm, SUM(CASE WHEN "VatGourpSa" IS NULL OR "VatGourpSa"='' THEN 1 ELSE 0 END) AS sem_grupo_venda, SUM(CASE WHEN "VatGroupPu" IS NULL OR "VatGroupPu"='' THEN 1 ELSE 0 END) AS sem_grupo_compra FROM "${S}"."OITM"`, 3);
  await run('cufd_reforma', `SELECT "TableID","AliasID","Descr" FROM "${S}"."CUFD" WHERE UPPER("AliasID") LIKE '%IBS%' OR UPPER("AliasID") LIKE '%CBS%' OR UPPER("Descr") LIKE '%IBS%' OR UPPER("Descr") LIKE '%CBS%' OR UPPER("Descr") LIKE '%REFORMA%' OR UPPER("AliasID") LIKE '%CLASSTRIB%'`, 60);
  await run('inv1_cols_reforma', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='INV1' AND (UPPER(COLUMN_NAME) LIKE '%IBS%' OR UPPER(COLUMN_NAME) LIKE '%CBS%' OR UPPER(COLUMN_NAME) LIKE '%CST%' OR UPPER(COLUMN_NAME) LIKE '%CLASSTRIB%')`, 40);
  await run('oinv_cols_reforma', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OINV' AND (UPPER(COLUMN_NAME) LIKE '%IBS%' OR UPPER(COLUMN_NAME) LIKE '%CBS%' OR UPPER(COLUMN_NAME) LIKE '%CST%' OR UPPER(COLUMN_NAME) LIKE '%NF%')`, 40);
  await run('oadp', `SELECT TOP 3 * FROM "${S}"."OADP"`, 3);
  console.log(JSON.stringify(out.map(r => r.ok ? { ...r, rows: clean(r.rows) } : r), null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
