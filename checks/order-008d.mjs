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
    const v=await page(s,'/customer/verify');r=await s.request('/customer/verify',{Code:otp,__RequestVerificationToken:token(v)});assert.equal(r.status,302);if(r.headers.get('location')?.toLowerCase()==='/customer/display-name'){const prompt=await page(s,'/customer/display-name');r=await s.request('/customer/display-name?handler=Skip',{__RequestVerificationToken:token(prompt)});assert.equal(r.status,302);}assert.equal(r.headers.get('location'),'/');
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
const myOrders='/customer/orders';
assert.equal((await session().request(myOrders)).status,302);
assert.equal((await admin.request(myOrders)).status,302,'admin identity alone cannot view customer history');
const customerCount=h=>Number(h.match(/data-customer-order-count="(\d+)"/)[1]);
assert.equal(customerCount(await page(a,myOrders)),0);assert.equal(customerCount(await page(b,myOrders)),0);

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
let mine=await page(winner,myOrders);assert.equal(customerCount(mine),1);assert.match(mine,new RegExp('data-customer-order-number="'+number+'"'));
assert.match(mine,/data-reservation-clock/);assert.equal(customerCount(await page(loser,myOrders)),0,'foreign order not listed');
assert.equal(customerCount(await page(winner,myOrders+'?status=reserved&p=999')),1);
assert.equal(customerCount(await page(winner,myOrders+'?status=cancelled')),0);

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
const confirmation=await page(winner,path+'?confirmCancel=true');
assert.match(confirmation,/id="cancel-confirm-title"/);
assert.equal(state().orders[0].status,1,'GET confirmation is read-only');
assert.equal((await loser.request(path+'?confirmCancel=true')).status,404);
assert.equal((await winner.request(path+'?handler=Cancel',{__RequestVerificationToken:token(confirmation)})).status,302);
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
// 008-E: administrative listing and audit. All customer information below is synthetic.
const adminOrders='/admin/orders';
assert.equal((await session().request(adminOrders)).status,302);
assert.equal((await a.request(adminOrders)).status,302,'customer cannot browse administrative orders');
function count(h){return Number(h.match(/data-order-count="(\d+)"/)[1]);}
assert.equal(count(await page(admin,adminOrders)),3);
for(const status of ['cancelled','expired','paid'])assert.equal(count(await page(admin,adminOrders+'?status='+status)),1);
assert.equal(count(await page(admin,adminOrders+'?status=reserved')),0);
assert.equal(count(await page(admin,adminOrders+'?kind=live')),0);
assert.equal(count(await page(admin,adminOrders+'?kind=rehearsal')),3);
assert.equal(count(await page(admin,adminOrders+'?q='+encodeURIComponent(number))),1);
assert.equal(count(await page(admin,adminOrders+'?q=CI-C-NEW&p=999')),3);
assert.equal(count(await page(admin,adminOrders+'?q=09120000099')),3,'normalized recipient mobile search');
assert.equal((await admin.request(adminOrders+'/999999999')).status,404);
const historyOf=id=>state().history.filter(e=>e.orderId===id);
s=state();assert.equal(s.history.length,6);
assert.deepEqual(historyOf(s.orders[0].id).map(e=>[e.from,e.to,e.actor]),[[null,1,1],[1,2,1]]);
assert.deepEqual(historyOf(s.orders[1].id).map(e=>[e.from,e.to,e.actor]),[[null,1,1],[1,3,3]]);
assert.deepEqual(historyOf(s.orders[2].id).map(e=>[e.from,e.to,e.actor]),[[null,1,1],[1,4,4]]);
let detail=await page(admin,adminOrders+'/'+s.orders[2].id);assert.match(detail,/data-history-actor="RehearsalVerification"/);assert.doesNotMatch(detail,/name="reason"/);
await add(winner,1);const q4=await checkout(winner);const r4=await place(winner,q4);assert.ok(receiptPath(r4).includes('/cart/order/'));
s=state();const adminTarget=s.orders.at(-1),detailPath=adminOrders+'/'+adminTarget.id;
assert.equal(adminTarget.status,1);assert.equal(held(s),1);assert.equal(physical(s),3);
detail=await page(admin,detailPath);assert.match(detail,/data-allocation-status="Held"/);assert.match(detail,/data-history-actor="Customer"/);
const revision=field(detail,'revision'),csrf=token(detail),reason='CI verified admin cancellation <script>';
assert.equal((await admin.request(detailPath+'?handler=Cancel',{revision,reason})).status,400);
assert.ok([302,403].includes((await winner.request(detailPath+'?handler=Cancel',{revision,reason,__RequestVerificationToken:q4.__RequestVerificationToken})).status));
assert.equal((await admin.request(detailPath+'?handler=Cancel',{revision,reason:'',__RequestVerificationToken:csrf})).status,302);
assert.equal((await admin.request(detailPath+'?handler=Cancel',{revision:'AAAAAAAAAAA=',reason,__RequestVerificationToken:csrf})).status,302);
assert.equal(state().orders.at(-1).status,1,'empty reason and stale revision do not mutate');
const cancels=await Promise.all([1,2].map(()=>admin.request(detailPath+'?handler=Cancel',{revision,reason,status:'Paid',actorId:'999',__RequestVerificationToken:csrf})));
assert.ok(cancels.every(r=>r.status===302));s=state();assert.equal(s.orders.at(-1).status,2);assert.equal(held(s),0);assert.equal(physical(s),3);
const hist=historyOf(adminTarget.id);assert.equal(hist.length,2,'parallel administrator cancellation records a single event');
assert.equal(hist[1].actor,2);assert.equal(hist[1].to,2);assert.equal(hist[1].reason,reason);assert.notEqual(hist[1].actorId,'999');assert.equal(hist[1].actorLabel,process.env.AdminBootstrap__Email);
detail=await page(admin,detailPath);assert.match(detail,/data-history-actor="Administrator"/);assert.match(detail,/&lt;script&gt;/);assert.doesNotMatch(detail,/CI verified admin cancellation <script>/);assert.doesNotMatch(detail,/name="reason"/);
assert.match(await receipt(winner,receiptPath(r4)),/data-order-status="Cancelled"/);
const ownerHistory=await receipt(winner,receiptPath(r4));
assert.match(ownerHistory,/data-customer-order-event="Cancelled"/);
assert.doesNotMatch(ownerHistory,/CI verified admin cancellation|CI-HOME-A.*CI-HOME-B/);
assert.ok(!ownerHistory.includes(process.env.AdminBootstrap__Email),'never expose administrator identity or internal reasons to customer');
assert.doesNotMatch(ownerHistory,/data-history-actor|data-allocation-status/);
const winnerList=await page(winner,myOrders),loserList=await page(loser,myOrders);
assert.equal(customerCount(winnerList),3);assert.equal(customerCount(loserList),1);
assert.match(winnerList,new RegExp('data-customer-order-number="'+adminTarget.number+'"'));
assert.ok(!loserList.includes(adminTarget.number),'owner only after administrator cancellation');
assert.equal(customerCount(await page(winner,myOrders+'?status=cancelled')),2);
assert.equal(customerCount(await page(winner,myOrders+'?status=paid')),1);
assert.equal(customerCount(await page(loser,myOrders+'?status=expired')),1);
console.log(sql('customer-history'));
console.log('PASS: 008-F customer orders owner isolation, status filters, current count, confirmation, snapshots, sanitized timeline and production rehearsal exclusion');

