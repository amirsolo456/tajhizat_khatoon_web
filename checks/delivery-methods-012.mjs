import assert from 'node:assert/strict';
import {readFile,mkdtemp,mkdir,writeFile,rm} from 'node:fs/promises';
import {spawn} from 'node:child_process';
import {tmpdir} from 'node:os';
import {join} from 'node:path';

if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci' ||
   process.env.Orders__EnableRehearsal!=='true' ||
   process.env.CustomerAuth__Provider!=='Development' ||
   !process.env.CustomerAuth__DevelopmentOtpFile ||
   !/Database=KhatoonDisposableCi(?:;|$)/i.test(process.env.ConnectionStrings__KhatoonEquipmentDb||''))
    throw new Error('Delivery checks require disposable SQL, Development OTP, and rehearsal-only checkout');

const base='http://127.0.0.1:5187',path='/admin/orders/delivery';
const pause=ms=>new Promise(r=>setTimeout(r,ms));
function session(){
    const cookies=new Map();
    const request=async(p,fields)=>{
        const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');
        const response=await fetch(base+p,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});
        for(const cookie of response.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1)) cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}
        return response;
    };return {request,cookies};
}
const decode=s=>(s||'').replace(/&#x([0-9a-f]+);/gi,(_,n)=>String.fromCodePoint(parseInt(n,16)))
    .replace(/&#([0-9]+);/g,(_,n)=>String.fromCodePoint(Number(n)))
    .replace(/&quot;/g,'"').replace(/&apos;/g,"'").replace(/&lt;/g,'<').replace(/&gt;/g,'>').replace(/&amp;/g,'&');
function token(html){const m=html.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF form token');return decode(m[1]);}
function field(html,name){
    const tag=[...html.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes('name="'+name+'"'))?.[0];
    assert.ok(tag,'field '+name);return decode(tag.match(/\bvalue="([^"]*)"/)?.[1]??'');
}
function textarea(html,name){
    const match=[...html.matchAll(/<textarea\b[^>]*>([\s\S]*?)<\/textarea>/g)].find(v=>v[0].includes('name="'+name+'"'));
    assert.ok(match,'textarea '+name);return decode(match[1]).replace(/\r\n/g,'\n').trim();
}
function attr(tag,name){return decode(tag.match(new RegExp('\\b'+name+'="([^"]*)"','i'))?.[1]??'');}
const tags=(html,name)=>[...html.matchAll(/<[a-zA-Z][^>]*>/g)].map(m=>m[0]).filter(t=>new RegExp('\\b'+name+'(?:\\s|=|>)','i').test(t));
async function page(s,p){const response=await s.request(p);assert.equal(response.status,200,p);return response.text();}
async function adminLogin(){
    const s=session(),h=await page(s,'/account/login');
    assert.equal((await s.request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(h)})).status,302);
    return s;
}
async function customerLogin(){
    const phone='09120000073',s=session(),h=await page(s,'/customer/login');
    assert.equal((await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)})).status,302);
    const line=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith('+98'+phone.slice(1)+' ')).at(-1);
    assert.ok(line,'development OTP emitted');const value=line.split(' ')[1];assert.match(value,/^\d{6}$/);
    const verify=await page(s,'/customer/verify');let response=await s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(verify)});
    assert.equal(response.status,302);
    if(response.headers.get('location')?.toLowerCase().startsWith('/customer/display-name')){
        const h=await page(s,'/customer/display-name');
        response=await s.request('/customer/display-name?handler=Skip',{__RequestVerificationToken:token(h)});
        assert.equal(response.status,302);
    }
    assert.equal(response.headers.get('location'),'/');return s;
}
const guest=session(),admin=await adminLogin(),customer=await customerLogin();
assert.equal((await guest.request(path)).status,302,'anonymous cannot read delivery administration');
assert.equal((await customer.request(path)).status,302,'customer cannot read delivery administration');
assert.equal((await guest.request('/cart/checkout')).status,302,'guest cannot create checkout order');
assert.ok([302,400,401,403].includes((await guest.request(path+'?handler=Save',{'Input.Name':'forged guest'})).status),'anonymous cannot mutate');
const customerProfile=await page(customer,'/customer');
const reviewUrl='/admin/orders/payment-review';
assert.equal((await guest.request(reviewUrl)).status,302,'anonymous payment review admin blocked');
assert.equal((await customer.request(reviewUrl)).status,302,'customer cannot inspect payment review');
const review=await page(admin,reviewUrl);
assert.ok(review.includes('data-payment-review-empty')&&review.includes('data-payment-initiation="false"')&&review.includes('data-payment-reconciliation="false"')&&decode(review).includes('غیرفعال'),'actual admin queue empty and both runtime flags off');
const callback='/payments/zarinpal/callback?Authority=A'+('a'.repeat(35))+'&Status=OK';
const disabledCallback=await guest.request(callback);
assert.equal(disabledCallback.status,404,'public callback disabled by default');
assert.ok(!(await disabledCallback.text()).includes('A'+('a'.repeat(35))),'disabled callback never echoes authority');
assert.equal((await customer.request('/payments/zarinpal/start',{Number:'KH-'+('A'.repeat(32)),__RequestVerificationToken:token(customerProfile)})).status,404,'authenticated start disabled');
assert.equal((await customer.request('/cart/checkout?handler=PlaceLive',{approval:'forged',__RequestVerificationToken:token(customerProfile)})).status,404,'real checkout placement disabled in rehearsal app');
const adminCsrf=token(await page(admin,path));
const dormantEvidence={attemptId:'12345678-1234-4321-8765-123456789abc',operation:'22345678-1234-4321-8765-123456789abc',__RequestVerificationToken:adminCsrf};
assert.equal((await admin.request(reviewUrl+'?handler=Observe',dormantEvidence)).status,404,'even authenticated admin cannot inquire with reconciliation disabled');
assert.equal((await admin.request(reviewUrl+'?handler=Release',{...dormantEvidence,evidenceId:'32345678-1234-4321-8765-123456789abc',confirmed:'true'})).status,404,'even authenticated admin cannot release with reconciliation disabled');
console.log('PASS: actual Store payment routes fail closed, no authority echo, role-protected empty review UI and disabled inquiry/release; rehearsal remains separate');
assert.ok([302,400,401,403].includes((await customer.request(path+'?handler=Save',{'Input.Name':'forged customer',__RequestVerificationToken:token(customerProfile)})).status),'customer cannot mutate');
assert.ok([302,400,401,403].includes((await customer.request(path+'?handler=Preview',{'Preview.Province':'زنجان','Preview.City':'زنجان','Preview.GoodsToman':'1000',__RequestVerificationToken:token(customerProfile)})).status),'customer cannot access quote preview');
async function list(){
    const h=await page(admin,path);
    const rows=tags(h,'data-delivery-method').map(t=>({
        id:attr(t,'data-method-id'),name:attr(t,'data-method-name'),kind:attr(t,'data-method-kind'),active:attr(t,'data-method-active').toLowerCase(),
        revision:attr(t,'data-method-revision'),fee:attr(t,'data-method-fee-irr')
    }));
    assert.ok(rows.every(r=>r.id&&r.name&&r.kind&&r.revision),'actual list metadata');
    return {h,rows};
}
async function row(name){
    const matches=(await list()).rows.filter(r=>r.name===name);
    assert.equal(matches.length,1,'unique delivery method '+name);return matches[0];
}
function quoteRows(h){
    return tags(h,'data-delivery-quote').map(t=>({
        id:attr(t,'data-quote-method-id'),kind:attr(t,'data-quote-kind'),fee:attr(t,'data-quote-fee-irr'),payable:attr(t,'data-quote-payable-irr')
    }));
}
function expectedQuote(quotes,row,fee,payable){
    const matches=quotes.filter(q=>q.id===row.id);assert.equal(matches.length,1,'eligible quote for '+row.name);
    assert.equal(matches[0].kind,row.kind==='ManualQuote'?'ManualQuote':'Payable');
    assert.equal(matches[0].fee,fee,'exact delivery IRR for '+row.name);
    assert.equal(matches[0].payable,payable,'exact payable IRR for '+row.name);
}
async function preview(province,city,goods='125000',expectedStatus=200){
    const h=await page(admin,path);
    const r=await admin.request(path+'?handler=Preview',{'Preview.Province':province,'Preview.City':city,'Preview.GoodsToman':goods,__RequestVerificationToken:token(h)});
    assert.equal(r.status,expectedStatus,'preview validation');
    return quoteRows(await r.text());
}
const defaults={
    'Input.Name':'CI nationwide delivery','Input.Kind':'FixedFee','Input.FeeToman':'24000',
    'Input.ZeroFeeConfirmed':'false','Input.Nationwide':'true','Input.IsEnabled':'true','Input.SortOrder':'10',
    'Input.Instructions':'CI delivery only','Input.CoverageText':''
};
async function save(fields={},existing=null,revision=null){
    const h=await page(admin,path+(existing?'?editId='+existing.id:'?add=true'));
    return admin.request(path+'?handler=Save',{...defaults,'Input.Id':existing?existing.id:'0','Input.Revision':revision??field(h,'Input.Revision'),...fields,__RequestVerificationToken:token(h)});
}
async function created(fields={}){
    const r=await save(fields);assert.equal(r.status,302,'valid delivery method saved');return row(fields['Input.Name']??defaults['Input.Name']);
}
assert.equal((await list()).rows.length,0,'fresh migration has no fabricated delivery rates');
assert.deepEqual(await preview('زنجان','ابهر'),[],'empty configuration has no eligible method');
assert.equal((await admin.request(path+'?editId=999999999')).status,404,'unknown delivery method');
assert.equal((await admin.request(path+'?handler=Save',defaults)).status,400,'save requires CSRF');
assert.equal((await admin.request(path+'?handler=Preview',{'Preview.Province':'زنجان','Preview.City':'ابهر','Preview.GoodsToman':'125000'})).status,400,'preview requires CSRF');

