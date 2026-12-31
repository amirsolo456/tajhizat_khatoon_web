import assert from 'node:assert/strict';
import {readFile,mkdtemp,mkdir,writeFile,rm} from 'node:fs/promises';
import {execFileSync,spawn} from 'node:child_process';
import {tmpdir} from 'node:os';
import {join} from 'node:path';

// Never run against a real database or a real SMS provider.
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci' ||
   process.env.CustomerAuth__Provider!=='Development' ||
   !process.env.CustomerAuth__DevelopmentOtpFile ||
   !/Database=KhatoonDisposableCi(?:;|$)/i.test(process.env.ConnectionStrings__KhatoonEquipmentDb||''))
    throw new Error('Review checks require the disposable SQL Server and Development OTP');
const base='http://127.0.0.1:5187';
const slug='ci-c-test', product='/product/'+slug, editor='/customer/reviews/'+slug;
const ownerPhone='09120000061', otherPhone='09120000062', ownerInternational='+989120000061', otherInternational='+989120000062';
const marker='CI genuine review alpha', replacement='CI genuine review revised alpha', otherMarker='CI genuine review beta';
const publicName='Review owner', privateName='Private review owner', adminReason='CI private moderation reason';
const pause=ms=>new Promise(r=>setTimeout(r,ms));
function session(){
    const cookies=new Map();
    const request=async(path,fields)=>{
        const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');
        const response=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});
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
function attr(tag,name){return decode(tag.match(new RegExp('\\b'+name+'="([^"]*)"','i'))?.[1]??'');}
const tags=(html,name)=>[...html.matchAll(/<[a-zA-Z][^>]*>/g)].map(m=>m[0]).filter(t=>new RegExp('\\b'+name+'(?:\\s|=|>)','i').test(t));
const plain=s=>decode(s.replace(/<[^>]+>/g,'')).replace(/\s+/g,' ').trim();
async function page(s,path){const response=await s.request(path);assert.equal(response.status,200,path);return response.text();}
async function loginCustomer(phone,international,displayName){
    const s=session(),login=await page(s,'/customer/login');
    assert.equal((await s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(login)})).status,302,'development OTP');
    const line=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith(international+' ')).at(-1);
    assert.ok(line,'development OTP emitted');const value=line.split(' ')[1];assert.match(value,/^\d{6}$/);
    const verify=await page(s,'/customer/verify');
    const res=await s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(verify)});
    assert.equal(res.status,302);const location=res.headers.get('location');
    if(location?.toLowerCase().startsWith('/customer/display-name')){
        const h=await page(s,'/customer/display-name');
        assert.equal((await s.request('/customer/display-name',{DisplayName:displayName,PublicConsent:'true',__RequestVerificationToken:token(h)})).status,302);
    }
    return s;
}
async function loginAdmin(){
    const s=session(),h=await page(s,'/account/login');
    assert.equal((await s.request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(h)})).status,302);
    return s;
}
// Time passing and temporary eligibility toggles only; all review rows and
// moderation are created through their real HTTP entry points.
const sqlPassword=(process.env.ConnectionStrings__KhatoonEquipmentDb||'').match(/(?:^|;)Password=([^;]+)/i)?.[1];
assert.ok(sqlPassword,'disposable CI SQL connection configured');
function sql(query){
    return execFileSync('docker',['exec','-e','SQLCMDPASSWORD','khatoon-ci-sql','/opt/mssql-tools18/bin/sqlcmd','-S','localhost','-U','sa','-C','-d','KhatoonDisposableCi','-b','-h','-1','-W','-Q',query],
        {env:{...process.env,SQLCMDPASSWORD:sqlPassword},encoding:'utf8',stdio:['ignore','pipe','pipe']}).trim();
}
function age(phone){assert.match(phone,/^\+98\d{10}$/);sql("SET NOCOUNT ON; UPDATE dbo.ProductReviews SET SubmittedUtc=DATEADD(minute,-3,SYSUTCDATETIME()) WHERE CustomerId=(SELECT Id FROM dbo.Customers WHERE Phone=N'"+phone+"');");}
function count(phone){assert.match(phone,/^\+98\d{10}$/);return Number(sql("SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.ProductReviews WHERE CustomerId=(SELECT Id FROM dbo.Customers WHERE Phone=N'"+phone+"');"));}
function statusRow(html,kind,productSlug){
    const rows=tags(html,kind).filter(x=>attr(x,'data-review-product')===productSlug);
    assert.equal(rows.length,1,kind+' exactly one owned review for '+productSlug);
    return {status:attr(rows[0],'data-review-status').toLowerCase(),revision:attr(rows[0],'data-review-revision'),tag:rows[0]};
}
async function own(s,productSlug=slug){return statusRow(await page(s,'/customer/reviews'),'data-own-review',productSlug);}
async function save(s,path,html,body){
    return s.request(path,{'Input.Rating':'5','Input.Text':marker,'Input.PublicConsent':'true','Input.Revision':field(html,'Input.Revision'),__RequestVerificationToken:token(html),...body});
}
async function moderationRows(admin){
    const h=await page(admin,'/admin/reviews?status=all');
    assert.ok(!plain(h).includes(privateName)&&!plain(h).includes(ownerInternational)&&!plain(h).includes(ownerPhone),'moderation view excludes private name and phone');
    return {h,rows:tags(h,'data-review-id').filter(t=>attr(t,'data-review-product')===slug).map(t=>({id:attr(t,'data-review-id'),revision:attr(t,'data-review-revision'),status:attr(t,'data-review-status').toLowerCase(),selected:attr(t,'data-review-selected').toLowerCase(),tag:t}))};
}
async function moderate(admin,row,action,reason=''){
    const {h}=await moderationRows(admin);
    const r=await admin.request('/admin/reviews?handler=Moderate',{id:row.id,revision:row.revision,action,reason,__RequestVerificationToken:token(h)});
    assert.equal(r.status,302,'moderation '+action);
}
async function current(admin,id){const r=(await moderationRows(admin)).rows.find(x=>x.id===id);assert.ok(r,'review moderation row');return r;}
async function publicState(guest,expected,{name,selected=false,text=marker}={}){
    const p=await page(guest,product),h=await page(guest,'/');
    const productCount=tags(p,'data-product-review').length,homeCount=tags(h,'data-home-review').length;
    assert.equal(productCount,expected,'approved public product review count');
    assert.equal(homeCount,selected?1:0,'selected homepage review count');
    if(expected){
        assert.ok(plain(p).includes(text),'actual approved review text');
        if(name)assert.ok(plain(p).includes(name),'actual selected attribution');
        assert.ok(tags(p,'data-review-name').length>=expected&&tags(p,'data-review-rating').length>=expected&&tags(p,'data-review-text').length>=expected);
    }else assert.ok(!plain(p).includes(marker)&&!plain(p).includes(replacement)&&!plain(p).includes(otherMarker),'unapproved/withdrawn reviews never public');
    if(selected){assert.ok(plain(h).includes(text),'actual selected excerpt');if(name)assert.ok(plain(h).includes(name));}
    else assert.ok(!plain(h).includes(marker)&&!plain(h).includes(replacement)&&!plain(h).includes(otherMarker),'no fake/hidden homepage review');
    for(const html of [p,h]){
        const v=plain(html);
        assert.ok(!v.includes(ownerInternational)&&!v.includes(ownerPhone)&&!v.includes(otherInternational)&&!v.includes(otherPhone)&&!v.includes(privateName)&&!v.includes(adminReason),'public review PII and moderation reason never exposed');
        assert.ok(!v.includes('خریدار تأییدشده')&&!v.includes('خریدار تاییدشده'),'no unproven verified-buyer label');
    }
}
const guest=session();
assert.equal((await guest.request('/customer/reviews')).status,302,'guest cannot list own reviews');
assert.equal((await guest.request(editor)).status,302,'guest cannot edit review');
assert.equal((await guest.request('/admin/reviews')).status,302,'guest cannot moderate');
await publicState(guest,0);
const admin=await loginAdmin();
assert.equal((await admin.request(editor)).status,302,'administrator alone cannot act as customer');
assert.equal(tags(await page(admin,'/admin/reviews?status=all'),'data-review-id').length,0,'no fabricated database review rows');

