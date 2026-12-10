const fs = require('fs');
const hdb = require('hdb');

const env = {};
for (const line of fs.readFileSync(__dirname + '/.env', 'utf8').split('\n')) {
  const m = line.match(/^([A-Z_]+)=(.*)$/);
  if (m) env[m[1]] = m[2].trim();
}
const S = env.HANA_SCHEMA;
const client = hdb.createClient({
  host: env.HANA_HOST, port: +env.HANA_PORT,
  user: env.HANA_USER, password: env.HANA_PASSWORD,
});

const q = (sql) => new Promise((res, rej) => client.exec(sql, (e, r) => (e ? rej(e) : res(r))));
const cols = async (t) => {
  try {
    return (await q(`SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='${t}' ORDER BY POSITION`)).map(r => r.COLUMN_NAME);
  } catch (e) { return []; }
};
const out = [];
async function run(name, sql, limit = 40) {
  try {
    let r = await q(sql);
    if (Array.isArray(r)) r = r.slice(0, limit);
    out.push({ name, ok: true, rows: r });
  } catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 200) }); }
}
const has = (c, f) => c.includes(f);
const pick = (c, list) => list.filter(f => c.includes(f));

(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));
  console.error('conectado a ' + env.HANA_HOST + ':' + env.HANA_PORT + ' schema ' + S);

  await run('hana_version', 'SELECT * FROM SYS.M_DATABASE', 5);

  await run('tabelas_fiscais_reforma', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (UPPER(TABLE_NAME) LIKE '%TAX%' OR UPPER(TABLE_NAME) LIKE '%VAT%' OR UPPER(TABLE_NAME) LIKE '%WHT%' OR UPPER(TABLE_NAME) LIKE '%NFE%' OR UPPER(TABLE_NAME) LIKE '%NFSE%' OR UPPER(TABLE_NAME) LIKE '%IBS%' OR UPPER(TABLE_NAME) LIKE '%CBS%' OR UPPER(TABLE_NAME) LIKE '%REFORM%' OR UPPER(TABLE_NAME) LIKE '%CLASSTRIB%') ORDER BY TABLE_NAME`, 300);

  const ocrd = await cols('OCRD');
  const oitm = await cols('OITM');
  const ovtm = await cols('OVTM');
  const inv1 = await cols('INV1');
  console.error('cols OCRD=' + ocrd.length + ' OITM=' + oitm.length + ' OVTM=' + ovtm.length + ' INV1=' + inv1.length);

  const bpF = pick(ocrd, ['CardCode', 'CardName', 'CardType', 'TaxId0', 'LicTradNum', 'State', 'County', 'TaxCode', 'Active', 'GroupCode']);
  const bpU = ocrd.filter(c => c.startsWith('U_'));
  if (bpF.length) {
    const miss = [];
    if (has(ocrd, 'LicTradNum')) miss.push(`SUM(CASE WHEN "LicTradNum" IS NULL OR "LicTradNum"='' THEN 1 ELSE 0 END) AS sem_ie`);
    if (has(ocrd, 'TaxId0')) miss.push(`SUM(CASE WHEN "TaxId0" IS NULL OR "TaxId0"='' THEN 1 ELSE 0 END) AS sem_cnpj`);
    if (has(ocrd, 'State')) miss.push(`SUM(CASE WHEN "State" IS NULL OR "State"='' THEN 1 ELSE 0 END) AS sem_uf`);
    if (has(ocrd, 'TaxCode')) miss.push(`SUM(CASE WHEN "TaxCode" IS NULL OR "TaxCode"='' THEN 1 ELSE 0 END) AS sem_cod_imposto`);
    await run('parceiros_lacunas', `SELECT COUNT(*) AS total, ${miss.join(', ')} FROM "${S}"."OCRD"`, 5);
    await run('parceiros_ufs', `SELECT ${has(ocrd,'State')?'"State"':'NULL'} AS UF, COUNT(*) AS n FROM "${S}"."OCRD" GROUP BY ${has(ocrd,'State')?'"State"':'NULL'} ORDER BY n DESC`, 30);
    if (bpU.length) await run('parceiros_udfs', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OCRD' AND COLUMN_NAME LIKE 'U\\_%' ORDER BY COLUMN_NAME`, 100);
  }

  const itF = pick(oitm, ['ItemCode', 'ItemName', 'NCMCode', 'TaxCode', 'VatGroupSa', 'VatGroupPu', 'InvnItem', 'SellItem']);
  if (itF.length) {
    const miss = [];
    if (has(oitm, 'NCMCode')) miss.push(`SUM(CASE WHEN "NCMCode" IS NULL OR "NCMCode"='' THEN 1 ELSE 0 END) AS sem_ncm`);
    if (has(oitm, 'VatGroupSa')) miss.push(`SUM(CASE WHEN "VatGroupSa" IS NULL OR "VatGroupSa"='' THEN 1 ELSE 0 END) AS sem_grupo_venda`);
    await run('itens_lacunas', `SELECT COUNT(*) AS total, ${miss.join(', ')} FROM "${S}"."OITM"`, 5);
    const itU = oitm.filter(c => c.startsWith('U_'));
    if (itU.length) await run('itens_udfs', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OITM' AND COLUMN_NAME LIKE 'U\\_%' ORDER BY COLUMN_NAME`, 100);
  }

  if (ovtm.length) await run('codigos_imposto', `SELECT * FROM "${S}"."OVTM" ORDER BY "Code"`, 300);

  await run('notas_2026', `SELECT COUNT(*) AS n, MIN("DocDate") AS primeira, MAX("DocDate") AS ultima FROM "${S}"."OINV" WHERE "DocDate" >= '2026-01-01'`, 5);
  if (inv1.length && has(inv1, 'TaxCode')) {
    await run('codigos_usados_2026', `SELECT i."TaxCode", COUNT(*) AS linhas, SUM(i."LineTotal") AS valor FROM "${S}"."INV1" i JOIN "${S}"."OINV" d ON i."DocEntry"=d."DocEntry" WHERE d."DocDate" >= '2026-01-01' GROUP BY i."TaxCode" ORDER BY linhas DESC`, 100);
  }

  await run('udfs_reforma', `SELECT "TableID", "AliasName", "Name" FROM "${S}"."CUFD" WHERE UPPER("AliasName") LIKE '%IBS%' OR UPPER("AliasName") LIKE '%CBS%' OR UPPER("AliasName") LIKE '%REFORM%' OR UPPER("AliasName") LIKE '%CLASSTRIB%' OR UPPER("Name") LIKE '%IBS%' OR UPPER("Name") LIKE '%CBS%'`, 100);
  await run('udfs_total', `SELECT COUNT(*) AS n FROM "${S}"."CUFD"`, 5);

  console.log(JSON.stringify(out, null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
