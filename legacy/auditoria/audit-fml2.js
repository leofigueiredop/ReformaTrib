const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const dec=v=>(v&&v.type==='Buffer'&&Array.isArray(v.data))?Buffer.from(v.data).toString('utf8'):v;
setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},115000);

(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));

 const fml=[22,33,38,40,60,61,62,63,66,67,68,69];
 const [rows1,rows2,fams]=await Promise.all([
  q(`SELECT "FmlId","VarName","Category","Parameter" FROM "${S}"."FML1" WHERE "FmlId" IN (${fml}) ORDER BY "FmlId","DispOrder"`),
  q(`SELECT "AbsId","Code","FmlLang" FROM "${S}"."OFML" WHERE "AbsId" IN (${fml}) ORDER BY "AbsId"`)
 ]);

 // 1) declarado x usado no texto da fórmula
 const byF={};
 for(const r of rows1){(byF[r.FmlId]=byF[r.FmlId]||[]).push(r);}
 console.log('=== declaradas x usadas (FmlLang) ===');
 for(const o of rows2){
  const src=dec(o.FmlLang)||'';
  const decl=byF[o.AbsId]||[];
  const used=decl.filter(d=>d.VarName!=='TaxAmt'&&src.includes(d.VarName)).map(d=>`${d.VarName}(${dec(d.Parameter)})`);
  const unused=decl.filter(d=>d.VarName!=='TaxAmt'&&!src.includes(d.VarName)).map(d=>`${d.VarName}(${dec(d.Parameter)})`);
  const cross=decl.filter(d=>String(dec(d.Parameter)).startsWith('1_3_')).map(d=>`${d.VarName}->${dec(d.Parameter)}`);
  console.log(`${o.AbsId}|${o.Code}|usa:[${used.join(', ')}]|decl_nao_usadas:[${unused.join(', ')}]|entr_de_outro_tipo:[${cross.join(' ')}]`);
 }

 // 2) quais tipos cada família em uso tem (para checar referência pendente)
 const famIds=[63,102,40,104,94,74,61];
 const tf=await q(`SELECT "AbsEntry","DispOrder","TypeId","FmlId" FROM "${S}"."TFC1" WHERE "AbsEntry" IN (${famIds}) ORDER BY "AbsEntry","DispOrder"`);
 const stt=await q(`SELECT "AbsId","Code" FROM "${S}"."OSTT" WHERE "AbsId" IN (10,16,19,21,24,25,32,33,34,35) ORDER BY "AbsId"`);
 const name={}; for(const s of stt) name[s.AbsId]=s.Code;
 console.log('\n=== famílias x tipos presentes ===');
 for(const f of famIds){
  const L=tf.filter(r=>r.AbsEntry===f).sort((a,b)=>a.DispOrder-b.DispOrder);
  const have=new Set(L.map(r=>r.TypeId));
  const need=new Set();
  for(const r of L){ for(const d of (byF[r.FmlId]||[])){ const p=String(dec(d.Parameter)); const m=p.match(/^1_3_(\d+)_/); if(m) need.add(+m[1]); } }
  const missing=[...need].filter(t=>!have.has(t));
  console.log(`${f} ordem:[${L.map(r=>r.DispOrder+':'+(name[r.TypeId]||r.TypeId)+'/f'+r.FmlId).join(' ')}] consome_tipos:[${[...need].sort((a,b)=>a-b).join(',')}] PENDENTES:[${missing.join(',')||'-'}]`);
 }

 // 3) quantos códigos de venda em uso caem em cada família (reconfirma 49/36)
 const oc=await q(`SELECT "TfcId","COUNT(*)" AS N FROM "${S}"."OSTC" GROUP BY "TfcId" ORDER BY "N" DESC`);
 console.log('\n=== OSTC por família (top) ===');
 console.log(oc.slice(0,12).map(r=>`${r.TfcId}:${r.N}`).join(' '));

 c.disconnect();
 process.exit(0);
})().catch(e=>{console.error('FATAL '+e.message);process.exit(1);});
