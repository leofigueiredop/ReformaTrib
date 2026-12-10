const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));

setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},280000);

(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));

 const types=await q(`SELECT "AbsId","Name" FROM "${S}"."OSTT" ORDER BY "AbsId"`);
 const tn={};for(const r of types)tn[r.AbsId]=r.Name;

 const sig=await q(`SELECT t."TaxCode" AS "Code",t."TaxType" AS "T",t."StaCode" AS "Sta",
   t."VatPercent" AS "Rate",SUM(CASE WHEN o."DocDate">='2026-01-01' THEN 1 ELSE 0 END) AS "N26",COUNT(*) AS "N"
   FROM "${S}"."TAX1" t JOIN "${S}"."OTAX" x ON x."AbsEntry"=t."AbsEntry"
   JOIN "${S}"."OINV" o ON o."DocEntry"=x."SrcObjAbs" AND x."SrcObjType"=13
   WHERE o."DocDate">='2025-01-01' AND x."Cancelled"='N' AND t."TaxCode" IS NOT NULL
   GROUP BY t."TaxCode",t."TaxType",t."StaCode",t."VatPercent"`);

 const ostc=await q(`SELECT "Code","Name","Rate","TfcId" FROM "${S}"."OSTC"`);
 const osta=await q(`SELECT "Code","Name","Rate","Type","EfctDate" FROM "${S}"."OSTA" ORDER BY "Type","Code"`);
 fs.writeFileSync('audit-desc-x-aliq.json',JSON.stringify({tn,sig,ostc,osta}));
 c.disconnect();

 const by={};for(const r of sig){const k=r.Code;(by[k]=by[k]||[]).push(r);}
 const oc={};for(const r of ostc)oc[r.Code]=r;
 const c26=Object.keys(by).filter(k=>by[k].some(r=>r.N26>0));
 console.log(`codigos com linha de imposto em NF de saida: 2 anos=${Object.keys(by).length} | 2026=${c26.length} | OSTC=${ostc.length} | OSTA=${osta.length}`);
 console.log(`linhas de imposto (agrupadas) lidas: ${sig.reduce((a,r)=>a+r.N,0)}`);

 console.log('\n=== OSTA (cadastro de alíquota por tipo) ===');
 for(const r of osta)console.log(`T${r.Type}|${tn[r.Type]||'?'}|${r.Code}|${r.Name}|Rate=${r.Rate}|${String(r.EfctDate).slice(0,10)}`);

 console.log('\n=== ASSINATURA 2026: codigo | nome | Rate OSTC | familia | tipo[StaCode=aliquota xN...] ===');
 const f26=k=>{const g={};for(const r of by[k]){if(!r.N26)continue;(g[r.T]=g[r.T]||[]).push(`${r.Sta}=${r.Rate} x${r.N26}`);}return Object.keys(g).sort((a,b)=>a-b).map(t=>`${t}:${tn[t]||'?'}[${g[t].join(', ')}]`).join(' ');};
 for(const k of c26.sort())console.log(`${k}|${oc[k]?oc[k].Name:'(sem OSTC)'}|${oc[k]?oc[k].Rate:'-'}|fam=${oc[k]?oc[k].TfcId:'-'}|${f26(k)}`);

 const only25=Object.keys(by).filter(k=>!c26.includes(k));
 console.log(`\nsó em 2025 (${only25.length}): ${only25.join(' ')}`);
 process.exit(0);
})().catch(e=>{console.error('FATAL '+e.message);process.exit(1);});
