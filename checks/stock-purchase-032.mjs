import assert from 'node:assert/strict';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL only');
const base='http://127.0.0.1:5192',path='/admin/inventory/purchases',cookies=new Map();
async function req(p,fields){
 const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');
 const r=await fetch(base+p,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});
 for(const c of r.headers.getSetCookie()){const pair=c.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}
 return r;
}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function fld(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(x=>x[0].includes('name="'+name+'"'));assert.ok(m,name);return (m[0].match(/\bvalue="([^"]*)"/)?.[1]??'').replace(/&#x([0-9a-f]+);/gi,(_,n)=>String.fromCodePoint(parseInt(n,16))).replace(/&#(\d+);/g,(_,n)=>String.fromCodePoint(Number(n))).replace(/&amp;/g,'&');}
assert.equal((await req(path)).status,302,'anonymous cannot access invoice page');
let h=await (await req('/account/login')).text();
assert.equal((await req('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(h)})).status,302);
let r=await req(path);assert.equal(r.status,200);h=await r.text();
const v=h.match(/<select[^>]*name="VariantId"[^>]*>[\s\S]*?<option[^>]*value="(\d+)"/),w=h.match(/<select[^>]*name="WarehouseId"[^>]*>[\s\S]*?<option[^>]*value="(\d+)"/);
assert.ok(v,'variant options');assert.ok(w,'warehouse options');
const header={'Input.OperationId':fld(h,'Input.OperationId'),'Input.PurchaseDate':fld(h,'Input.PurchaseDate'),'Input.SupplierName':'CI-only HTTP supplier','Input.SupplierInvoiceNumber':'CI HTTP 032',VariantId:v[1],WarehouseId:w[1],__RequestVerificationToken:token(h)};
r=await req(path+'?handler=Add',header);assert.equal(r.status,200);h=await r.text();
const row={...header,__RequestVerificationToken:token(h),'Input.Lines[0].VariantId':fld(h,'Input.Lines[0].VariantId'),'Input.Lines[0].WarehouseId':fld(h,'Input.Lines[0].WarehouseId'),'Input.Lines[0].ExpectedVersion':fld(h,'Input.Lines[0].ExpectedVersion'),'Input.Lines[0].Quantity':'2','Input.Lines[0].UnitCostToman':'۳٬۷۰۰'};
const noCsrf={...row};delete noCsrf.__RequestVerificationToken;assert.equal((await req(path+'?handler=Post',noCsrf)).status,400);
await req(path+'?handler=Post',{...row,'Input.Lines[0].Quantity':'0'}).then(x=>assert.equal(x.status,200));
r=await req(path+'?handler=Post',row);assert.equal(r.status,302,'first receipt');
const location=r.headers.get('location');assert.ok(location?.includes('receipt='));
assert.equal((await req(path+'?handler=Post',row)).status,302,'identical retry successfully no-op');
assert.equal((await req(path+'?handler=Post',{...row,'Input.Lines[0].UnitCostToman':'3701'})).status,200,'changed replay rejected');
r=await req(location);assert.equal(r.status,200);h=await r.text();assert.match(h,/CI-only HTTP supplier/);assert.match(h,/7,400/);
console.log('PASS: actual AdminOnly HTTP receipt page, selection and Persian price, CSRF, save and exact retry, changed replay, details.');
