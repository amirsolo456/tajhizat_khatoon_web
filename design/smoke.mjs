import assert from 'node:assert/strict';
const base = process.argv[2] || 'http://127.0.0.1:5187';
async function get(path,status=200){
  const res = await fetch(base+path);
  assert.equal(res.status,status,path);
  return (await res.text()).replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16)));
}
assert.match(await get('/'),/dir="rtl"/);
const items = JSON.parse(await get('/api/catalog?pageSize=100'));
const page = await fetch(base+'/api/catalog?pageSize=1');
assert.equal((await page.json()).length, 1);
assert.ok(Number(page.headers.get('x-total-count')) >= items.length);
assert.equal(page.headers.get('x-page'), '1');
if(process.argv[3]!=='production'){
  const guest = await fetch(base+'/admin',{redirect:'manual'});
  assert.equal(guest.status,302);
  assert.match(guest.headers.get('location') ?? '',/\/account\/login/i);
  assert.match(await get('/'),/content="noindex"/);
}
assert.equal(new Set(items.map(p=>p.category.slug)).size,9);
assert.equal(new Set(items.map(p=>p.slug)).size,items.length);
const list = await get('/products');
for(const p of items){
  const path = '/product/'+p.slug;
  assert.ok(list.includes(path));
  assert.ok((await get('/category/'+p.category.slug)).includes(path));
  assert.ok((await get('/products?q='+p.sku)).includes(path));
  const html = await get(path);
  assert.ok(html.includes(p.name));
  assert.ok(html.includes((p.irr/10).toLocaleString('fa-IR')));
}
assert.match(await get('/products?q=سرنگ'),/injector-5/);
assert.doesNotMatch(await get('/products?q=absent'),/href="\/product\//);
for(const path of ['/product/missing','/category/missing','/api/catalog/missing']) await get(path,404);
await get('/components',process.argv[3]==='production'?404:200);
for(const path of ['/theme.css','/pasture.svg','/vazir.woff2']) await get(path);
console.log('Passed catalog, routes, prices, search, showcase and assets for '+items.length+' products');
