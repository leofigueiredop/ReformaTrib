const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const out=[];
async function run(n,sql,lim=60){try{let r=await q(sql);if(Array.isArray(r))r=r.slice(0,lim);out.push({name:n,ok:true,rows:r});}catch(e){out.push({name:n,ok:false,err:String(e.message).slice(0,180)});}}
(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));
 // tabela-mestre que define a combinacao/ordem dos tipos por codigo de imposto
 await run('tabelas_com_stacode',`SELECT TABLE_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND COLUMN_NAME='StaCode' GROUP BY TABLE_NAME ORDER BY TABLE_NAME`,40);
 await run('ddstipo',`SELECT COUNT(*) AS n FROM "${S}"."DDSTipo"`,2);
 await run('ddstipo_amostra',`SELECT TOP 8 * FROM "${S}"."DDSTipo"`,8);
 await run('ostc_tax1_master',`SELECT COUNT(*) AS n FROM "${S}"."TAX1" WHERE "SrcArrType"=12`,2);
 // PIS/COFINS ainda ativos em notas nov/dez 2026
 await run('pis_cofins_ativos_2026',`SELECT t."StaCode", COUNT(*) AS linhas, SUM(CASE WHEN t."VatPercent">0 THEN 1 ELSE 0 END) AS com_aliquota FROM "${S}"."TAX1" t WHERE t."StaCode" LIKE 'PI%' OR t."StaCode" LIKE 'CO%' OR t."StaCode" LIKE 'CF%' GROUP BY t."StaCode" ORDER BY linhas DESC`,14);
 // quantos dos 85 codigos de venda tem linha CBS hoje
 await run('codigos_venda_com_cbs',`WITH usados AS (SELECT DISTINCT i."TaxCode" AS code FROM "${S}"."INV1" i JOIN "${S}"."OINV" d ON d."DocEntry"=i."DocEntry" WHERE d."DocDate" >= '2025-01-01') SELECT COUNT(*) AS usados, SUM(CASE WHEN t.code IS NOT NULL THEN 1 ELSE 0 END) AS com_linha_cbs FROM usados u LEFT JOIN (SELECT DISTINCT "TaxCode" AS code FROM "${S}"."TAX1" WHERE "StaCode"='CBS001') t ON t.code=u.code`,3);
 // cClassTrib no cadastro do item (ANCM = NCM do add-on?)
 await run('ancm',`SELECT COUNT(*) AS n FROM "${S}"."ANCM"`,2);
 await run('ancm_cols',`SELECT COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}' AND TABLE_NAME='ANCM' AND (UPPER(COLUMN_NAME) LIKE '%CCLAS%' OR UPPER(COLUMN_NAME) LIKE '%CST%' OR UPPER(COLUMN_NAME) LIKE '%IBS%' OR UPPER(COLUMN_NAME) LIKE '%CBS%')`,30);
 await run('ostc_amostra_reforma',`SELECT TOP 6 "Code","Name","Rate","CfopIn","CfopOut","ValidForAR","EfctDate","TfcId","TaxIcms" FROM "${S}"."OSTC" WHERE UPPER("Name") LIKE '%CBS%'`,8);
 await run('cufd_stacode',`SELECT "TableID","FieldID","AliasID","Descr" FROM "${S}"."CUFD" WHERE "TableID"='TAX1' AND UPPER("AliasID") LIKE '%CCLAS%'`,6);
 console.log(JSON.stringify(out,null,1));
 c.disconnect();
})().catch(e=>{console.error('FATAL '+e.message);process.exit(1);});
