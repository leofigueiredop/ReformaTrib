const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));

setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},280000);

(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));
 const per=await q(`SELECT t."TaxCode" AS "K", COUNT(*) AS "N",
   SUM(CASE WHEN t."StaCode" LIKE 'CBS%' THEN 1 ELSE 0 END) AS "C",
   SUM(CASE WHEN o."DocDate">='2026-08-01' AND o."DocDate"<'2026-12-01' THEN 1 ELSE 0 END) AS "N4",
   SUM(CASE WHEN o."DocDate">='2026-08-01' AND o."DocDate"<'2026-12-01' AND t."StaCode" LIKE 'CBS%' THEN 1 ELSE 0 END) AS "C4",
   SUM(CASE WHEN t."StaCode" LIKE 'PI%' THEN 1 ELSE 0 END) AS "P"
   FROM "${S}"."TAX1" t JOIN "${S}"."OTAX" x ON x."AbsEntry"=t."AbsEntry"
   JOIN "${S}"."OINV" o ON o."DocEntry"=x."SrcObjAbs" AND x."SrcObjType"=13
   WHERE o."DocDate">='2026-01-01' AND x."Cancelled"='N' AND o."CANCELED"='N' AND t."TaxCode" IS NOT NULL
   GROUP BY t."TaxCode"`);
 const nm={};for(const r of await q(`SELECT "Code","Name","Rate","TfcId" FROM "${S}"."OSTC"`))nm[r.Code]=r;
 let tl=0,tc=0,tl4=0,tc4=0,sem=0,com=0;
 const rows=per.map(r=>({k:r.K,n:+r.N,c:+r.C,n4:+r.N4,c4:+r.C4,p:+r.P,nm:nm[r.K]?nm[r.K].Name:'(sem OSTC)',fam:nm[r.K]?nm[r.K].TfcId:''}));
 for(const r of rows){tl+=r.n;tc+=r.c;tl4+=r.n4;tc4+=r.c4;r.c?com++:sem++;}
 console.log(`codigos=${rows.length} comCBS=${com} semCBS=${sem}`);
 console.log(`2026 linhas=${tl} comCBS=${tc} semCBS=${tl-tc}`);
 console.log(`ago-nov linhas=${tl4} comCBS=${tc4} semCBS=${tl4-tc4}`);
 const fams={};for(const r of rows){if(r.c)continue;const f=r.fam||'?';fams[f]=fams[f]||{n:0,l:0};fams[f].n++;fams[f].l+=r.n;}
 console.log('sem CBS por familia:',JSON.stringify(fams));
 console.log('--- sem CBS, ordenado por linhas 2026 ---');
 rows.filter(r=>!r.c).sort((a,b)=>b.n-a.n).forEach(r=>console.log([r.k,r.n,r.n4,r.p,r.fam,r.nm].join('|')));
 console.log('--- com CBS, top 12 ---');
 rows.filter(r=>r.c).sort((a,b)=>b.n-a.n).slice(0,12).forEach(r=>console.log([r.k,r.n,r.n4,r.c,r.fam,r.nm].join('|')));
 const res={rows};fs.writeFileSync('audit-desc-x-aliq3.json',JSON.stringify(res,null,1));
 c.disconnect();process.exit(0);
})().catch(e=>{console.log('FATAL',e.message);process.exit(1);});
