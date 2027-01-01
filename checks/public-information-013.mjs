import assert from 'node:assert/strict';
import {readFile,mkdtemp,mkdir,writeFile,rm} from 'node:fs/promises';
import {spawn,execFileSync} from 'node:child_process';
import {tmpdir} from 'node:os';
import {join} from 'node:path';

if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci' ||
   process.env.CustomerAuth__Provider!=='Development' ||
   !process.env.CustomerAuth__DevelopmentOtpFile ||
   !/Database=KhatoonDisposableCi(?:;|$)/i.test(process.env.ConnectionStrings__KhatoonEquipmentDb||''))
    throw new Error('Public information checks require disposable SQL and Development OTP');
const base='http://127.0.0.1:5187',path='/admin/settings/public-information';
const keys=['about','contact','shipping','returns','warranty','privacy','terms'];
const labels={about:'درباره',contact:'ارتباط',shipping:'ارسال',returns:'مرجوعی',warranty:'ضمانت',privacy:'حریم خصوصی',terms:'شرایط'};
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
    const m=[...html.matchAll(/<textarea\b[^>]*>([\s\S]*?)<\/textarea>/g)].find(v=>v[0].includes('name="'+name+'"'));
    assert.ok(m,'textarea '+name);return decode(m[1]).replace(/\r\n/g,'\n').trim();
}
function attr(tag,name){return decode(tag.match(new RegExp('\\b'+name+'="([^"]*)"','i'))?.[1]??'');}
const tags=(html,name)=>[...html.matchAll(/<[a-zA-Z][^>]*>/g)].map(m=>m[0]).filter(t=>new RegExp('\\b'+name+'(?:\\s|=|>)','i').test(t));
const plain=s=>decode(s.replace(/<[^>]+>/g,'')).replace(/\s+/g,' ').trim();
async function page(s,p){const response=await s.request(p);assert.equal(response.status,200,p);return response.text();}
async function adminLogin(){
    const s=session(),h=await page(s,'/account/login');
    assert.equal((await s.request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(h)})).status,302);
    return s;
}
async function customerLogin(){
    const phone='09120000074',s=session(),h=await page(s,'/customer/login');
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
const initialHome=await page(guest,'/');
const initialTrust=attr(tags(initialHome,'data-trust-seal')[0]??'','href');
assert.ok(initialTrust.startsWith('https://trustseal.enamad.ir/'),'existing genuine eNAMAD link');
const initialLogo=initialHome.match(/<img\b[^>]*class="store-brand-logo"[^>]*src="([^"]+)"/)?.[1];
assert.ok(initialLogo,'existing genuine logo');
const footer=html=>html.match(/<footer\b[\s\S]*?<\/footer>/i)?.[0]??'';
const dialog=(html,id)=>html.match(new RegExp('<dialog\\b[^>]*id="'+id+'"[\\s\\S]*?<\\/dialog>','i'))?.[0]??'';
function publishedLinks(html){
    const rows=tags(html,'data-public-info-link');
    for(const t of rows){const slug=attr(t,'data-public-info-link');assert.ok(keys.includes(slug));assert.equal(attr(t,'href'),'/information/'+slug,'actual fixed route');}
    return [...new Set(rows.map(t=>attr(t,'data-public-info-link')))].sort();
}
async function state(){
    const h=await page(admin,path);
    const rows=tags(h,'data-public-info-kind').map(t=>[attr(t,'data-public-info-kind'),attr(t,'data-public-info-status').toLowerCase()]);
    assert.equal(rows.length,7,'one admin slot per fixed allowlisted page');
    assert.deepEqual(rows.map(x=>x[0]).sort(),[...keys].sort());
    return Object.fromEntries(rows);
}
async function unavailable(slug){
    const r=await guest.request('/information/'+slug);
    assert.equal(r.status,404,'draft/withdrawn/unknown information is unavailable: '+slug);
    const h=await r.text();
    assert.ok(/noindex/i.test(r.headers.get('x-robots-tag')??'')||/<meta\b[^>]*name="robots"[^>]*content="[^"]*noindex/i.test(h),'unavailable page is noindex');
    assert.ok(!plain(h).includes('CI real public information')&&!plain(h).includes('CI private draft'),'unavailable response never leaks draft body');
}
function fixture(slug,revisionLabel='initial'){
    return {
        'Input.Title':'CI real public information '+labels[slug]+' '+revisionLabel,
        'Input.Summary':'خلاصه آزمایشی '+labels[slug]+' '+revisionLabel,
        'Input.Body':'متن آزمایشی تأییدشده برای '+labels[slug]+'\nCI genuine '+slug+' '+revisionLabel+' <script>window.__publicInfoXss=1</script> & details',
        'Input.Attest':'true'
    };
}
async function editor(slug){return page(admin,path+'/'+slug);}
async function action(slug,handler,fields={},revision=null){
    const h=await editor(slug);
    return admin.request(path+'/'+slug+'?handler='+handler,{
        ...(handler==='Withdraw'?{}:fixture(slug)),
        'Input.Revision':revision??field(h,'Input.Revision'),
        ...fields,__RequestVerificationToken:token(h)
    });
}
async function publication(slug,expected){
    const r=await guest.request('/information/'+slug);assert.equal(r.status,200,'published page available '+slug);
    const h=await r.text();
    assert.ok(/<meta\b[^>]*name="robots"[^>]*content="[^\"]*noindex/i.test(h),'published page still noindex before SEO launch');
    assert.equal(tags(h,'data-public-info-body').length,1,'real public text container');
    assert.equal(tags(h,'data-public-info-summary').length,1,'summary container');
    assert.ok(plain(h.match(/<h1\b[^>]*>[\s\S]*?<\/h1>/i)?.[0]??'').includes(expected['Input.Title']),'actual owner-attested title');
    assert.ok(plain(h).includes(expected['Input.Body'].replace(/\s+/g,' ').trim()),'exact owner-authored body without rendering markup');
    assert.ok(decode(h).includes(expected['Input.Summary']),'actual owner-authored summary');
    assert.ok(!h.includes('<script>window.__publicInfoXss=1</script>'),'stored markup never becomes executable');
    assert.ok(!h.includes(process.env.AdminBootstrap__Email),'never expose administrator identity');
    assert.equal(attr(tags(h,'data-trust-seal')[0]??'','href'),initialTrust,'genuine trust seal destination unchanged');
    return h;
}

assert.equal((await guest.request(path)).status,302,'anonymous cannot administer information');
assert.equal((await customer.request(path)).status,302,'customer cannot administer information');
assert.equal((await guest.request(path+'/about')).status,302);
assert.equal((await customer.request(path+'/about')).status,302);
const customerProfile=await page(customer,'/customer');
assert.ok([302,400,401,403].includes((await customer.request(path+'/about?handler=Publish',{...fixture('about'),__RequestVerificationToken:token(customerProfile)})).status),'customer cannot publish');
assert.ok([302,400,401,403].includes((await guest.request(path+'/about?handler=Publish',fixture('about'))).status),'anonymous cannot publish');
assert.equal((await admin.request(path+'/not-a-page')).status,404,'invalid admin key');
assert.equal((await admin.request(path+'/not-a-page?handler=Publish',{...fixture('about'),'Input.Revision':'',__RequestVerificationToken:token(await editor('about'))})).status,404,'invalid publication key cannot create arbitrary route');
assert.equal((await admin.request(path+'/about?handler=Publish',fixture('about'))).status,400,'publication requires CSRF');
assert.equal((await admin.request(path+'/about?handler=SaveDraft',fixture('about'))).status,400,'draft requires CSRF');
assert.equal((await admin.request(path+'/about?handler=Withdraw',{'Input.Revision':''})).status,400,'withdrawal requires CSRF');

// Migration creates no speculative, seeded or empty page records.
const password=(process.env.ConnectionStrings__KhatoonEquipmentDb||'').match(/(?:^|;)Password=([^;]+)/i)?.[1];
assert.ok(password,'disposable CI SQL connection configured');
const count=Number(execFileSync('docker',['exec','-e','SQLCMDPASSWORD','khatoon-ci-sql','/opt/mssql-tools18/bin/sqlcmd','-S','localhost','-U','sa','-C','-d','KhatoonDisposableCi','-b','-h','-1','-W','-Q','SET NOCOUNT ON; SELECT COUNT(*) FROM dbo.PublicInformationPages;'],{env:{...process.env,SQLCMDPASSWORD:password},encoding:'utf8',stdio:['ignore','pipe','pipe']}).trim());
assert.equal(count,0,'no fabricated public information seed rows');
const empty=await state();for(const kind of keys)assert.equal(empty[kind],'missing');
assert.deepEqual(publishedLinks(initialHome),[],'no empty public-information link');
assert.ok(initialHome.includes('href="#store-about"'),'genuine About footer anchor retained before publication');
assert.ok(initialHome.includes('href="/#home-social-title"'),'genuine contact social fallback retained');
for(const kind of keys)await unavailable(kind);
await unavailable('not-a-page');

const missingRevision=field(await editor('about'),'Input.Revision');
assert.equal(missingRevision,'');
for(const [label,fields] of [
    ['explicit publication approval',{'Input.Attest':'false'}],
    ['required title',{'Input.Title':' '}],
    ['title length',{'Input.Title':'x'.repeat(121)}],
    ['summary length',{'Input.Summary':'x'.repeat(301)}],
    ['required body',{'Input.Body':' '}],
    ['body length',{'Input.Body':'x'.repeat(12001)}]
]){
    assert.equal((await action('about','Publish',fields)).status,400,label);
    assert.equal((await state()).about,'missing','invalid publication does not create row');
}
const draft={'Input.Title':'CI private draft about','Input.Summary':'CI private draft summary','Input.Body':'CI private draft body with no attestation','Input.Attest':'false'};
assert.equal((await action('about','SaveDraft',draft)).status,302);
assert.equal((await state()).about,'draft');
assert.equal(textarea(await editor('about'),'Input.Body'),draft['Input.Body']);
await unavailable('about');
assert.deepEqual(publishedLinks(await page(guest,'/')),[],'draft not linked');
assert.equal((await action('about','Publish',{},missingRevision)).status,409,'stale missing revision rejected after draft insert');
assert.equal((await state()).about,'draft');
const beforePublishRevision=field(await editor('about'),'Input.Revision');
assert.equal((await action('about','Publish')).status,302);
assert.equal((await state()).about,'published');
assert.notEqual(field(await editor('about'),'Input.Revision'),beforePublishRevision,'publication changes rowversion');
await publication('about',fixture('about'));
assert.equal((await action('about','Withdraw',{},beforePublishRevision)).status,409,'stale withdrawal cannot hide latest publication');
await publication('about',fixture('about'));
assert.deepEqual(publishedLinks(await page(guest,'/')),['about']);

// Saving a draft explicitly unpublishes this revision until a new explicit
// approval. The previous published text must not be silently retained.
const revisionLabel='revised';
const revised=fixture('about',revisionLabel);
assert.equal((await action('about','SaveDraft',{...revised,'Input.Attest':'false'})).status,302);
assert.equal((await state()).about,'draft');await unavailable('about');
assert.deepEqual(publishedLinks(await page(guest,'/')),[],'draft save removes public link');
assert.equal(textarea(await editor('about'),'Input.Body'),revised['Input.Body']);
assert.equal((await action('about','Publish',{'Input.Attest':'false'})).status,400);
assert.equal((await state()).about,'draft');
assert.equal((await action('about','Publish',revised)).status,302);
await publication('about',revised);

for(const kind of keys.filter(k=>k!=='about')){
    assert.equal((await action(kind,'Publish')).status,302,'publish attested '+kind);
    await publication(kind,fixture(kind));
}
const all=await state();for(const kind of keys)assert.equal(all[kind],'published');
for(const publicPath of ['/','/products','/product/ci-c-test','/cart']){
    const h=await page(guest,publicPath);
    assert.deepEqual(publishedLinks(footer(h)),[...keys].sort(),'footer exposes only published fixed pages '+publicPath);
    assert.deepEqual(publishedLinks(dialog(h,'mobile-drawer')),[...keys].sort(),'installed drawer actual links '+publicPath);
    assert.ok(publishedLinks(dialog(h,'mobile-contact')).includes('contact'),'installed contact sheet actual page link');
    assert.equal(attr(tags(h,'data-trust-seal')[0]??'','href'),initialTrust,'existing genuine seal unaffected');
}

// Real admin-configured destinations, never synthetic public contact claims.
// These CI-only fixture URLs are inspected, not visited, and restored afterwards.
const socialPath='/admin/settings/social';
const socialKeys=['Instagram','WhatsApp','YouTube','Rubika'];
const socialFixture={Instagram:'https://www.instagram.com/khatoon_ci_fixture/',WhatsApp:'https://wa.me/989120000000',YouTube:'https://www.youtube.com/@khatoon_ci_fixture',Rubika:'https://rubika.ir/khatoon_ci_fixture'};
let socialForm=await page(admin,socialPath);
const originalSocial=Object.fromEntries(socialKeys.map(k=>[k,field(socialForm,k)]));
async function setSocial(values){
    const form=await page(admin,socialPath);
    assert.equal((await admin.request(socialPath,{...values,Revision:field(form,'Revision'),__RequestVerificationToken:token(form)})).status,302);
}
function contactSocial(h,platform,url){
    const matches=tags(h,'data-mobile-social').filter(t=>attr(t,'data-mobile-social')===platform);
    assert.ok(matches.some(t=>attr(t,'href')===url),'contact renders real configured '+platform+' link');
}
await setSocial(socialFixture);
try{
    const contact=await publication('contact',fixture('contact'));
    const main=contact.match(/<main\b[\s\S]*?<\/main>/i)?.[0]??'';
    assert.ok(main,'actual contact page content');
    for(const [k,v] of Object.entries(socialFixture))contactSocial(main,k.toLowerCase(),v);
    assert.equal(contact.match(/<img\b[^>]*class="store-brand-logo"[^>]*src="([^"]+)"/)?.[1],initialLogo,'real branding component unchanged');
    const home=await page(guest,'/');
    for(const [k,v] of Object.entries(socialFixture)){
        assert.ok(tags(home,'data-social-platform').some(t=>attr(t,'data-social-platform')===k.toLowerCase()&&attr(t,'href')===v),'existing homepage social links remain genuine');
    }
    assert.equal(attr(tags(home,'data-trust-seal')[0]??'','href'),initialTrust);
    await browserEvidence();
}finally{await setSocial(originalSocial);}


async function browserEvidence(){
    const profile=await mkdtemp(join(tmpdir(),'khatoon-public-info-chrome-'));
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
        if(r.exceptionDetails)throw new Error('Public information browser evaluation failed');return r.result.value;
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
        const state=await evaluate('(()=>{const e=document.querySelector('+JSON.stringify(selector)+');if(!e)return null;e.scrollIntoView({block:"center"});const doc=document.documentElement,r=e.getBoundingClientRect();return {w:doc.clientWidth,scroll:doc.scrollWidth,rtl:getComputedStyle(document.body).direction==="rtl",visible:!!(r.width&&r.height),font:[...document.fonts].some(f=>f.family.includes("Vazirmatn")&&f.status==="loaded"),xss:!!window.__publicInfoXss};})()');
        assert.ok(state&&state.rtl&&state.visible&&state.font&&!state.xss&&state.scroll<=state.w+3,'public information RTL/no overflow/no executable markup '+name+' '+JSON.stringify(state));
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
            await navigate('/');await screenshot('public-information-footer-'+width,'footer [data-public-info-link]');
            await navigate('/information/about');await screenshot('public-information-about-'+width,'[data-public-info-body]');
            await navigate('/information/contact');await screenshot('public-information-contact-'+width,'[data-public-info-body]');
            await navigate('/information/terms');await screenshot('public-information-terms-'+width,'[data-public-info-body]');
            await useCookies(admin);await navigate(path);
            await screenshot('public-information-admin-'+width,'[data-public-info-kind]');
            await navigate(path+'/shipping');await screenshot('public-information-editor-'+width,'form:has([name="Input.Title"])');
        }
        await viewport(390);await useCookies(guest);
        const installed=(await command('Page.addScriptToEvaluateOnNewDocument',{source:"Object.defineProperty(navigator,'standalone',{configurable:true,value:true})"})).identifier;
        await navigate('/');
        const drawer=await evaluate('(()=>{const a=document.querySelector("[data-mobile-open=mobile-drawer]");if(!a)return false;a.click();return true;})()');
        assert.ok(drawer,'installed drawer trigger');await eventually(()=>evaluate('document.querySelector("#mobile-drawer")?.open'),'installed drawer open');
        assert.equal(await evaluate('document.querySelectorAll("#mobile-drawer [data-public-info-link]").length'),7,'all approved public links in drawer');
        await screenshot('public-information-pwa-drawer-390','#mobile-drawer');
        await evaluate('document.querySelector("#mobile-drawer [data-mobile-close]").click();true');
        await eventually(()=>evaluate('!document.querySelector("#mobile-drawer").open'),'drawer closed');
        const contact=await evaluate('(()=>{const a=document.querySelector(".mobile-bottom-nav [data-mobile-open=mobile-contact]");if(!a)return false;a.click();return true;})()');
        assert.ok(contact,'installed contact trigger');await eventually(()=>evaluate('document.querySelector("#mobile-contact")?.open'),'installed contact sheet open');
        await screenshot('public-information-pwa-contact-sheet-390','#mobile-contact');
        assert.ok(await evaluate('!!document.querySelector("#mobile-contact a[data-public-info-link=contact][href=\\"/information/contact\\"]")'),'actual contact information link in installed sheet');
        await evaluate('document.querySelector("#mobile-contact a[data-public-info-link=contact]").click();true');
        await eventually(()=>evaluate('document.readyState==="complete"&&location.pathname==="/information/contact"'),'installed actual contact page route');
        await screenshot('public-information-pwa-contact-page-390','[data-public-info-body]');
        await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:installed});
        console.log('PASS: Chrome public footer/pages and actual admin editor at 1440/390 RTL; installed PWA drawer and contact sheet link to genuine published page, no markup execution');
    }finally{
        ws?.close();chrome.kill();
        await new Promise(r=>{if(chrome.exitCode!==null)r();else{chrome.once('exit',r);setTimeout(r,2000);}});
        // Chrome child processes can finish writing after the parent exits; retry cleanup without suppressing failures.
        await rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:150});
    }
}