for(const [label,fields] of [
    ['blank required name',{'Input.Name':' '}],
    ['negative fee',{'Input.FeeToman':'-1'}],
    ['fractional fee',{'Input.FeeToman':'12.5'}],
    ['fee IRR overflow',{'Input.FeeToman':'922337203685477581'}],
    ['zero explicitly confirmed',{'Input.FeeToman':'0','Input.ZeroFeeConfirmed':'false'}],
    ['coverage required when not nationwide',{'Input.Nationwide':'false','Input.CoverageText':''}],
    ['nationwide may not also contain coverage',{'Input.CoverageText':'زنجان'}],
    ['overlapping whole-province and city coverage',{'Input.Nationwide':'false','Input.CoverageText':'زنجان\nزنجان|ابهر'}],
    ['duplicate normalized region coverage',{'Input.Nationwide':'false','Input.CoverageText':'آذربايجان شرقي|تبريز\nآذربایجان شرقی|تبریز'}],
    ['manual quote cannot carry price',{'Input.Kind':'ManualQuote','Input.FeeToman':'1000'}],
    ['pickup requires location instructions',{'Input.Kind':'Pickup','Input.FeeToman':'0','Input.ZeroFeeConfirmed':'true','Input.Instructions':''}],
]){
    assert.equal((await save(fields)).status,400,label);
}
assert.equal((await list()).rows.length,0,'invalid method submissions never persist');

