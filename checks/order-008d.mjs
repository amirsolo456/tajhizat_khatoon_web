import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {execFileSync} from 'node:child_process';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||process.env.Orders__EnableRehearsal!=='true')throw new Error('Disposable SQL only');
const base='http://127.0.0.1:5187';
function session(){const cookies=new Map();return {cookies,request:async(path,fields)=>{
    const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');
    const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});
    for(const c of r.headers.getSetCookie()){const pair=c.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}
    return r;
}}}
const sql=(mode,prefix='order')=>execFileSync('dotnet',['run','--project','checks/Store.Checks/Store.Checks.csproj','--configuration','Release','--no-build','--','--'+prefix+'-'+mode+'-sql'],{encoding:'utf8'});
const state=()=>JSON.parse(sql('state').match(/ORDER-STATE:(.+)/)[1]);
const physical=s=>s.balances.reduce((n,b)=>n+b.physical,0),held=s=>s.balances.reduce((n,b)=>n+b.reserved,0);
const decode=s=>(s??'').replace(/&#x([0-9a-f]+);/gi,(_,h)=>String.fromCodePoint(parseInt(h,16))).replace(/&#(\d+);/g,(_,n)=>String.fromCodePoint(Number(n))).replace(/&amp;/g,'&');
function field(h,name,optional=false){const tag=[...h.matchAll(/<input\b[^>]*>/g)].map(x=>x[0]).find(x=>x.includes('name="'+name+'"'));if(!optional)assert.ok(tag,'field '+name);return decode(tag?.match(/value="([^"]*)"/)?.[1]);}
const token=h=>field(h,'__RequestVerificationToken');
async function page(s,path){const r=await s.request(path);assert.equal(r.status,200,path);assert.match(r.headers.get('cache-control')??'',/no-store/);return r.text();}
async function signIn(s,phone){
    const h=await page(s,'/customer/login');let r=await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)});assert.equal(r.status,302);
    const otp=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith('+98'+phone.slice(1)+' ')).at(-1)?.split(' ')[1];assert.match(otp,/^\d{6}$/);
    const v=await page(s,'/customer/verify');r=await s.request('/customer/verify',{Code:otp,__RequestVerificationToken:token(v)});assert.equal(r.status,302);
}
async function address(s,label,id='0',revision=''){
    const h=await page(s,'/customer/addresses?add=true');
    const r=await s.request('/customer/addresses?handler=Save',{'Input.Id':id,'Input.Revision':revision,'Input.Title':label,'Input.RecipientName':'CI receiver','Input.RecipientPhone':'09120000099','Input.Province':'Zanjan','Input.City':'Zanjan','Input.AddressLine':label+' CI test only','Input.PostalCode':'0123456789',__RequestVerificationToken:token(h)});
    assert.equal(r.status,302);
}
const p=await(await fetch(base+'/api/catalog/ci-c-test')).json(),variant=p.variants.find(v=>v.sku==='CI-C-NEW');assert.ok(variant);
async function add(s,n){const h=await page(s,'/product/ci-c-test?variantId='+variant.id);assert.equal((await s.request('/cart?handler=Add',{variantId:String(variant.id),quantity:String(n),productSlug:p.slug,__RequestVerificationToken:token(h)})).status,302);}
async function checkout(s){
    let h=await page(s,'/cart');
    if(h.includes('data-cart-price-warning')){assert.equal((await s.request('/cart?handler=AcknowledgePrices',{quoteToken:field(h,'quoteToken'),__RequestVerificationToken:token(h)})).status,302);h=await page(s,'/cart');}
    assert.match(h,/href="\/cart\/checkout"/);
    h=await page(s,'/cart/checkout');assert.match(h,/name="checkoutToken"/);
    return {checkoutToken:field(h,'checkoutToken'),addressKey:field(h,'addressKey'),__RequestVerificationToken:token(h)};
}
const place=(s,f)=>s.request('/cart/checkout?handler=Place',f);
const receiptPath=r=>r.headers.get('location')??'';
const receiptNo=path=>path.split('/').at(-1);
async function receipt(s,path){const h=await page(s,path);assert.match(h,/data-order-number="KH-/);return h;}
const wait=ms=>new Promise(r=>setTimeout(r,ms));
async function eventually(fn,label){for(let i=0;i<35;i++){if(await fn())return;await wait(1000);}throw new Error('Timed out: '+label);}
const admin=session(),a=session(),b=session();
let h=await page(admin,'/account/login');assert.equal((await admin.request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(h)})).status,302);
const settingsPath='/admin/orders/settings';
async function setMinutes(n,revision=null){const html=await page(admin,settingsPath);return admin.request(settingsPath,{ReservationMinutes:String(n),Revision:revision??field(html,'Revision',true),__RequestVerificationToken:token(html)});}
assert.equal(field(await page(admin,settingsPath),'ReservationMinutes'),'30');
assert.equal((await setMinutes(0)).status,200);assert.equal(field(await page(admin,settingsPath),'ReservationMinutes'),'30');
assert.equal((await setMinutes(45)).status,302);assert.equal(field(await page(admin,settingsPath),'ReservationMinutes'),'45');
assert.equal((await setMinutes(25,'')).status,200,'stale singleton revision rejected');
assert.equal(field(await page(admin,settingsPath),'ReservationMinutes'),'45');
sql('prepare');
await signIn(a,'09120000021');await signIn(b,'09120000022');
assert.equal((await a.request(settingsPath)).status,302,'customer cannot modify global settings');
assert.equal((await session().request('/cart/checkout')).status,302,'guest cannot create order');
await address(a,'CI-HOME-A');await address(b,'CI-HOME-B');
await add(a,4);await add(b,4);
const qa=await checkout(a),qb=await checkout(b);
assert.equal((await place(a,{checkoutToken:qa.checkoutToken,addressKey:qa.addressKey})).status,400,'CSRF');
assert.equal((await place(b,{...qb,checkoutToken:qa.checkoutToken})).status,302,'foreign attempt rejected');
assert.equal(state().orders.length,0);
const results=await Promise.all([place(a,qa),place(b,qb)]);assert.ok(results.every(r=>r.status===302));
const winningIndex=results.findIndex(r=>receiptPath(r).includes('/cart/order/'));
assert.ok(winningIndex>=0);assert.equal(results.filter(r=>receiptPath(r).includes('/cart/order/')).length,1,'no oversell under parallel checkout');
const winner=winningIndex===0?a:b,loser=winningIndex===0?b:a,wq=winningIndex===0?qa:qb,lq=winningIndex===0?qb:qa;
const path=receiptPath(results[winningIndex]),number=receiptNo(path);
let s=state();assert.equal(s.orders.length,1);assert.equal(physical(s),5);assert.equal(held(s),4);assert.equal(s.reservations.length,2,'multi-warehouse allocation');assert.equal(s.sales,0);
const duration=o=>(Date.parse(o.expires)-Date.parse(o.created))/60000;
assert.ok(Math.abs(duration(s.orders[0])-45)<.01,'global setting determines new expiry');
assert.match(await receipt(winner,path),/data-order-status="Reserved"/);
assert.equal((await loser.request(path)).status,404,'cross owner read rejected');
assert.equal((await loser.request(path+'?handler=Cancel',{__RequestVerificationToken:lq.__RequestVerificationToken})).status,404);
assert.equal(receiptPath(await place(winner,wq)),path,'retry returns same order, cart not double consumed');assert.equal(state().orders.length,1);
assert.equal((await setMinutes(5)).status,302);
assert.ok(Math.abs(duration(state().orders[0])-45)<.01,'existing deadline immutable');
// Snapshot survives editing the genuine source address and catalog price.
let book=await page(winner,'/customer/addresses');const aid=book.match(/data-address-id="(\d+)"/)[1];
const edit=await page(winner,'/customer/addresses?edit='+aid);await address(winner,'CI-CHANGED-ADDRESS',aid,field(edit,'Input.Revision'));
const beforePrice=state().orders[0].total;
sql('price-850','cart');
let rh=await receipt(winner,path);assert.doesNotMatch(rh,/CI-CHANGED-ADDRESS/);assert.match(rh,new RegExp('data-order-total-irr="'+beforePrice+'"'));
assert.equal(await (await winner.request(path+'?handler=Cancel',{})).status,400,'cancel requires CSRF');
assert.equal((await winner.request(path+'?handler=Cancel',{__RequestVerificationToken:token(rh)})).status,302);
s=state();assert.equal(held(s),0);assert.equal(physical(s),5);assert.equal(s.orders[0].status,2);assert.equal(s.sales,0);
assert.equal(receiptPath(await place(winner,wq)),path);assert.equal(held(state()),0,'replay cancelled request does not re-reserve');
const stale=await place(loser,lq);assert.equal(stale.status,302);assert.ok(!receiptPath(stale).includes('/cart/order/'),'stale price rejected');assert.equal(state().orders.length,1);
const fresh=await checkout(loser);const rr=await place(loser,fresh);assert.equal(rr.status,302);const path2=receiptPath(rr);assert.ok(path2.includes('/cart/order/'));s=state();assert.equal(s.orders.length,2);assert.equal(held(s),4);assert.equal(s.orders[1].total,4*850);assert.ok(Math.abs(duration(s.orders[1])-5)<.01);
sql('price-restore','cart');sql('expire');
await eventually(async()=>{const h=await receipt(loser,path2);return h.includes('data-order-status="Expired"');},'automatic expiry worker');
s=state();assert.equal(held(s),0);assert.equal(physical(s),5);assert.equal(s.sales,0);
await add(winner,2);const q3=await checkout(winner);const r3=await place(winner,q3);assert.ok(receiptPath(r3).includes('/cart/order/'));
s=state();assert.equal(held(s),2);assert.equal(physical(s),5);
console.log(sql('pay'));s=state();assert.equal(physical(s),3);assert.equal(held(s),0);assert.equal(s.orders[2].status,4);assert.ok(s.sales>=1);
console.log('PASS: 008-D actual checkout, admin duration, owner/CSRF isolation, price/address snapshot, parallel oversell guard, multi-warehouse holds, duplicate requests, cancellation, automatic expiry and internal verified-test deduction');
