import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {execFileSync} from 'node:child_process';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL only');
const base='http://127.0.0.1:5187';
function session(){const cookies=new Map();return {cookies,request:async(path,fields)=>{
    const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');
    const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:fields instanceof FormData?fields:new URLSearchParams(fields)}:{})});
    for(const c of r.headers.getSetCookie()){const pair=c.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}
    return r;
}}}
const sql=mode=>execFileSync('dotnet',['run','--project','checks/Store.Checks/Store.Checks.csproj','--configuration','Release','--no-build','--','--cart-'+mode+'-sql'],{encoding:'utf8'});
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
async function page(s,path){const r=await s.request(path);assert.equal(r.status,200,path);return r.text();}
async function product(slug){const r=await fetch(base+'/api/catalog/'+slug);assert.equal(r.status,200);return r.json();}
function state(h){const rows=[...h.matchAll(/<article\b[^>]*data-cart-variant="(\d+)"[^>]*data-cart-quantity="(\d+)"[^>]*data-cart-eligible="(true|false)"[^>]*>/g)].map(m=>({id:Number(m[1]),quantity:Number(m[2]),eligible:m[3]==='true',tag:m[0]}));const count=Number(h.match(/data-cart-count="(\d+)"/)?.[1]);assert.equal(count,rows.reduce((n,r)=>n+r.quantity,0),'header contains total units');return rows;}
async function cart(s){const r=await s.request('/cart');assert.equal(r.status,200);assert.match(r.headers.get('cache-control'),/no-store/);return state(await r.text());}
async function add(s,p,v,qty,extra={}){const h=await page(s,'/product/'+p.slug);return s.request('/cart?handler=Add',{variantId:v.id,quantity:qty,productSlug:p.slug,__RequestVerificationToken:token(h),...extra});}
async function change(s,handler,id,qty){let h=await page(s,'/cart');if(!h.includes('__RequestVerificationToken'))h=await page(s,'/product/injector-5');return s.request('/cart?handler='+handler,{variantId:id,...(qty!==undefined?{quantity:qty}:{}),__RequestVerificationToken:token(h)});}
async function signIn(s,phone){let h=await page(s,'/customer/login');let r=await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)});
    // Existing 007 tests share the same loopback IP; wait for its rate-limit window rather than bypass it.
    if(r.status===429){await new Promise(r=>setTimeout(r,61000));h=await page(s,'/customer/login');r=await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)});}
    assert.equal(r.status,302,'OTP request');const full='+98'+phone.slice(1);
    const value=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith(full+' ')).at(-1)?.split(' ')[1];assert.match(value??'',/^\d{6}$/);
    h=await page(s,'/customer/verify');r=await s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(h)});if(r.status===429){await new Promise(r=>setTimeout(r,61000));h=await page(s,'/customer/verify');r=await s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(h)});}assert.equal(r.status,302);assert.equal(r.headers.get('location'),'/');
}
async function logout(s){const h=await page(s,'/customer');const r=await s.request('/customer/logout',{__RequestVerificationToken:token(h)});assert.equal(r.status,302);}
sql('prepare');const before=sql('snapshot').match(/CART-STOCK:([A-F0-9]+)/)[1];
// Exercise the real media uploader and verify the cart consumes that same dedicated thumbnail.
const admin=session();let adminHtml=await page(admin,'/account/login');assert.equal((await admin.request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(adminHtml)})).status,302);
adminHtml=await page(admin,'/admin/products?q=KH-101');const productId=adminHtml.match(/<tr data-product-id="(\d+)"/)[1];const mediaPath='/admin/media/product/'+productId;
adminHtml=await page(admin,mediaPath);const revision=adminHtml.match(/<input[^>]*name="Input.Revision"[^>]*value="([^"]+)"/)[1];
const file=new FormData();file.set('Input.Revision',revision);file.set('Input.Alt','Synthetic cart photo');file.set('Input.Order','0');file.set('Input.Featured','true');file.set('Input.File',new Blob([Buffer.from('UklGRkwAAABXRUJQVlA4IEAAAADQAwCdASpAAEAAPm02mEkkIqKhIggAgA2JaQB2AAAgbqagCvELcgAA/ueL///Abr4tpl//87B/Zv70eAAAAAAA','base64')]),'cart.webp');file.set('__RequestVerificationToken',token(adminHtml));
assert.equal((await admin.request(mediaPath+'?handler=Save',file)).status,302);
const a=await product('injector-5'),b=await product('shears-500'),multi=await product('ci-c-test'),blade=await product('blade-13'),heater=await product('heater-fan');
const va=a.variants[0],vb=b.variants[0],vnew=multi.variants.find(v=>v.sku==='CI-C-NEW'),vroot=multi.variants.find(v=>v.sku==='CI-C-ROOT');assert.ok(vnew&&vroot);assert.ok(va.availableQuantity>=10);
const guest=session(),other=session();assert.deepEqual(await cart(guest),[]);assert.ok(!guest.cookies.has('Khatoon.Cart'),'empty GET not issued cookie');
assert.equal((await guest.request('/cart?handler=Add',{variantId:va.id,quantity:1,productSlug:a.slug})).status,400,'CSRF required');
const h=await page(guest,'/product/'+a.slug);assert.ok(h.includes('add-to-cart'));const guestToken=guest.cookies.get('Khatoon.Cart');assert.ok(guestToken&&guestToken.length>64,'opaque protected browser cookie');
const quoteResponse=await guest.request('/cart?handler=Quote',{variantId:va.id,quantity:2,productSlug:a.slug,__RequestVerificationToken:token(h)});assert.equal(quoteResponse.status,302);const quoteUrl=new URL(quoteResponse.headers.get('location'),base);assert.equal(quoteUrl.pathname.toLowerCase(),'/product/injector-5');assert.equal(quoteUrl.searchParams.get('variantId'),String(va.id));assert.equal(quoteUrl.searchParams.get('quantity'),'2');assert.ok(!quoteUrl.searchParams.has('__RequestVerificationToken')); 
assert.deepEqual(await cart(guest),[],'view/quote does not create line');
for(const q of [0,-1,va.availableQuantity+1]){assert.equal((await add(guest,a,va,q)).status,302);assert.deepEqual(await cart(guest),[],'invalid add does not change cart');}
assert.equal((await add(guest,a,va,1,{productSlug:b.slug})).status,302);assert.deepEqual(await cart(guest),[],'variant must match submitted product');
assert.equal((await add(guest,a,va,2,{priceIrr:1,customerId:999,cartId:999})).status,302);let rows=await cart(guest);assert.equal(rows.length,1);assert.equal(rows[0].quantity,2);assert.match(rows[0].tag,new RegExp('data-cart-unit-irr="'+va.retailIrr+'"'),'server price only');assert.ok(a.cardImage?.thumbnailUrl&&(await page(guest,'/cart')).includes(a.cardImage.thumbnailUrl),'real product thumbnail displayed');assert.equal((await fetch(base+a.cardImage.thumbnailUrl)).headers.get('content-type'),'image/webp');const reopened=session();reopened.cookies.set('Khatoon.Cart',guest.cookies.get('Khatoon.Cart'));assert.equal((await cart(reopened))[0].quantity,2,'cart persisted across browser session with cookie');
assert.deepEqual(await cart(other),[]);await change(other,'Remove',va.id);assert.equal((await cart(guest))[0].quantity,2,'other browser cannot modify owner cart');
const forged=session();forged.cookies.set('Khatoon.Cart',guestToken.slice(0,-2)+'xx');assert.deepEqual(await cart(forged),[],'tampered guest token cannot access cart');forged.cookies.set('Khatoon.Cart','not-a-protected%token');assert.deepEqual(await cart(forged),[],'malformed token fails closed');
await add(guest,a,va,1);assert.equal((await cart(guest))[0].quantity,3,'same SKU combines');
const postToken=token(await page(guest,'/cart'));await Promise.all([1,2].map(()=>guest.request('/cart?handler=Increase',{variantId:va.id,__RequestVerificationToken:postToken})));assert.equal((await cart(guest))[0].quantity,5,'serialized concurrent increments');
await change(guest,'Decrease',va.id);assert.equal((await cart(guest))[0].quantity,4);await change(guest,'Set',va.id,5);assert.equal((await cart(guest))[0].quantity,5);
await change(guest,'Set',va.id,9999);assert.equal((await cart(guest))[0].quantity,5,'stock gate');
await add(guest,multi,vnew,2);await add(guest,multi,vroot,1);rows=await cart(guest);assert.equal(rows.length,3);assert.equal(rows.find(r=>r.id===vnew.id).quantity,2);assert.match(rows.find(r=>r.id===vnew.id).tag,/data-cart-unit-irr="900"/);assert.ok(rows.some(r=>r.id===vroot.id),'separate variants of same product');
await change(guest,'Remove',vnew.id);await change(guest,'Remove',vroot.id);assert.equal((await cart(guest)).length,1);
const zero=(await(await fetch(base+'/api/catalog?pageSize=100')).json()).find(p=>p.availableQuantity===0);assert.ok(zero);const zp=await product(zero.slug);await add(guest,zp,zp.variants.find(v=>v.availableQuantity===0),1);assert.equal((await cart(guest)).length,1);
await signIn(guest,'09120000011');assert.ok(!guest.cookies.has('Khatoon.Cart'));assert.equal((await cart(guest))[0].quantity,5,'guest cart transferred after OTP');
await logout(guest);assert.deepEqual(await cart(guest),[],'logout hides customer cart');
const returning=session();await add(returning,a,va,7);await add(returning,b,vb,1);const staleCookie=returning.cookies.get('Khatoon.Cart');sql('resend');await signIn(returning,'09120000011');
rows=await cart(returning);assert.equal(rows.length,2);assert.equal(rows.find(r=>r.id===va.id).quantity,12,'merged quantities retained even over stock');assert.match(rows.find(r=>r.id===va.id).tag,/data-cart-review="true"/);assert.ok(!returning.cookies.has('Khatoon.Cart'));
const replay=session();replay.cookies.set('Khatoon.Cart',staleCookie);assert.deepEqual(await cart(replay),[],'merged guest token cannot expose customer or old cart');
await change(returning,'Set',va.id,8);assert.match((await cart(returning)).find(r=>r.id===va.id).tag,/data-cart-review="false"/);await change(returning,'Increase',va.id);assert.equal((await cart(returning)).find(r=>r.id===va.id).quantity,9);
const second=session();await signIn(second,'09120000012');assert.deepEqual(await cart(second),[]);await change(second,'Remove',va.id);assert.equal((await cart(returning)).find(r=>r.id===va.id).quantity,9,'other customer cannot access cart');
await add(returning,heater,heater.variants[0],1);sql('disable');rows=await cart(returning);assert.equal(rows.find(r=>r.id===heater.variants[0].id).eligible,false,'disabled publication remains clearly marked');await change(returning,'Increase',heater.variants[0].id);assert.equal((await cart(returning)).find(r=>r.id===heater.variants[0].id).quantity,1);await change(returning,'Remove',heater.variants[0].id);sql('enable');
const expired=session();await add(expired,blade,blade.variants[0],1);const expiredCookie=expired.cookies.get('Khatoon.Cart');sql('expire');assert.deepEqual(await cart(expired),[],'expired guest hidden');await add(expired,blade,blade.variants[0],2);assert.equal((await cart(expired))[0].quantity,2);assert.notEqual(expired.cookies.get('Khatoon.Cart'),expiredCookie,'expired guest rotated, not resurrected');
const after=sql('snapshot').match(/CART-STOCK:([A-F0-9]+)/)[1];assert.equal(after,before,'no stock, reservation, rowversion or movement changes');sql('check');
console.log('PASS: 008-A CSRF, isolation, server price, exact variant, add/set/increase/decrease/remove, stock gate, parallel updates, OTP merge and review, persisted customer cart, logout, expiry and immutable inventory');