const nationwide=await created();
assert.equal(nationwide.kind,'FixedFee');assert.equal(nationwide.active,'true');assert.equal(nationwide.fee,'240000','whole toman converted exactly once to IRR');
assert.equal((await save()).status,400,'duplicate method name rejected');
assert.equal((await save({'Input.Name':'  CI NATIONWIDE DELIVERY  '})).status,400,'trimmed case-insensitive duplicate rejected');
assert.equal((await list()).rows.length,1);

const localFields={
    'Input.Name':'CI city delivery','Input.Kind':'FixedFee','Input.FeeToman':'13500','Input.Nationwide':'false',
    'Input.SortOrder':'20','Input.CoverageText':'آذربايجان شرقي|تبريز'
};
const local=await created(localFields);
assert.equal(local.kind,'FixedFee');assert.equal(local.fee,'135000');
const manualFields={
    'Input.Name':'CI transport quote','Input.Kind':'ManualQuote','Input.FeeToman':'','Input.ZeroFeeConfirmed':'false',
    'Input.Nationwide':'false','Input.SortOrder':'30','Input.CoverageText':'زنجان','Input.Instructions':'برای هزینه واقعی حمل استعلام می‌شود.'
};
const manual=await created(manualFields);
assert.equal(manual.kind,'ManualQuote');assert.equal(manual.fee,'','manual quote persists no invented numeric fee');
const pickupFields={
    'Input.Name':'CI local pickup','Input.Kind':'Pickup','Input.FeeToman':'0','Input.ZeroFeeConfirmed':'true',
    'Input.Nationwide':'false','Input.SortOrder':'40','Input.CoverageText':'زنجان|زنجان','Input.Instructions':'محل دریافت آزمایشی: زنجان، نشانی نمونه.'
};
const pickup=await created(pickupFields);
assert.equal(pickup.kind,'Pickup');assert.equal(pickup.fee,'0');
const zeroFields={
    'Input.Name':'CI explicitly free delivery','Input.Kind':'FixedFee','Input.FeeToman':'0','Input.ZeroFeeConfirmed':'true',
    'Input.Nationwide':'false','Input.SortOrder':'50','Input.CoverageText':'زنجان|ابهر'
};
const zero=await created(zeroFields);
assert.equal(zero.fee,'0','zero delivery fee only after explicit admin confirmation');

