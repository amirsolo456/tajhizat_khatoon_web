import assert from 'node:assert/strict';
const base = process.argv[2] || 'http://127.0.0.1:5187';
async function get(path,status=200){
  const res = await fetch(base+path);
  assert.equal(res.status,status,path);
  return (await res.text()).replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16)));
}
const home = await get('/');
assert.match(home,/dir="rtl"/);
assert.match(home,/class="home-hero"/);
assert.match(home,/images\/home\/equipment\.webp/);
const items = JSON.parse(await get('/api/catalog'));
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
for(const path of ['/theme.css','/pasture.svg','/vazir.woff2','/images/home/equipment.webp','/images/home/shearing.webp','/images/home/housing.webp']) await get(path);
console.log('Passed catalog, routes, prices, search, showcase and assets for '+items.length+' products');