const owner=await loginCustomer(ownerPhone,ownerInternational,publicName);
let account=await page(owner,'/customer');
assert.equal((await owner.request('/customer',{Name:privateName,__RequestVerificationToken:token(account)})).status,302);
assert.equal((await owner.request('/admin/reviews')).status,302,'customer cannot moderate');
assert.equal((await owner.request('/customer/reviews/ci-draft')).status,404,'draft product cannot be reviewed');
let form=await page(owner,editor);
assert.equal((await owner.request(editor,{'Input.Rating':'5','Input.Text':marker,'Input.PublicConsent':'true'})).status,400,'review submission requires CSRF');
for(const [label,body] of [
    ['zero rating',{'Input.Rating':'0'}],
    ['rating above five',{'Input.Rating':'6'}],
    ['required public text consent',{'Input.PublicConsent':'false'}],
    ['too-short text',{'Input.Text':'x'}],
    ['too-long text',{'Input.Text':'x'.repeat(1001)}],
    ['Persian mobile digits',{'Input.Text':'please contact ۰۹۱۲۱۲۳۴۵۶۷ here'}],
    ['email',{'Input.Text':'please contact review@example.com'}],
    ['external URL',{'Input.Text':'please visit https://example.com now'}],
]){
    const res=await save(owner,editor,form,body);assert.equal(res.status,400,label+' invalid');
}
assert.equal(count(ownerInternational),0,'invalid submissions never persist');
const escapedText=marker+' <script>window.__reviewXss=1</script> & quality';
const creation=await Promise.all([
    save(owner,editor,form,{'Input.Text':escapedText,CustomerId:'999999',ProductId:'999999',Status:'Approved'}),
    save(owner,editor,form,{'Input.Text':escapedText,CustomerId:'999998',ProductId:'999998',Status:'Approved'}),
]);
let accepted=creation.find(r=>r.status===302);
let initialText=escapedText;
if(!accepted){
    // Escaping or rejection of markup are both safe. If the validator rejects
    // angle brackets, verify the ordinary accepted review through the same form.
    assert.ok(creation.every(r=>r.status===400),'markup rejected consistently');
    form=await page(owner,editor);
    accepted=await save(owner,editor,form,{'Input.Text':marker,CustomerId:'999999',ProductId:'999999',Status:'Approved'});
    assert.equal(accepted.status,302,'valid review accepted after markup rejected');
    initialText=marker;
}else{
    assert.equal(creation.filter(r=>r.status===302).length,1,'concurrent duplicate submission only one success');
    assert.ok(creation.some(r=>[409,429].includes(r.status)),'duplicate mutation refused');
}
assert.equal(count(ownerInternational),1,'one per customer/product, forged posted IDs ignored');
assert.equal((await own(owner)).status,'pending','customer cannot publish or select own review');
await publicState(guest,0);
form=await page(owner,editor);
assert.equal((await save(owner,editor,form,{'Input.Text':replacement})).status,429,'per-customer review write cooldown');
const rows=(await moderationRows(admin)).rows;
assert.equal(rows.length,1);const id=rows[0].id,oldRevision=rows[0];
assert.ok(id&&oldRevision.revision);
await moderate(admin,oldRevision,'select');
assert.equal((await current(admin,id)).status,'pending','pending review cannot be selected');
await moderate(admin,await current(admin,id),'approve');
assert.equal((await current(admin,id)).status,'approved');
await moderate(admin,oldRevision,'reject',adminReason);
assert.equal((await current(admin,id)).status,'approved','stale moderator revision cannot overwrite approval');
await moderate(admin,await current(admin,id),'select');
assert.equal((await current(admin,id)).selected,'true');
await publicState(guest,1,{name:publicName,selected:true,text:marker});
const rawApproved=await page(guest,product);
assert.ok(!rawApproved.includes('<script>window.__reviewXss=1</script>'),'stored markup never becomes executable');
if(initialText===escapedText)assert.ok(decode(rawApproved).includes(escapedText),'plain-text markup retained only as escaped content');