let quotes=await preview('آذربایجان شرقی','تبریز');
assert.equal(quotes.length,2,'nationwide plus exact normalized city coverage only');
expectedQuote(quotes,nationwide,'240000','1490000');
expectedQuote(quotes,local,'135000','1385000');
quotes=await preview('آذربایجان شرقی','مراغه');
assert.equal(quotes.length,1,'different city not eligible for city-only method');
expectedQuote(quotes,nationwide,'240000','1490000');
quotes=await preview('زنجان','ابهر');
assert.equal(quotes.length,3,'whole-province, nationwide and explicitly free matching city methods');
expectedQuote(quotes,nationwide,'240000','1490000');
expectedQuote(quotes,manual,'','');
expectedQuote(quotes,zero,'0','1250000');
quotes=await preview('زنجان','زنجان');
assert.equal(quotes.length,3,'selected pickup location/city only');
expectedQuote(quotes,nationwide,'240000','1490000');
expectedQuote(quotes,manual,'','');
expectedQuote(quotes,pickup,'0','1250000');
assert.deepEqual(await preview('','','125000',400),[],'unknown address fails closed, including nationwide');
assert.deepEqual(await preview('زنجان','','125000',400),[],'incomplete address fails closed');
assert.deepEqual(await preview('نامشخص','ابهر','125000',400),[],'explicit unknown address rejected');
assert.deepEqual(await preview('زنجان','ابهر','12.5',400),[],'non-whole goods toman rejected');
assert.deepEqual(await preview('زنجان','ابهر','922337203685477581',400),[],'goods IRR overflow rejected');

const localEdit=await page(admin,path+'?editId='+local.id);
assert.equal(field(localEdit,'Input.Revision'),local.revision);
const previousCoverage=textarea(localEdit,'Input.CoverageText');
assert.ok(previousCoverage.includes('|'),'city coverage round-trips without guessing');
const changeFields={...localFields,'Input.CoverageText':'آذربایجان شرقی|مراغه'};
assert.equal((await save(changeFields,local)).status,302);
const changed=await row(local.name);assert.notEqual(changed.revision,local.revision,'coverage change bumps parent revision');
assert.equal((await save(localFields,local,local.revision)).status,409,'stale parent revision rejected');
assert.equal((await row(local.name)).revision,changed.revision,'stale coverage save made no changes');
quotes=await preview('آذربایجان شرقی','تبریز');assert.deepEqual(quotes.map(q=>q.id),[nationwide.id],'old coverage removed');
quotes=await preview('آذربایجان شرقی','مراغه');
assert.equal(quotes.length,2,'new city coverage applies');
expectedQuote(quotes,changed,'135000','1385000');
assert.equal((await save({...changeFields,'Input.IsEnabled':'false'},changed)).status,302);
const disabled=await row(local.name);assert.equal(disabled.active,'false');assert.notEqual(disabled.revision,changed.revision);
quotes=await preview('آذربایجان شرقی','مراغه');
assert.deepEqual(quotes.map(q=>q.id),[nationwide.id],'disabled method remains stored but excluded from preview');
quotes=await preview('زنجان','ابهر','922337203685477580');
const unavailable=quotes.find(q=>q.id===nationwide.id);
assert.deepEqual(unavailable,{id:nationwide.id,kind:'Unavailable',fee:'',payable:''},'per-method sum overflow fails closed, no wrapped payable');
expectedQuote(quotes,manual,'','');
expectedQuote(quotes,zero,'0','9223372036854775800');
assert.equal((await save({'Input.IsEnabled':'false'},nationwide)).status,302);
const disabledNationwide=await row(nationwide.name);
assert.equal(disabledNationwide.active,'false');
assert.deepEqual(await preview('اصفهان','کاشان'),[],'valid region with no eligible active configured method returns no quote');
assert.equal((await save({'Input.IsEnabled':'true'},disabledNationwide)).status,302);

