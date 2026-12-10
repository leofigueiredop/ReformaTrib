const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const dec=v=>(v&&v.type==='Buffer'&&Array.isArray(v.data))?Buffer.from(v.data).toString('utf8'):v;

setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},115000);

(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));

 const f = await q(`SELECT "FmlId","DispOrder","VarName","Category","Parameter","DataType"
   FROM "${S}"."FML1" WHERE "FmlId" IN (22,33,38,40,60,61,62,63,66,67,68,69)
   ORDER BY "FmlId","DispOrder"`);
 console.log('=== FML1 ('+f.length+' linhas) ===');
 for(const r of f) console.log(`${r.FmlId}|${r.DispOrder}|${r.VarName}|cat=${r.Category}|param=${dec(r.Parameter)}|${r.DataType}`);

 const o = await q(`SELECT "AbsId","Code","SttId","FmlType","IsOrigFml" FROM "${S}"."OFML"
   WHERE "AbsId" IN (22,33,38,40,60,61,62,63,66,67,68,69) ORDER BY "AbsId"`);
 console.log('\n=== OFML meta ===');
 for(const r of o) console.log(`${r.AbsId}|${r.Code}|SttId=${r.SttId}|${r.FmlType}|orig=${r.IsOrigFml}`);

 const n = await q(`SELECT "FmlId","COUNT(*)" AS N FROM "${S}"."FML1" GROUP BY "FmlId" ORDER BY "FmlId"`);
 console.log('\n=== FML1 contagem por fórmula ('+n.length+') ===');
 console.log(n.map(r=>`${r.FmlId}:${r.N}`).join(' '));

 c.disconnect();
 process.exit(0);
})().catch(e=>{console.error('FATAL '+e.message);process.exit(1);});