// A bounded real browser pass exercises public, account, admin and installed
// standalone surfaces while an approved selected review actually exists.
async function browserEvidence(){
    const profile=await mkdtemp(join(tmpdir(),'khatoon-review-chrome-'));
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
        if(r.exceptionDetails)throw new Error('Review browser evaluation failed');return r.result.value;
    }
    async function navigate(path){
        await command('Page.navigate',{url:base+path});
        const expected=new URL(base+path).pathname;
        await eventually(()=>evaluate('document.readyState==="complete"&&location.pathname.toLowerCase()==='+JSON.stringify(expected.toLowerCase())),'navigation '+path);
        await evaluate('document.fonts.ready.then(()=>true)');
    }
    async function viewport(width){
        const height=width<600?844:900;
        await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<600,screenWidth:width,screenHeight:height});
        await command('Emulation.setTouchEmulationEnabled',width<600?{enabled:true,maxTouchPoints:1}:{enabled:false});await pause(150);
    }
    async function screenshot(name,selector){
        const state=await evaluate('(()=>{const e=document.querySelector('+JSON.stringify(selector)+');if(!e)return null;e.scrollIntoView({block:"center"});const doc=document.documentElement,r=e.getBoundingClientRect();return {w:doc.clientWidth,scroll:doc.scrollWidth,rtl:getComputedStyle(document.body).direction==="rtl",visible:!!(r.width&&r.height),font:[...document.fonts].some(f=>f.family.includes("Vazirmatn")&&f.status==="loaded"),xss:!!window.__reviewXss};})()');
        assert.ok(state&&state.rtl&&state.visible&&state.font&&!state.xss&&state.scroll<=state.w+3,'review UI RTL/no overflow/no executable markup '+name+' '+JSON.stringify(state));
        await pause(450);const r=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:false,fromSurface:true});
        await writeFile(join(screenshots,name+'.png'),Buffer.from(r.data,'base64'));
    }
    async function useCookies(s){
        await command('Network.clearBrowserCookies');
        for(const [name,value] of s.cookies)await command('Network.setCookie',{name,value,url:base,path:'/'});
    }
    try{
        const port=await eventually(async()=>Number((await readFile(join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0]),'Chrome port',45000);
        const pages=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json(),target=pages.find(p=>p.type==='page');
        assert.ok(target?.webSocketDebuggerUrl);
        ws=new WebSocket(target.webSocketDebuggerUrl);
        await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true});});
        ws.addEventListener('message',event=>{const message=JSON.parse(event.data),item=waiting.get(message.id);if(!item)return;waiting.delete(message.id);clearTimeout(item.timeout);if(message.error)item.reject(new Error(message.error.message));else item.resolve(message.result);});
        await command('Page.enable');await command('Runtime.enable');await command('Network.enable');
        for(const width of [1440,390]){
            await viewport(width);await useCookies(guest);
            await navigate('/');await screenshot('reviews-home-'+width,'[data-home-review]');
            await navigate(product);
            assert.ok(await evaluate('!!document.querySelector("[data-detail-tab=reviews]")'),'review tab exists');
            await evaluate('document.querySelector("[data-detail-tab=reviews]").click();true');
            await screenshot('reviews-product-'+width,'[data-product-review]');
            await useCookies(owner);await navigate('/customer/reviews');await screenshot('reviews-own-'+width,'[data-own-review]');
            await navigate(editor);await screenshot('reviews-edit-'+width,'form:has([name="Input.Rating"])');
            await useCookies(admin);await navigate('/admin/reviews?status=all');await screenshot('reviews-admin-'+width,'[data-review-id]');
        }
        await viewport(390);await useCookies(owner);
        const installed=(await command('Page.addScriptToEvaluateOnNewDocument',{source:"Object.defineProperty(navigator,'standalone',{configurable:true,value:true})"})).identifier;
        await navigate('/');
        const open=await evaluate('(()=>{const a=document.querySelector(".mobile-bottom-nav [data-mobile-open=mobile-account]");if(!a)return false;a.click();return true;})()');
        assert.ok(open,'standalone account sheet trigger');await eventually(()=>evaluate('document.querySelector("#mobile-account")?.open'),'standalone account open');
        assert.ok(await evaluate('!!document.querySelector("#mobile-account a[href=\\"/customer/reviews\\"]")'),'actual reviews link in installed account sheet');
        await screenshot('reviews-pwa-account-390','#mobile-account');
        await navigate('/customer/reviews');await screenshot('reviews-pwa-own-390','[data-own-review]');
        await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:installed});
        console.log('PASS: Chrome public product tab/selected home, owned edit and admin review UI at 1440/390, standalone account review link and real RTL rendering');
    }finally{
        ws?.close();chrome.kill();
        await new Promise(resolve=>{
            if(chrome.exitCode!==null||chrome.signalCode!==null)return resolve();
            const timer=setTimeout(()=>{chrome.kill('SIGKILL');resolve();},5000);
            chrome.once('exit',()=>{clearTimeout(timer);resolve();});
        });
        // Chromium's subprocesses can finish writing their isolated temporary
        // profile after the main process exits. Retry only local cleanup; do
        // not turn a successfully verified browser flow into an ENOTEMPTY failure.
        await rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200}).catch(error=>{
            if(!['ENOTEMPTY','EBUSY','EPERM'].includes(error?.code))throw error;
            console.warn('Disposable Chrome profile cleanup deferred to the CI runner:',error.code);
        });
    }
}
await browserEvidence();

