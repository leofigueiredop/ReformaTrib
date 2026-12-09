// Auditoria 4 — TipoAliquota, onde mora a aliquota por codigo, e o que a base de teste permite. SOMENTE LEITURA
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
async function run(name, sql, limit = 200) {
  try { let r = await q(sql); if (Array.isArray(r)) r = r.slice(0, limit); out.push({ name, ok: true, rows: r }); }
  catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 200) }); }
}
const clean = (rows) => (rows || []).map(r => Object.fromEntries(Object.entries(r).map(([k, v]) => [k, (v && v.type === 'Buffer') ? '<blob>' : v])));

(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));

  // 1) O que e TipoAliquotaId (a AliquotaPadrao tem 5 linhas, uma por TipoAliquotaId)
  await run('tabelas_com_tipoaliquotaid', `SELECT TABLE_NAME, COUNT(*) AS cols FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND COLUMN_NAME='TipoAliquotaId' GROUP BY TABLE_NAME`, 20);
  await run('tabelas_tipo', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (LOWER(TABLE_NAME) LIKE '%tipo%' OR LOWER(TABLE_NAME) LIKE '%aliquota%') ORDER BY TABLE_NAME`, 40);

  // 2) Aliquotas por codigo de imposto existem em alguma tabela de cadastro?
  await run('tabelas_aliquota_por_codigo', `SELECT TABLE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND COLUMN_NAME='TaxCode' AND TABLE_NAME IN (SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND LOWER(TABLE_NAME) LIKE '%aliquota%')`, 20);

  // 3) Estourar TB de cadastro small do add-on: tabelas com colunas U_TX_% e pouquissimas linhas
  await run('tabelas_utx_cadastro', `SELECT T.TABLE_NAME, COUNT(DISTINCT C.COLUMN_NAME) AS cols_utx FROM SYS.TABLES T JOIN SYS.TABLE_COLUMNS C ON C.SCHEMA_NAME=T.SCHEMA_NAME AND C.TABLE_NAME=T.TABLE_NAME WHERE T.SCHEMA_NAME='${S}' AND UPPER(C.COLUMN_NAME) LIKE 'U_TX_%' GROUP BY T.TABLE_NAME ORDER BY T.TABLE_NAME`, 60);

  // 4) Base de teste: estrutura do add-on presente?
  await run('teste_tem_estrutura', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='98ONETESTE' AND TABLE_NAME IN ('AliquotaPadrao','AliquotaNcm','AliquotaItem','CodigoTributacaoDia','TaxCodeCodigoTributacaoDia','OSTC','TAX1','OTAX','INV1','OINV','RIN1','ORIN','CUFD') ORDER BY TABLE_NAME`, 20);
  await run('teste_cols_utx', `SELECT COUNT(DISTINCT TABLE_NAME || '.' || COLUMN_NAME) AS cols_utx FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='98ONETESTE' AND UPPER(COLUMN_NAME) LIKE 'U_TX_%'`, 3);
  await run('teste_cufd_utx', `SELECT COUNT(*) AS cufd_utx FROM "98ONETESTE"."CUFD" WHERE UPPER("AliasID") LIKE 'U_TX_%'`, 3);
  await run('teste_aliquotapadrao', `SELECT COUNT(*) AS n FROM "98ONETESTE"."AliquotaPadrao"`, 3);
  await run('teste_volumes', `SELECT 'OINV' T, COUNT(*) N FROM "98ONETESTE"."OINV" UNION ALL SELECT 'ORIN', COUNT(*) FROM "98ONETESTE"."ORIN" UNION ALL SELECT 'ORDR', COUNT(*) FROM "98ONETESTE"."ORDR"`, 5);
  await run('prod_aliquota_ncm_item', `SELECT 'AliquotaNcm' T, COUNT(*) N FROM "${S}"."AliquotaNcm" UNION ALL SELECT 'AliquotaItem', COUNT(*) FROM "${S}"."AliquotaItem" UNION ALL SELECT 'CodigoTributacaoDia', COUNT(*) FROM "${S}"."CodigoTributacaoDia"`, 5);

  // 5) CBS/IBS no documento: quantos codigos tem linha CBS001 e com que aliquota (prova que a aliquota vem da tabela global)
  await run('tax1_cbs_aliquotas', `SELECT "StaCode", "VatPercent", COUNT(DISTINCT "TaxCode") AS codigos, COUNT(*) AS linhas FROM "${S}"."TAX1" WHERE "StaCode" IN ('CBS001','IBSUF001','IBSMU001') GROUP BY "StaCode","VatPercent" ORDER BY "StaCode", linhas DESC`, 20);

  // 6) PIS/COFINS zerados? (linhas PI/CF com aliquota 0 em 2026 vs 2025) -> efeito do teste 2026
  await run('tax1_pis_cofins_2026', `SELECT t."StaCode", t."VatPercent", COUNT(*) AS linhas FROM "${S}"."TAX1" t JOIN "${S}"."OTAX" o ON o."AbsEntry"=t."AbsEntry" JOIN "${S}"."OINV" d ON d."ObjType"=o."SrcObjType" AND d."AbsEntry"=o."SrcObjAbs" WHERE d."DocDate" >= '2026-11-01' AND t."StaCode" LIKE 'PI%' GROUP BY t."StaCode", t."VatPercent" ORDER BY linhas DESC`, 15);

  console.log(JSON.stringify(out.map(r => r.ok ? { ...r, rows: clean(r.rows) } : r), null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
