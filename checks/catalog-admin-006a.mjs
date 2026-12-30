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
const form = [['Input.PersianName','CI 006A Test'],['Input.EnglishName','CI 006A'],['Input.Slug','ci-006a'],['Input.Sku','CI-006A'],['Input.RetailPriceToman','100'],['Input.CategoryIds',categories[0]],['Input.CategoryIds',categories[1]],['Input.Description','Original dummy description'],['__RequestVerificationToken',token(html)]];
assert.equal((await request('/admin/products/create',form)).status,302,'create multi-category draft');
await publicStatus('ci-006a',404);
let row = await adminRow('CI-006A'); assert.equal(row.status,'draft');
assert.equal((await request('/admin/products/create',form)).status,200,'duplicate slug/SKU rejected');
response = await request(`/admin/products/edit/${row.id}`); assert.equal(response.status,200); html = await response.text();
const edit = [['Input.PersianName','CI 006A Edited'],['Input.EnglishName','CI 006A'],['Input.Slug','ci-006a'],['Input.CategoryIds',categories[0]],['Input.CategoryIds',categories[1]],['Input.Revision',field(html,'Input.Revision')],['Input.Description','Edited dummy description'],['__RequestVerificationToken',token(html)]];
assert.equal((await request(`/admin/products/edit/${row.id}`,edit)).status,302,'edit saved');
const stale = await request(`/admin/products/edit/${row.id}`,edit); assert.equal(stale.status,200,'stale edit rejected');
await transition('CI-006A','publish','published'); await publicStatus('ci-006a',200);
const product = await (await fetch(`${base}/api/catalog/ci-006a`)).json();
assert.equal(product.irr,1000,'price remains integer IRR');
assert.equal(product.name,'CI 006A Edited');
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
const copySlug = field(html,'Input.Slug'); assert.match(copySlug,/^ci-006a-copy-/); await publicStatus(copySlug,404);
response = await request(`/admin/products?categoryId=${categories[1]}&status=draft&availability=out-of-stock`);
assert.equal(response.status,200); assert.ok((await response.text()).includes('CI-006A'));
console.log('PASS: 006-A shared editor, multi-category draft, stable URL, edit, duplicate, status transitions, CSRF, filters and public catalog');