// Display-name consent governs attribution independently of review publication.
account=await page(owner,'/customer');
assert.equal((await owner.request('/customer?handler=DisplayName',{DisplayName:'Changed review label',PublicConsent:'false',DisplayRevision:field(account,'DisplayRevision'),__RequestVerificationToken:token(account)})).status,302);
await publicState(guest,1,{name:'مشتری خاتون',selected:true});
assert.ok(!plain(await page(guest,product)).includes(publicName)&&!plain(await page(guest,product)).includes('Changed review label'),'withdrawn name consent dynamically anonymizes all public reviews');
sql("SET NOCOUNT ON; UPDATE dbo.Customers SET IsActive=0 WHERE Phone=N'"+ownerInternational+"';");
try{await publicState(guest,0);}finally{sql("SET NOCOUNT ON; UPDATE dbo.Customers SET IsActive=1 WHERE Phone=N'"+ownerInternational+"';");}
await publicState(guest,1,{name:'مشتری خاتون',selected:true});
sql("SET NOCOUNT ON; UPDATE dbo.Products SET IsActive=0 WHERE Slug=N'"+slug+"';");
try{assert.equal((await guest.request(product)).status,404,'inactive product not public');assert.equal(tags(await page(guest,'/'),'data-home-review').length,0,'inactive product excluded from selected homepage');}finally{sql("SET NOCOUNT ON; UPDATE dbo.Products SET IsActive=1 WHERE Slug=N'"+slug+"';");}
await publicState(guest,1,{name:'مشتری خاتون',selected:true});

