const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const num=v=>parseFloat(String(v).replace(',','.'));
const pct=v=>num(v).toFixed(2).replace('.',',');

setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},280000);

(async()=>{
 const J=JSON.parse(fs.readFileSync('audit-desc-x-aliq.json','utf8'));
 const by={};for(const r of J.sig){if(!r.N26)continue;(by[r.Code]=by[r.Code]||[]).push(r);}
 const oc={};for(const r of J.ostc)oc[r.Code]=r;
 const os={};for(const r of J.osta)os[r.Code]=r;
 const codes=Object.keys(by).sort();

 const taxa=st=>/^ICMS[R|D]/.test(st)?null:st==='IS01'?'IS':/^IBSUF/.test(st)?'IBSUF':/^IBSMU/.test(st)?'IBSMU':/^CBS/.test(st)?'CBS':st==='FCP001'?'FCP':/^IP/.test(st)?'IPI':/^PI/.test(st)?'PIS':/^(CF|CO)/.test(st)?'COFINS':/^ICDF|^ID/.test(st)?'ICMS':/^IC/.test(st)?'ICMS':/^IS/.test(st)?'ISS':null;

 // linhas 2026 por imposto: {imposto:[{sta,rate,n}]}
 const res=[];
 for(const k of codes){
   const g={};let lines=0;
   for(const r of by[k]){const t=taxa(r.Sta);if(!t)continue;(g[t]=g[t]||[]).push({sta:r.Sta,rate:num(r.Rate),n:+r.N26});}
   const one=t=>g[t]&&g[t].length===1?g[t][0]:null;
   const nm=oc[k]?oc[k].Name:'';
   const flags=[];const det=[];
   const cmp=(label,pat,imp)=>{
     const m=nm.match(pat);const li=one(imp);
     if(!m)return;
     const v=num(m[1]);
     if(!li){if(v===0)return;flags.push('SEM_LINHA');det.push(`${label} ${m[1]} no nome, sem linha de ${imp}`);return;}
     if(Math.abs(v-li.rate)>0.005){flags.push('DIVERGE');det.push(`${label}: nome ${m[1]} x calculado ${pct(li.rate)}`);}
   };
   cmp('ICMS',/ICMS ([\d,]+) ?%? ?CST ?\d*/,'ICMS');
   cmp('IPI',/IPI ([\d,]+) ?%? ?CST ?\d*/,'IPI');
   cmp('PIS',/PIS ([\d,]+) ?%? ?CST ?\d*/,'PIS');
   cmp('COFINS',/COFINS ([\d,]+) ?%? ?CST ?\d*/,'COFINS');
   cmp('ISS',/ISS ([\d,]+) ?%/,'ISS');
   // multiplos valores para o mesmo imposto
   for(const t of Object.keys(g)){const d=[...new Set(g[t].map(x=>x.rate.toFixed(4)))];if(d.length>1){flags.push('MULTIPLAS');det.push(`${t} com ${d.length} alíquotas: ${d.join('/')}`);}}
   // IBS/CBS no nome
   const ib=nm.match(/IBS-([\d,]+)\|CBS-([\d,]+)/);
   const lCBS=one('CBS'),lIBS=one('IBSUF');
   const temCBS=g['CBS']&&g['CBS'].reduce((a,x)=>a+x.n,0)>0;
   if(ib){
     if(!temCBS){flags.push('NOME_CITA_SEM_LINHA');det.push(`nome cita IBS ${ib[1]} e CBS ${ib[2]}, sem linha de IBS/CBS`);}
     else{
       const nIB=num(ib[1]),nCB=num(ib[2]);
       const rCBS=lCBS?lCBS.rate:null,rIBS=lIBS?lIBS.rate:null;
       if(rCBS!==null&&rIBS!==null&&Math.abs(nIB-rCBS)<0.005&&Math.abs(nCB-rIBS)<0.005&&Math.abs(nIB-nCB)>0.005){flags.push('IBS_CBS_TROCADOS');det.push(`nome: IBS ${ib[1]} e CBS ${ib[2]} | calculado: CBS ${pct(rCBS)} e IBS UF ${pct(rIBS)}`);}
       else if((rCBS===null||Math.abs(nCB-rCBS)>0.005)||(rIBS===null||Math.abs(nIB-rIBS)>0.005)){flags.push('DIVERGE');det.push(`IBS/CBS nome ${ib[1]}/${ib[2]} x calculado IBS UF ${rIBS===null?'-':pct(rIBS)} / CBS ${rCBS===null?'-':pct(rCBS)}`);}
     }
   }else if(temCBS){flags.push('LINHA_SEM_CITAR');det.push(`calcula CBS ${lCBS?pct(lCBS.rate):''} e IBS UF ${lIBS?pct(lIBS.rate):''}, nome não cita`);}
   // FCP
   const f=nm.match(/FCP ([\d,]+)/);
   if(f){const lF=one('FCP');const v=num(f[1]);
     if(lF&&Math.abs(v-lF.rate)>0.005){flags.push('FCP_NOME_X_LINHA');det.push(`FCP: nome ${f[1]}% x linha ${pct(lF.rate)}%`);}}
   // aliquota interna de destino x linha DIFAL
   const d=nm.match(/(?:ALIQ DEST|A\.DEST) ([\d,]+)/);
   if(d){const li=g['ICMS']?g['ICMS'].find(x=>/^ICDF|^ID/.test(x.sta)):null;
     const o=li?os[li.sta]:null;const m2=o?String(o.Name).match(/Destinat[áa]rio ([\d,]+)%/):null;
     if(m2&&Math.abs(num(d[1])-num(m2[1]))>0.005){flags.push('DEST_DIVERGE');det.push(`ALIQ DEST ${d[1]} no nome x cadastro da linha ${o.Name}`);}
     if(li&&Math.abs(num(nm.match(/ICMS ([\d,]+)/)[1])-li.rate)>0.005){flags.push('DIVERGE');det.push(`ICMS ${RegExp.$1} x DIFAL ${pct(li.rate)}`);}}
   // total do codigo x soma das linhas
   if(oc[k]){let s=0;for(const t of ['ICMS','IPI','PIS','COFINS','CBS','IBSUF','IBSMU']){const x=one(t);if(x)s+=x.rate;}
     if(Math.abs(num(oc[k].Rate)-s)>0.005&&!flags.includes('MULTIPLAS')){flags.push('TOTAL_DIVERGE');det.push(`Rate do código ${pct(oc[k].Rate)} x soma das linhas ${pct(s)}`);}}
   lines=Object.keys(g).reduce((a,t)=>Math.max(a,g[t].reduce((x,y)=>x+y.n,0)),0);
   res.push({k,nm,rate:oc[k]?oc[k].Rate:null,fam:oc[k]?oc[k].TfcId:null,temCBS,lines,flags:[...new Set(flags)],det});
 }

 console.log('=== CONFERENCIA NOME X CALCULO (codigos com linha de imposto em NF de saida em 2026) ===');
 for(const r of res)console.log(`${r.k}|fam=${r.fam}|linhas=${r.lines}|${r.temCBS?'com CBS':'sem CBS'}|${r.flags.join('+')||'COERENTE'}|${r.det.join('; ')}|${r.nm}`);
 const cnt={};for(const r of res){const key=r.flags.join('+')||'COERENTE';cnt[key]=(cnt[key]||0)+1;}
 console.log('\n=== CONTAGEM ===');
 for(const k of Object.keys(cnt).sort())console.log(`${k}: ${cnt[k]}`);
 const com=res.filter(r=>r.temCBS),sem=res.filter(r=>!r.temCBS);
 const L=a=>a.reduce((x,r)=>x+r.lines,0);
 const find={};for(const r of res)for(const f of r.flags)(find[f]=find[f]||[]).push(r);
 console.log('\n=== ACHADOS (nao exclusivos) ===');
 for(const f of Object.keys(find)){const a=find[f];console.log(`${f}: ${a.length} codigos, ${a.reduce((x,r)=>x+r.lines,0)} linhas em 2026`);}
 console.log(`sem achado: ${res.filter(r=>!r.flags.length).length} codigos`);
 const fcps=res.filter(r=>r.flags.includes('FCP_NOME_X_LINHA'));
 console.log('FCP 2 no nome: '+fcps.map(r=>r.k).join(' '));
 const inv=res.filter(r=>r.flags.includes('IBS_CBS_TROCADOS'));
 console.log('IBS/CBS trocados: '+inv.map(r=>r.k).join(' '));
 console.log(`codigos: ${res.length} | com CBS ${com.length} (${L(com)} linhas) | sem CBS ${sem.length} (${L(sem)} linhas) | total ${L(res)}`);
 fs.writeFileSync('audit-desc-x-aliq-res.json',JSON.stringify(res));

 await new Promise((res2,rej)=>c.connect(e=>(e?rej(e):res2())));
 const mensal=await q(`SELECT TO_CHAR(o."DocDate",'YYYY-MM') AS M,
   SUM(CASE WHEN t."StaCode" LIKE 'PI%' THEN 1 ELSE 0 END) AS PIS,
   SUM(CASE WHEN t."StaCode" LIKE 'CBS%' THEN 1 ELSE 0 END) AS CBS,
   COUNT(DISTINCT o."DocEntry") AS DOCS,
   COUNT(DISTINCT CASE WHEN t."StaCode" LIKE 'CBS%' THEN o."DocEntry" END) AS DOCS_CBS
   FROM "${S}"."TAX1" t JOIN "${S}"."OTAX" x ON x."AbsEntry"=t."AbsEntry"
   JOIN "${S}"."OINV" o ON o."DocEntry"=x."SrcObjAbs" AND x."SrcObjType"=13
   WHERE o."DocDate">='2025-01-01' AND x."Cancelled"='N' AND o."CANCELED"='N'
   GROUP BY TO_CHAR(o."DocDate",'YYYY-MM') ORDER BY M`);
 console.log('\n=== MENSAL (NF de saida nao canceladas): mes | linhas de item | com linha CBS | % | notas | notas com CBS ===');
 for(const r of mensal)console.log(`${r.M}|linhas=${+r.PIS}|comCBS=${+r.CBS}|${r.PIS?(100*r.CBS/r.PIS).toFixed(1):'-'}}%|notas=${+r.DOCS}|notasComCBS=${+r.DOCS_CBS}`);

 const cols=await q(`SELECT TABLE_NAME,COLUMN_NAME FROM SYS.TABLE_COLUMNS WHERE SCHEMA_NAME='${S}'
   AND TABLE_NAME IN ('OSTA','OSTT') ORDER BY TABLE_NAME,POSITION`);
 const cg={};for(const r of cols)(cg[r.TABLE_NAME]=cg[r.TABLE_NAME]||[]).push(r.COLUMN_NAME);
 console.log('\n=== COLUNAS ===');
 for(const t of Object.keys(cg))console.log(`${t} (${cg[t].length}): ${cg[t].join(', ')}`);

 const marc=await q(`SELECT a."Type" AS T, t."Name" AS NM, a."TaxInPrice" AS TIP, a."InGrossRev" AS IGR, a."Exempt" AS EX, COUNT(*) AS N
   FROM "${S}"."OSTA" a LEFT JOIN "${S}"."OSTT" t ON t."AbsId"=a."Type" WHERE a."Type" IN (10,12,16,19,21,24,32,33,34,35)
   GROUP BY a."Type",t."Name",a."TaxInPrice",a."InGrossRev",a."Exempt" ORDER BY a."Type",a."TaxInPrice"`);
 console.log('\n=== MARCACAO POR TIPO: tipo | nome | incluso no preco | incluso na receita bruta | isento | linhas de aliquota ===');
 for(const r of marc)console.log(`${r.T}|${r.NM}|preco=${r.TIP}|receita=${r.IGR}|isento=${r.EX}|${+r.N}`);
 const flags=await q(`SELECT "Code","Name","Rate","Type" FROM "${S}"."OSTA" WHERE "Code" IN ('CBS001','IBSUF001','IBSMU001','PI16BT01','IC19BT02')`);
 const colFlag=cg['OSTA'].filter(x=>/PRICE|INCL|TAX|BASE|DEDUCT|OFFCL|NEG|ISNET/i.test(x));
 if(colFlag.length){const fl=await q(`SELECT ${colFlag.map(x=>`"${x}"`).concat(['"Code"']).map(x=>`${x} AS "${x.replace(/"/g,'')}"`).join(',')} FROM "${S}"."OSTA" WHERE "Code" IN ('CBS001','IBSUF001','IBSMU001','PI16BT01','IC19BT02')`);
   console.log('\n=== MARCACOES POR LINHA DE ALIQUOTA ===');
   for(const r of fl)console.log(Object.keys(r).map(x=>`${x}=${r[x]}`).join(' | '));}
 c.disconnect();process.exit(0);
})().catch(e=>{console.error('FATAL '+e.message);process.exit(1);});
