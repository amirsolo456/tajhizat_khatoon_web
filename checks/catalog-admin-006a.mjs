import assert from 'node:assert/strict';
if (process.env.KHATOON_INTEGRATION_TEST !== 'disposable-ci') throw new Error('Disposable SQL Server only');
const base = 'http://127.0.0.1:5187';
const cookies = new Map();
async function request(path, fields) {
  const headers = {};
  if (cookies.size) headers.cookie = [...cookies].map(([key,value]) => `${key}=${value}`).join('; ');
  const response = await fetch(base + path, {headers, redirect:'manual', ...(fields ? {method:'POST', body:new URLSearchParams(fields)} : {})});
  for (const cookie of response.headers.getSetCookie()) {
    const pair = cookie.split(';')[0], equals = pair.indexOf('=');
    const key = pair.slice(0,equals), value = pair.slice(equals+1);
    if (value) cookies.set(key,value); else cookies.delete(key);
  }
  return response;
}
function token(html) { const result = html.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/); assert.ok(result,'CSRF token'); return result[1]; }
function field(html, name) { const matches = [...html.matchAll(/<input\b[^>]*>/g)]; const input = matches.find(m=>m[0].includes(`name="${name}"`)); assert.ok(input,`field ${name}`); const value = input[0].match(/\bvalue="([^"]*)"/); assert.ok(value); return value[1]; }
async function publicStatus(slug, status) { assert.equal((await fetch(`${base}/product/${slug}`)).status,status); assert.equal((await fetch(`${base}/api/catalog/${slug}`)).status,status); }
async function adminRow(q) {
  const response = await request(`/admin/products?q=${encodeURIComponent(q)}`); assert.equal(response.status,200);
  const html = await response.text(); const item = html.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);
  assert.ok(item,`listing finds ${q}`); return {id:item[1],status:item[2],revision:field(item[3],'revision'),csrf:token(html)};
}
async function transition(q, action, expectedStatus) {
  const row = await adminRow(q);
  const fields = {id:row.id,revision:row.revision,action,__RequestVerificationToken:row.csrf};
  assert.equal((await request('/admin/products?handler=Transition',fields)).status,302,action);
  const next = await adminRow(q); assert.equal(next.status,expectedStatus); return row;
}
assert.equal((await request('/admin/products/create')).status,302,'anonymous create protected');
assert.equal((await request('/admin/products/edit/1')).status,302,'anonymous edit protected');
let response = await request('/account/login');
assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(await response.text())})).status,302);
response = await request('/admin/products/create'); assert.equal(response.status,200);
let html = await response.text();
const select = html.match(/<select[^>]*name="Input.CategoryIds"[^>]*>([\s\S]*?)<\/select>/);
assert.ok(select,'shared multi-category selector');
const categories = [...select[1].matchAll(/<option[^>]*value="(\d+)"/g)].map(m=>m[1]);
assert.ok(categories.length>=2,'two seeded categories');
assert.equal(field(html,'Input.MinimumOrderQuantity'),'1','minimum default one');
assert.doesNotMatch(html,/<input[^>]*name="Input\.Sku"/i,'standard product form contains no SKU field');
const autoFields=(suffix,csrf)=>({'Input.PersianName':'CI Auto SKU '+suffix,'Input.Slug':'ci-auto-sku-'+suffix,
  'Input.RetailPriceToman':'100','Input.CategoryIds':categories[0],__RequestVerificationToken:csrf});
let auto=await request('/admin/products/create',autoFields('a',token(html)));
assert.equal(auto.status,302,'automatic SKU without any posted SKU');
const autoLocation=auto.headers.get('location');
assert.match(autoLocation,/\/admin\/media\/product\/\d+/i);
const autoMedia=await (await request(autoLocation)).text();
const generated=autoMedia.match(/KHT-[A-F0-9]{20}/)?.[0];assert.ok(generated,'generated SKU displayed immediately after saving');
async function generatedFor(suffix){
  const item=await adminRow('CI Auto SKU '+suffix);
  const edit=await (await request('/admin/products/edit/'+item.id)).text();
  const sku=edit.match(/KHT-[A-F0-9]{20}/)?.[0];assert.ok(sku,'persisted SKU on edit');return sku;
}
assert.equal(await generatedFor('a'),generated,'same persisted code remains unchanged');
// One token is valid for both concurrent POSTs in this same authenticated browser session;
// distinct product slugs must be stored exactly once and receive different SKU codes.
const autoToken=token(await(await request('/admin/products/create')).text());
const parallel=await Promise.all(['b','c'].map(suffix=>request('/admin/products/create',autoFields(suffix,autoToken))));
assert.ok(parallel.every(r=>r.status===302),'concurrent product creates both succeed');
const parallelCodes=await Promise.all(['b','c'].map(generatedFor));
assert.equal(new Set([generated,...parallelCodes]).size,3,'concurrent SKU allocation globally unique');
const duplicate=await request('/admin/products/create',{...autoFields('duplicate',autoToken),'Input.Sku':generated});
assert.equal(duplicate.status,200,'explicit duplicate generated SKU rejected by same global uniqueness rules');
const invalid=await request('/admin/products/create',{...autoFields('invalid',autoToken),'Input.RetailPriceToman':'0'});
assert.equal(invalid.status,200,'automatic SKU does not bypass price validation');

