import assert from 'node:assert/strict';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL Server only');
const base='http://127.0.0.1:5187',cookies=new Map();
const url=(path,params={})=>path+'?'+new URLSearchParams(params);
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>`${k}=${v}`).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function field(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes(`name="${name}"`));assert.ok(m,name);return m[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
async function page(path,params={}){const r=await request(url(path,params));assert.equal(r.status,200,path);return r.text();}
let r=await request('/admin/pricing');assert.equal(r.status,302);
for(const path of ['/admin/pricing/tiers','/admin/products/variants'])assert.equal((await request(path)).status,302);
r=await request('/account/login');assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(await r.text())})).status,302);
let html=await page('/admin/products/create');const category=html.match(/<select[^>]*name="Input.CategoryIds"[^>]*>[\s\S]*?<option[^>]*value="(\d+)"/);assert.ok(category);
assert.equal((await request('/admin/products/create',{'Input.PersianName':'CI C Test','Input.Slug':'ci-c-test','Input.Sku':'CI-C-ROOT','Input.RetailPriceToman':'150','Input.CategoryIds':category[1],__RequestVerificationToken:token(html)})).status,302);
html=await page('/admin/products',{q:'CI-C-ROOT'});let product=html.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(product);const scopeId=product[1],variants='/admin/products/variants',tiers='/admin/pricing/tiers';
async function variant(sku){const h=await page(variants,{scopeId,q:sku});const m=h.match(/<tr data-variant-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(m,sku);return {id:m[1],status:m[2],revision:field(m[3],'revision'),token:token(h)};}
async function saveVariant(data,editId='',expected=302){const h=await page(variants,{scopeId,editId});assert.equal((await request(url(variants,{handler:'Save'}),{scopeId,editId,'Input.Revision':field(h,'Input.Revision'),...data,__RequestVerificationToken:token(h)})).status,expected);}
const root=await variant('CI-C-ROOT');
const newVariantForm=await page(variants,{scopeId});
assert.doesNotMatch(newVariantForm,/<input[^>]*name="Input\.Sku"/i,'standard variant create has no SKU field');
// Test concurrent automatic variants with distinct model values and no manual SKU.
const autoVariantToken=token(newVariantForm);
const autoVariants=await Promise.all(['a','b'].map(suffix=>request(url(variants,{handler:'Save'}),{scopeId,
    'Input.Model':'CI Auto Variant '+suffix,'Input.RetailToman':'100',__RequestVerificationToken:autoVariantToken})));
assert.ok(autoVariants.every(r=>r.status===302),'concurrent automatic variants succeed');
const autoVariantRows=await page(variants,{scopeId,q:'CI Auto Variant'});
const autoVariantCodes=[...autoVariantRows.matchAll(/<td dir="ltr">(KHT-[A-F0-9]{20})<\/td>/g)].map(m=>m[1]);
assert.equal(autoVariantCodes.length,2,'two persisted generated variant SKUs');
assert.equal(new Set(autoVariantCodes).size,2,'distinct automatic variant SKUs');
const autoVariant=await variant(autoVariantCodes[0]);
await saveVariant({'Input.Sku':'CI-ILLEGAL-RENAME','Input.RetailToman':'100'},autoVariant.id,200);
await saveVariant({'Input.Model':'CI Auto Variant Updated','Input.RetailToman':'100'},autoVariant.id);
assert.equal((await variant(autoVariantCodes[0])).id,autoVariant.id,'edit without SKU retains exact persisted code');

await saveVariant({'Input.Sku':'CI-C-NEW','Input.Model':'Synthetic 5L','Input.Capacity':'5','Input.RetailToman':'100'});
let v=await variant('CI-C-NEW');
await saveVariant({'Input.Sku':'CI-C-ROOT','Input.RetailToman':'100'},'',200);
await saveVariant({'Input.Sku':'CI-C-NEW','Input.RetailToman':'0'},v.id,200);
await saveVariant({'Input.Sku':'CI-C-NEW','Input.Model':'Synthetic Edited','Input.Capacity':'5','Input.RetailToman':'100.1'},v.id);
await saveVariant({'Input.Sku':'CI-C-NEW','Input.Model':'Synthetic Edited','Input.Capacity':'5','Input.RetailToman':'100'},v.id);
for(const code of autoVariantCodes){
    const row=await variant(code);
    assert.equal((await request(url(variants,{handler:'Transition'}),{scopeId,id:row.id,revision:row.revision,action:'archive',__RequestVerificationToken:row.token})).status,302);
    assert.equal((await variant(code)).status,'archived');
}
await saveVariant({'Input.Sku':autoVariantCodes[0],'Input.RetailToman':'100'},'',200);

const variantId=v.id;
async function tier(min,vid=variantId){const h=await page(tiers,{variantId:vid});const m=[...h.matchAll(/<tr data-tier-id="(\d+)" data-min="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/g)].find(x=>x[2]===String(min));assert.ok(m,`tier ${min}`);return {id:m[1],status:m[3],revision:field(m[4],'revision'),token:token(h)};}
async function saveTier(min,max,toman,{vid=variantId,expected=302,editId='',from='',to=''}={}){const h=await page(tiers,{variantId:vid,editId});assert.equal((await request(url(tiers,{handler:'Save'}),{variantId:vid,editId,'Input.Revision':field(h,'Input.Revision'),'Input.MinimumQuantity':String(min),'Input.MaximumQuantity':max==null?'':String(max),'Input.PriceToman':String(toman),'Input.ValidFromUtc':from,'Input.ValidToUtc':to,__RequestVerificationToken:token(h)})).status,expected,`tier ${min}`);}
async function tierAction(min,action,status){const t=await tier(min);assert.equal((await request(url(tiers,{handler:'Transition'}),{variantId,id:t.id,revision:t.revision,action,__RequestVerificationToken:t.token})).status,302);assert.equal((await tier(min)).status,status);}
await saveTier(1,1,100);await saveTier(2,4,90);await saveTier(5,9,80);await saveTier(10,null,70);
await saveTier(4,6,75,{expected:200});await saveTier(20,19,65,{expected:200});await saveTier(20,null,0,{expected:200});await saveTier(20,null,'922337203685477580.8',{expected:200});
await saveTier(20,null,65,{vid:root.id,from:'2099-01-02T00:00:00',to:'2099-01-01T00:00:00',expected:200});
await saveTier(20,null,65,{vid:root.id,from:'2099-01-01T00:00:00'});
const two=await tier(2);await saveTier(2,4,90,{editId:two.id});
assert.equal((await request('/api/catalog/ci-c-test/quote?quantity=2')).status,404,'draft quote private');
html=await page('/admin/products',{q:'CI-C-ROOT'});product=html.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);
assert.equal((await request('/admin/products?handler=Transition',{id:scopeId,revision:field(product[3],'revision'),action:'publish',__RequestVerificationToken:token(html)})).status,302);
async function quote(id,qty,status=200){const res=await fetch(base+url('/api/catalog/ci-c-test/quote',{variantId:id,quantity:qty}));assert.equal(res.status,status,`quote ${id}/${qty}`);return status===200?await res.json():null;}
for(const [qty,toman] of [[1,100],[2,90],[4,90],[5,80],[9,80],[10,70]]){const q=await quote(variantId,qty);assert.equal(q.unitIrr,toman*10);assert.equal(q.totalIrr,toman*10*qty);assert.equal(q.availableQuantity,0);}
assert.equal((await quote(root.id,20)).unitIrr,1500,'future price ignored');await quote(variantId,0,400);await quote(999999,1,404);
const publicHtml=await (await fetch(base+url('/product/ci-c-test',{variantId,quantity:5}))).text();assert.match(publicHtml,/data-quote-unit-irr="800"/);assert.match(publicHtml,/data-quote-total-irr="4000"/);assert.match(publicHtml,/product-price-tiers/);assert.doesNotMatch(publicHtml,/CI-C-NEW|CI-C-ROOT/,'customer product page does not display internal SKU');
// Effective finite last range extends virtually; a subsequent configured
// range replaces it without duplicates or altering the intermediate ranges.
const last=await tier(10);await saveTier(10,12,70,{editId:last.id});
assert.equal((await quote(variantId,13)).unitIrr,700);assert.equal((await quote(variantId,2147483647)).unitIrr,700);
const tailHtml=await(await fetch(base+url('/product/ci-c-test',{variantId,quantity:13}))).text();
assert.match(tailHtml,/data-derived-tier="true"/);assert.match(tailHtml,/data-quote-unit-irr="700"/);assert.match(tailHtml,/data-quote-total-irr="9100"/);
await saveTier(13,15,65);assert.equal((await quote(variantId,16)).unitIrr,650);
await tierAction(13,'deactivate','inactive');assert.equal((await quote(variantId,16)).unitIrr,700);
await tierAction(13,'archive','archived');
await saveTier(10,null,70,{editId:last.id});
const firstTier=await tier(1);await saveTier(1,1,110,{editId:firstTier.id});
const effectiveProduct=await(await fetch(base+'/api/catalog/ci-c-test')).json();
assert.equal(effectiveProduct.irr,1100,'detail default unit not stale raw retail');
const search=await(await fetch(base+'/api/catalog?q=CI-C-ROOT')).json();
assert.equal(search.find(p=>p.slug==='ci-c-test').irr,1100,'list and search price match initial server quote');
await saveTier(1,1,100,{editId:firstTier.id});
console.log('PASS: finite tail HTTP quote, virtual displayed tail, next configured tier replacement, inactive tail removal and actual default card/list price');
await tierAction(2,'deactivate','inactive');assert.equal((await quote(variantId,2)).unitIrr,1000);await tierAction(2,'activate','published');await tierAction(2,'archive','archived');await tierAction(2,'restore','inactive');await tierAction(2,'activate','published');assert.equal((await quote(variantId,2)).unitIrr,900);
async function variantAction(sku,action,expectedStatus){const row=await variant(sku);assert.equal((await request(url(variants,{handler:'Transition'}),{scopeId,id:row.id,revision:row.revision,action,__RequestVerificationToken:row.token})).status,302);assert.equal((await variant(sku)).status,expectedStatus);}
await variantAction('CI-C-NEW','archive','archived');await quote(variantId,1,404);await variantAction('CI-C-ROOT','deactivate','published'); // cannot hide last sellable variant of published product
await variantAction('CI-C-NEW','restore','inactive');await variantAction('CI-C-NEW','activate','published');assert.equal((await quote(variantId,2)).unitIrr,900);
console.log('PASS: 006-C variants, SKU uniqueness, exact toman/rial, non-overlap, dates, 1/2/5/10 pricing, storefront quote and archive/restore');
