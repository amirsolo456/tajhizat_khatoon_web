import assert from 'node:assert/strict';
import {execFileSync,spawn} from 'node:child_process';
import {rename,mkdir,stat} from 'node:fs/promises';
import {join} from 'node:path';

if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci' ||
   process.env.CustomerAuth__Provider!=='Development' ||
   !/Server=127\.0\.0\.1,1433;Database=KhatoonDisposableCi(?:;|$)/i.test(process.env.ConnectionStrings__KhatoonEquipmentDb||'') ||
   !process.env.RUNNER_TEMP || process.env.Media__StoragePath!==join(process.env.RUNNER_TEMP,'khatoon-catalog-media'))
    throw new Error('Readiness checks require exact disposable CI server and storage');
const pwd=(process.env.ConnectionStrings__KhatoonEquipmentDb||'').match(/(?:^|;)Password=([^;]+)/i)?.[1];
assert.ok(pwd);
const root=process.env.Media__StoragePath, parked=root+'-readiness-check';
function sql(query){return execFileSync('docker',['exec','-e','SQLCMDPASSWORD','khatoon-ci-sql','/opt/mssql-tools18/bin/sqlcmd','-S','localhost','-U','sa','-C','-d','KhatoonDisposableCi','-b','-h','-1','-W','-Q',query],{env:{...process.env,SQLCMDPASSWORD:pwd},encoding:'utf8',stdio:['ignore','pipe','pipe']}).trim();}
async function health(route,status,body){
    const r=await fetch('http://127.0.0.1:5187/health/'+route);
    assert.equal(r.status,status,route);
    assert.equal(await r.text(),body,'generic body only');
    assert.match(r.headers.get('cache-control')||'',/no-store/);
    assert.match(r.headers.get('x-robots-tag')||'',/noindex/);
}
await mkdir(root,{recursive:true});
await health('live',200,'live');await health('ready',200,'ready');
const baseline=sql('SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;');
const fake='20990101000000_ReadinessUnknownFixture';
try{
    sql("INSERT dbo.__EFMigrationsHistory (MigrationId,ProductVersion) VALUES ('"+fake+"','10.0.16');");
    await health('ready',503,'unavailable');await health('live',200,'live');
}finally{sql("DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId='"+fake+"';");}
await health('ready',200,'ready');
const [last,version]=sql("SET NOCOUNT ON; SELECT TOP(1) MigrationId+'|'+ProductVersion FROM dbo.__EFMigrationsHistory ORDER BY MigrationId DESC;").split('|');
assert.match(last,/^\d{14}_[A-Za-z0-9]+$/);assert.match(version,/^[0-9.]+$/);
try{
    sql("DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId='"+last+"';");
    await health('ready',503,'unavailable');await health('live',200,'live');
}finally{sql("IF NOT EXISTS(SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId='"+last+"') INSERT dbo.__EFMigrationsHistory (MigrationId,ProductVersion) VALUES ('"+last+"','"+version+"');");}
assert.equal(sql('SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;'),baseline);
await health('ready',200,'ready');
await rename(root,parked);
try{
    await health('ready',503,'unavailable');await health('live',200,'live');
    await assert.rejects(stat(root),'health does not create missing media directory');
}finally{await rename(parked,root);}
await health('ready',200,'ready');
// A separate production-mode process intentionally points only to an unavailable
// loopback port. No startup migration/seed, real provider or checkout is enabled.
const dead=spawn('dotnet',['bin/Release/net10.0/Store.dll','--urls','http://127.0.0.1:5188'],{
    cwd:'Store',stdio:'ignore',env:{...process.env,ASPNETCORE_ENVIRONMENT:'Production',DOTNET_ENVIRONMENT:'Production',
    ConnectionStrings__KhatoonEquipmentDb:'Server=127.0.0.1,1;Database=KhatoonDisposableCi;User ID=unavailable_fixture;Password=not_a_secret;Encrypt=True;TrustServerCertificate=True;Connect Timeout=2',
    CustomerAuth__Provider:'Disabled',Orders__EnableRehearsal:'false',Catalog__SeedDemoData:'false',Database__ApplyPendingMigrations:'false',Storefront__IndexingEnabled:'false'}
});
try{
    let started=false;
    for(let i=0;i<60;i++){
        try{const r=await fetch('http://127.0.0.1:5188/health/live',{signal:AbortSignal.timeout(1000)});if(r.status===200&&await r.text()==='live'){started=true;break;}}catch{}
        if(dead.exitCode!==null)break;
        await new Promise(resolve=>setTimeout(resolve,250));
    }
    assert.ok(started,'production liveness remains available when SQL is unavailable');
    const before=Date.now();
    const r=await fetch('http://127.0.0.1:5188/health/ready',{signal:AbortSignal.timeout(8000)});
    assert.equal(r.status,503);assert.equal(await r.text(),'unavailable');
    assert.match(r.headers.get('cache-control')||'',/no-store/);
    assert.ok(Date.now()-before<7500,'bounded unavailable SQL response');
}finally{
    dead.kill();
    await new Promise(resolve=>{if(dead.exitCode!==null)resolve();else{dead.once('exit',resolve);setTimeout(resolve,2000);}});
}
console.log('PASS: actual generic no-store/noindex liveness/readiness, exact migration chain rejects extra/missing history, missing durable storage fails without mutation; recovery succeeds and unavailable SQL is bounded');