// The existing customer checkout remains explicitly rehearsal-only, with
// goods totals only; the new admin preview is neither a checkout nor a carrier call.
const address=await page(customer,'/customer/addresses?add=true');
assert.equal((await customer.request('/customer/addresses?handler=Save',{'Input.Id':'0','Input.Revision':'','Input.Title':'CI delivery address','Input.RecipientName':'CI receiver','Input.RecipientPhone':'09120000073','Input.Province':'زنجان','Input.City':'ابهر','Input.AddressLine':'نشانی آزمایشی','Input.PostalCode':'0123456789',__RequestVerificationToken:token(address)})).status,302);
const catalog=await(await fetch(base+'/api/catalog?pageSize=24')).json();
let chosen=null;
for(const item of catalog){
    const p=await(await fetch(base+'/api/catalog/'+encodeURIComponent(item.slug))).json();
    const variant=p.variants?.find(v=>Number(v.availableQuantity)>0);
    if(variant){chosen={p,variant};break;}
}
assert.ok(chosen,'available genuine catalog variant for unchanged checkout verification');
const detail=await page(customer,'/product/'+chosen.p.slug+'?variantId='+chosen.variant.id);
assert.equal((await customer.request('/cart?handler=Add',{variantId:String(chosen.variant.id),quantity:'1',productSlug:chosen.p.slug,__RequestVerificationToken:token(detail)})).status,302);
let cart=await page(customer,'/cart');
if(cart.includes('data-cart-price-warning')){
    assert.equal((await customer.request('/cart?handler=AcknowledgePrices',{quoteToken:field(cart,'quoteToken'),__RequestVerificationToken:token(cart)})).status,302);
    cart=await page(customer,'/cart');
}
assert.ok(!cart.includes('data-delivery-quote'),'no public delivery quote in cart');
const checkout=await page(customer,'/cart/checkout');
assert.match(decode(checkout),/هزینه ارسال محاسبه نشده است/,'delivery pricing not activated at checkout');
assert.match(checkout,/name="checkoutToken"/,'existing rehearsal checkout still functional');
assert.ok(!checkout.includes('data-delivery-quote')&&!checkout.includes(nationwide.name),'admin method/rate not exposed as customer quote');
assert.ok([401,403,404].includes((await customer.request('/api/delivery/quote')).status),'no public delivery quote API');
console.log('PASS: delivery setup and preview only; existing protected rehearsal checkout unchanged; no gateway or order creation attempted');


