const fs=require('fs');const hdb=require('hdb');const env={};
for(const l of fs.readFileSync('.env','utf8').split('\n')){const m=l.match(/^([A-Z_]+)=(.*)$/);if(m)env[m[1]]=m[2].trim();}
const S=env.HANA_SCHEMA;
const c=hdb.createClient({host:env.HANA_HOST,port:+env.HANA_PORT,user:env.HANA_USER,password:env.HANA_PASSWORD});
const q=(sql)=>new Promise((res,rej)=>c.exec(sql,(e,r)=>(e?rej(e):res(r))));
const show=(t,rows)=>{console.log('## '+t);for(const r of rows)console.log(Object.values(r).join('|'));};
setTimeout(()=>{console.log('TIMEOUT');process.exit(2);},280000);
(async()=>{
 await new Promise((res,rej)=>c.connect(e=>(e?rej(e):res())));
 show('tabelas com nome de empresa/filial/regime/parametro: tabela|linhas',await q(`SELECT T."TABLE_NAME" AS "T",(SELECT COUNT(*) FROM SYS.TABLES) AS "X" FROM SYS.TABLES T WHERE T."SCHEMA_NAME"='${S}' AND (T."TABLE_NAME" LIKE '%Empresa%' OR T."TABLE_NAME" LIKE '%Filial%' OR T."TABLE_NAME" LIKE '%Regime%' OR T."TABLE_NAME" LIKE '%Parametro%' OR T."TABLE_NAME" LIKE '%Param%') ORDER BY 1`));
 c.disconnect();process.exit(0);
})().catch(e=>{console.log('FATAL',e.message);process.exit(1);});