// Withdraw exactly the current revision, remove links in both storefront and
// installed app, return 404/noindex, and restore the genuine fallback anchors.
assert.equal((await action('contact','Withdraw')).status,302);
assert.equal((await state()).contact,'draft');await unavailable('contact');
let links=await page(guest,'/');
assert.deepEqual(publishedLinks(footer(links)),keys.filter(k=>k!=='contact').sort());
assert.ok(!publishedLinks(dialog(links,'mobile-contact')).includes('contact'));
assert.ok(links.includes('href="/#home-social-title"'),'genuine contact social fallback still present');
assert.equal((await action('about','Withdraw')).status,302);
await unavailable('about');links=await page(guest,'/');
assert.ok(!publishedLinks(dialog(links,'mobile-drawer')).includes('about'));
assert.ok(dialog(links,'mobile-drawer').includes('href="#store-about"'),'genuine about anchor restored when page removed');
for(const kind of keys.filter(k=>k!=='about'&&k!=='contact')){
    await publication(kind,fixture(kind));assert.equal((await action(kind,'Withdraw')).status,302);await unavailable(kind);
}
links=await page(guest,'/');
assert.deepEqual(publishedLinks(links),[],'withdrawn pages have no dead published navigation links');
assert.equal(attr(tags(links,'data-trust-seal')[0]??'','href'),initialTrust,'unchanged genuine trust after all withdrawals');
assert.ok(links.includes('href="#store-about"')&&links.includes('href="/#home-social-title"'),'existing real fallback links remain');
console.log('PASS: real protected public-information drafts, explicit attested publication, validation/CSRF, stale revision, escaped markup, withdrawal/noindex and genuine navigation, branding and configured social links');