console.log(sql('history'));
console.log('PASS: 008-E admin orders list, filters, snapshot details, authorization/CSRF, reason validation, stale/concurrent cancellation, immutable audit and safe XSS rendering');

// 008-G: exercise exact checkout generations, same-customer concurrency,
// previously reviewed address/identity changes, manual stock races, and
// aggregate reservation consistency on the real disposable SQL database.
async function cartChange(s,handler){const h=await page(s,'/cart');const r=await s.request('/cart?handler='+handler,{variantId:String(variant.id),__RequestVerificationToken:token(h)});assert.equal(r.status,302);}
const cartQuantity=async s=>Number((await page(s,'/cart')).match(new RegExp('data-cart-variant="'+variant.id+'" data-cart-quantity="(\\d+)"'))?.[1]??0);
const beforeHardening=state(),beforeCount=beforeHardening.orders.length,beforePhysical=physical(beforeHardening),beforeSales=beforeHardening.sales;
assert.equal(await cartQuantity(winner),0);
await add(winner,1);
const staleGeneration=await checkout(winner);
await cartChange(winner,'Increase');await cartChange(winner,'Decrease');
assert.equal(await cartQuantity(winner),1);
assert.equal(receiptPath(await place(winner,staleGeneration)),'/cart','same quantities restored but old cart generation rejected');
assert.equal(state().orders.length,beforeCount);
const staleIdentity=await checkout(winner);
sql('identity-change');
try{assert.equal(receiptPath(await place(winner,staleIdentity)),'/cart','product identity changed without price change');}
finally{sql('identity-restore');}
assert.equal(await cartQuantity(winner),1);
const staleAddress=await checkout(winner);
book=await page(winner,'/customer/addresses');const ownerAddressId=book.match(/data-address-id="(\d+)"/)[1];
const ownerEdit=await page(winner,'/customer/addresses?edit='+ownerAddressId);
await address(winner,'CI-HARDENING-ADDRESS',ownerAddressId,field(ownerEdit,'Input.Revision'));
assert.equal(receiptPath(await place(winner,staleAddress)),'/cart','address version changed before placement');
const foreignBook=await page(loser,'/customer/addresses');const foreignId=foreignBook.match(/data-address-id="(\d+)"/)[1];
const foreignEdit=await page(loser,'/customer/addresses?edit='+foreignId);
const sameCartReview=await checkout(winner);
assert.equal((await place(winner,{...sameCartReview,addressKey:foreignId+':'+field(foreignEdit,'Input.Revision')})).status,404,'foreign address rejected in checkout transaction');
assert.equal(await cartQuantity(winner),1);
assert.equal(state().orders.length,beforeCount);
const alternateTab=await checkout(winner);
const equalPosts=await Promise.all([place(winner,sameCartReview),place(winner,sameCartReview)]);
const firstPath=receiptPath(equalPosts[0]);assert.match(firstPath,/^\/cart\/order\/KH-/);assert.equal(receiptPath(equalPosts[1]),firstPath);
assert.equal(state().orders.length,beforeCount+1);assert.equal(held(state()),1);
await add(winner,1);
assert.equal(receiptPath(await place(winner,alternateTab)),'/cart','unused alternate-tab token cannot revive same refilled cart');
assert.equal(receiptPath(await place(winner,sameCartReview)),firstPath,'committed retry returns old receipt');
assert.equal(await cartQuantity(winner),1,'committed retry never clears refilled cart');
const current=await checkout(winner);
const secondPath=receiptPath(await place(winner,current));
assert.match(secondPath,/^\/cart\/order\/KH-/);assert.notEqual(firstPath,secondPath);assert.equal(state().orders.length,beforeCount+2);assert.equal(held(state()),2);
console.log(sql('inconsistent-hold'));
assert.equal(held(state()),2);
const pair=state().balances.find(b=>b.reserved===2);assert.ok(pair,'both orders hold same pair');
const adjustPath='/admin/inventory/adjust?variantId='+variant.id+'&warehouseId='+pair.warehouse;
async function adjustment(kind,quantity){
    const html=await page(admin,adjustPath);
    return {VariantId:String(variant.id),WarehouseId:String(pair.warehouse),'Input.OperationId':field(html,'Input.OperationId'),'Input.ExpectedVersion':field(html,'Input.ExpectedVersion'),
        'Input.Kind':kind,'Input.Quantity':String(quantity),'Input.Reason':'CI check of order stock concurrency',__RequestVerificationToken:token(html)};
}
// Reduction below existing reservations must not touch stock.
const unsafeReduction=await adjustment('Reduction',pair.physical-1);
assert.equal((await admin.request(adjustPath,unsafeReduction)).status,200);
assert.equal(physical(state()),beforePhysical);assert.equal(held(state()),2);
const firstOrder=state().orders.find(o=>o.number===receiptNo(firstPath));
const firstAdminPath=adminOrders+'/'+firstOrder.id;
const firstAdminDetail=await page(admin,firstAdminPath),firstOwnerDetail=await page(winner,firstPath+'?confirmCancel=true');
await Promise.all([winner.request(firstPath+'?handler=Cancel',{__RequestVerificationToken:token(firstOwnerDetail)}),
    admin.request(firstAdminPath+'?handler=Cancel',{revision:field(firstAdminDetail,'revision'),reason:'CI simultaneous owner/admin cancellation',__RequestVerificationToken:token(firstAdminDetail)})]);
