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
async function run(name, sql, limit = 12) {
  try { let r = await q(sql); if (Array.isArray(r)) r = r.slice(0, limit); out.push({ name, ok: true, rows: r }); }
  catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 160) }); }
}
(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));
  await run('aliq_counts', `SELECT 'Padrao' T, COUNT(*) N FROM "${S}"."AliquotaPadrao" UNION ALL SELECT 'Ncm', COUNT(*) FROM "${S}"."AliquotaNcm" UNION ALL SELECT 'Item', COUNT(*) FROM "${S}"."AliquotaItem" UNION ALL SELECT 'Nbs', COUNT(*) FROM "${S}"."AliquotaNbs"`, 6);
  await run('aliq_padrao_amostra', `SELECT TOP 6 * FROM "${S}"."AliquotaPadrao"`, 6);
  await run('aliq_ncm_amostra', `SELECT TOP 6 * FROM "${S}"."AliquotaNcm"`, 6);
  await run('crd7_ie', `SELECT COUNT(*) AS total, SUM(CASE WHEN "TaxId1" IS NULL OR "TaxId1"='' THEN 1 ELSE 0 END) AS sem_ie, SUM(CASE WHEN ("TaxId0" IS NOT NULL AND "TaxId0"<>'') AND ("TaxId1" IS NULL OR "TaxId1"='') THEN 1 ELSE 0 END) AS com_cnpj_sem_ie FROM "${S}"."CRD7"`, 3);
  await run('ocrd_vatid', `SELECT COUNT(*) AS total, SUM(CASE WHEN "VatIDNum" IS NULL OR "VatIDNum"='' THEN 1 ELSE 0 END) AS sem_vatid, SUM(CASE WHEN "CardType"='S' THEN 1 ELSE 0 END) AS clientes, SUM(CASE WHEN "CardType"='V' THEN 1 ELSE 0 END) AS fornecedores FROM "${S}"."OCRD"`, 3);
  await run('crd7_amostra', `SELECT TOP 5 "CardCode","Address","TaxId0","TaxId1","CNAEId","AddrType" FROM "${S}"."CRD7" WHERE "TaxId0" IS NOT NULL AND "TaxId0"<>''`, 5);
  console.log(JSON.stringify(out, null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