const other=await loginCustomer(otherPhone,otherInternational,'Second review owner');
assert.equal(tags(await page(other,'/customer/reviews'),'data-own-review').length,0,'second customer cannot see owner review record');
const otherForm=await page(other,editor);
assert.equal(field(otherForm,'Input.Revision'),'','second customer cannot receive owner revision');
const foreign=await save(other,editor,otherForm,{'Input.Revision':oldRevision.revision,'Input.Text':otherMarker});
assert.ok([400,409].includes(foreign.status),'foreign revision not accepted');
assert.equal(count(otherInternational),0);
assert.equal((await own(owner)).status,'approved','foreign request does not touch owner review');
assert.equal((await save(other,editor,await page(other,editor),{'Input.Text':otherMarker})).status,302);
assert.equal((await own(other)).status,'pending');
assert.equal(count(otherInternational),1);
await publicState(guest,1,{name:'مشتری خاتون',selected:true});
const second=(await moderationRows(admin)).rows.find(x=>x.id!==id);assert.ok(second);
await moderate(admin,second,'reject',adminReason);
assert.equal((await current(admin,second.id)).status,'rejected');
await publicState(guest,1,{name:'مشتری خاتون',selected:true});

age(ownerInternational);
const oldEdit=await page(owner,editor),oldEditRevision=field(oldEdit,'Input.Revision');assert.ok(oldEditRevision);
assert.equal((await save(owner,editor,oldEdit,{'Input.Text':replacement,'Input.Rating':'4'})).status,302,'owner edit resubmits for moderation');
assert.equal((await own(owner)).status,'pending');
assert.equal((await current(admin,id)).selected,'false','edition clears prior homepage selection');
await publicState(guest,0);
age(ownerInternational);
assert.equal((await save(owner,editor,oldEdit,{'Input.Text':'stale revision must fail'})).status,409,'stale owner edit cannot overwrite newer review');
await moderate(admin,await current(admin,id),'approve');
await moderate(admin,await current(admin,id),'select');
await publicState(guest,1,{text:replacement,name:'مشتری خاتون',selected:true});
await moderate(admin,await current(admin,id),'unselect');
await publicState(guest,1,{text:replacement,name:'مشتری خاتون',selected:false});
await moderate(admin,await current(admin,id),'select');
const withdrawal=await page(owner,editor),revision=field(withdrawal,'Input.Revision');assert.ok(revision);
assert.equal((await owner.request(editor+'?handler=Withdraw',{revision})).status,400,'withdrawal requires CSRF');
assert.equal((await owner.request(editor+'?handler=Withdraw',{revision,__RequestVerificationToken:token(withdrawal)})).status,302,'owner can immediately withdraw review despite cooldown');
assert.equal((await own(owner)).status,'withdrawn');
assert.equal((await current(admin,id)).selected,'false');
await publicState(guest,0);
// Daily cap uses actual distinct published products. Age only the cooldown;
// all genuine user submissions remain inside the same rolling day.
const catalog=await(await fetch(base+'/api/catalog?pageSize=24')).json();
const distinct=[...new Set(catalog.map(p=>p.slug))].filter(x=>x!==slug).slice(0,5);
assert.equal(distinct.length,5,'enough real published product fixtures to test review daily cap');
for(let i=0;i<distinct.length;i++){
    age(otherInternational);
    const path='/customer/reviews/'+encodeURIComponent(distinct[i]),h=await page(other,path);
    const r=await save(other,path,h,{'Input.Text':'CI additional genuine pending review '+String(i+1)});
    assert.equal(r.status,i<4?302:429,i<4?'additional distinct review accepted':'sixth new product review inside the day rate limited');
}
assert.equal(count(otherInternational),5,'rolling new-review cap persisted across products');
await publicState(guest,0);
console.log('PASS: real review ownership, OTP, consent, validation/PII, safe plain text, duplicate concurrency, cooldown/daily cap, admin moderation/selection/stale revision, active eligibility, dynamic attribution, edit reset and immediate withdrawal');
