// Auditoria 3 — onde mora o cadastro (determinacao) e os numeros que faltam. SOMENTE LEITURA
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

  // 1) Todas as tabelas com campo cClass* (sem truncar)
  await run('cclas_todas', `SELECT TABLE_NAME, COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND UPPER(COLUMN_NAME) LIKE '%CCLAS%' ORDER BY TABLE_NAME`, 120);

  // 2) Tabelas de cadastro/determinacao do add-on (nomes em portugues) e seus tamanhos
  await run('tabelas_fiscais_pt', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND (TABLE_NAME LIKE '%Aliquota%' OR LOWER(TABLE_NAME) LIKE '%determin%' OR LOWER(TABLE_NAME) LIKE '%imposto%' OR LOWER(TABLE_NAME) LIKE '%tribut%' OR LOWER(TABLE_NAME) LIKE '%regime%' OR LOWER(TABLE_NAME) LIKE '%cfop%' OR LOWER(TABLE_NAME) LIKE '%ncm%' OR LOWER(TABLE_NAME) LIKE '%config%') ORDER BY TABLE_NAME`, 120);

  // 3) Tamanho das tabelas de cadastro candidatas
  await run('tam_cadidatas', `SELECT 'AliquotaPadrao' T, COUNT(*) N FROM "${S}"."AliquotaPadrao"
    UNION ALL SELECT 'TaxCodeCodigoTributacaoDia', COUNT(*) FROM "${S}"."TaxCodeCodigoTributacaoDia"
    UNION ALL SELECT 'TaxRegime', COUNT(*) FROM "${S}"."TaxRegime"
    UNION ALL SELECT 'TaxRegimeNfe', COUNT(*) FROM "${S}"."TaxRegimeNfe"
    UNION ALL SELECT 'AITM', COUNT(*) FROM "${S}"."AITM"
    UNION ALL SELECT 'ADO4', COUNT(*) FROM "${S}"."ADO4"
    UNION ALL SELECT 'OSTC', COUNT(*) FROM "${S}"."OSTC"`, 10);

  // 4) AITM (extensao de item) tem cClassTrib preenchido?
  await run('aitm_cclas', `SELECT COUNT(*) AS linhas, SUM(CASE WHEN "U_TX_cclasstr" IS NULL OR "U_TX_cclasstr"='' THEN 1 ELSE 0 END) AS vazio FROM "${S}"."AITM"`, 3);
  await run('aitm_amostra', `SELECT TOP 3 * FROM "${S}"."AITM"`, 3);

  // 5) Linhas de nota de devolucao (RIN1) + codigos usados em devolucao
  await run('rin1_existe', `SELECT TABLE_NAME FROM SYS.TABLES WHERE SCHEMA_NAME='${S}' AND TABLE_NAME IN ('RIN1','P19','INV9','RIN6') ORDER BY TABLE_NAME`, 6);
  await run('codigos_devolucao_rin1', `SELECT COUNT(DISTINCT i."TaxCode") AS codigos, COUNT(*) AS linhas FROM "${S}"."RIN1" i JOIN "${S}"."ORIN" d ON d."DocEntry"=i."DocEntry" WHERE d."DocDate" >= '2025-01-01'`, 3);

  // 6) cClassTrib por codigo de imposto nas notas (TAX1 = linha de imposto de documento)
  await run('codigos_com_sem_cclas_vendas', `
    WITH usados AS (
      SELECT DISTINCT i."TaxCode" AS code
      FROM "${S}"."INV1" i JOIN "${S}"."OINV" d ON d."DocEntry"=i."DocEntry"
      WHERE d."DocDate" >= '2025-01-01'
    )
    SELECT COUNT(*) AS codigos_usados,
           SUM(CASE WHEN t.com_cclas IS NULL THEN 1 ELSE 0 END) AS nunca_com_cclas,
           SUM(CASE WHEN t.com_cclas = 0 THEN 1 ELSE 0 END) AS sempre_vazio
    FROM usados u
    LEFT JOIN (
      SELECT "TaxCode" AS code, SUM(CASE WHEN "U_TX_cclas" IS NOT NULL AND "U_TX_cclas"<>'' THEN 1 ELSE 0 END) AS com_cclas
      FROM "${S}"."TAX1" GROUP BY "TaxCode"
    ) t ON t.code = u."TaxCode"`, 5);

  // 7) Ordem/combinacao dos tipos de imposto: TAX1 por documento tem LineSeq (ordem) e StaCode
  await run('tax1_stacode_top', `SELECT "StaCode", COUNT(*) AS n, COUNT(DISTINCT "TaxCode") AS codigos FROM "${S}"."TAX1" GROUP BY "StaCode" ORDER BY n DESC`, 25);
  await run('tax1_ordem_amostra', `SELECT TOP 10 "AbsEntry","LineSeq","TaxCode","StaCode","VatPercent","BaseSum","VatSum","IsItmLevel" FROM "${S}"."TAX1" WHERE "TaxCode"='54050001' ORDER BY "AbsEntry" DESC, "LineSeq"`, 12);
  await run('tax1_rate_vs_ostc', `SELECT o."Code", o."Rate" AS ostc_rate, COUNT(t."AbsEntry") AS linhas_doc, COUNT(DISTINCT t."StaCode") AS tipos FROM "${S}"."OSTC" o JOIN "${S}"."TAX1" t ON t."TaxCode"=o."Code" GROUP BY o."Code", o."Rate" ORDER BY linhas_doc DESC`, 12);

  // 8) AliquotaPadrao: 5 linhas -> escopo da 'vigencia' do add-on
  await run('aliquotapadrao_todas', `SELECT * FROM "${S}"."AliquotaPadrao"`, 10);
  await run('taxcode_dia', `SELECT COUNT(*) AS n FROM "${S}"."TaxCodeCodigoTributacaoDia"`, 2);

  console.log(JSON.stringify(out.map(r => r.ok ? { ...r, rows: clean(r.rows) } : r), null, 1));
  client.disconnect();
})().catch(e => { console.error('ERRO FATAL: ' + e.message); process.exit(1); });
