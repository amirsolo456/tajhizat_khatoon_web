import assert from 'node:assert/strict';
import {randomUUID} from 'node:crypto';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL Server only');
const base='http://127.0.0.1:5187',cookies=new Map(),url=(p,q={})=>p+'?'+new URLSearchParams(q);
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>`${k}=${v}`).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function field(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes(`name="${name}"`));assert.ok(m,name);return (m[0].match(/\bvalue="([^"]*)"/)?.[1]??'').replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16))).replace(/&#(\d+);/g,(_,n)=>String.fromCodePoint(Number(n))).replace(/&amp;/g,'&');}
async function page(path,params={}){const r=await request(url(path,params));assert.equal(r.status,200,path);return r.text();}
const warehouses='/admin/inventory/warehouses',adjust='/admin/inventory/adjust',inventory='/admin/inventory',movements='/admin/inventory/movements';
for(const path of [warehouses,adjust,inventory,movements])assert.equal((await request(path)).status,302,'anonymous '+path);
let r=await request('/account/login');assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(await r.text())})).status,302);
async function saveWarehouse(data,editId='',expected=302){const h=await page(warehouses,{editId});assert.equal((await request(url(warehouses,{handler:'Save'}),{editId,'Input.Revision':field(h,'Input.Revision'),...data,__RequestVerificationToken:token(h)})).status,expected);}
async function warehouse(){const h=await page(warehouses,{q:'CI-D-WH'});const m=h.match(/<tr data-warehouse-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(m);return {id:m[1],status:m[2],revision:field(m[3],'revision'),token:token(h)};}
async function warehouseAction(action,expected){const w=await warehouse();assert.equal((await request(url(warehouses,{handler:'Transition'}),{id:w.id,revision:w.revision,action,__RequestVerificationToken:w.token})).status,302);assert.equal((await warehouse()).status,expected);}
await saveWarehouse({'Input.Name':'CI D Warehouse','Input.Code':'CI-D-WH'});const warehouseId=(await warehouse()).id;
await saveWarehouse({'Input.Name':'CI D Duplicate','Input.Code':'CI-D-WH'},'',200);
await saveWarehouse({'Input.Name':'CI D Warehouse Edited','Input.Code':'CI-D-WH'},warehouseId);
await warehouseAction('archive','archived');await warehouseAction('restore','inactive');await warehouseAction('activate','published');
let h=await page('/admin/products/create');const category=h.match(/<select[^>]*name="Input.CategoryIds"[^>]*>[\s\S]*?<option[^>]*value="(\d+)"/);assert.ok(category);
assert.equal((await request('/admin/products/create',{'Input.PersianName':'CI D Product','Input.Slug':'ci-d-product','Input.Sku':'CI-D-SKU','Input.RetailPriceToman':'100','Input.CategoryIds':category[1],__RequestVerificationToken:token(h)})).status,302);
h=await page('/admin/products',{q:'CI-D-SKU'});const p=h.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(p);const productId=p[1];
h=await page('/admin/products/variants',{scopeId:productId});const v=h.match(/<tr data-variant-id="(\d+)" data-status="([^"]+)">/);assert.ok(v);const variantId=v[1];
async function form(kind,quantity,reason='test') {const h=await page(adjust,{variantId,warehouseId});return {VariantId:variantId,WarehouseId:warehouseId,'Input.OperationId':field(h,'Input.OperationId'),'Input.ExpectedVersion':field(h,'Input.ExpectedVersion'),'Input.Kind':kind,'Input.Quantity':String(quantity),'Input.Reason':reason,__RequestVerificationToken:token(h)};}
async function post(data){return (await request(adjust,data)).status;}
async function amounts(physical,reserved=0){const h=await page(inventory,{q:'CI-D-SKU',warehouseId});assert.match(h,new RegExp(`data-variant-id="${variantId}" data-warehouse-id="${warehouseId}" data-physical="${physical}" data-reserved="${reserved}" data-available="${physical-reserved}"`));}
async function history(n){const h=await page(movements,{q:'CI-D-SKU',warehouseId});const rows=[...h.matchAll(/data-movement-id="(\d+)" data-delta="(-?\d+)" data-kind="([^"]+)"/g)];assert.equal(rows.length,n);return rows;}
const first=await form('Intake',10,'CI D initial receipt');const stale=await form('Intake',1,'CI D stale');
assert.equal(await post(first),302);await amounts(10);await history(1);
assert.equal(await post(first),302,'retry succeeds without applying twice');await amounts(10);await history(1);
assert.equal(await post(stale),200,'stale first-balance form rejected');await amounts(10);await history(1);
const a=await form('Intake',1,'CI D concurrent A'),b=await form('Intake',1,'CI D concurrent B');const outcomes=await Promise.all([post(a),post(b)]);assert.deepEqual(outcomes.sort(),[200,302],'one rowversion change accepted');await amounts(11);await history(2);
const same=await form('Intake',1,'CI D duplicate concurrent');const duplicates=await Promise.all([post(same),post(same)]);assert.deepEqual(duplicates,[302,302],'idempotent concurrent duplicate');await amounts(12);await history(3);
const tampered={...same,'Input.Quantity':'2'};assert.equal(await post(tampered),200);await amounts(12);
assert.equal(await post(await form('Reduction',3,'CI D shipped')),302);await amounts(9);
assert.equal(await post(await form('Adjustment',-2,'CI D count correction')),302);await amounts(7);const rows=await history(5);assert.ok(rows.some(x=>x[3]==='Reduction'&&x[2]==='-3'));assert.ok(rows.some(x=>x[3]==='Adjustment'&&x[2]==='-2'));
assert.equal(await post(await form('Reduction',8,'invalid')),200);assert.equal(await post(await form('Intake',0,'invalid')),200);assert.equal(await post(await form('Adjustment',1,'')),200);await amounts(7);await history(5);
const missing=await form('Intake',1,'missing csrf');delete missing.__RequestVerificationToken;assert.equal(await post(missing),400);
await warehouseAction('archive','published'); // stocked warehouse cannot be deactivated or archived
h=await page('/admin/products',{q:'CI-D-SKU'});const row=h.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.equal((await request('/admin/products?handler=Transition',{id:productId,revision:field(row[3],'revision'),action:'publish',__RequestVerificationToken:token(h)})).status,302);
const quote=await (await fetch(base+url('/api/catalog/ci-d-product/quote',{variantId,quantity:1}))).json();assert.equal(quote.availableQuantity,7,'storefront inventory synchronized');
console.log('PASS: 006-D warehouse CRUD, first receipt, duplicate and concurrent submissions, intake/reduction/adjustment, immutable history routes and storefront quantity');

// Real SQL + HTTP discovery fixture: the inventory created above remains
// unchanged. No fake product(s), no test mutation of a production database.
const tiers='/admin/pricing/tiers';
async function discovery(expected){
    const h=await(await fetch(base+'/')).text();
    const group=h.match(/<section[^>]*data-tier-products(?:[\s=>])[\s\S]*?<\/section>/)?.[0]??'';
    assert.equal(group.includes('/product/ci-d-product?variantId='+variantId),expected,'homepage shows only a reachable qualifying variant');
    assert.doesNotMatch(group,/\/product\/ci-c-test\?/,'zero-stock tiered product excluded');
    const detail=await(await fetch(base+url('/product/ci-d-product',{variantId,quantity:1}))).text();
    assert.equal(detail.includes('data-detail-tier-intro'),expected,'detail label uses exactly same qualifying variant');
    if(expected){
        assert.match(group,/data-tier-price-card="true"/);
        assert.match(group,/tier-price-unit-label/);
        assert.match(detail,/data-quote-unit-irr="1000"/);
    }
    const product=await(await fetch(base+'/api/catalog/ci-d-product')).json();
    assert.equal(product.irr,1000,'ordinary price contract unchanged');
    assert.equal(Object.hasOwn(product,'tierDiscoveryVariantId'),false,'internal discovery marker not in JSON');
}
async function savedTier(){
    const h=await page(tiers,{variantId});
    const row=h.match(/<tr data-tier-id="(\d+)" data-min="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);
    assert.ok(row,'real persisted test tier');
    return {id:row[1],minimum:Number(row[2]),status:row[3],revision:field(row[4],'revision'),token:token(h)};
}
async function saveDiscoveryTier(min,max,toman,{id='',from='',to=''}={}){
    const h=await page(tiers,{variantId,editId:id});
    assert.equal((await request(url(tiers,{handler:'Save'}),{variantId,editId:id,'Input.Revision':field(h,'Input.Revision'),'Input.MinimumQuantity':String(min),'Input.MaximumQuantity':max==null?'':String(max),'Input.PriceToman':String(toman),'Input.ValidFromUtc':from,'Input.ValidToUtc':to,__RequestVerificationToken:token(h)})).status,302,'save discovery test tier');
}
async function transitionTier(action,status){
    const t=await savedTier();
    assert.equal((await request(url(tiers,{handler:'Transition'}),{variantId,id:t.id,revision:t.revision,action,__RequestVerificationToken:t.token})).status,302);
    assert.equal((await savedTier()).status,status);
}
await discovery(false); // no tiers
await saveDiscoveryTier(2,4,90,{from:'2099-01-01T00:00:00'});
await discovery(false); // future
const discoveryId=(await savedTier()).id;
await saveDiscoveryTier(2,4,90,{id:discoveryId,to:'2000-01-01T00:00:00'});
await discovery(false); // expired
await saveDiscoveryTier(2,4,100,{id:discoveryId});await discovery(false); // equal
await saveDiscoveryTier(2,4,110,{id:discoveryId});await discovery(false); // premium
await saveDiscoveryTier(8,9,90,{id:discoveryId});await discovery(false); // insufficient stock
await saveDiscoveryTier(2,4,90,{id:discoveryId});await discovery(true);
const lower=await(await fetch(base+url('/api/catalog/ci-d-product/quote',{variantId,quantity:5}))).json();
assert.equal(lower.unitIrr,900);assert.equal(lower.totalIrr,4500);assert.equal(lower.availableQuantity,7);
await transitionTier('deactivate','inactive');await discovery(false);
await transitionTier('activate','published');await discovery(true);
await transitionTier('archive','archived');await discovery(false);
await transitionTier('restore','inactive');await discovery(false);
await transitionTier('activate','published');await discovery(true); // leave a real browser fixture
console.log('PASS: homepage tier discovery follows actual admin-managed current prices, sold stock, archive/activation and exact HTTP quote; no hidden JSON change');