assert.equal(state().orders.find(o=>o.id===firstOrder.id).status,2);assert.equal(historyOf(firstOrder.id).length,2);
assert.equal((await winner.request(secondPath+'?handler=Cancel',{__RequestVerificationToken:token(await page(winner,secondPath+'?confirmCancel=true'))})).status,302);
assert.equal(held(state()),0);assert.equal(physical(state()),beforePhysical);
// A real admin reduction competes with a two-unit checkout. Both cannot win.
await add(winner,2);
const raceReview=await checkout(winner),raceReduction=await adjustment('Reduction',2);
const raceCount=state().orders.length;
const [raceOrder,raceStock]=await Promise.all([place(winner,raceReview),admin.request(adjustPath,raceReduction)]);
const orderWon=receiptPath(raceOrder).includes('/cart/order/'),stockWon=raceStock.status===302;
assert.ok(orderWon!==stockWon,'exactly one order or competing stock adjustment can commit');
if(orderWon){
    assert.equal(state().orders.length,raceCount+1);assert.equal(held(state()),2);
    const racePath=receiptPath(raceOrder);
    assert.equal((await winner.request(racePath+'?handler=Cancel',{__RequestVerificationToken:token(await page(winner,racePath+'?confirmCancel=true'))})).status,302);
}else{
    assert.equal(physical(state()),beforePhysical-2);assert.equal(held(state()),0);assert.equal(state().orders.length,raceCount);
    assert.equal((await admin.request(adjustPath,await adjustment('Intake',2))).status,302,'restore disposable stock through actual adjustment');
    await cartChange(winner,'Remove');
}
assert.equal(physical(state()),beforePhysical);assert.equal(held(state()),0);
assert.equal(state().sales,beforeSales);
// Retain an explicit test-only verification boundary. No payment endpoint/provider.
await add(winner,1);const latePath=receiptPath(await place(winner,await checkout(winner)));assert.match(latePath,/^\/cart\/order\/KH-/);
console.log(sql('late-payment'));assert.equal(physical(state()),beforePhysical);assert.equal(held(state()),0);assert.equal(state().sales,beforeSales);
assert.match(await receipt(winner,latePath),/data-order-status="Expired"/);
console.log(sql('invariants'));console.log(sql('history'));
console.log('PASS: 008-G exact revision and displayed identity, stale/foreign address, same-token parallel retry, alternate-tab refill, competing inventory adjustment, dual cancellation, late payment and persisted conservation invariants');