async function browserEvidence(){
    const profile=await mkdtemp(join(tmpdir(),'khatoon-delivery-chrome-'));
    const screenshots=process.env.KHATOON_BROWSER_SCREENSHOTS||join(profile,'screenshots');
    await mkdir(screenshots,{recursive:true});
    const chrome=spawn(process.env.CHROME_BIN||'google-chrome',['--headless=new','--no-sandbox','--disable-dev-shm-usage','--disable-gpu','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
    let spawnError,ws,sequence=0;chrome.on('error',e=>spawnError=e);
    const waiting=new Map();
    async function eventually(fn,label,timeout=15000){
        const until=Date.now()+timeout;
        while(Date.now()<until){if(spawnError)throw spawnError;try{const result=await fn();if(result)return result;}catch{}await pause(100);}
        throw new Error('Timed out: '+label);
    }
    function command(method,params={}){
        const id=++sequence;return new Promise((resolve,reject)=>{
            const timeout=setTimeout(()=>{waiting.delete(id);reject(new Error('CDP timeout: '+method));},15000);
            waiting.set(id,{resolve,reject,timeout});ws.send(JSON.stringify({id,method,params}));
        });
    }
    async function evaluate(expression){
        const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
        if(r.exceptionDetails)throw new Error('Delivery browser evaluation failed');return r.result.value;
    }
    async function navigate(p){
        await command('Page.navigate',{url:base+p});
        const expected=new URL(base+p);
        await eventually(()=>evaluate('document.readyState==="complete"&&location.pathname.toLowerCase()==='+JSON.stringify(expected.pathname.toLowerCase())+'&&location.search==='+JSON.stringify(expected.search)),'navigation '+p);
        await evaluate('document.fonts.ready.then(()=>true)');
    }
    async function viewport(width){
        const height=width<600?844:900;
        await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<600,screenWidth:width,screenHeight:height});
        await command('Emulation.setTouchEmulationEnabled',width<600?{enabled:true,maxTouchPoints:1}:{enabled:false});await pause(150);
    }
    async function screenshot(name,selector){
        const state=await evaluate('(()=>{const e=document.querySelector('+JSON.stringify(selector)+');if(!e)return null;e.scrollIntoView({block:"center"});const doc=document.documentElement,r=e.getBoundingClientRect();return {w:doc.clientWidth,scroll:doc.scrollWidth,rtl:getComputedStyle(document.body).direction==="rtl",visible:!!(r.width&&r.height),font:[...document.fonts].some(f=>f.family.includes("Vazirmatn")&&f.status==="loaded")};})()');
        assert.ok(state&&state.rtl&&state.visible&&state.font&&state.scroll<=state.w+3,'delivery admin UI RTL/no overflow '+name+' '+JSON.stringify(state));
        await pause(450);const r=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:false,fromSurface:true});
        await writeFile(join(screenshots,name+'.png'),Buffer.from(r.data,'base64'));
    }
    try{
        const port=await eventually(async()=>Number((await readFile(join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0]),'Chrome port',45000);
        const pages=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json(),target=pages.find(p=>p.type==='page');
        assert.ok(target?.webSocketDebuggerUrl);
        ws=new WebSocket(target.webSocketDebuggerUrl);
        await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true});});
        ws.addEventListener('message',event=>{const message=JSON.parse(event.data),item=waiting.get(message.id);if(!item)return;waiting.delete(message.id);clearTimeout(item.timeout);if(message.error)item.reject(new Error(message.error.message));else item.resolve(message.result);});
        await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
        for(const [name,value] of admin.cookies)await command('Network.setCookie',{name,value,url:base,path:'/'});
        for(const width of [1440,390]){
            await viewport(width);await navigate(path);
            await screenshot('delivery-admin-list-'+width,'[data-delivery-method]');
            await navigate(path+'?editId='+nationwide.id);
            await screenshot('delivery-admin-edit-'+width,'form:has([name="Input.Name"])');
            await navigate(path);
            const submitted=await evaluate('(()=>{const f=document.querySelector(\'form:has([name="Preview.Province"])\');if(!f)return false;f.querySelector(\'[name="Preview.Province"]\').value="زنجان";f.querySelector(\'[name="Preview.City"]\').value="ابهر";f.querySelector(\'[name="Preview.GoodsToman"]\').value="125000";f.requestSubmit();return true;})()');
            assert.ok(submitted,'actual preview form exists');
            await eventually(()=>evaluate('document.readyState==="complete"&&!!document.querySelector("[data-delivery-quote]")'),'admin browser preview');
            await screenshot('delivery-admin-preview-'+width,'[data-delivery-quote]');
        }
        console.log('PASS: Chrome delivery settings, edit and exact preview screens, actual admin at 1440/390 RTL without horizontal overflow');
    }finally{
        ws?.close();chrome.kill();
        await new Promise(r=>{if(chrome.exitCode!==null)r();else{chrome.once('exit',r);setTimeout(r,2000);}});
        await rm(profile,{recursive:true,force:true,maxRetries:8,retryDelay:200});
    }
}
await browserEvidence();
console.log('PASS: empty configuration, authenticated admin CRUD/preview, validation/CSRF, exact IRR/overflow, explicit zero/pickup, manual nonpayable, normalized coverage/revision/disable; no public quote/checkout integration');
