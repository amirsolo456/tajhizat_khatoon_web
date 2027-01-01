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
const nameDecisions=new Set();
async function signIn(s,phone){let h=await page(s,'/customer/login');let r=await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)});
    // Existing 007 tests share the same loopback IP; wait for its rate-limit window rather than bypass it.
    if(r.status===429){await new Promise(r=>setTimeout(r,61000));h=await page(s,'/customer/login');r=await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)});}
    assert.equal(r.status,302,'OTP request');const full='+98'+phone.slice(1);
    const value=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith(full+' ')).at(-1)?.split(' ')[1];assert.match(value??'',/^\d{6}$/);
    h=await page(s,'/customer/verify');r=await s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(h)});if(r.status===429){await new Promise(r=>setTimeout(r,61000));h=await page(s,'/customer/verify');r=await s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(h)});}assert.equal(r.status,302);if(r.headers.get('location')?.toLowerCase()==='/customer/display-name'){assert.ok(!nameDecisions.has(phone),'skip decision must not be prompted again');h=await page(s,'/customer/display-name');r=await s.request('/customer/display-name?handler=Skip',{__RequestVerificationToken:token(h)});assert.equal(r.status,302);}assert.equal(r.headers.get('location'),'/');nameDecisions.add(phone);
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
assert.equal((await add(guest,a,va,2,{priceIrr:1,customerId:999,cartId:999})).status,302);let rows=await cart(guest);assert.equal(rows.length,1);assert.equal(rows[0].quantity,2);assert.match(rows[0].tag,new RegExp('data-cart-unit-irr="'+va.retailIrr+'"'),'server price only');const cartPhotoHtml=await page(guest,'/cart');assert.ok(a.cardImage?.thumbnailUrl&&cartPhotoHtml.includes(a.cardImage.thumbnailUrl)&&cartPhotoHtml.includes('product-image--cart'),'real product thumbnail uses shared cart image');assert.equal((await fetch(base+a.cardImage.thumbnailUrl)).headers.get('content-type'),'image/webp');const reopened=session();reopened.cookies.set('Khatoon.Cart',guest.cookies.get('Khatoon.Cart'));assert.equal((await cart(reopened))[0].quantity,2,'cart persisted across browser session with cookie');
assert.deepEqual(await cart(other),[]);await change(other,'Remove',va.id);assert.equal((await cart(guest))[0].quantity,2,'other browser cannot modify owner cart');
const forged=session();forged.cookies.set('Khatoon.Cart',guestToken.slice(0,-2)+'xx');assert.deepEqual(await cart(forged),[],'tampered guest token cannot access cart');forged.cookies.set('Khatoon.Cart','not-a-protected%token');assert.deepEqual(await cart(forged),[],'malformed token fails closed');
await add(guest,a,va,1);assert.equal((await cart(guest))[0].quantity,3,'same SKU combines');
const postToken=token(await page(guest,'/cart'));await Promise.all([1,2].map(()=>guest.request('/cart?handler=Increase',{variantId:va.id,__RequestVerificationToken:postToken})));assert.equal((await cart(guest))[0].quantity,5,'serialized concurrent increments');
await change(guest,'Decrease',va.id);assert.equal((await cart(guest))[0].quantity,4);await change(guest,'Set',va.id,5);assert.equal((await cart(guest))[0].quantity,5);
await change(guest,'Set',va.id,9999);assert.equal((await cart(guest))[0].quantity,5,'stock gate');
await add(guest,multi,vnew,2);await add(guest,multi,vroot,1);rows=await cart(guest);assert.equal(rows.length,3);assert.equal(rows.find(r=>r.id===vnew.id).quantity,2);assert.match(rows.find(r=>r.id===vnew.id).tag,/data-cart-unit-irr="900"/);assert.ok(rows.some(r=>r.id===vroot.id),'separate variants of same product');assert.doesNotMatch(await page(guest,'/cart'),/CI-C-NEW|CI-C-ROOT/,'cart hides internal SKU');
await change(guest,'Remove',vnew.id);await change(guest,'Remove',vroot.id);assert.equal((await cart(guest)).length,1);
const zero=(await(await fetch(base+'/api/catalog?pageSize=100')).json()).find(p=>p.availableQuantity===0);assert.ok(zero);const zp=await product(zero.slug);await add(guest,zp,zp.variants.find(v=>v.availableQuantity===0),1);assert.equal((await cart(guest)).length,1);
sql('minimum-injector-6');
try{
  await signIn(guest,'09120000011');assert.match(await page(guest,'/'),/class="cart-notice"/,'cart merge notice survives display-name skip');assert.ok(!guest.cookies.has('Khatoon.Cart'));
  const mergedBelowMin=(await cart(guest))[0];assert.equal(mergedBelowMin.quantity,5,'guest cart transferred after OTP without silently increasing');
  assert.match(mergedBelowMin.tag,/data-cart-review="true"/,'merged legacy quantity below new minimum needs review');
}finally{sql('minimum-injector-restore');}
await logout(guest);assert.deepEqual(await cart(guest),[],'logout hides customer cart');
const returning=session();await add(returning,a,va,7);await add(returning,b,vb,1);const staleCookie=returning.cookies.get('Khatoon.Cart');sql('resend');await signIn(returning,'09120000011');
rows=await cart(returning);assert.equal(rows.length,2);assert.equal(rows.find(r=>r.id===va.id).quantity,12,'merged quantities retained even over stock');assert.match(rows.find(r=>r.id===va.id).tag,/data-cart-review="true"/);assert.ok(!returning.cookies.has('Khatoon.Cart'));
const replay=session();replay.cookies.set('Khatoon.Cart',staleCookie);assert.deepEqual(await cart(replay),[],'merged guest token cannot expose customer or old cart');
await change(returning,'Set',va.id,8);assert.match((await cart(returning)).find(r=>r.id===va.id).tag,/data-cart-review="false"/);await change(returning,'Increase',va.id);assert.equal((await cart(returning)).find(r=>r.id===va.id).quantity,9);
const second=session();await signIn(second,'09120000012');assert.deepEqual(await cart(second),[]);await change(second,'Remove',va.id);assert.equal((await cart(returning)).find(r=>r.id===va.id).quantity,9,'other customer cannot access cart');
await add(returning,heater,heater.variants[0],1);sql('disable');rows=await cart(returning);assert.equal(rows.find(r=>r.id===heater.variants[0].id).eligible,false,'disabled publication remains clearly marked');await change(returning,'Increase',heater.variants[0].id);assert.equal((await cart(returning)).find(r=>r.id===heater.variants[0].id).quantity,1);await change(returning,'Remove',heater.variants[0].id);sql('enable');
const expired=session();await add(expired,blade,blade.variants[0],1);const expiredCookie=expired.cookies.get('Khatoon.Cart');sql('expire');assert.deepEqual(await cart(expired),[],'expired guest hidden');await add(expired,blade,blade.variants[0],2);assert.equal((await cart(expired))[0].quantity,2);assert.notEqual(expired.cookies.get('Khatoon.Cart'),expiredCookie,'expired guest rotated, not resurrected');
// 008-B: real current price at each quantity, aggregate arithmetic and exact protected review.
function amount(h,name,value){assert.match(h,new RegExp('data-cart-'+name+'="'+value+'"'),name);}
function reviewToken(h){const m=h.match(/<input[^>]*name="quoteToken"[^>]*value="([^"]+)"/);assert.ok(m,'protected review token');return m[1];}
function changed(h,value){amount(h,'price-changed',value);}
async function ack(s,h,value,csrf=token(h)){return s.request('/cart?handler=AcknowledgePrices',{quoteToken:value,__RequestVerificationToken:csrf});}
const priced=session();await add(priced,multi,vnew,1);let ph=await page(priced,'/cart');
amount(ph,'retail-sum-irr',1000);amount(ph,'final-irr',1000);amount(ph,'discount-sum-irr',0);changed(ph,false);
assert.ok(priced.cookies.get('Khatoon.CartQuote'),'first viewed quote establishes protected baseline');
await change(priced,'Increase',vnew.id);ph=await page(priced,'/cart');
amount(ph,'unit-irr',900);amount(ph,'total-irr',1800);amount(ph,'discount-irr',200);amount(ph,'final-irr',1800);changed(ph,true);
const staleReview=reviewToken(ph);
assert.equal((await priced.request('/cart?handler=AcknowledgePrices',{quoteToken:staleReview})).status,400,'price acknowledgement requires CSRF');
sql('price-850');
assert.equal((await ack(priced,ph,staleReview)).status,302);
ph=await page(priced,'/cart');amount(ph,'final-irr',1700);amount(ph,'discount-sum-irr',300);changed(ph,true);
const freshReview=reviewToken(ph);const priorBaseline=priced.cookies.get('Khatoon.CartQuote');
assert.equal((await ack(priced,ph,freshReview.slice(0,-5)+'xxxxx')).status,302);assert.equal(priced.cookies.get('Khatoon.CartQuote'),priorBaseline,'bad quote cannot update baseline');
const independent=session();await add(independent,multi,vnew,2);const ih=await page(independent,'/cart');const independentBaseline=independent.cookies.get('Khatoon.CartQuote');
assert.equal((await ack(independent,ih,freshReview)).status,302);assert.equal(independent.cookies.get('Khatoon.CartQuote'),independentBaseline,'cross-cart review rejected');
assert.equal((await ack(priced,ph,freshReview)).status,302);ph=await page(priced,'/cart');changed(ph,false);
sql('price-875');ph=await page(priced,'/cart');amount(ph,'unit-irr',875);amount(ph,'final-irr',1750);amount(ph,'discount-sum-irr',250);changed(ph,true);
assert.match(ph.replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16))),/۸۷٫۵/,'exact tenths of a toman');
assert.equal((await ack(priced,ph,reviewToken(ph))).status,302);changed(await page(priced,'/cart'),false);
await add(priced,multi,vroot,1);ph=await page(priced,'/cart');amount(ph,'retail-sum-irr',3500);amount(ph,'final-irr',3250);amount(ph,'discount-sum-irr',250);changed(ph,true);
sql('price-premium');ph=await page(priced,'/cart');amount(ph,'premium-sum-irr',400);amount(ph,'discount-sum-irr',0);amount(ph,'final-irr',3900);
sql('price-expired');ph=await page(priced,'/cart');amount(ph,'premium-sum-irr',0);amount(ph,'discount-sum-irr',0);amount(ph,'final-irr',3500);
sql('price-restore');ph=await page(priced,'/cart');amount(ph,'final-irr',3300);
await change(priced,'Set',vnew.id,5);ph=await page(priced,'/cart');amount(ph,'unit-irr',800);amount(ph,'retail-sum-irr',6500);amount(ph,'discount-sum-irr',1000);amount(ph,'final-irr',5500);
await add(priced,heater,heater.variants[0],1);sql('disable');ph=await page(priced,'/cart');amount(ph,'pricing-valid',false);assert.doesNotMatch(ph,/data-cart-final-irr="[0-9]+"/,'no partial final amount');assert.doesNotMatch(ph,/name="quoteToken"/,'cannot accept invalid cart');sql('enable');await change(priced,'Remove',heater.variants[0].id);
console.log('PASS: 008-B actual tier/discount/premium/expiry, exact totals, quantity changes, stale/tampered/cross-cart acknowledgement, CSRF, invalid aggregate');
// Actual HTTP add and cart reprice at quantity beyond final configured maximum.
const tailCart=session();assert.match(sql('tail-cart-on'),/TAIL-CART-FIXTURE:tail-cart-on/);
try{
  const tq=await(await fetch(base+'/api/catalog/ci-c-test/quote?variantId='+vnew.id+'&quantity=5')).json();
  assert.equal(tq.unitIrr,900,'actual finite-tail fixture quote before cart POST');
  assert.equal((await add(tailCart,multi,vnew,5,{priceIrr:1})).status,302);
  const th=await page(tailCart,'/cart');amount(th,'unit-irr',900);amount(th,'retail-irr',1000);amount(th,'total-irr',4500);amount(th,'final-irr',4500);
  assert.equal((await cart(tailCart))[0].quantity,5);
  await change(tailCart,'Remove',vnew.id);
}finally{assert.match(sql('tail-cart-off'),/TAIL-CART-FIXTURE:tail-cart-off/);}
console.log('PASS: HTTP cart final finite tier continuation and exact server total, client price ignored');
// Per-product minimum is independent of each variant's quantity pricing.
const minimumCart=session();
await add(minimumCart,multi,vnew,1); // legacy cart before owner changes the policy
sql('minimum-2');
try {
  let mh=await page(minimumCart,'/cart');
  amount(mh,'minimum',2);amount(mh,'review',true);amount(mh,'pricing-valid',false);
  assert.doesNotMatch(mh,/data-cart-final-irr="[0-9]+"/,'no partial payable below minimum');
  assert.equal((await fetch(base+'/api/catalog/ci-c-test/quote?variantId='+vnew.id+'&quantity=1')).status,400);
  const quote=await(await fetch(base+'/api/catalog/ci-c-test/quote?variantId='+vnew.id)).json();
  assert.equal(quote.quantity,2);assert.equal(quote.unitIrr,900,'wholesale tier still applies at MOQ');
  await change(minimumCart,'Increase',vnew.id);assert.equal((await cart(minimumCart))[0].quantity,2);
  await change(minimumCart,'Decrease',vnew.id);assert.equal((await cart(minimumCart))[0].quantity,2,'cannot decrement below minimum');
  await change(minimumCart,'Set',vnew.id,1);assert.equal((await cart(minimumCart))[0].quantity,2,'cannot set below minimum');
  await add(minimumCart,multi,vroot,1);assert.equal((await cart(minimumCart)).length,1,'different variant must independently meet MOQ');
  await add(minimumCart,multi,vroot,2);assert.equal((await cart(minimumCart)).length,2);
  sql('minimum-3');
  mh=await page(minimumCart,'/cart');amount(mh,'pricing-valid',false);
  await change(minimumCart,'Set',vroot.id,3);assert.equal((await cart(minimumCart)).find(r=>r.id===vroot.id).quantity,2,'stock below minimum cannot be added');
  await change(minimumCart,'Remove',vroot.id);assert.equal((await cart(minimumCart)).length,1,'removal always available');
  await change(minimumCart,'Set',vnew.id,3);assert.equal((await cart(minimumCart))[0].quantity,3);
  assert.match((await cart(minimumCart))[0].tag,/data-cart-review="false"/);
  await change(minimumCart,'Remove',vnew.id);
} finally {sql('minimum-restore');}
console.log('PASS: MOQ stale cart, API quote, wholesale tier, per-variant add/set/decrease, stock threshold and removal');