// A multi-SKU order must be all-or-nothing even if the second SKU is depleted
// after review. Use the existing independent synthetic root variant and real
// administrator adjustment form, then restore inventory by the same endpoint.
const rootVariant=p.variants.find(v=>v.sku==='CI-C-ROOT');assert.ok(rootVariant);
const available=async id=>(await(await fetch(base+'/api/catalog/ci-c-test')).json()).variants.find(v=>v.id===id).availableQuantity;
const rootStock=await available(rootVariant.id),newStock=await available(variant.id);
assert.ok(rootStock>=1&&newStock>=1);
const defaultWarehouse=beforeHardening.balances[0].warehouse;
const rootAdjust='/admin/inventory/adjust?variantId='+rootVariant.id+'&warehouseId='+defaultWarehouse;
async function rootMovement(kind,quantity){
    const html=await page(admin,rootAdjust);
    return admin.request(rootAdjust,{VariantId:String(rootVariant.id),WarehouseId:String(defaultWarehouse),'Input.OperationId':field(html,'Input.OperationId'),'Input.ExpectedVersion':field(html,'Input.ExpectedVersion'),
        'Input.Kind':kind,'Input.Quantity':String(quantity),'Input.Reason':'CI multi-SKU atomic checkout',__RequestVerificationToken:token(html)});
}
await add(winner,1);
const rootPage=await page(winner,'/product/ci-c-test?variantId='+rootVariant.id);
assert.equal((await winner.request('/cart?handler=Add',{variantId:String(rootVariant.id),quantity:'1',productSlug:p.slug,__RequestVerificationToken:token(rootPage)})).status,302);
const multiOld=await checkout(winner),multiCount=state().orders.length;
assert.equal((await rootMovement('Reduction',rootStock)).status,302);assert.equal(await available(rootVariant.id),0);
try{
    assert.equal(receiptPath(await place(winner,multiOld)),'/cart','shortage on second SKU rejects whole order');
    assert.equal(state().orders.length,multiCount);assert.equal(held(state()),0);assert.equal(await available(variant.id),newStock);
    assert.equal(await cartQuantity(winner),1,'first line survives rejected multi-line checkout');
    assert.match(await page(winner,'/cart'),new RegExp('data-cart-variant="'+rootVariant.id+'" data-cart-quantity="1"'));
}finally{
    assert.equal((await rootMovement('Intake',rootStock)).status,302);
}
const multiFresh=await checkout(winner),multiCart=await page(winner,'/cart');
const multiTotal=Number(multiCart.match(/data-cart-final-irr="(\d+)"/)[1]);
const multiPath=receiptPath(await place(winner,multiFresh));assert.match(multiPath,/^\/cart\/order\/KH-/);
const multiReceipt=await receipt(winner,multiPath);assert.equal((multiReceipt.match(/class="order-summary-line"/g)||[]).length,2,'both order lines rendered');assert.match(multiReceipt,/Synthetic Edited/);assert.doesNotMatch(multiReceipt,/CI-C-ROOT|CI-C-NEW/,'customer receipt hides internal SKU');
assert.match(multiReceipt,new RegExp('data-order-total-irr="'+multiTotal+'"'));
assert.equal(await available(rootVariant.id),rootStock-1);assert.equal(await available(variant.id),newStock-1);
const multiCancel=await page(winner,multiPath+'?confirmCancel=true');
assert.equal((await winner.request(multiPath+'?handler=Cancel',{__RequestVerificationToken:token(multiCancel)})).status,302);
assert.equal(await available(rootVariant.id),rootStock);assert.equal(await available(variant.id),newStock);
assert.equal(await cartQuantity(winner),0);
console.log(sql('invariants'));console.log(sql('history'));
console.log('PASS: multi-SKU checkout is atomic on second-SKU depletion; both actual lines, exact total and full release verified');

// Real authenticated account without an address cannot obtain an attempt token
// or create an order through forced POST, while its ordinary cart is preserved.
const noAddress=session();await signIn(noAddress,'09120000024');await add(noAddress,1);
await page(noAddress,'/cart');const noAddressReview=await page(noAddress,'/cart/checkout');
assert.doesNotMatch(noAddressReview,/name="checkoutToken"/);
const noAddressCount=state().orders.length;
assert.equal(receiptPath(await place(noAddress,{checkoutToken:'forged',addressKey:'',__RequestVerificationToken:token(noAddressReview)})),'/cart');
assert.equal(state().orders.length,noAddressCount);assert.equal(await cartQuantity(noAddress),1);
await cartChange(noAddress,'Remove');
console.log('PASS: authenticated customer without delivery address cannot create order; cart retained');
