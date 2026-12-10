// Auditoria 2 — o que e TAX1/OTAX de verdade, onde mora o cadastro de imposto, e os numeros citados. SOMENTE LEITURA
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
async function run(name, sql, limit = 40) {
  try { let r = await q(sql); if (Array.isArray(r)) r = r.slice(0, limit); out.push({ name, ok: true, rows: r }); }
  catch (e) { out.push({ name, ok: false, err: String(e.message).slice(0, 200) }); }
}
const clean = (rows) => (rows || []).map(r => Object.fromEntries(Object.entries(r).map(([k, v]) => [k, (v && v.type === 'Buffer') ? '<blob>' : v])));

(async () => {
  await new Promise((res, rej) => client.connect((e) => (e ? rej(e) : res())));

  // 1) TAX1 eh snapshot de documento? (elo OTAX -> objeto de origem)
  await run('otax_srcobjtype', `SELECT "SrcObjType", COUNT(*) AS n FROM "${S}"."OTAX" GROUP BY "SrcObjType" ORDER BY n DESC`, 20);
  await run('otax_amostra', `SELECT TOP 5 * FROM "${S}"."OTAX"`, 5);
  await run('tax1_srcarrtype', `SELECT "SrcArrType", COUNT(*) AS n FROM "${S}"."TAX1" GROUP BY "SrcArrType" ORDER BY n DESC`, 10);
  await run('tax1_count', `SELECT COUNT(*) AS linhas FROM "${S}"."TAX1"`, 2);
  await run('tax1_valuedate', `SELECT COUNT(*) AS linhas, SUM(CASE WHEN "ValueDate" IS NULL THEN 1 ELSE 0 END) AS valuedate_null FROM "${S}"."TAX1"`, 2);
  await run('tax1_cols_cclas', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='TAX1' AND UPPER(COLUMN_NAME) LIKE '%CCLAS%'`, 10);

  // 2) Onde mora o cClassTrib de cadastro vs. de linha (varredura completa, sem truncar)
  await run('todas_cols_cclas', `SELECT TABLE_NAME, COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND (UPPER(COLUMN_NAME) LIKE '%CCLAS%' OR UPPER("COLUMN_NAME") LIKE '%CLASSTRIB%') ORDER BY TABLE_NAME`, 80);

  // 3) Quais tabelas tem TaxCode e qual o tamanho de cada (master = poucas linhas; documento = milhoes)
  await run('tabelas_com_taxcode', `SELECT TABLE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND COLUMN_NAME='TaxCode' GROUP BY TABLE_NAME ORDER BY TABLE_NAME`, 60);

  // 4) OSTC: confirmacao de que NAO ha vigencia (colunas) + EfctDate/CheckDate populados?
  await run('ostc_vigencia', `SELECT COUNT(*) AS total, SUM(CASE WHEN "EfctDate" IS NULL THEN 1 ELSE 0 END) AS efctdate_null, SUM(CASE WHEN "CheckDate" IS NULL THEN 1 ELSE 0 END) AS checkdate_null, MIN("EfctDate") AS efct_min, MAX("EfctDate") AS efct_max FROM "${S}"."OSTC"`, 3);
  await run('ostc_rate_zero', `SELECT COUNT(*) AS total, SUM(CASE WHEN "Rate"=0 OR "Rate" IS NULL THEN 1 ELSE 0 END) AS rate_zero FROM "${S}"."OSTC"`, 3);

  // 5) Numeros citados no relatorio, medidos agora
  await run('codigos_vendas_2anos', `SELECT COUNT(DISTINCT i."TaxCode") AS codigos, COUNT(*) AS linhas FROM "${S}"."INV1" i JOIN "${S}"."OINV" d ON d."DocEntry"=i."DocEntry" WHERE d."DocDate" >= '2025-01-01'`, 3);
  await run('codigos_devolucao', `SELECT COUNT(DISTINCT i."TaxCode") AS codigos, COUNT(*) AS linhas FROM "${S}"."P19" i JOIN "${S}"."ORIN" d ON d."DocEntry"=i."DocEntry" WHERE d."DocDate" >= '2025-01-01'`, 3);
  await run('cclas_por_codigo_tax1', `SELECT COUNT(DISTINCT "TaxCode") AS codigos_com_cclas FROM "${S}"."TAX1" WHERE "U_TX_cclas" IS NOT NULL AND "U_TX_cclas"<>''`, 3);
  await run('pedidos_abertos_det', `SELECT COUNT(*) AS abertos, MIN("DocDate") AS mais_antigo, MAX("DocDate") AS mais_novo FROM "${S}"."ORDR" WHERE "DocStatus"='O'`, 3);
  await run('pedidos_abertos_2026', `SELECT COUNT(*) AS abertos_2026 FROM "${S}"."ORDR" WHERE "DocStatus"='O' AND "DocDate" >= '2026-01-01'`, 3);

  // 6) Mapeamento de ObjType (para interpretar INV6.ObjType=13)
  await run('objtype_map', `SELECT 'OINV' T, "ObjType" FROM "${S}"."OINV" GROUP BY "ObjType" UNION ALL SELECT 'ORIN', "ObjType" FROM "${S}"."ORIN" GROUP BY "ObjType" UNION ALL SELECT 'ORDR', "ObjType" FROM "${S}"."ORDR" GROUP BY "ObjType" UNION ALL SELECT 'ODLN', "ObjType" FROM "${S}"."ODLN" GROUP BY "ObjType" UNION ALL SELECT 'OQUT', "ObjType" FROM "${S}"."OQUT" GROUP BY "ObjType"`, 12);

  // 7) Base de teste: 98ONETENTE tem as tabelas do add-on? (premissa "addon nao roda la")
  await run('teste_tabelas_addon', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='98ONETESTE' AND (TABLE_NAME IN ('AliquotaPadrao','AliquotaNcm','AliquotaItem','TaxCodeCodigoTributacaoDia','OSTC','TAX1','OTAX') OR TABLE_NAME LIKE 'U\\_%' OR TABLE_NAME LIKE '@%') ORDER BY TABLE_NAME`, 40);
  await run('teste_ostc_nov2026', `SELECT COUNT(*) AS codigos, MAX("UpdateDate") AS ultima_atualizacao FROM "98ONETESTE"."OSTC"`, 3);

  // 8) Determinacao por item: o que realmente guia o codigo de imposto num documento novo
  await run('oitm_vat_cols', `SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='OITM' AND (UPPER(COLUMN_NAME) LIKE '%VAT%' OR UPPER(COLUMN_NAME) LIKE '%TAX%' OR UPPER(COLUMN_NAME) LIKE '%CFOP%' OR UPPER(COLUMN_NAME) LIKE '%CST%' OR UPPER(COLUMN_NAME) LIKE '%IBS%' OR UPPER(COLUMN_NAME) LIKE '%CBS%') ORDER BY COLUMN_NAME`, 60);
  await run('oitm_vatgroup_dist', `SELECT COUNT(*) AS itens, COUNT(DISTINCT "VatGourpSa") AS grupos_venda, SUM(CASE WHEN "VatGourpSa" IS NULL OR "VatGourpSa"='' THEN 1 ELSE 0 END) AS sem_grupo FROM "${S}"."OITM"`, 3);
  await run('ovtp_ovtg', `SELECT 'OVTP' T, COUNT(*) AS n FROM "${S}"."OVTP" UNION ALL SELECT 'OVTG', COUNT(*) FROM "${S}"."OVTG"`, 4);
  await run('ovtp_amostra', `SELECT TOP 5 * FROM "${S}"."OVTP"`, 5);
  await run('aliquota_item_nula', `SELECT 'Ncm' T, COUNT(*) AS n FROM "${S}"."AliquotaNcm" UNION ALL SELECT 'Item', COUNT(*) FROM "${S}"."AliquotaItem" UNION ALL SELECT 'Nbs', COUNT(*) FROM "${S}"."AliquotaNbs"`, 4);

  console.log(JSON.stringify(out.map(r => r.ok ? { ...r, rows: clean(r.rows) } : r), null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
