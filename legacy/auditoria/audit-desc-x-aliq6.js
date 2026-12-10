const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const show=(t,rows)=>{console.log('## '+t);for(const r of rows)console.log(Object.values(r).join('|'));};
setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},280000);
(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));
 const tb=['MatrizFilial','RegimeTributacao','RegimeApuracaoSimplesNacional','ClassificacaoDaEmpresa'];
 const cols=await q(`SELECT "TABLE_NAME" AS "T","COLUMN_NAME" AS "C" FROM SYS.TABLE_COLUMNS WHERE "SCHEMA_NAME"='${S}' AND "TABLE_NAME" IN (${tb.map(x=>`'${x}'`).join(',')}) ORDER BY "TABLE_NAME","POSITION"`);
 const g={};for(const r of cols)(g[r.T]=g[r.T]||[]).push(r.C);
 for(const t of tb){console.log('COLUNAS '+t+': '+g[t].join(', '));}
 for(const t of tb){const n=(await q(`SELECT COUNT(*) AS "N" FROM "${S}"."${t}"`))[0].N;if(+n<=40)show(t+' ('+n+' linhas)',await q(`SELECT * FROM "${S}"."${t}"`));else console.log('## '+t+' tem '+n+' linhas (nao listada)');}
 c.disconnect();process.exit(0);
})().catch(e=>{console.log('FATAL',e.message);process.exit(1);});
