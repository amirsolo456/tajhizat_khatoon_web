import assert from 'node:assert/strict';
import {mkdir,writeFile,rm,symlink} from 'node:fs/promises';
import {join} from 'node:path';
if(process.env.CI!=='true'||process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||!process.env.RUNNER_TEMP)throw new Error('Disposable CI only');
const root=join(process.env.RUNNER_TEMP,'khatoon-public-validation'),file=join(root,'10830197.txt');
const base='http://127.0.0.1:5187';
async function get(path='/10830197.txt'){return fetch(base+path);}
await mkdir(root,{recursive:true});
try{
  assert.equal((await get()).status,404);
  const bytes=Buffer.from('synthetic-verification-fixture\r\n','utf8');
  await writeFile(file,bytes);
  const response=await get();
  assert.equal(response.status,200);assert.deepEqual(Buffer.from(await response.arrayBuffer()),bytes);
  assert.match(response.headers.get('content-type'),/^text\/plain/);
  assert.match(response.headers.get('x-robots-tag'),/noindex/);
  assert.match(response.headers.get('cache-control'),/no-store/);
  assert.equal((await get('/10830198.txt')).status,404);
  assert.equal((await get('/khatoon-public-validation/10830197.txt')).status,404);
  await writeFile(file,Buffer.alloc(4097,65));assert.equal((await get()).status,404);
  await rm(file);
  const other=join(root,'other.txt');await writeFile(other,bytes);await symlink(other,file);assert.equal((await get()).status,404);
  await rm(file);await rm(other);
  assert.equal((await get()).status,404);
  console.log('PASS: exact public validation route preserves bytes, rejects missing/oversized/symlink files and exposes no directory or alternate file.');
}finally{await rm(root,{recursive:true,force:true});}
