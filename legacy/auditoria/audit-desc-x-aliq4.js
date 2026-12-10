const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const show=(t,rows)=>{console.log('## '+t);for(const r of rows)console.log(Object.values(r).join('|'));};

setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},280000);

(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));
 show('11520001 por mes (INV1): mes|linhas|valor',await q(`SELECT TO_CHAR(o."DocDate",'YYYY-MM') AS "M",COUNT(*) AS "N",SUM(i."LineTotal") AS "V"
   FROM "${S}"."INV1" i JOIN "${S}"."OINV" o ON o."DocEntry"=i."DocEntry"
   WHERE i."TaxCode"='11520001' AND o."DocDate">='2026-01-01' AND o."CANCELED"='N' GROUP BY TO_CHAR(o."DocDate",'YYYY-MM') ORDER BY 1`));
 show('11520001 ago-nov por tipo de parceiro e UF (agrupado): tipo|UF|linhas|parceiros',await q(`SELECT r."CardType" AS "T",r."State1" AS "UF",COUNT(*) AS "N",COUNT(DISTINCT o."CardCode") AS "P"
   FROM "${S}"."INV1" i JOIN "${S}"."OINV" o ON o."DocEntry"=i."DocEntry" JOIN "${S}"."OCRD" r ON r."CardCode"=o."CardCode"
   WHERE i."TaxCode"='11520001' AND o."DocDate">='2026-08-01' AND o."DocDate"<'2026-12-01' AND o."CANCELED"='N' GROUP BY r."CardType",r."State1" ORDER BY 3 DESC`));
 show('11520001 ago-nov por grupo de itens (top 8): grupo|linhas',await q(`SELECT TOP 8 g."ItmsGrpNam" AS "G",COUNT(*) AS "N" FROM "${S}"."INV1" i JOIN "${S}"."OINV" o ON o."DocEntry"=i."DocEntry" JOIN "${S}"."OITM" m ON m."ItemCode"=i."ItemCode" JOIN "${S}"."OITB" g ON g."ItmsGrpCod"=m."ItmsGrpCod"
   WHERE i."TaxCode"='11520001' AND o."DocDate">='2026-08-01' AND o."DocDate"<'2026-12-01' AND o."CANCELED"='N' GROUP BY g."ItmsGrpNam" ORDER BY 2 DESC`));
 c.disconnect();process.exit(0);
})().catch(e=>{console.log('FATAL',e.message);process.exit(1);});