// 008-C: two authenticated synthetic owners, no new OTP requests or real addresses.
const addressPath='/customer/addresses';
const listAddresses=h=>[...h.matchAll(/<article[^>]*data-address-id="(\d+)"[^>]*data-address-default="(true|false)"[^>]*>/g)].map(m=>({id:Number(m[1]),isDefault:m[2]==='true'}));
const unescapeHtml=s=>s.replace(/&#x([0-9a-f]+);/gi,(_,hex)=>String.fromCodePoint(parseInt(hex,16))).replace(/&#(\d+);/g,(_,n)=>String.fromCodePoint(Number(n))).replace(/&amp;/g,'&');
const revisionOf=h=>unescapeHtml(h.match(/<input[^>]*name="Input.Revision"[^>]*value="([^"]+)"/)[1]);
const addressInput=(title,id=0,revision='')=>({'Input.Id':String(id),'Input.Revision':revision,'Input.Title':title,'Input.RecipientName':'CI recipient','Input.RecipientPhone':'۰۹۱۲۰۰۰۰۰۹۹','Input.Province':'زنجان','Input.City':'زنجان','Input.AddressLine':'CI fixture only','Input.Plaque':'12','Input.Unit':'2','Input.PostalCode':'۰۱۲۳۴۵۶۷۸۹'});
async function readAddresses(s){const r=await s.request(addressPath);assert.equal(r.status,200);assert.match(r.headers.get('cache-control'),/no-store/);return r.text();}
async function saveAddress(s,input){const h=await page(s,addressPath+'?add=true');return s.request(addressPath+'?handler=Save',{...input,__RequestVerificationToken:token(h)});}
async function editInfo(s,id){const h=await page(s,addressPath+'?edit='+id);return {h,revision:revisionOf(h),csrf:token(h)};}
async function addressAction(s,handler,id,revision){const h=await page(s,addressPath+'?add=true');return s.request(addressPath+'?handler='+handler,{id:String(id),revision,__RequestVerificationToken:token(h)});}
assert.equal((await session().request(addressPath)).status,302,'anonymous address book requires customer login');
assert.equal((await admin.request(addressPath)).status,302,'administrator cookie is not a customer cookie');
assert.equal(listAddresses(await readAddresses(returning)).length,0);
assert.equal((await returning.request(addressPath+'?handler=Save',addressInput('CSRF'))).status,400);
assert.equal((await saveAddress(returning,{...addressInput('INVALID'),'Input.PostalCode':'123'})).status,200);
assert.equal(listAddresses(await readAddresses(returning)).length,0,'invalid postal code not persisted');
assert.equal((await saveAddress(returning,{...addressInput('INVALID'),'Input.RecipientPhone':'123'})).status,200);
assert.equal(listAddresses(await readAddresses(returning)).length,0,'invalid mobile not persisted');
for(const invalid of [{'Input.Province':'Unknown'},{'Input.City':'مشهد'},{'Input.City':'Legacy Village'}]){
    assert.equal((await saveAddress(returning,{...addressInput('INVALID'),...invalid})).status,200,'server rejects forged/nonmatching location');
    assert.equal(listAddresses(await readAddresses(returning)).length,0,'invalid location not persisted');
}

assert.equal((await saveAddress(returning,{...addressInput('CI-HOME'),'Input.CustomerId':'999','Input.IsDefault':'false'})).status,302);
let ah=await readAddresses(returning),ar=listAddresses(ah);assert.equal(ar.length,1);assert.equal(ar[0].isDefault,true);assert.match(ah,/0123456789/);assert.match(ah,/989120000099/);
const homeId=ar[0].id;
// A historical free-text destination stays usable only on its own existing row.
assert.match(sql('address-legacy'),/ADDRESS-LEGACY-FIXTURE/);
let legacy=await editInfo(returning,homeId);
assert.match(legacy.h,/Legacy Zanjan/);assert.match(legacy.h,/Legacy Village/);
assert.equal((await saveAddress(returning,{...addressInput('CI-HOME',homeId,legacy.revision),'Input.Province':'Legacy Zanjan','Input.City':'Legacy Village'})).status,302,'unchanged existing legacy destination can still edit other address fields');
legacy=await editInfo(returning,homeId);
assert.equal((await saveAddress(returning,{...addressInput('CI-HOME',homeId,legacy.revision),'Input.City':'Legacy Village'})).status,200,'changed province cannot retain unrelated legacy city');
assert.equal((await saveAddress(returning,{...addressInput('NEW-LEGACY'),'Input.Province':'Legacy Zanjan','Input.City':'Legacy Village'})).status,200,'legacy values cannot be copied to new address');
assert.equal((await saveAddress(returning,addressInput('CI-HOME',homeId,legacy.revision))).status,302,'existing address can switch to selected canonical pair');
const oldHome=(await editInfo(returning,homeId)).revision;
assert.equal((await saveAddress(returning,addressInput('CI-WORK'))).status,302);
ar=listAddresses(await readAddresses(returning));assert.equal(ar.length,2);const workId=ar.find(a=>!a.isDefault).id;
assert.equal(listAddresses(await readAddresses(second)).length,0,'owner isolation');
assert.equal((await second.request(addressPath+'?edit='+homeId)).status,404);
assert.equal((await second.request(addressPath+'?remove='+homeId)).status,404);
assert.equal((await saveAddress(second,addressInput('HIJACK',homeId,oldHome))).status,404);
for(const handler of ['Default','Delete'])assert.equal((await addressAction(second,handler,homeId,oldHome)).status,404);
const workRevision=(await editInfo(returning,workId)).revision;
assert.equal((await addressAction(returning,'Default',workId,workRevision)).status,302);
ar=listAddresses(await readAddresses(returning));assert.equal(ar.filter(a=>a.isDefault).length,1);assert.equal(ar[0].id,workId);
assert.equal((await saveAddress(returning,addressInput('STALE',homeId,oldHome))).status,409,'old revision rejected');
const currentHome=(await editInfo(returning,homeId)).revision;
assert.equal((await saveAddress(returning,addressInput('CI-EDIT <script>',homeId,currentHome))).status,302);
ah=await readAddresses(returning);assert.doesNotMatch(ah,/CI-EDIT <script>/);assert.match(ah,/CI-EDIT/);
assert.equal((await returning.request(addressPath+'?remove='+workId)).status,200,'delete confirmation is read-only');
assert.equal(listAddresses(await readAddresses(returning)).length,2);
assert.equal((await addressAction(returning,'Delete',workId,(await editInfo(returning,workId)).revision)).status,302);
ar=listAddresses(await readAddresses(returning));assert.equal(ar.length,1);assert.equal(ar[0].id,homeId);assert.equal(ar[0].isDefault,true);
assert.equal((await addressAction(returning,'Delete',homeId,(await editInfo(returning,homeId)).revision)).status,302);
assert.equal(listAddresses(await readAddresses(returning)).length,0);
const addressForm=await page(returning,addressPath+'?add=true'),addressCsrf=token(addressForm);
const concurrent=await Promise.all(['CI-PARALLEL-1','CI-PARALLEL-2'].map(title=>returning.request(addressPath+'?handler=Save',{...addressInput(title),__RequestVerificationToken:addressCsrf})));
assert.ok(concurrent.every(r=>r.status===302));ar=listAddresses(await readAddresses(returning));assert.equal(ar.length,2);assert.equal(ar.filter(a=>a.isDefault).length,1,'parallel first creates share one default');
console.log('PASS: 008-C address CRUD, normalized phone/postal, default promotion, stale revision, parallel create, CSRF, administrator/guest/owner isolation and XSS encoding');
assert.equal((await returning.request('/cart/checkout')).status,404,'checkout disabled without explicit rehearsal opt-in');
const after=sql('snapshot').match(/CART-STOCK:([A-F0-9]+)/)[1];assert.equal(after,before,'no stock, reservation, rowversion or movement changes');sql('check');
console.log('PASS: 008-A CSRF, isolation, server price, exact variant, add/set/increase/decrease/remove, stock gate, parallel updates, OTP merge and review, persisted customer cart, logout, expiry and immutable inventory');