const form = [['Input.PersianName','CI 006A Test'],['Input.EnglishName','CI 006A'],['Input.Slug','ci-006a'],['Input.Sku','CI-006A'],['Input.RetailPriceToman','100'],['Input.MinimumOrderQuantity','2'],['Input.CategoryIds',categories[0]],['Input.CategoryIds',categories[1]],['Input.Description','Original dummy description'],['__RequestVerificationToken',token(html)]];
assert.equal((await request('/admin/products/create',form)).status,302,'create multi-category draft');
await publicStatus('ci-006a',404);
let row = await adminRow('CI-006A'); assert.equal(row.status,'draft');
assert.equal((await request('/admin/products/create',form)).status,200,'duplicate slug/SKU rejected');
response = await request(`/admin/products/edit/${row.id}`); assert.equal(response.status,200); html = await response.text();
assert.equal(field(html,'Input.MinimumOrderQuantity'),'2','minimum persisted from create');
const badMin = await request('/admin/products/edit/'+row.id,[['Input.MinimumOrderQuantity','0'],['Input.PersianName','Invalid min'],['Input.Slug','ci-006a'],['Input.CategoryIds',categories[0]],['Input.Revision',field(html,'Input.Revision')],['__RequestVerificationToken',token(html)]]);
assert.equal(badMin.status,200,'zero minimum rejected');
const edit = [['Input.PersianName','CI 006A Edited'],['Input.EnglishName','CI 006A'],['Input.Slug','ci-006a'],['Input.CategoryIds',categories[0]],['Input.CategoryIds',categories[1]],['Input.Revision',field(html,'Input.Revision')],['Input.Description','Edited dummy description'],['__RequestVerificationToken',token(html)]];
assert.equal((await request(`/admin/products/edit/${row.id}`,edit)).status,302,'edit saved');
const stale = await request(`/admin/products/edit/${row.id}`,edit); assert.equal(stale.status,200,'stale edit rejected');
await transition('CI-006A','publish','published'); await publicStatus('ci-006a',200);
const product = await (await fetch(`${base}/api/catalog/ci-006a`)).json();
assert.equal(product.irr,1000,'price remains integer IRR');
assert.equal(product.name,'CI 006A Edited');
assert.equal(product.minimumOrderQuantity,2,'legacy edit omission does not reset stored minimum');
assert.equal(product.variants[0].minimumOrderQuantity,2);
assert.equal((await fetch(base+'/api/catalog/ci-006a/quote?quantity=1')).status,400,'under-minimum API quote rejected');
let moqQuote=await(await fetch(base+'/api/catalog/ci-006a/quote')).json();
assert.equal(moqQuote.quantity,2);assert.equal(moqQuote.totalIrr,2000);

row = await adminRow('CI-006A');
response = await request('/admin/products?handler=Transition',{id:row.id,revision:row.revision,action:'archive'});
assert.equal(response.status,400,'mutation rejects missing CSRF');
await transition('CI-006A','unpublish','draft'); await publicStatus('ci-006a',404);
await transition('CI-006A','deactivate','inactive'); await publicStatus('ci-006a',404);
await transition('CI-006A','activate','draft');
await transition('CI-006A','archive','archived'); await publicStatus('ci-006a',404);
await transition('CI-006A','restore','draft'); await publicStatus('ci-006a',404);
row = await adminRow('CI-006A');
response = await request('/admin/products?handler=Duplicate',{id:row.id,revision:row.revision,__RequestVerificationToken:row.csrf});
assert.equal(response.status,302,'duplicate draft created');
const location = response.headers.get('location'); assert.match(location,/\/admin\/products\/edit\/\d+/i);
html = await (await request(location)).text();
assert.equal(field(html,'Input.MinimumOrderQuantity'),'2','duplicate inherits product minimum');
const copySlug = field(html,'Input.Slug'); assert.match(copySlug,/^ci-006a-copy-/); await publicStatus(copySlug,404);
response = await request(`/admin/products?categoryId=${categories[1]}&status=draft&availability=out-of-stock`);
assert.equal(response.status,200); assert.ok((await response.text()).includes('CI-006A'));
console.log('PASS: 006-A shared editor, multi-category draft, stable URL, edit, duplicate, status transitions, CSRF, filters and public catalog');
