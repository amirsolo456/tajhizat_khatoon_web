import assert from 'node:assert/strict';
import {runInNewContext} from 'node:vm';
import {spawn} from 'node:child_process';
import {mkdtemp,readFile,mkdir,writeFile,rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL only');
const base='http://127.0.0.1:5187';
const profile=await mkdtemp(join(tmpdir(),'khatoon-chrome-'));
const screenshots=process.env.KHATOON_BROWSER_SCREENSHOTS||join(profile,'screenshots');
await mkdir(screenshots,{recursive:true});
const chrome=spawn(process.env.CHROME_BIN||'google-chrome',['--headless=new','--no-sandbox','--disable-dev-shm-usage','--disable-gpu','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:'ignore'});
let spawnError;chrome.on('error',e=>spawnError=e);
let socket,sequence=0,heldDocument=null,holdDocument=false;
const waiting=new Map();
const delay=ms=>new Promise(r=>setTimeout(r,ms));
async function eventually(fn,label,timeout=15000){
    const until=Date.now()+timeout;
    while(Date.now()<until){if(spawnError)throw spawnError;try{const result=await fn();if(result)return result;}catch{}await delay(100);}
    throw new Error('Timed out: '+label);
}
function command(method,params={}){
    const id=++sequence;
    return new Promise((resolve,reject)=>{
        const timeout=setTimeout(()=>{waiting.delete(id);reject(new Error('CDP timeout: '+method));},15000);
        waiting.set(id,{resolve,reject,timeout});socket.send(JSON.stringify({id,method,params}));
    });
}
async function evaluate(expression){
    const r=await command('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
    if(r.exceptionDetails)throw new Error('Browser evaluation failed: '+r.exceptionDetails.text);
    return r.result.value;
}
async function navigate(path){
    await command('Page.navigate',{url:base+path});
    await eventually(()=>evaluate(`document.readyState==='complete'&&location.pathname.toLowerCase()===${JSON.stringify(path.split('?')[0].toLowerCase())}`),'navigation '+path);
    await evaluate('document.fonts.ready.then(()=>true)');
}
async function viewport(width,height){
    await command('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:width<600,screenWidth:width,screenHeight:height});
    await command('Emulation.setTouchEmulationEnabled',width<600?{enabled:true,maxTouchPoints:1}:{enabled:false});
    await delay(150);
}
async function screenshot(name){
    const r=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:false,fromSurface:true});
    await writeFile(join(screenshots,name+'.png'),Buffer.from(r.data,'base64'));
}
async function click(selector){
    const rect=await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});if(!e)return null;e.scrollIntoView({block:'center',inline:'center'});const r=e.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()`);
    assert.ok(rect,'click target '+selector);
    const hit=await evaluate(`(()=>{const e=document.elementFromPoint(${rect.x},${rect.y});return !!e?.closest(${JSON.stringify(selector)});})()`);
    assert.ok(hit,'browser target is visible at pointer location '+selector);
    if(await evaluate('innerWidth<600')){
        await command('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x:rect.x,y:rect.y}]});
        await command('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
    }else{
        await command('Input.dispatchMouseEvent',{type:'mousePressed',x:rect.x,y:rect.y,button:'left',clickCount:1});
        await command('Input.dispatchMouseEvent',{type:'mouseReleased',x:rect.x,y:rect.y,button:'left',clickCount:1});
    }
}
async function key(selector,key,code,number){
    assert.equal(await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});if(!e)return false;e.scrollIntoView({block:'center'});e.focus();return document.activeElement===e;})()`),true);
    await command('Input.dispatchKeyEvent',{type:'keyDown',key,code,text:key===' '?' ':key==='Enter'?'\r':'',unmodifiedText:key===' '?' ':key==='Enter'?'\r':'',windowsVirtualKeyCode:number,nativeVirtualKeyCode:number});
    await command('Input.dispatchKeyEvent',{type:'keyUp',key,code,windowsVirtualKeyCode:number,nativeVirtualKeyCode:number});
}
async function layout(name,width,admin=false){
    const state=await evaluate(`(()=>{
        const doc=document.documentElement;
        const main=document.querySelector('main');
        const toolbar=document.querySelector('.home-header,.storefront-light-header');
        const tables=[...document.querySelectorAll('.admin-table-wrap')];
        const fields=[...document.querySelectorAll('label[for]')];
        const ids=[...document.querySelectorAll('[id]')].map(e=>e.id).filter(Boolean);
        return {rtl:getComputedStyle(document.body).direction==='rtl',lang:doc.lang,viewport:doc.clientWidth,windowWidth:innerWidth,scroll:doc.scrollWidth,
            toolbarBlur:toolbar?getComputedStyle(toolbar).backdropFilter:null,mainWidth:main?.getBoundingClientRect().width,missingLabels:fields.filter(l=>!document.getElementById(l.htmlFor)).map(l=>l.htmlFor),
            duplicateIds:ids.filter((id,i)=>ids.indexOf(id)!==i),
            tables:tables.map(t=>({width:t.clientWidth,scroll:t.scrollWidth,tabindex:t.tabIndex,overflow:getComputedStyle(t).overflowX,role:t.getAttribute('role')})),
            font:[...document.fonts].some(f=>f.family.includes('Vazirmatn')&&f.status==='loaded'),
            adminScript:!!document.querySelector('script[src*="admin.js"]')};
    })()`);
    assert.ok(state.rtl&&state.lang==='fa',name+' Persian RTL');
    assert.equal(state.windowWidth,width,name+' emulated window width '+JSON.stringify(state));
    assert.ok(state.viewport>=width-20&&state.viewport<=width+2,name+' viewport accounts for vertical scrollbar '+JSON.stringify(state));
    assert.ok(state.scroll<=state.viewport+3,name+' no page overflow '+JSON.stringify(state));
    assert.deepEqual(state.missingLabels,[],name+' labels');
    assert.deepEqual(state.duplicateIds,[],name+' unique IDs');
    assert.ok(state.font,name+' actual Vazirmatn loaded');
    assert.equal(state.adminScript,admin,name+' admin script isolated');
    if(state.toolbarBlur!==null)assert.ok(state.toolbarBlur.includes('blur(20px)'),name+' shared frosted toolbar');
    if(!admin&&width>700&&state.toolbarBlur!==null){
        const icons=await evaluate(`(()=>{const h=document.querySelector('.home-header,.storefront-light-header'),svgs=[...h.querySelectorAll('.header-cart>svg,.store-account-guest>svg,.store-account-trigger>svg:not(.glass-dropdown-chevron)')],cart=h.querySelector('.header-cart'),badge=cart?.querySelector('[data-cart-count]');return {icons:svgs.map(e=>{const r=e.getBoundingClientRect(),t=e.closest('a,summary').getBoundingClientRect();return {w:r.width,h:r.height,stroke:parseFloat(getComputedStyle(e).strokeWidth),tw:t.width,th:t.height};}),badge:badge?(()=>{const b=badge.getBoundingClientRect(),c=cart.getBoundingClientRect();return {inside:b.left>=c.left-1&&b.right<=c.right+1&&b.top>=c.top-1&&b.bottom<=c.bottom+1,count:badge.dataset.cartCount};})():null};})()`);
        assert.equal(icons.icons.length,2,name+' shared desktop account/cart icons');
        assert.ok(icons.icons.every(e=>e.w===28&&e.h===28&&Math.abs(e.stroke-1.9)<.01&&e.tw>=44&&e.th>=44)&&icons.badge?.inside&&/^\d+$/.test(icons.badge.count),name+' optical sizing, 44px targets, real count badge '+JSON.stringify(icons));
    }
    if(admin&&width<600)assert.ok(state.mainWidth>=state.viewport-4,name+' mobile main uses full width');
    if(admin){
        const visual=await evaluate(`(()=>{
            const css=e=>getComputedStyle(e),body=document.body,nav=document.querySelector('.admin-sidebar nav'),active=nav?.querySelectorAll('[aria-current="page"]'),header=document.querySelector('.admin-header');
            const controls=[...document.querySelectorAll('.admin-content input:not([type=hidden]):not([type=checkbox]):not([type=radio]),.admin-content select,.admin-content textarea')].filter(e=>e.getClientRects().length);
            const color=s=>s.match(/[0-9.]+/g)?.slice(0,3).map(Number)??[];
            const relative=s=>{const c=color(s).map(x=>{x/=255;return x<=.04045?x/12.92:((x+.055)/1.055)**2.4});return .2126*c[0]+.7152*c[1]+.0722*c[2]};
            const contrast=(a,b)=>{const x=relative(a),y=relative(b);return (Math.max(x,y)+.05)/(Math.min(x,y)+.05)};
            return {shell:body.classList.contains('admin-shell'),background:css(body).backgroundImage,text:css(body).color,header:css(header).backgroundColor,active:active?.length,selected:active?.[0]?.getAttribute('href'),selectedColor:active?.[0]?css(active[0]).backgroundColor:null,
              contrast:controls.map(e=>({contrast:contrast(css(e).color,css(e).backgroundColor),label:e.name||e.id})),
              narrowNav:css(nav).overflowX,navHeight:nav?.getBoundingClientRect().height,modalColor:css(document.querySelector('.admin-modal')).backgroundColor};
        })()`);
        assert.ok(visual.shell&&visual.background.includes('linear-gradient')&&visual.text==='rgb(248, 251, 246)'&&visual.header.startsWith('rgba(16, 27, 14,')&&visual.active===1&&visual.selectedColor==='rgb(23, 107, 58)'&&visual.modalColor==='rgb(28, 44, 25)',name+' authenticated Khatoon glass shell '+JSON.stringify(visual));
        assert.ok(visual.contrast.every(x=>Number.isFinite(x.contrast)&&x.contrast>=4.5),name+' readable field colors '+JSON.stringify(visual.contrast));
        if(width<600)assert.ok(['auto','scroll'].includes(visual.narrowNav),name+' mobile scrollable admin navigation');
    }
    for(const table of state.tables){assert.equal(table.role,'region');assert.equal(table.tabindex,0);assert.ok(['auto','scroll'].includes(table.overflow));}
    await screenshot(name);console.log('PASS: Chrome RTL '+name+' '+state.viewport+'px, no document overflow, font and label checks');
}
try{
    const port=await eventually(async()=>{const text=await readFile(join(profile,'DevToolsActivePort'),'utf8');return Number(text.split('\n')[0]);},'Chrome debugging port',45000);
    const pages=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
    const target=pages.find(p=>p.type==='page');assert.ok(target?.webSocketDebuggerUrl);
    socket=new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
    socket.addEventListener('message',event=>{const message=JSON.parse(event.data);if(message.method==='Fetch.requestPaused'){if(holdDocument){heldDocument=message.params.requestId;}else void command('Fetch.continueRequest',{requestId:message.params.requestId});return;}const item=waiting.get(message.id);if(!item)return;waiting.delete(message.id);clearTimeout(item.timeout);if(message.error)item.reject(new Error(message.error.message));else item.resolve(message.result);});
    await command('Page.enable');await command('Runtime.enable');
    // Native app mode is emulated via iOS' actual standalone API only for the
    // test document; normal browser and native installability are tested separately.
    async function appMode(){
        return (await command('Page.addScriptToEvaluateOnNewDocument',{source:"Object.defineProperty(navigator,'standalone',{configurable:true,value:true})"})).identifier;
    }
    async function closeAppSheet(id){
        await click('#'+id+' [data-mobile-close]');
        await eventually(()=>evaluate("!document.getElementById("+JSON.stringify(id)+").open"),'smooth app modal close');
    }
    async function openAppSheet(id,trigger){
        await click(trigger||'.mobile-bottom-nav [data-mobile-open='+id+']');
        await eventually(()=>evaluate("document.getElementById("+JSON.stringify(id)+").open"),'native app modal '+id);
        await delay(350);
    }
    async function checkAppSocial(configured,width){
        await openAppSheet('mobile-contact');
        const state=await evaluate(`(()=>{const p=document.querySelector('#mobile-contact'),cards=[...p.querySelectorAll('[data-mobile-social]')],r=cards.map(x=>x.getBoundingClientRect()),q=p.getBoundingClientRect();return {links:cards.map(x=>[x.dataset.mobileSocial,x.getAttribute('href'),x.getAttribute('aria-disabled')]),rtl:r[0].left>=r[1].right-1&&r[2].left>=r[3].right-1&&Math.abs(r[0].top-r[1].top)<2&&Math.abs(r[2].top-r[3].top)<2&&r.every(x=>Math.abs(x.width-r[0].width)<2),inside:q.left>=0&&q.right<=innerWidth&&q.bottom<=innerHeight,focus:p.contains(document.activeElement),scroll:document.documentElement.style.overflow,blur:getComputedStyle(p).backdropFilter,about:p.querySelector('a[href="#store-about"]')!=null,seal:p.querySelector('a[href*="trustseal.enamad.ir"]')?.referrerPolicy};})()`);
        assert.deepEqual(state.links.map(x=>x[0]),['instagram','whatsapp','youtube','rubika']);
        assert.ok(state.rtl&&state.inside&&state.focus&&state.scroll==='hidden'&&state.blur.includes('blur(20px)')&&state.about&&state.seal==='origin','native contact sheet RTL geometry '+JSON.stringify(state));
        assert.ok(state.links.every(x=>configured?x[1]?.startsWith('https://')&&!x[2]:!x[1]&&x[2]==='true'),'real saved links or explicitly inert placeholders');
        await screenshot('pwa-contact-'+(configured?'configured-':'missing-')+width);
        await closeAppSheet('mobile-contact');
        assert.equal(await evaluate("document.activeElement?.dataset.mobileOpen"),'mobile-contact','returns focus');
        await openAppSheet('mobile-drawer','.mobile-header-action[data-mobile-open=mobile-drawer]');
        const drawer=await evaluate(`(()=>{const p=document.querySelector('#mobile-drawer'),r=p.getBoundingClientRect();return {right:r.right,left:r.left,top:r.top,scroll:p.querySelector('.mobile-dialog-scroll').scrollHeight,links:[...p.querySelectorAll('[data-mobile-social]')].map(x=>[x.dataset.mobileSocial,x.getAttribute('href'),x.getAttribute('aria-disabled')])};})()`);
        assert.deepEqual(drawer.links,state.links,'one same DB social component in both surfaces');
        assert.ok(Math.abs(drawer.right-width)<2&&drawer.left>0&&drawer.top===0,'right modal drawer in RTL '+JSON.stringify(drawer));
        await evaluate("document.querySelector('#mobile-drawer .mobile-social-grid').scrollIntoView({block:'end'});true");await delay(400);
        await screenshot('pwa-drawer-'+(configured?'configured-':'missing-')+width);
        await key('#mobile-drawer [data-mobile-close]','Escape','Escape',27);
        await eventually(()=>evaluate("!document.querySelector('#mobile-drawer').open"),'Escape dismisses drawer');
        assert.equal(await evaluate("document.documentElement.style.overflow"),'','document scrolling restored');
    }
    if(process.argv.includes('--category-menu-preview')){
        const summary='[data-store-dropdown=category] summary',panel='[data-store-dropdown=category] [data-glass-dropdown-panel]';
        for(const width of [1440,390,320]){
            await viewport(width,width<600?844:900);await navigate('/');
            assert.equal(await evaluate("document.querySelector('[data-store-dropdown=category]').open"),false);
            const closedArrow=await evaluate("(()=>{const e=document.querySelector('[data-store-dropdown=category] .glass-dropdown-chevron');return {path:e.querySelector('path').getAttribute('d'),matrix:new DOMMatrixReadOnly(getComputedStyle(e).transform).m11};})()");
            assert.equal(closedArrow.path,'M5 14l7-7 7 7');assert.ok(closedArrow.matrix>.99,'physical upward chevron while closed, independent of RTL');
            await key(summary,'Enter','Enter',13);
            await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=category]').open"),'native keyboard disclosure');
            await delay(260);
            assert.ok(await evaluate("new DOMMatrixReadOnly(getComputedStyle(document.querySelector('[data-store-dropdown=category] .glass-dropdown-chevron')).transform).m11 < -.99"),'downward chevron while open');
            const state=await evaluate(`(()=>{const p=document.querySelector('${panel}'),r=p.getBoundingClientRect(),a=[...p.querySelectorAll('[data-category-menu-slug]')],f=a.filter(x=>x.dataset.categoryMenuSlug.startsWith('ci-menu-'));const g=p.querySelector('[data-category-menu-slug="ci-menu-parent"]'),c=p.querySelector('[data-category-menu-slug="ci-menu-first"]');return {rtl:getComputedStyle(p).direction==='rtl',blur:getComputedStyle(p).backdropFilter,scrollbar:getComputedStyle(p).scrollbarWidth,scrollable:p.scrollHeight>p.clientHeight,left:r.left,right:r.right,top:r.top,bottom:r.bottom,viewport:document.documentElement.clientWidth,windowHeight:innerHeight,overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth,all:p.firstElementChild.getAttribute('href'),slugs:f.map(e=>e.dataset.categoryMenuSlug),groups:f.map(e=>e.dataset.categoryGroup),firstLabel:c.querySelector('.category-menu-label').textContent.trim(),indent:parseFloat(getComputedStyle(c).paddingInlineStart)>parseFloat(getComputedStyle(g).paddingInlineStart),iconRight:f.every(e=>e.querySelector('.category-menu-icon').getBoundingClientRect().left>=e.querySelector('.category-menu-label').getBoundingClientRect().right-1)};})()`);
            assert.equal(state.all,'/#categories');
            assert.deepEqual(state.slugs,['ci-menu-parent','ci-menu-first','ci-menu-nested','ci-menu-last']);
            assert.deepEqual(state.groups,['true','true','false','false']);
            assert.equal(state.firstLabel,'زیرگروه جدید آزمایشی');
            assert.ok(state.rtl&&state.blur.includes('blur(20px)')&&state.scrollbar==='none'&&state.scrollable&&state.indent&&state.iconRight,'RTL glass groups, right icons, indentation and hidden native scrollbars '+JSON.stringify(state));
            assert.ok(state.left>=-1&&state.right<=state.viewport+1&&state.top>=0&&state.bottom<=state.windowHeight+2&&state.overflow<=1,'category panel stays in viewport '+JSON.stringify(state));
            await screenshot('category-menu-'+width);
            await key('[data-category-menu-slug="ci-menu-first"]','Escape','Escape',27);
            assert.equal(await evaluate("!document.querySelector('[data-store-dropdown=category]').open&&document.activeElement===document.querySelector('[data-store-dropdown=category] summary')"),true,'Escape closes and returns focus');
            await click(summary);await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=category]').open"),'pointer opens disclosure');
            if(width<600){await command('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[{x:width-4,y:4}]});await command('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});}
            else{await command('Input.dispatchMouseEvent',{type:'mousePressed',x:width-20,y:4,button:'left',clickCount:1});await command('Input.dispatchMouseEvent',{type:'mouseReleased',x:width-20,y:4,button:'left',clickCount:1});}
            await eventually(()=>evaluate("!document.querySelector('[data-store-dropdown=category]').open"),'outside closes disclosure');
            await click(summary);await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=category]').open"),'reopen');
            await evaluate("document.querySelector('.home-nav > a').focus();true");
            assert.equal(await evaluate("!document.querySelector('[data-store-dropdown=category]').open"),true,'focus leaving closes disclosure');
            await click(summary);await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=category]').open"),'real category navigation');
            await click('[data-category-menu-slug="ci-menu-parent"]');
            await eventually(()=>evaluate("location.pathname==='/category/ci-menu-parent'&&document.readyState==='complete'"),'actual group category link');
            await click(summary);await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=category]').open"),'category pages share menu');
            assert.equal(await evaluate("document.querySelector('[data-category-menu-slug=ci-menu-parent]').getAttribute('aria-current')"),'page');
            await click('[data-category-menu-slug="ci-menu-nested"]');
            await eventually(()=>evaluate("location.pathname==='/category/ci-menu-nested'&&document.readyState==='complete'"),'actual nested category link');
        }
        await viewport(1440,900);await navigate('/');await click(summary);
        await evaluate("document.querySelector('[data-category-menu-slug=ci-e-category] img').scrollIntoView({block:'nearest'});true");
        await eventually(()=>evaluate("(()=>{const img=document.querySelector('[data-category-menu-slug=ci-e-category] img');return img.complete&&img.naturalWidth>0&&!img.hidden&&img.getAttribute('src').startsWith('/media/');})()"),'real uploaded category thumbnail visible in menu');
        console.log('PASS: Chrome category menus 1440/390/320, glass RTL, focus and Escape/outside, no overflow or white scrollbar, real DB image and category links');
        // Browser mobile stays unchanged. Native browser install surface is
        // offered by the browser alone; no page-level notification or CTA.
        await viewport(390,844);await navigate('/');
        assert.ok(await evaluate("!document.documentElement.hasAttribute('data-pwa-standalone')&&getComputedStyle(document.querySelector('.mobile-bottom-nav')).display==='none'&&getComputedStyle(document.querySelector('.home-header-row')).display!=='none'"),'ordinary mobile browser stays unchanged');
        const manifestResponse=await fetch(base+'/manifest.webmanifest'),manifest=await manifestResponse.json();
        assert.equal(manifestResponse.status,200);assert.match(manifestResponse.headers.get('content-type'),/application\/manifest\+json/);
        assert.equal(manifest.display,'standalone');assert.equal(manifest.id,'/');assert.equal(manifest.scope,'/');assert.equal(manifest.start_url,'/');assert.equal(manifest.lang,'fa');assert.equal(manifest.dir,'rtl');
        assert.deepEqual(manifest.icons.map(x=>x.sizes),['192x192','512x512','512x512']);
        for(const icon of manifest.icons){const r=await fetch(base+icon.src);assert.equal(r.status,200);const data=Buffer.from(await r.arrayBuffer());assert.equal(data.readUInt32BE(16),Number(icon.sizes.split('x')[0]));assert.equal(data.readUInt32BE(20),Number(icon.sizes.split('x')[1]));}
        await eventually(()=>evaluate("navigator.serviceWorker.controller?.scriptURL.endsWith('/sw.js')"),'actual secure-context worker controls app');
        assert.deepEqual(await evaluate('caches.keys()'),[],'worker keeps no cache storage');
        const manifestInfo=await command('Page.getAppManifest');
        assert.ok(manifestInfo.url.endsWith('/manifest.webmanifest')&&!manifestInfo.errors.some(x=>x.critical),'Chrome parses the native app manifest without critical errors');
        const worker=await fetch(base+'/sw.js');assert.equal(worker.status,200);assert.match(worker.headers.get('cache-control'),/no-store/);
        const handlers={};let fetched=0;
        runInNewContext(await worker.text(),{self:{location:{origin:base},addEventListener:(name,fn)=>handlers[name]=fn},URL,Response,fetch:()=>{fetched++;return Promise.reject(new Error('offline'));}});
        for(const [path,method,mode] of [['/cart','GET','navigate'],['/customer','GET','navigate'],['/customer/verify','POST','navigate'],['/admin','GET','navigate'],['/api/catalog','GET','cors'],['/payment','GET','navigate'],['/products','POST','navigate'],['/images/pwa/icon-192.png','GET','no-cors']]){
            let intercepted=false;handlers.fetch({request:{url:base+path,method,mode},respondWith:()=>{intercepted=true;}});
            assert.equal(intercepted,false,path+' worker never intercepts sensitive/mutation/subresource paths');
        }
        let offline;handlers.fetch({request:{url:base+'/products',method:'GET',mode:'navigate'},respondWith:r=>offline=r});
        const offlineResponse=await offline;assert.equal(fetched,1);assert.equal(offlineResponse.status,503);assert.equal(offlineResponse.headers.get('cache-control'),'no-store');assert.match(await offlineResponse.text(),/اتصال اینترنت برقرار نیست/);
        console.log('PASS: offline worker only public GET navigation fallback and never sensitive requests or mutations');

        assert.ok(await evaluate("isSecureContext&&document.querySelector('link[rel=manifest]').getAttribute('href')==='/manifest.webmanifest'"),'actual manifest and secure localhost');
        const mode=await appMode();
        for(const width of [320,390,430]){
            await viewport(width,844);await navigate('/');await delay(400);
            const state=await evaluate(`(()=>{const h=document.querySelector('.mobile-header-bar'),n=document.querySelector('.mobile-bottom-nav'),r=n.getBoundingClientRect(),a=[...n.querySelectorAll('a')],q=h.getBoundingClientRect();return {standalone:document.documentElement.hasAttribute('data-pwa-standalone'),nav:a.map(x=>x.textContent.trim()),fixed:getComputedStyle(n).position,blur:getComputedStyle(h).backdropFilter,inside:r.left>=0&&r.right<=innerWidth&&q.left>=0&&q.right<=innerWidth,rtl:a[0].getBoundingClientRect().left>a[4].getBoundingClientRect().left,overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth,cart:h.querySelector('[data-cart-count]').dataset.cartCount};})()`);
            assert.deepEqual(state.nav,['خانه','دسته‌بندی','سبد خرید','ارتباط','حساب من']);assert.ok(state.standalone&&state.fixed==='fixed'&&state.blur.includes('blur(20px)')&&state.inside&&state.rtl&&state.overflow<=1&&/^\d+$/.test(state.cart),'standalone five-tab RTL geometry '+JSON.stringify(state));
            await screenshot('pwa-home-'+width);
            await checkAppSocial(false,width);
            await openAppSheet('mobile-categories');
            const slugs=await evaluate("Array.from(document.querySelectorAll('#mobile-categories [data-category-menu-slug]')).map(x=>x.dataset.categoryMenuSlug).filter(x=>x.startsWith('ci-menu-'))");
            assert.deepEqual(slugs,['ci-menu-parent','ci-menu-first','ci-menu-nested','ci-menu-last']);
            await evaluate("(()=>{const x=document.querySelector('#mobile-category-filter');if(!x)return false;x.value='جدید';x.dispatchEvent(new Event('input',{bubbles:true}));return true;})()");
            if(await evaluate("!!document.querySelector('#mobile-category-filter')"))assert.deepEqual(await evaluate("Array.from(document.querySelectorAll('#mobile-categories [data-category-menu-slug]:not([hidden])')).map(x=>x.dataset.categoryMenuSlug).filter(x=>x.startsWith('ci-menu-'))"),['ci-menu-parent','ci-menu-first','ci-menu-nested']);
            await screenshot('pwa-categories-'+width);
            await closeAppSheet('mobile-categories');
            await openAppSheet('mobile-account');
            assert.ok(await evaluate("document.querySelector('#mobile-account a.mobile-login-cta').getAttribute('href')==='/customer'"));
            await closeAppSheet('mobile-account');
            await click('.mobile-bottom-nav a[href="/cart"]');
            await eventually(()=>evaluate("location.pathname==='/cart'&&document.readyState==='complete'"),'real standalone cart route');
        }
        // Hold one real media request on a cold 390px document and throttle the
        // network. The injected fixture only selects a known public image in
        // a real card; it does not change the DB or service worker.
        async function coldFirstScroll(installed){
            await command('Network.enable');
            await command('Network.setCacheDisabled',{cacheDisabled:true});
            await command('Network.emulateNetworkConditions',{offline:false,latency:120,downloadThroughput:240*1024,uploadThroughput:100*1024,connectionType:'cellular3g'});
            heldDocument=null;holdDocument=true;
            const fixture=(await command('Page.addScriptToEvaluateOnNewDocument',{source:`(()=>{const add=()=>{const cards=document.querySelectorAll('.home-products .product-card');if(cards.length<2)return false;const card=cards[cards.length-1],m=card.querySelector('.media');if(!m)return false;card.dataset.coldFixture='true';const i=document.createElement('img');i.className='product-image product-image--card';i.width=400;i.height=400;i.loading='lazy';i.decoding='async';i.fetchPriority='low';i.src='/images/home/continuous-barn.webp?mobile-cold=1';m.classList.add('real-media');m.replaceChildren(i);return true;};const obs=new MutationObserver(()=>{if(add())obs.disconnect()});obs.observe(document,{subtree:true,childList:true});})();`})).identifier;
            await command('Fetch.enable',{patterns:[{urlPattern:'*mobile-cold=1*',resourceType:'Image',requestStage:'Request'}]});
            try{
                await command('Page.navigate',{url:base+'/?cold-first-scroll='+Date.now()});
                await eventually(()=>evaluate("document.documentElement.dataset.homeReady==='true'&&document.querySelector('[data-store-loading]').hidden&&!!document.querySelector('[data-cold-fixture]')"),'cold initial section releases');
                if(installed){await openAppSheet('mobile-drawer','.mobile-header-action[data-mobile-open=mobile-drawer]');await closeAppSheet('mobile-drawer');}
                else assert.ok(await evaluate("getComputedStyle(document.querySelector('.home-header-row')).display!=='none'"),'browser still interactive');
                const before=await evaluate(`(()=>{const c=document.querySelector('[data-cold-fixture]'),r=c.getBoundingClientRect();return {size:[c.offsetWidth,c.offsetHeight],top:r.top,viewport:innerHeight};})()`);
                assert.ok(before.top>before.viewport,'fixture initially offscreen');
                await evaluate("(()=>{const c=document.querySelector('[data-cold-fixture]');scrollTo(0,scrollY+c.getBoundingClientRect().top-innerHeight-150);return true;})()");
                await eventually(()=>evaluate("document.querySelector('[data-cold-fixture] img').dataset.homeImagePrimed==='true'"),'near viewport image primed before entry');
                await eventually(()=>heldDocument,'real media network request held');
                const start=Date.now();
                await evaluate("document.querySelector('[data-cold-fixture]').scrollIntoView({block:'center',behavior:'instant'});true");
                await eventually(()=>evaluate("document.querySelector('[data-cold-fixture]').dataset.homeEntered==='true'"),'first card entry without waiting on held network');
                const revealMs=Date.now()-start;
                await eventually(()=>evaluate("document.querySelector('[data-cold-fixture] img').dataset.storeImageLoading==='true'"),'only affected media skeleton');
                assert.ok(await evaluate("!document.querySelector('[data-cold-fixture] img').complete&&document.querySelector('[data-store-loading]').hidden"),'no entire page overlay for unfinished card');
                await screenshot('pwa-cold-media-'+(installed?'app':'browser'));
                holdDocument=false;await command('Fetch.continueRequest',{requestId:heldDocument});heldDocument=null;
                await eventually(()=>evaluate("(()=>{const i=document.querySelector('[data-cold-fixture] img');return i.complete&&i.naturalWidth>0&&!i.hasAttribute('data-store-image-loading')})()"),'real image decoded and skeleton clears',25000);
                const after=await evaluate("(()=>{const c=document.querySelector('[data-cold-fixture]');return [c.offsetWidth,c.offsetHeight]})()");
                assert.deepEqual(after,before.size,'no card layout shift from loading');
                await evaluate("scrollTo(0,0);true");await delay(600);await evaluate("document.querySelector('[data-cold-fixture]').scrollIntoView({block:'center',behavior:'instant'});true");await delay(200);
                assert.ok(await evaluate("document.querySelector('[data-cold-fixture]').getAnimations().length===0"),'one-time entrance not replayed');
                console.log('PASS: cold throttled 390 '+(installed?'standalone':'browser')+' first-card reveal '+revealMs+'ms, stable '+after.join('x')+', media-only skeleton and no replay');
            }finally{
                holdDocument=false;if(heldDocument)await command('Fetch.continueRequest',{requestId:heldDocument});heldDocument=null;await command('Fetch.disable');await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:fixture});await command('Network.emulateNetworkConditions',{offline:false,latency:0,downloadThroughput:-1,uploadThroughput:-1});await command('Network.setCacheDisabled',{cacheDisabled:false});
            }
        }
        await viewport(390,844);await coldFirstScroll(true);
        await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:mode});
        await coldFirstScroll(false);
        await viewport(390,844);await navigate('/');
        assert.equal(await evaluate("getComputedStyle(document.querySelector('.mobile-bottom-nav')).display"),'none','return to unchanged mobile browser');
        console.log('PASS: native PWA manifest, verified icon sizes and worker, no cache; standalone 320/390/430 five tabs, real cart and category data, guest account, shared contact/drawer, browser appearance preserved');

    } else if(process.argv.includes('--order-preview')){
        assert.equal(process.env.Orders__EnableRehearsal,'true');
        await viewport(1440,900);await navigate('/customer/login');
        await evaluate("document.querySelector('[name=Phone]').value='09120000023';true");await click('form button[type="submit"]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/verify'&&document.readyState==='complete'"),'rehearsal customer OTP');
        const otp=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith('+989120000023 ')).at(-1)?.split(' ')[1];assert.match(otp,/^\d{6}$/);
        await evaluate(`document.querySelector('[name=Code]').value=${JSON.stringify(otp)};true`);await click('form button[type="submit"]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/display-name'&&document.readyState==='complete'"),'first verified customer name prompt');
        await layout('customer-display-name-desktop',1440);
        await viewport(390,844);await layout('customer-display-name-mobile',390);
        await evaluate("document.querySelector('[data-display-name-form] [name=DisplayName]').value='CI Display Customer';true");
        await click('[data-display-name-form] button[type="submit"]');
        await eventually(()=>evaluate("location.pathname==='/'&&document.readyState==='complete'"),'verified customer returns home after name decision');
        assert.equal(await evaluate("getComputedStyle(document.querySelector('[data-customer-display-name]')).display"),'none','display name label does not crowd mobile header');
        await viewport(1440,900);
        await eventually(()=>evaluate("document.querySelector('[data-customer-display-name]')?.getBoundingClientRect().width>0"),'owner display name shown beside desktop account');
        assert.equal(await evaluate("document.querySelector('[data-customer-display-name]').textContent.trim()"),'CI Display Customer');
        await layout('customer-display-name-header-desktop',1440);
        await viewport(1024,900);await layout('customer-display-name-header-narrow',1024);
        await viewport(1440,900);
        await navigate('/customer/addresses?add=true');
        await evaluate(`(()=>{const values={Title:'CI checkout',RecipientName:'CI Test',RecipientPhone:'09120000023',Province:'زنجان',City:'زنجان',AddressLine:'Synthetic address only',PostalCode:'1234567890'};for(const [k,v] of Object.entries(values)){const field=document.querySelector('[name="Input.'+k+'"]');field.value=v;if(k==='Province')field.dispatchEvent(new Event('change',{bubbles:true}));}return true;})()`);
        await click('.address-editor button[type="submit"]');await eventually(()=>evaluate("document.readyState==='complete'&&!!document.querySelector('.address-card')"),'address saved');
        const catalog=(await(await fetch(base+'/api/catalog/ci-c-test')).json()).variants.find(v=>v.sku==='CI-C-NEW');
        await navigate('/product/ci-c-test?variantId='+catalog.id+'&quantity=1');
        await click('#add-to-cart');await eventually(()=>evaluate("location.pathname==='/cart'&&document.readyState==='complete'"),'add order fixture');
        await click('a[href="/cart/checkout"]');await eventually(()=>evaluate("location.pathname==='/cart/checkout'&&document.readyState==='complete'"),'checkout page');
        for(const width of [1440,390]){
            await viewport(width,width<600?844:900);await layout('checkout-rehearsal-'+width,width);
            const state=await evaluate(`(()=>{const h=document.querySelector('.home-header'),a=document.querySelector('.order-address-panel').getBoundingClientRect(),b=document.querySelector('.order-summary').getBoundingClientRect();return {header:getComputedStyle(h).backdropFilter,checked:!!document.querySelector('[name=addressKey]:checked'),cols:${width}>760?Math.abs(a.top-b.top)<2:b.top>=a.bottom,titleColor:getComputedStyle(document.querySelector('.order-summary-line>div>strong')).color,addressColor:getComputedStyle(document.querySelector('.order-address-option strong')).color,priceColor:getComputedStyle(document.querySelector('.order-summary-line>strong')).color,overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth};})()`);
            assert.ok(state.header.includes('blur(20px)')&&state.checked&&state.cols&&[state.titleColor,state.addressColor,state.priceColor].every(c=>c==='rgb(255, 255, 255)')&&state.overflow<=3,'real responsive checkout with frosted header and high-contrast pricing');
        }
        await click('.order-summary button[type="submit"]');await eventually(()=>evaluate("location.pathname.startsWith('/cart/order/')&&document.querySelector('[data-order-status]')?.dataset.orderStatus==='Reserved'"),'actual reserved receipt');
        await layout('order-receipt-mobile',390);await viewport(1440,900);await layout('order-receipt-desktop',1440);
        const receiptUrl=await evaluate("location.pathname"),orderNumber=await evaluate("document.querySelector('[data-order-number]').dataset.orderNumber");
        const clockBefore=await evaluate("document.querySelector('[data-reservation-remaining]').textContent");
        await eventually(()=>evaluate("document.querySelector('[data-reservation-remaining]').textContent!=="+JSON.stringify(clockBefore)),'real server expiry countdown ticks');
        const pwaAccountMode=await appMode();
        await viewport(390,844);await navigate('/');
        await openAppSheet('mobile-account');
        assert.ok(await evaluate("!!document.querySelector('#mobile-account a[href=\"/customer/orders\"]')&&!!document.querySelector('#mobile-account a[href=\"/customer/addresses\"]')&&!!document.querySelector('#mobile-account form[method=post] input[name=__RequestVerificationToken]')"),'standalone authenticated account uses real routes and POST CSRF');
        await screenshot('pwa-account-authenticated-390');
        await closeAppSheet('mobile-account');await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:pwaAccountMode});await viewport(1440,900);
        await navigate('/');await click('[data-store-dropdown=account] summary');await delay(280);
        await click('.store-account-dropdown a[href="/customer/orders"]');
        await eventually(()=>evaluate("location.pathname==='/customer/orders'&&!!document.querySelector('[data-customer-order-number]')"),'profile link to actual order history');
        for(const width of [1440,390]){
            await viewport(width,width<600?844:900);await layout('customer-orders-'+width,width);
            assert.equal(await evaluate("document.querySelector('[data-customer-order-count]').dataset.customerOrderCount"),'1');
        }
        await click('.customer-order-card a.address-action');await eventually(()=>evaluate("location.pathname.startsWith('/cart/order/')&&!!document.querySelector('[data-customer-order-event=Reserved]')"),'history receipt from account');
        await click('a[href*="confirmCancel"]');await eventually(()=>evaluate("!!document.querySelector('#cancel-confirm-title')"),'customer cancellation read-only confirmation');
        await layout('customer-cancel-confirm-mobile',390);
        await click('.order-cancel-confirm a.address-action');await eventually(()=>evaluate("document.querySelector('[data-order-status]').dataset.orderStatus==='Reserved'&&!document.querySelector('#cancel-confirm-title')"),'customer cancellation dismissed');
        await viewport(1440,900);

        // Admin and customer cookies remain separate; the admin uses the real
        // protected list/detail and the shared native confirmation dialog.
        await navigate('/account/login');
        await evaluate(`(()=>{document.querySelector('[name="Input.Email"]').value=${JSON.stringify(process.env.AdminBootstrap__Email)};
            document.querySelector('[name="Input.Password"]').value=${JSON.stringify(process.env.AdminBootstrap__Password)};
            document.querySelector('form').requestSubmit();return true;})()`);
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/admin'&&document.readyState==='complete'"),'administrator login for orders');
        await navigate('/admin/orders?q='+encodeURIComponent(orderNumber));
        await layout('admin-orders-desktop',1440,true);
        assert.equal(await evaluate("document.querySelector('[data-order-count]').dataset.orderCount"),'1');
        await viewport(390,844);await layout('admin-orders-mobile',390,true);
        await viewport(1440,900);
        await click('tr[data-order-id] a.admin-button');
        await eventually(()=>evaluate("document.querySelector('.admin-order-panels')?.dataset.orderStatus==='Reserved'"),'actual administrator order detail');
        await layout('admin-order-detail-desktop',1440,true);await viewport(390,844);await layout('admin-order-detail-mobile',390,true);
        await viewport(1440,900);
        await evaluate("document.querySelector('#reason').value='CI browser administrator cancellation';true");
        await click('.admin-order-danger');await eventually(()=>evaluate("document.getElementById('admin-confirmation').open"),'order cancellation confirmation');
        await click('#admin-confirmation button[value="cancel"]');
        await eventually(()=>evaluate("!document.getElementById('admin-confirmation').open&&document.querySelector('.admin-order-panels').dataset.orderStatus==='Reserved'"),'dismiss leaves reservation intact');
        await click('.admin-order-danger');await eventually(()=>evaluate("document.getElementById('admin-confirmation').open"),'confirmation reopens');
        await click('#admin-confirmation button[value="confirm"]');
        await eventually(()=>evaluate("document.querySelector('.admin-order-panels')?.dataset.orderStatus==='Cancelled'&&!!document.querySelector('[data-history-actor=Administrator]')"),'admin cancellation and event committed');
        await layout('admin-order-cancelled',1440,true);
        await navigate(receiptUrl);await eventually(()=>evaluate("document.querySelector('[data-order-status]')?.dataset.orderStatus==='Cancelled'"),'customer sees administrative cancellation');
        console.log('PASS: 008-E actual admin desktop/mobile list/detail, native confirmation dismiss/accept, audit and customer-visible cancellation');
        assert.ok(await evaluate("!!document.querySelector('[data-customer-order-event=Cancelled]')&&!document.querySelector('#cancel-confirm-title')"));
        assert.ok(await evaluate("!document.body.textContent.includes('CI browser administrator cancellation')"),'internal cancellation reason not displayed');
        await navigate('/customer/orders?status=cancelled');await layout('customer-orders-cancelled',1440);
        assert.equal(await evaluate("document.querySelector('[data-customer-order-status]').dataset.customerOrderStatus"),'Cancelled');
        console.log('PASS: 008-F real profile navigation, owner orders desktop/mobile, live countdown, history, cancel confirmation and filtered cancelled list');


        // Regression: an authenticated header appears even on a hidden pilot
        // or missing product (HTTP 404). Its antiforgery token must be issued
        // under the customer, not the concurrent administrator/anonymous user.
        const missingProduct='/product/khatoon-payment-test-logout-ci';
        await viewport(390,844);await navigate(missingProduct);
        assert.equal(await evaluate("document.title.includes('محصول پیدا نشد')&&!!document.querySelector('.storefront-light-header .store-account-menu')"),true,'missing private product with customer header');
        assert.equal(await evaluate(`(async()=>{const form=document.querySelector('.store-account-dropdown form');
            return (await fetch(form.action,{method:'POST',headers:{'Content-Type':'application/x-www-form-urlencoded'},body:'__RequestVerificationToken=invalid',redirect:'manual'})).status;})()`),400,'tampered logout CSRF is rejected');
        await navigate(missingProduct);
        await click('[data-store-dropdown=account] summary');await delay(280);
        await click('.store-account-dropdown button[type=submit]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/login'&&!!document.querySelector('.store-account-guest')"),'actual mobile missing-product header POST logout');
        await navigate('/admin/orders');assert.ok(await evaluate("!!document.querySelector('[data-order-count]')"),'customer logout preserves separate admin session');
        await navigate('/');assert.ok(await evaluate("!!document.querySelector('.store-account-guest')&&!document.querySelector('.store-account-menu')"),'customer cookie no longer authenticates on public page');

        // A fresh synthetic customer login in the same browser ensures an
        // administrator cookie cannot poison customer OTP or public form tokens.
        await navigate('/customer/login');await evaluate("document.querySelector('[name=Phone]').value='09129950381';true");await click('form button[type="submit"]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/verify'&&document.readyState==='complete'"),'second synthetic customer OTP');
        const secondOtp=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith('+989129950381 ')).at(-1)?.split(' ')[1];assert.match(secondOtp,/^\d{6}$/);
        await evaluate(`document.querySelector('[name=Code]').value=${JSON.stringify(secondOtp)};true`);await click('form button[type="submit"]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/display-name'&&document.readyState==='complete'"),'second customer verified');
        await click('.display-name-skip-form button[type=submit]');await eventually(()=>evaluate("location.pathname==='/'&&document.readyState==='complete'"),'second customer returns to storefront');
        assert.ok(await evaluate(`(async()=>{const r=await fetch('/customer/logout');const path=new URL(r.url).pathname.toLowerCase();return r.ok&&['/customer','/customer/','/customer/index'].includes(path)&&(await r.text()).includes('display-name-settings');})()`),'GET logout does not sign out');

        const logoutAppMode=await appMode();await navigate('/');await openAppSheet('mobile-account');
        await click('#mobile-account form[method=post] button[type=submit]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/login'&&!!document.querySelector('.store-account-guest')"),'standalone glass-home account sheet POST logout');
        await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:logoutAppMode});
        await viewport(1440,900);
        await navigate('/admin/orders');assert.ok(await evaluate("!!document.querySelector('[data-order-count]')"),'standalone logout preserves administrator session');
        console.log('PASS: authenticated missing/private-product logout from touch and standalone layouts, forged CSRF rejected, GET nonmutating, customer/admin separation');
        for(const width of [1440,390]){
            await viewport(width,width<600?844:900);await navigate('/admin/settings/branding');await layout('admin-branding-'+width,width,true);
            assert.ok(await evaluate("document.querySelectorAll('.branding-preview img').length===2&&!!document.querySelector('[name=Logo][type=file]')&&!!document.querySelector('.admin-logo .store-brand-logo')"),'real branding form and shared admin logo');
        }
        console.log('PASS: responsive actual browser rehearsal checkout, receipt, cancellation, glass account menu and scoped POST logout');
        // Social hub uses admin-configured destinations, never synthetic public defaults.
        await viewport(1440,900);
        await navigate('/admin/settings/social');
        await layout('admin-social-links-desktop',1440,true);
        assert.equal(await evaluate(`document.querySelectorAll('[data-social-preview-state="missing"]').length`),4);
        assert.equal(await evaluate(`document.querySelectorAll('.admin-social-preview [data-social-preview] a').length`),0);
        await viewport(390,844);await layout('admin-social-links-mobile',390,true);
        await evaluate(`(()=>{const links={Instagram:'https://www.instagram.com/khatoon_ci_fixture/',WhatsApp:'https://wa.me/989120000000',YouTube:'https://www.youtube.com/@khatoon_ci_fixture',Rubika:'https://rubika.ir/khatoon_ci_fixture'};for(const [k,v] of Object.entries(links))document.querySelector('[name="'+k+'"]').value=v;document.querySelector('.admin-form').requestSubmit();return true;})()`);
        await eventually(()=>evaluate("document.querySelector('.admin-notification')?.textContent.includes('ذخیره شد')&&document.querySelector('[name=Instagram]')?.value.includes('khatoon_ci_fixture')&&document.readyState==='complete'"),'social links saved');
        assert.equal(await evaluate(`document.querySelectorAll('[data-social-preview-state="saved"]').length`),4);
        const pwaConfigured=await appMode();
        await viewport(390,844);await navigate('/');await checkAppSocial(true,390);
        await command('Page.removeScriptToEvaluateOnNewDocument',{identifier:pwaConfigured});
        await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
        async function socialHover(configured){
            for(const platform of ['instagram','whatsapp','youtube','rubika']){
                const selector='.home-social-hub [data-social-platform='+platform+']';
                await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});await delay(320);
                await evaluate(`document.querySelector(${JSON.stringify(selector)}).scrollIntoView({block:'center',behavior:'instant'});true`);
                if(platform==='instagram')await eventually(()=>evaluate("(()=>{const lights=Array.from(document.querySelectorAll('.home-social-hub .social-instagram-card :is(.social-icon-instagram,.social-instagram-cta)'));return lights.length===2&&lights.every(x=>getComputedStyle(x).filter==='none');})()"),'both Instagram lights settle before hover');
                const before=await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)}),r=e.getBoundingClientRect(),others=[...document.querySelectorAll('.home-social-hub [data-social-platform]')].filter(x=>x!==e);return {x:r.x+r.width/2,y:r.y+r.height/2,iconShadow:getComputedStyle(e.querySelector('.social-app-icon')).boxShadow,iconBackground:getComputedStyle(e.querySelector('.social-app-icon')).backgroundImage,glow:[...e.querySelectorAll('.social-icon-instagram,.social-instagram-cta')].map(x=>[getComputedStyle(x).boxShadow,getComputedStyle(x).filter,getComputedStyle(x).backgroundImage,getComputedStyle(x).color]),neighbors:others.map(x=>{const q=x.getBoundingClientRect();return [q.x,q.y,q.width,q.height]})};})()`);
                await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:before.x,y:before.y});await delay(320);
                // The actual filter/shadow transition lasts 300ms. A fixed wall-clock
                // sleep can end before Chrome paints the terminal interpolated state on CI.
                if(platform==='instagram')await eventually(()=>evaluate("(()=>{const card=document.querySelector('.home-social-hub .social-instagram-card'),lights=Array.from(card.querySelectorAll(':is(.social-icon-instagram,.social-instagram-cta)'));return card.matches(':hover')&&lights.length===2&&lights.every(x=>getComputedStyle(x).filter.includes('brightness(1.12)')&&getComputedStyle(x).boxShadow.includes('rgba(220, 57, 112'));})()"),'both Instagram elements finish actual hover glow');
                if(configured&&platform!=='instagram')await eventually(()=>evaluate(`(()=>{const icon=document.querySelector(${JSON.stringify(selector+' .social-app-icon')});return getComputedStyle(icon).boxShadow!==${JSON.stringify(before.iconShadow)};})()`),'configured icon matching glass glow '+platform);
                const after=await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)}),icon=e.querySelector('.social-app-icon'),copy=e.querySelector('.social-link-copy,h3'),cs=getComputedStyle(e),m=new DOMMatrixReadOnly(cs.transform),others=[...document.querySelectorAll('.home-social-hub [data-social-platform]')].filter(x=>x!==e);return {hover:e.matches(':hover'),media:[matchMedia('(hover:hover)').matches,matchMedia('(pointer:coarse)').matches,matchMedia('(pointer:fine)').matches],hit:e.contains(document.elementFromPoint(${before.x},${before.y})),lift:m.m42,scale:m.m11,icon:new DOMMatrixReadOnly(getComputedStyle(icon).transform).m11,copy:new DOMMatrixReadOnly(getComputedStyle(copy).transform).m11,shadow:cs.boxShadow,opacity:parseFloat(getComputedStyle(e,'::before').opacity),cursor:cs.cursor,inert:!e.matches('a,button')&&!e.hasAttribute('href'),iconShadow:getComputedStyle(e.querySelector('.social-app-icon')).boxShadow,iconBackground:getComputedStyle(e.querySelector('.social-app-icon')).backgroundImage,glow:[...e.querySelectorAll('.social-icon-instagram,.social-instagram-cta')].map(x=>[getComputedStyle(x).boxShadow,getComputedStyle(x).filter,getComputedStyle(x).backgroundImage,getComputedStyle(x).color]),neighbors:others.map(x=>{const q=x.getBoundingClientRect();return [q.x,q.y,q.width,q.height]})};})()`);
                assert.ok(after.hover&&after.hit&&after.lift<-2&&after.scale>1&&after.icon>1.025&&after.copy>1.02&&after.shadow!=='none'&&after.opacity<1,'card and icon/copy hover motion '+platform+' '+JSON.stringify(after));
                assert.ok(after.neighbors.every((r,i)=>r.every((v,j)=>Math.abs(v-before.neighbors[i][j])<.6)),'hover does not move neighbors '+platform);
                if(!configured)assert.ok(after.inert&&after.cursor==='default','unconfigured card stays inert on decorative hover');
                if(platform==='instagram')assert.ok(before.glow.length===2&&after.glow.length===2&&after.glow.every((g,i)=>g[0]!==before.glow[i][0]&&g[0].includes('rgba(220, 57, 112')&&g[1].includes('brightness(1.12)')),'CTA and Instagram gradient icon illuminate together across full card hover');
                if(platform==='instagram')assert.ok(after.glow.every(g=>g[2].includes('radial-gradient')&&g[2].includes('rgba(234, 139, 42, 0.61)')&&g[3]==='rgb(255, 255, 255)'),'translucent tinted glass with specular layer and white readable copy/icon');
                else if(configured)assert.ok(after.iconBackground.includes('radial-gradient')&&after.iconShadow!==before.iconShadow&&after.iconShadow.includes('inset'),'configured secondary platform color glass retains icon and gains matching light');
                else assert.equal(after.iconShadow,before.iconShadow,'inert secondary icon does not imply newly configured destination');


                if(!configured||platform==='instagram')await screenshot('social-hover-'+(configured?'active-':'missing-')+platform);
                await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});
                await eventually(()=>evaluate(`getComputedStyle(document.querySelector(${JSON.stringify(selector)})).transform==='none'`),'smooth hover return '+platform);
                if(platform==='instagram'){
                    await eventually(()=>evaluate("(()=>{const lights=Array.from(document.querySelectorAll('.home-social-hub .social-instagram-card :is(.social-icon-instagram,.social-instagram-cta)'));return lights.length===2&&lights.every(x=>getComputedStyle(x).filter==='none');})()"),'both Instagram lights return to resting state');
                    if(configured){
                        await command('Input.dispatchKeyEvent',{type:'keyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
                        await command('Input.dispatchKeyEvent',{type:'keyUp',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
                        await evaluate("document.querySelector('.home-social-hub a.social-instagram-card[data-social-state=saved]').focus({preventScroll:true});true");
                        await eventually(()=>evaluate("(()=>{const lights=Array.from(document.querySelectorAll('.home-social-hub .social-instagram-card :is(.social-icon-instagram,.social-instagram-cta)'));return document.activeElement?.matches('a.social-instagram-card:focus-visible')&&lights.length===2&&lights.every(x=>getComputedStyle(x).filter.includes('brightness(1.12)'));})()"),'genuine Instagram link keyboard focus lights both elements');
                        await evaluate("document.activeElement.blur();true");
                    }
                }

            }
        }
        async function socialEntrance(width,configured){
            const selector='.home-social-hub [data-social-platform]';
            assert.equal(await evaluate(`document.querySelectorAll('${selector}[data-social-entered=true]').length`),0,'no below-fold entrance before scrolling');
            const first=selector+'[data-social-platform=instagram]';
            await evaluate(`document.querySelector(${JSON.stringify(first)}).scrollIntoView({block:'center',behavior:'instant'});true`);
            await eventually(()=>evaluate(`document.querySelector(${JSON.stringify(first)}).classList.contains('social-entry-running')&&getComputedStyle(document.querySelector(${JSON.stringify(first)})).animationName==='social-card-enter'`),'mobile first viewport entrance');
            for(const platform of ['instagram','whatsapp','youtube','rubika']){
                await evaluate(`document.querySelector('${selector}[data-social-platform=${platform}]').scrollIntoView({block:'center',behavior:'instant'});true`);
                await eventually(()=>evaluate(`document.querySelector('${selector}[data-social-platform=${platform}]').dataset.socialEntered==='true'`),'mobile social card entered '+platform);
            }
            await eventually(()=>evaluate("!document.querySelector('.home-social-hub .social-entry-running')"),'entrance settles');
            assert.ok(await evaluate(`Array.from(document.querySelectorAll('${selector}')).every(e=>getComputedStyle(e).transform==='none')`),'mobile settled geometry');
            assert.ok(await evaluate("(()=>{const lights=Array.from(document.querySelectorAll('.home-social-hub .social-instagram-card :is(.social-icon-instagram,.social-instagram-cta)'));return lights.length===2&&lights.every(x=>getComputedStyle(x).filter==='none');})()"),'no forced Instagram hover glow on coarse mobile');

            await evaluate("window.scrollTo(0,0);true");await delay(150);
            await evaluate("document.querySelector('.home-social-hub').scrollIntoView({block:'center',behavior:'instant'});true");await delay(600);
            assert.equal(await evaluate(`document.querySelectorAll('${selector}[data-social-entered=true]').length`),4,'one-time entrance retained');
            assert.equal(await evaluate("document.querySelectorAll('.home-social-hub .social-entry-running').length"),0,'no mobile re-entry replay');
            if(configured&&width===390){
                const pt=await evaluate("(()=>{const e=document.querySelector('.home-social-hub a[data-social-platform=whatsapp]');e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()");
                await command('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[pt]});await delay(100);
                await command('Input.dispatchTouchEvent',{type:'touchCancel',touchPoints:[]});
                assert.equal(await evaluate("location.pathname"),'/','cancelled touch never follows social link');
            }
        }
        async function verifySocial(width,configured){
            await viewport(width,width<600?844:900);await navigate('/');
            await eventually(()=>evaluate("!!document.querySelector('.social-instagram-card')"),'visible social hub');
            const state=await evaluate(`(()=>{const h=document.querySelector('.home-social-hub'),i=h.querySelector('.social-instagram-card').getBoundingClientRect(),l=h.querySelector('.social-hub-links').getBoundingClientRect(),reviews=document.querySelector('.home-reviews'),footer=document.querySelector('footer'),cards=[...h.querySelectorAll('[data-social-platform]')],r=[...h.querySelectorAll('.social-hub-link')].map(e=>e.getBoundingClientRect()),mobile=${width}<=760;return {platforms:cards.map(e=>e.dataset.socialPlatform),active:cards.filter(e=>e.matches('a[data-social-state=saved]')&&e.getAttribute('href')?.startsWith('https://')&&e.target==='_blank'&&e.rel==='noopener noreferrer').length,missing:cards.filter(e=>!e.matches('a,button')&&!e.hasAttribute('href')&&e.getAttribute('aria-disabled')==='true'&&e.dataset.socialState==='missing').length,ordered:!!(reviews.compareDocumentPosition(h)&Node.DOCUMENT_POSITION_FOLLOWING)&&!!(h.compareDocumentPosition(footer)&Node.DOCUMENT_POSITION_FOLLOWING)&&h===document.querySelector('main').lastElementChild,duplicate:!!footer.querySelector('.footer-social-links'),arranged:mobile?i.bottom<=l.top+1&&r.every(x=>Math.abs(x.top-r[0].top)<2&&Math.abs(x.width-r[0].width)<2&&Math.abs(x.height-r[0].height)<2)&&r[0].left>=r[1].right-1&&r[1].left>=r[2].right-1:i.left>=l.right-1&&Math.abs(i.top-l.top)<2&&r.every(x=>Math.abs(x.height-r[0].height)<2),overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth,aligned:[...h.querySelectorAll('.social-link-copy strong,.social-link-copy small')].every(e=>mobile?getComputedStyle(e).textAlign==='center':['start','right'].includes(getComputedStyle(e).textAlign))};})()`);
            assert.deepEqual(state.platforms,['instagram','whatsapp','youtube','rubika']);
            assert.equal(state.active,configured?4:0);assert.equal(state.missing,configured?0:4);
            assert.ok(state.ordered&&!state.duplicate&&state.arranged&&state.overflow<=1&&state.aligned,'social hub immediately after reviews, above footer without duplicates, responsive RTL and equal mobile card rows '+JSON.stringify(state));
            if(width>760)await socialHover(configured);else await socialEntrance(width,configured);
            await evaluate("document.querySelector('.home-social-hub').scrollIntoView({block:'center',behavior:'instant'})");
            await eventually(()=>evaluate("Array.from(document.querySelectorAll('.home-social-hub .social-app-icon img')).every(i=>i.complete&&i.naturalWidth>0)"),'transparent PNG marks loaded');
            const marks=await evaluate("Array.from(document.querySelectorAll('.home-social-hub .social-app-icon img')).map(i=>{const c=document.createElement('canvas');c.width=i.naturalWidth;c.height=i.naturalHeight;const ctx=c.getContext('2d');ctx.drawImage(i,0,0);const data=ctx.getImageData(0,0,c.width,c.height).data;let min=255,max=0;for(let k=3;k<data.length;k+=4){min=Math.min(min,data[k]);max=Math.max(max,data[k]);}return {png:i.src.endsWith('.png'),width:i.naturalWidth,height:i.naturalHeight,min,max};})");
            assert.ok(marks.length===4&&marks.every(m=>m.png&&m.width>=178&&m.height>=178&&m.min===0&&m.max===255),'exact high-res transparent social PNG assets '+JSON.stringify(marks));
            await screenshot((configured?'home-social-':'home-social-missing-')+width);
            await navigate('/products');
            const footer=await evaluate(`(()=>{const f=document.querySelector('footer .footer-social-links'),a=[...f.querySelectorAll('[data-social-platform]')],r=a.map(e=>e.getBoundingClientRect());return {platforms:a.map(e=>e.dataset.socialPlatform),labelled:a.every(e=>e.textContent.trim().length>0),active:a.filter(e=>e.matches('a[data-social-state=saved]')&&e.getAttribute('href')?.startsWith('https://')&&e.rel==='noopener noreferrer'&&e.target==='_blank').length,missing:a.filter(e=>!e.matches('a,button')&&!e.hasAttribute('href')&&e.getAttribute('aria-disabled')==='true'&&e.dataset.socialState==='missing').length,arranged:${width}>760?r.every(x=>Math.abs(x.top-r[0].top)<2):Math.abs(r[0].top-r[1].top)<2&&Math.abs(r[2].top-r[3].top)<2&&r[2].top>=r[0].bottom,inside:r.every(x=>x.left>=-1&&x.right<=innerWidth+1),overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth};})()`);
            assert.deepEqual(footer.platforms,['instagram','whatsapp','youtube','rubika']);
            assert.equal(footer.active,configured?4:0);assert.equal(footer.missing,configured?0:4);
            assert.ok(footer.labelled&&footer.arranged&&footer.inside&&footer.overflow<=1,'interior footer responsive labels and safe active/inert links');
            await evaluate("document.querySelector('footer .footer-social-links').scrollIntoView({block:'center',behavior:'instant'})");
            await eventually(()=>evaluate("Array.from(document.querySelectorAll('footer .footer-social-links img')).every(i=>i.complete&&i.naturalWidth>0)"),'footer social icons loaded');
            await screenshot((configured?'footer-social-':'footer-social-missing-')+width);
        }
        for(const width of [1440,390,430])await verifySocial(width,true);
        await navigate('/admin/settings/social');
        await evaluate(`(()=>{for(const k of ['Instagram','WhatsApp','YouTube','Rubika'])document.querySelector('[name="'+k+'"]').value='';document.querySelector('.admin-form').requestSubmit();return true;})()`);
        await eventually(()=>evaluate("document.querySelector('.admin-notification')?.textContent.includes('ذخیره شد')&&document.querySelector('[name=Instagram]')?.value===''&&document.readyState==='complete'"),'fixture cleared');
        assert.equal(await evaluate(`document.querySelectorAll('[data-social-preview-state="missing"]').length`),4);
        for(const width of [1440,390,320,430])await verifySocial(width,false);
        await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
        await viewport(390,844);await navigate('/');
        await evaluate("document.querySelector('.home-social-hub').scrollIntoView({block:'center',behavior:'instant'});true");await delay(650);
        assert.equal(await evaluate("document.querySelectorAll('.home-social-hub [data-social-entered=true]').length"),0,'reduced motion skips mobile social entrances');
        await viewport(1440,900);await navigate('/');
        const pt=await evaluate("(()=>{const e=document.querySelector('.social-hub-link');e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()");
        await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:pt.x,y:pt.y});await delay(320);
        assert.equal(await evaluate("getComputedStyle(document.querySelector('.social-hub-link')).transform"),'none','reduced motion suppresses decorative hover transform');
        assert.ok(await evaluate("Array.from(document.querySelectorAll('.home-social-hub .social-instagram-card :is(.social-icon-instagram,.social-instagram-cta)')).every(x=>getComputedStyle(x).transitionDuration==='0s')"),'reduced motion disables Instagram light transitions');

        await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
        console.log('PASS: independent social icon/text hover, stationary neighboring cards, one-time mobile entrance at 320/390/430, transparent PNG and reduced-motion behavior');
        console.log('PASS: visible social hub below selected reviews, mobile equal three cards, no duplicate homepage footer row, saved admin preview, active and inert links on homepage and interior footer');
    } else if(process.argv.includes('--home-preview')){
        // The seeded storefront has no actual qualifying tier. Do not show
        // a fabricated discount section, heading or placeholder.
        await navigate('/');
        assert.equal(await evaluate("!!document.querySelector('[data-tier-products]')"),false);
        // Motion acceptance runs against the actual seeded storefront before reduced-motion previews.
        await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
        // The hero request is actually held cold while the HTML and JS still execute.
        // Critical skeleton must release on its deadline, not wait for the full page.
        await viewport(1440,900);
        await command('Network.enable');
        await command('Network.setCacheDisabled',{cacheDisabled:true});
        heldDocument=null;holdDocument=true;
        await command('Fetch.enable',{patterns:[{urlPattern:'*/images/home/continuous-barn.webp*',resourceType:'Image',requestStage:'Request'}]});
        try {
            await command('Page.navigate',{url:base+'/?initial-loading-ci=1'});
            await eventually(()=>heldDocument,'cold banner request held');
            await eventually(()=>evaluate(`(()=>{const o=document.querySelector('[data-store-loading]');return document.documentElement.dataset.homeReady==='pending'&&o&&!o.hidden&&getComputedStyle(o).visibility==='visible'&&o.dataset.loadingKind==='home';})()`),'initial home skeleton',5000);
            await eventually(()=>evaluate(`document.documentElement.dataset.homeReady==='true'&&document.querySelector('[data-store-loading]').hidden&&!document.querySelector('.home-showcase-image.is-current').complete`),'bounded initial gate releases before unfinished image',3000);
            assert.ok(await evaluate(`(()=>{const images=[...document.querySelectorAll('.home-featured-card img.product-image,.home-products .product-card img.product-image')];return images.every(i=>i.fetchPriority==='low'&&(i.loading==='lazy'||i.dataset.homeImagePrimed==='true'));})()`),'homepage product images lazy until near viewport');
        } finally {
            holdDocument=false;
            if(heldDocument)await command('Fetch.continueRequest',{requestId:heldDocument});
            await command('Fetch.disable');heldDocument=null;
            await command('Network.setCacheDisabled',{cacheDisabled:false});
        }
        await eventually(()=>evaluate("document.querySelector('.home-showcase-image.is-current').complete"),'hero finally loaded');
        console.log('PASS: bounded cold-home skeleton, near-viewport lazy low priority product images and no full-page wait');
        for (const width of [1440,390]) {
            await viewport(width,width<600?844:900);await navigate('/');
            await eventually(()=>evaluate("document.documentElement.dataset.homeReady==='true'&&document.querySelector('[data-store-loading]').hidden"),'initial gate released');
            for (const i of [0,1]) {
                await evaluate(`document.querySelectorAll('.home-featured-card')[${i}].scrollIntoView({block:'end',behavior:'instant'})`);
                const motion=await eventually(()=>evaluate(`(()=>{
                    const c=document.querySelectorAll('.home-featured-card')[${i}];
                    const a=c.getAnimations().find(a=>Number(a.effect.getKeyframes()[0]?.opacity)===0.18);
                    if(!a)return null;
                    a.pause();a.currentTime=140;
                    return {x:new DOMMatrix(a.effect.getKeyframes()[0].transform).m41,width:c.offsetWidth,overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth};
                })()`),'featured entrance '+i+' at '+width);
                assert.ok(i===0?motion.x>0:motion.x<0,'alternating RTL entry');
                assert.ok(motion.overflow<=3,'motion stays within viewport');
                if(width===1440)await screenshot('featured-entrance-'+i);
                await evaluate(`document.querySelectorAll('.home-featured-card')[${i}].getAnimations().forEach(a=>a.finish())`);
                await eventually(()=>evaluate(`document.querySelectorAll('.home-featured-card')[${i}].getAnimations().length===0`),'featured entrance settles');
                assert.equal(await evaluate(`document.querySelectorAll('.home-featured-card')[${i}].offsetWidth`),motion.width,'same card dimensions');
            }
            console.log('PASS: alternating one-time featured entrance '+width+'px, no horizontal overflow');
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:1,y:1});
            await evaluate("document.querySelector('.home-products .product-card').scrollIntoView({block:'center',behavior:'instant'})");
            const wave=await eventually(()=>evaluate(`(()=>{
                const cards=[...document.querySelectorAll('.home-products .product-card')];
                const animations=cards.slice(0,2).map(c=>c.getAnimations().find(a=>Number(a.effect.getKeyframes()[0]?.opacity)===.2));
                if(animations.some(a=>!a))return null;
                animations.forEach(a=>{a.pause();a.currentTime=180;});
                return {delays:animations.map(a=>a.effect.getTiming().delay),distances:animations.map(a=>new DOMMatrix(a.effect.getKeyframes()[0].transform).m42),sizes:cards.map(c=>[c.offsetWidth,c.offsetHeight]),overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth};
            })()`),'staggered ordinary product wave '+width);
            assert.deepEqual(wave.delays,[0,85]);assert.deepEqual(wave.distances,[28,28]);assert.ok(wave.overflow<=3);
            await screenshot('home-small-card-wave-'+width);
            await evaluate("document.querySelectorAll('.home-products .product-card').forEach(c=>c.getAnimations().forEach(a=>a.finish()))");
            await eventually(()=>evaluate("[...document.querySelectorAll('.home-products .product-card')].every(c=>!c.getAnimations().some(a=>Number(a.effect.getKeyframes()[0]?.opacity)===.2))"),'wave settles');
            assert.deepEqual(await evaluate("[...document.querySelectorAll('.home-products .product-card')].map(c=>[c.offsetWidth,c.offsetHeight])"),wave.sizes);
            await evaluate("window.scrollTo(0,0)");
            await evaluate("document.querySelector('.home-products .product-card').scrollIntoView({block:'center',behavior:'instant'})");
            await delay(110);
            assert.ok(await evaluate("!document.querySelector('.home-products .product-card').getAnimations().some(a=>Number(a.effect.getKeyframes()[0]?.opacity)===.2)"),'wave only once per page');
            console.log('PASS: one-time staggered upward small product wave '+width+'px, stable dimensions');
            const seal=await evaluate(`(()=>{const footer=document.querySelector('.home-footer-columns'),brand=footer.querySelector('.footer-brand .logo'),a=footer.querySelector('.footer-trust-seal-link'),img=a.querySelector('img'),f=footer.getBoundingClientRect(),b=brand.getBoundingClientRect(),r=a.getBoundingClientRect();return {left:r.left-f.left,right:f.right-b.right,aligned:Math.abs(r.top-b.top)<2,nonoverlap:r.right<=b.left,code:new URL(a.href).searchParams.get('Code'),imageOrigin:new URL(img.src).origin,ref:a.referrerPolicy,imgRef:img.referrerPolicy,target:a.target,diameter:r.width,height:r.height,overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth};})()`);
            assert.ok(seal.aligned&&seal.nonoverlap&&Math.abs(seal.left-seal.right)<3&&seal.overflow<=3,'RTL footer trust seal opposite brand: '+JSON.stringify(seal));
            assert.equal(seal.code,'0Brj2IAfGSb9v9C5ZD8C3LCqBKlmelzz');assert.equal(seal.imageOrigin,'https://trustseal.enamad.ir');assert.equal(seal.ref,'origin');assert.equal(seal.imgRef,'origin');assert.equal(seal.target,'_blank');assert.ok(Math.abs(seal.diameter-seal.height)<2);
            assert.ok(await evaluate("document.querySelector('link[rel=icon]').href.includes('khatoon-logo.webp')"),'browser uses owner logo');
            // Simulate an unavailable issuer in browser QA without altering the real live link.
            const originalSeal=await evaluate(`(()=>{const img=document.querySelector('[data-trust-seal] img'),original=img.getAttribute('src');img.loading='eager';img.src='data:image/gif;base64,invalid';return original;})()`);
            await eventually(()=>evaluate("document.querySelector('[data-trust-seal]').dataset.trustSealState==='unavailable'"),'issuer image unavailable');
            const fallback=await evaluate(`(()=>{const a=document.querySelector('[data-trust-seal]'),img=a.querySelector('img');return {state:a.dataset.trustSealState,text:a.querySelector('.footer-trust-seal-label').textContent.trim(),shown:getComputedStyle(a.querySelector('.footer-trust-seal-label')).display!=='none',imageHidden:getComputedStyle(img).display==='none',href:a.href};})()`);
            assert.equal(fallback.state,'unavailable');assert.ok(fallback.shown&&fallback.imageHidden&&fallback.text==='استعلام اینماد خاتون'&&fallback.href.startsWith('https://trustseal.enamad.ir/?id=9613583'),'fallback is readable and same official link');
            await evaluate("document.querySelector('.home-footer').scrollIntoView({block:'end',behavior:'instant'})");await screenshot('footer-trust-seal-fallback-'+width);
            await evaluate(`(async()=>{const a=document.querySelector('[data-trust-seal]'),img=a.querySelector('img');img.src='data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7';await img.decode();})()`);
            await eventually(()=>evaluate("document.querySelector('[data-trust-seal]').dataset.trustSealState==='loaded'"),'valid image restores official image slot');
            await evaluate(`document.querySelector('[data-trust-seal] img').setAttribute('src',${JSON.stringify(originalSeal)})`);
            await navigate('/product/shears-500');
        }
        await viewport(1440,900);await navigate('/product/shears-500');
        const button=await evaluate(`(()=>{const b=document.querySelector('#add-to-cart');b.scrollIntoView({block:'center'});const r=b.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2,w:r.width,h:r.height};})()`);
        await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});await delay(400);
        assert.match(await evaluate("getComputedStyle(document.querySelector('#add-to-cart')).backgroundSize"),/^0% 100%$/,'initial fill empty');
        await screenshot('purchase-gradient-rest');
        await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:button.x,y:button.y});
        const mid=await eventually(()=>evaluate(`(()=>{const b=document.querySelector('#add-to-cart'),a=b.getAnimations().find(a=>a.transitionProperty==='background-size');if(!a)return null;a.pause();a.currentTime=140;const size=parseFloat(getComputedStyle(b).backgroundSize);return size>0&&size<100?size:null;})()`),'animated intermediate gradient');
        assert.ok(mid>0&&mid<100);await screenshot('purchase-gradient-motion');
        await evaluate("document.querySelector('#add-to-cart').getAnimations().forEach(a=>a.play())");
        await eventually(()=>evaluate("getComputedStyle(document.querySelector('#add-to-cart')).backgroundSize==='100% 100%'"),'gradient fills');
        const end=await evaluate(`(()=>{const b=document.querySelector('#add-to-cart'),r=b.getBoundingClientRect();return {w:r.width,h:r.height,color:getComputedStyle(b).color};})()`);
        assert.equal(end.w,button.w);assert.equal(end.h,button.h);assert.equal(end.color,'rgb(255, 255, 255)');
        await screenshot('purchase-gradient-hover');
        await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});
        await eventually(()=>evaluate("getComputedStyle(document.querySelector('#add-to-cart')).backgroundSize==='0% 100%'"),'gradient reverses');
        console.log('PASS: CTA gradient hover fills and reverses without size or text-color change');
        // A single continuous scene per slide, decoded before a non-dimming crossfade.
        await viewport(1440,900);await navigate('/');
        const initial=await evaluate(`(async()=>{const imgs=[...document.querySelectorAll('.home-showcase-image')],active=imgs.find(i=>i.classList.contains('is-current'));await active.decode();return {count:imgs.length,active:active.src,unique:new Set(imgs.map(i=>i.dataset.sceneSource)).size,visible:imgs.filter(i=>getComputedStyle(i).opacity==='1').length,hero:document.querySelectorAll('.home-hero-slide img').length,repeat:getComputedStyle(document.querySelector('.home-showcase'),'::before').backgroundImage.includes('url(')};})()`);
        assert.ok(initial.count===3&&initial.unique===3&&initial.visible===1&&initial.active.includes('continuous-barn.webp')&&!initial.hero&&!initial.repeat,'one full-height image per banner with chosen default');
        const pauseControl=await evaluate(`(()=>{const p=document.querySelector('[data-hero-pause]'),r=p.getBoundingClientRect();return {w:r.width,h:r.height,text:p.textContent.trim(),dots:document.querySelectorAll('[data-hero-dot]').length,clip:getComputedStyle(p).clipPath};})()`);
        assert.equal(pauseControl.w,1);assert.equal(pauseControl.h,1);assert.equal(pauseControl.dots,3);assert.ok(pauseControl.clip.includes('50%'),'pause glyph removed from visible carousel');
        assert.equal(pauseControl.text,'توقف اسلایدر');console.log('PASS: visible carousel only has three dots; accessible text pause preserved');
        await click('[data-hero-dot="1"]');
        const fade=await eventually(()=>evaluate(`(()=>{const inc=document.querySelector('.home-showcase-image.is-incoming'),old=document.querySelector('.home-showcase-image.is-current');if(!inc||!old)return null;const a=inc.getAnimations().find(a=>a.animationName==='home-scene-in');if(!a)return null;a.pause();a.currentTime=450;return {old:Number(getComputedStyle(old).opacity),next:Number(getComputedStyle(inc).opacity),loaded:inc.complete&&inc.naturalWidth>0,z:Number(getComputedStyle(inc).zIndex),oldZ:Number(getComputedStyle(old).zIndex),size:[inc.getBoundingClientRect().height,old.getBoundingClientRect().height]};})()`),'decoded continuous-scene crossfade');
        assert.equal(fade.old,1,'outgoing photo remains fully opaque at midpoint');assert.ok(fade.next>0&&fade.next<1&&fade.loaded&&fade.z>fade.oldZ&&Math.abs(fade.size[0]-fade.size[1])<2,'incoming fades on top without image dip');
        await screenshot('home-continuous-crossfade');
        await evaluate("document.querySelector('.home-showcase-image.is-incoming')?.getAnimations().forEach(a=>a.play())");
        await eventually(()=>evaluate("!document.querySelector('.home-showcase-image.is-incoming')&&document.querySelector('.home-showcase-image.is-current').src.includes('continuous-equipment.webp')"),'crossfade settled');
        await click('[data-hero-dot="2"]');await click('[data-hero-dot="0"]');
        await eventually(()=>evaluate("document.querySelectorAll('.home-showcase-image.is-current').length===1&&!document.querySelector('.home-showcase-image.is-incoming')&&document.querySelector('.home-showcase-image.is-current').src.includes('continuous-barn.webp')&&document.querySelector('[data-hero-dot=\"0\"]').getAttribute('aria-current')==='true'"),'latest manual banner choice wins');
        console.log('PASS: single continuous backgrounds, decoded 900ms crossfade over opaque previous, rapid selection');
        const search=await evaluate(`(()=>{const f=document.querySelector('.home-hero-slide:not([hidden]) .home-search'),i=f.querySelector('input');i.focus();const s=getComputedStyle(f),a=getComputedStyle(i);const result={borders:[s.borderTopColor,s.borderRightColor,s.borderBottomColor,s.borderLeftColor],outline:a.outlineStyle,focus:s.boxShadow};i.blur();return result;})()`);
        assert.ok(search.borders.every(c=>c==='rgb(212, 175, 55)')&&search.outline==='none'&&search.focus!=='none','full gold group outline, no double input ring');
        for(const selector of ['.home-featured-action','.home-featured-bag','.home-product-card .home-product-bag']){
            const point=await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()`);
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});await delay(400);
            const rest=await evaluate(`getComputedStyle(document.querySelector(${JSON.stringify(selector)})).backgroundSize`);assert.equal(rest,'0% 100%');
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:point.x,y:point.y});
            await eventually(()=>evaluate(`(()=>{const s=getComputedStyle(document.querySelector(${JSON.stringify(selector)}));return s.backgroundImage.includes('linear-gradient')&&s.backgroundSize==='100% 100%';})()`),'card CTA fills '+selector);
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});await eventually(()=>evaluate(`getComputedStyle(document.querySelector(${JSON.stringify(selector)})).backgroundSize==='0% 100%'`),'card CTA reverses '+selector);
        }
        assert.ok(await evaluate("!!document.querySelector('.home-category-art[src$=\"lamps.webp\"]')"),'approved real lamp-derived category artwork');
        console.log('PASS: full gold search outline, lamp photo fallback and card/featured CTA gradient');
        // The development seed has no uploaded card images. Add a temporary transparent
        // image to the existing rendered media slots for this visual regression only.
        // No persistence or product data changes; the next navigation restores the seed.
        const photoTargets=[
            {card:'.home-featured-card',title:'.home-featured-copy h3',mode:'featured',scale:1.06},
            {card:'.home-product-card',title:'.product-card-title',mode:'card',scale:1.07}
        ];
        for(const target of photoTargets){
            const sel=JSON.stringify(target.card),title=JSON.stringify(target.title);
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});
            await evaluate(`(async()=>{const c=document.querySelector(${sel}),m=c.querySelector('.media');
                if(!m.querySelector('img')){m.classList.add('real-media');m.replaceChildren();const img=document.createElement('img');img.className='product-image product-image--${target.mode}';img.src='/images/category-art/lamps.webp';img.alt='Temporary transparent hover test';m.append(img);}
                const img=m.querySelector('img');img.loading='eager';await img.decode();c.querySelector(${title}).scrollIntoView({block:'center',behavior:'instant'});return true;})()`);
            await delay(750);
            const state=()=>evaluate(`(()=>{const c=document.querySelector(${sel}),m=c.querySelector('.media'),img=m.querySelector('img'),t=c.querySelector(${title}),other=[...document.querySelectorAll(${sel})].find(x=>x!==c),r=t.getBoundingClientRect(),b=other.getBoundingClientRect();
                return {x:r.x+r.width/2,y:r.y+r.height/2,hover:c.matches(':hover'),scale:new DOMMatrix(getComputedStyle(img).transform).m11,duration:getComputedStyle(img).transitionDuration,fit:getComputedStyle(img).objectFit,geometry:[c.offsetWidth,c.offsetHeight,m.offsetWidth,m.offsetHeight,t.offsetTop,other.offsetWidth,other.offsetHeight,b.x,b.y],overflow:document.documentElement.scrollWidth-document.documentElement.clientWidth};})()`);
            const rest=await state();assert.equal(rest.scale,1);assert.equal(rest.fit,'contain');assert.equal(rest.duration,'0.275s');
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:rest.x,y:rest.y});
            await eventually(async()=>{const a=await state();return a.hover&&Math.abs(a.scale-target.scale)<.001;},'photo hover reaches target '+target.mode);
            const zoom=await state();assert.deepEqual(zoom.geometry,rest.geometry,'stable card and neighbor geometry '+target.mode);assert.ok(zoom.overflow<=3);
            await screenshot('home-photo-hover-'+target.mode);
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});
            await eventually(async()=>Math.abs((await state()).scale-1)<.001,'photo returns to original scale '+target.mode);
            await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
            const reducedRest=await state();await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:reducedRest.x,y:reducedRest.y});await delay(150);
            const reduced=await state();assert.ok(reduced.hover);assert.equal(reduced.scale,1,'no zoom in reduced motion');
            await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:2,y:2});
            await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
        }
        console.log('PASS: featured 6% and ordinary home card 7% transparent-photo hover, stable geometry, reset and reduced motion');
        // Capture the untouched development seed, before regression cases insert unusual fixtures.
        await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
        for(const width of [1920,1440,1024,768,390]){
            await viewport(width,width<600?844:1000);await navigate('/');
            assert.ok(await evaluate("[...document.querySelectorAll('.home-featured-card,.home-products .product-card')].every(c=>c.getAnimations().length===0&&getComputedStyle(c).opacity==='1')"),'reduced motion cards immediately visible');
            const geometry=await evaluate(`(async()=>{
                const scene=document.querySelector('[data-home-showcase]'),grid=document.querySelector('.home-products .product-card-grid'),featured=[...scene.querySelectorAll('.home-featured-card')],cards=[...grid.querySelectorAll('.home-product-card')];
                const box=e=>e.getBoundingClientRect();await scene.querySelector('.home-showcase-image.is-current').decode();const imageDecode=[...scene.querySelectorAll('.home-category-art')];for(const im of imageDecode){im.loading='eager';await im.decode();}
                return {count:cards.length,columns:getComputedStyle(grid).gridTemplateColumns.split(' ').length,rows:[...new Set(cards.map(c=>Math.round(box(c).top)))].length,
                    noOverflow:document.documentElement.scrollWidth<=document.documentElement.clientWidth+3,sceneImage:scene.querySelector('.home-showcase-image.is-current')?.src,sceneCount:scene.querySelectorAll('.home-showcase-image').length,activeImages:scene.querySelectorAll('.home-showcase-image.is-current').length,heroPhotos:scene.querySelectorAll('.home-hero-slide img').length,backdropBottom:box(scene.querySelector('.home-showcase-backdrops')).bottom,sceneBottom:box(scene).bottom,
                    headerSceneTop:box(scene.querySelector('.home-showcase-backdrops')).top,headerTop:box(document.querySelector('.home-header')).top,headerBottom:box(document.querySelector('.home-header')).bottom,heroTop:box(scene.querySelector('.home-hero')).top,headerColor:getComputedStyle(document.querySelector('.home-header')).backgroundColor,headerBlur:getComputedStyle(document.querySelector('.home-header')).backdropFilter,categoryScrollbar:getComputedStyle(document.querySelector('[data-category-track]')).scrollbarWidth,categoryOverflow:getComputedStyle(document.querySelector('[data-category-track]')).overflowX,
                    lastFeaturedBottom:box(featured.at(-1)).bottom,productTop:box(grid).top,featured:featured.map(c=>({price:c.querySelector('.home-featured-price strong')?.innerText,alpha:getComputedStyle(c).backgroundColor,alignment:getComputedStyle(c.querySelector('.home-featured-copy')).textAlign,photo:[box(c.querySelector('.media')).width,box(c.querySelector('.media')).height],bag:!!c.querySelector('.home-featured-bag')})),
                    shape:getComputedStyle(cards[0],'::before').backgroundImage,iconCount:imageDecode.length,reviewsEmpty:!!document.querySelector('.home-review-empty')&&document.querySelector('[data-home-reviews]').hidden&&!document.querySelector('.home-reviews .home-review-card'),footer:!!document.querySelector('.home-footer'),header:!!document.querySelector('.home-header')};
            })()`);
            assert.equal(geometry.count,6,'six real catalog cards');assert.equal(geometry.columns,width>850?3:2);assert.equal(geometry.rows,width>850?2:3);
            assert.ok(geometry.noOverflow&&geometry.header&&geometry.footer&&geometry.reviewsEmpty&&geometry.iconCount>=9,'fixed layout, real fallback artwork and no invented reviews '+JSON.stringify(geometry));
            assert.ok(geometry.sceneImage.includes('continuous-barn.webp')&&geometry.sceneCount===3&&geometry.activeImages===1&&geometry.heroPhotos===0&&Math.abs(geometry.sceneBottom-geometry.backdropBottom)<2&&Math.abs(geometry.sceneBottom-geometry.lastFeaturedBottom)<2&&geometry.productTop>geometry.sceneBottom,'background ends after featured pair');
            assert.ok(geometry.featured.length===2&&geometry.featured.every(f=>f.price&&f.alpha.includes('0.05')&&f.alignment==='start'&&f.bag&&Math.abs(f.photo[0]-f.photo[1])<2),'balanced transparent featured panels with actual price '+JSON.stringify(geometry));
            assert.ok(geometry.shape.includes('glass-card.svg'),'shared concave glass silhouette');
            assert.equal(geometry.categoryScrollbar,'none');assert.equal(geometry.categoryOverflow,'auto','native category scrolling remains available');
            assert.ok(Math.abs(geometry.headerSceneTop-geometry.headerTop)<2&&Math.abs(geometry.headerBottom-geometry.heroTop)<2&&geometry.headerColor.includes('0.68')&&geometry.headerBlur.includes('blur(20px)'),'one continuous scene behind frosted header '+JSON.stringify(geometry));

            console.log('PASS: refined glass homepage '+width+'px, six cards, scene, price, category artwork and truthful reviews');
            const metrics=await command('Page.getLayoutMetrics');
            const full=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,fromSurface:true,clip:{x:0,y:0,width:metrics.cssContentSize.width,height:metrics.cssContentSize.height,scale:1}});
            await writeFile(join(screenshots,'home-clean-preview-'+width+'.png'),Buffer.from(full.data,'base64'));
        }
        console.log('PASS: clean disposable development catalog homepage screenshots');
        // A genuine delayed network request, rather than a timer-only simulated page loading.
        await viewport(1440,900);await navigate('/');
        await eventually(()=>evaluate("document.documentElement.dataset.homeReady==='true'"),'home decode complete');
        assert.ok(await evaluate("document.querySelector('[data-store-loading]').hidden&&!document.querySelector('[data-store-main]').hasAttribute('aria-busy')"),'initial page visible, no false loading');
        await command('Network.enable');await command('Network.setCacheDisabled',{cacheDisabled:true});
        const slow={offline:false,latency:2400,downloadThroughput:500000,uploadThroughput:500000};
        const normal={offline:false,latency:0,downloadThroughput:-1,uploadThroughput:-1};
        try {
            await command('Network.emulateNetworkConditions',slow);
            const oldImage=await evaluate(`(()=>{const i=document.querySelector('.home-category-art');i.scrollIntoView({block:'center'});const r=i.getBoundingClientRect();const url=new URL(i.src);url.searchParams.set('skeleton','ci');i.src=url.href;return {w:r.width,h:r.height};})()`);
            await eventually(()=>evaluate("document.querySelector('.home-category-art').dataset.storeImageLoading==='true'"),'real slow image skeleton');
            const newImage=await evaluate(`(()=>{const i=document.querySelector('.home-category-art'),r=i.getBoundingClientRect();return {w:r.width,h:r.height,animation:getComputedStyle(i).animationName};})()`);
            assert.equal(newImage.w,oldImage.w);assert.equal(newImage.h,oldImage.h);assert.equal(newImage.animation,'none','reduced motion is static');
            await eventually(()=>evaluate("document.querySelector('.home-category-art').complete&&!document.querySelector('.home-category-art').hasAttribute('data-store-image-loading')"),'image skeleton removed after load');
        }finally{await command('Network.emulateNetworkConditions',normal);await command('Network.setCacheDisabled',{cacheDisabled:false});}
        // Hold the real document request at the network boundary. Chrome's ordinary
        // throttling can leave localhost document navigations too quick to observe.
        async function heldNavigation(selector,path,kind){
            // CDP Runtime.evaluate may wait for the next document while a native
            // document request is held. Observe the actual visible state in the
            // old document and verify its record after the browser commits.
            await evaluate(`(()=>{sessionStorage.removeItem('khatoon-skeleton-ci');const o=document.querySelector('[data-store-loading]');const record=()=>{if(!o.hidden&&getComputedStyle(o).visibility==='visible'&&getComputedStyle(o).display!=='none'){sessionStorage.setItem('khatoon-skeleton-ci',o.dataset.loadingKind);}};o.addEventListener('animationend',record);new MutationObserver(record).observe(document.querySelector('[data-store-main]'),{attributes:true,attributeFilter:['aria-busy']});return true;})()`);
            heldDocument=null;holdDocument=true;
            // Inspect the network boundary rather than a service-worker initiated fetch.
            await command('Network.setBypassServiceWorker',{bypass:true});
            await command('Fetch.enable',{patterns:[{urlPattern:base+path,resourceType:'Document',requestStage:'Request'}]});
            try{
                await click(selector);
                await eventually(()=>heldDocument,'native document request held');
                // The old document remains displayed during this truly delayed response.
                await delay(1100);
            }finally{
                holdDocument=false;
                if(heldDocument)await command('Fetch.continueRequest',{requestId:heldDocument});
                await command('Fetch.disable');heldDocument=null;
                await command('Network.setBypassServiceWorker',{bypass:false});
            }
            await eventually(()=>evaluate("document.readyState==='complete'&&document.querySelector('[data-store-loading]').hidden"),'destination loaded and placeholder cleared');
            const marker=await evaluate("sessionStorage.getItem('khatoon-skeleton-ci')");
            assert.equal(marker,kind,'old page showed actual skeleton while document request was delayed');
            await evaluate("sessionStorage.removeItem('khatoon-skeleton-ci')");
        }
        await heldNavigation('.home-all-products','/products*','catalog');
        assert.equal(await evaluate('location.pathname'),'/products');
        await viewport(390,844);
        await heldNavigation('.product-card-link','/product/*','detail');
        assert.ok(await evaluate("location.pathname.startsWith('/product/')"));
        console.log('PASS: genuine slow image and native page navigation skeleton, desktop/mobile, stable dimensions, reduced motion and final content');
        for(const width of [1440,390]){
            await viewport(width,width<600?844:1000);await navigate('/product/shears-500');
            assert.ok(await evaluate("document.querySelectorAll('.detail-related .product-card').length===3"),'real published fallback products present in a single-product category');
            const metrics=await command('Page.getLayoutMetrics');
            const full=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,fromSurface:true,clip:{x:0,y:0,width:metrics.cssContentSize.width,height:metrics.cssContentSize.height,scale:1}});
            await writeFile(join(screenshots,'detail-clean-preview-'+width+'.png'),Buffer.from(full.data,'base64'));
        }
        // Real empty and three-line cart, using only existing disposable seed and native handlers.
        await viewport(1440,1000);await navigate('/cart');
        assert.ok(await evaluate("document.body.classList.contains('cart-glass')&&!!document.querySelector('.cart-empty')&&!document.querySelector('.cart-price-summary')&&!document.querySelector('.cart-list')"),'empty cart no summary or purchase action');
        await screenshot('cart-empty-glass');
        for(const width of [1440,390,320]){
            await viewport(width,width<600?844:1000);await navigate('/cart');
            assert.ok(await evaluate("!!document.querySelector('.store-account-guest')&&!document.querySelector('[data-store-dropdown=account]')"),'guest retains direct login action');
            await click('.cart-empty-action');
            await eventually(()=>evaluate("location.pathname==='/products'&&document.readyState==='complete'"),'actual empty cart store link');
            await layout('empty-cart-to-catalog-'+width,width);
            assert.ok(await evaluate("document.body.classList.contains('catalog-glass')&&!!document.querySelector('.home-header')&&!!document.querySelector('.home-footer')&&document.querySelectorAll('.catalog-results .home-product-card').length>=2&&!document.querySelector('[data-hero-carousel]')"),'approved shared glass cards/header/footer on actual catalog; not a second homepage');
        }
        await viewport(390,844);
        const categoryUrl=await evaluate("document.querySelector('.catalog-categories a[href^=\"/category/\"]').getAttribute('href')");
        await click('.catalog-categories a[href^="/category/"]');
        await eventually(()=>evaluate("location.pathname==="+JSON.stringify(categoryUrl)+"&&document.readyState==='complete'"),'real category link');
        await layout('glass-category-mobile',390);
        assert.ok(await evaluate("document.body.classList.contains('catalog-glass')&&!!document.querySelector('.catalog-categories [aria-current=page]')"),'category uses same catalog and current selection');
        await evaluate("document.querySelector('.catalog-search input').value='KHATOON-NO-MATCH-TEST-9F3';true");
        await click('.catalog-search button');
        await eventually(()=>evaluate("location.pathname==='/products'&&!!document.querySelector('.catalog-empty')"),'real no-results search');
        assert.ok(await evaluate("document.body.classList.contains('catalog-glass')&&document.querySelector('meta[name=robots]').content.includes('noindex')"),'search noindex preserved');
        await layout('glass-search-empty-mobile',390);
        await viewport(1440,1000);
        console.log('PASS: empty cart opens actual glass catalog; real category/search, no results and responsive shared cards');
        for(const width of [1440,390]){
            await viewport(width,width<600?844:1000);await navigate('/');
            const search='[data-hero-slide]:not([hidden]) input[name=q]';
            const scope='[data-hero-slide]:not([hidden])';
            await click(search);
            await evaluate(`(()=>{const i=document.querySelector(${JSON.stringify(search)});i.value='NO-KHATOON-RESULT-9F3';i.dispatchEvent(new Event('input',{bubbles:true}));return true;})()`);
            await eventually(()=>evaluate(`document.querySelector(${JSON.stringify(scope+' [data-search-status]')}).textContent.includes('پیدا نشد')`),'actual empty suggestions');
            await evaluate(`(()=>{const i=document.querySelector(${JSON.stringify(search)});for(const q of ['س','سر','سرنگ']){i.value=q;i.dispatchEvent(new Event('input',{bubbles:true}));}return true;})()`);
            await eventually(()=>evaluate(`document.querySelectorAll(${JSON.stringify(scope+' .store-search-option[href^="/product/"]')}).length>0`),'latest real Persian product suggestions');
            await delay(240);
            const state=await evaluate(`(()=>{const f=document.querySelector(${JSON.stringify(scope+' [data-store-search]')}),p=f.querySelector('[data-search-suggestions]'),r=p.getBoundingClientRect(),i=f.querySelector('input'),o=[...p.querySelectorAll('.store-search-option[href^="/product/"]')];return {expanded:i.getAttribute('aria-expanded'),count:o.length,href:o[0].getAttribute('href'),blur:getComputedStyle(p).backdropFilter,inside:r.left>=0&&r.right<=document.documentElement.clientWidth+1,visible:!p.hidden,term:i.value};})()`);
            assert.ok(state.expanded==='true'&&state.count<=5&&state.inside&&state.visible&&state.blur.includes('blur(20px)')&&state.term==='سرنگ',JSON.stringify(state));
            await screenshot('live-search-suggestions-'+width);
            await key(search,'Escape','Escape',27);
            assert.equal(await evaluate(`document.querySelector(${JSON.stringify(scope+' [data-search-suggestions]')}).hidden`),true);
            await evaluate(`(()=>{const i=document.querySelector(${JSON.stringify(search)});i.dispatchEvent(new Event('input',{bubbles:true}));return true;})()`);
            await eventually(()=>evaluate(`!!document.querySelector(${JSON.stringify(scope+' .store-search-all')})`),'suggestions reopen');
            await delay(240);
            if(width===1440){
                await key(search,'ArrowDown','ArrowDown',40);
                assert.ok(await evaluate(`!!document.querySelector(${JSON.stringify(search)}).getAttribute('aria-activedescendant')`));
                await key(search,'Enter','Enter',13);
                await eventually(()=>evaluate("location.pathname==="+JSON.stringify(state.href)+"&&document.readyState==='complete'"),'keyboard suggestion navigates to real product');
            }else{
                await click(scope+' .store-search-all');
                await eventually(()=>evaluate("location.pathname==='/products'&&document.body.classList.contains('catalog-glass')&&!!document.querySelector('.catalog-results')"),'tap all results reaches new glass catalog');
                assert.equal(await evaluate("new URLSearchParams(location.search).get('q')"),'سرنگ');
            }
        }
        console.log('PASS: real Persian autocomplete desktop/mobile, latest query, no-results status, keyboard selection and all-results glass destination');
        await viewport(1440,1000);
        for(const slug of ['shears-500','waterer-steel','lamp-250']){
            await navigate('/product/'+slug);await click('#add-to-cart');
            await eventually(()=>evaluate("location.pathname==='/cart'&&document.readyState==='complete'"),'actual preview cart add');
        }
        assert.equal(await evaluate("document.querySelectorAll('.cart-line').length"),3);
        if(await evaluate("!!document.querySelector('.cart-review-form button')")){
            await click('.cart-review-form button');
            await eventually(()=>evaluate("document.querySelector('.cart-price-summary')?.dataset.cartPriceChanged==='false'"),'quote reviewed');
        }
        // Clear only the status notice by rendering the same cart again.
        for(const width of [1920,1440,1024,768,390]){
            await viewport(width,width<600?844:1000);await navigate('/cart');
            const state=await evaluate(`(()=>{
                const r=e=>e.getBoundingClientRect(),root=document.documentElement;
                const list=document.querySelector('.cart-products-panel'),sum=document.querySelector('.cart-price-summary'),lr=r(list),sr=r(sum);
                const rows=[...document.querySelectorAll('.cart-line')];
                return {overflow:root.scrollWidth-root.clientWidth,glass:document.body.classList.contains('cart-glass'),header:!!document.querySelector('.home-header [data-cart-count]'),headerBlur:getComputedStyle(document.querySelector('.home-header')).backdropFilter,cover:Number.parseFloat(getComputedStyle(document.querySelector('main'),'::before').top),headerHeight:r(document.querySelector('.home-header')).height,
                    list:{left:lr.left,top:lr.top,width:lr.width,bottom:lr.bottom},summary:{left:sr.left,top:sr.top,width:sr.width},
                    rows:rows.map(c=>{const mr=r(c.querySelector('.cart-line-media')),q=[...c.querySelectorAll('.cart-quantity-control button')].map(r);return {height:r(c).height,width:r(c).width,photo:[mr.width,mr.height],qty:[q[0].width,q[1].width],total:Number(c.dataset.cartTotalIrr),remove:!!c.querySelector('button[formaction*="Remove"]')};}),
                    final:Number(sum.dataset.cartFinalIrr),checkout:document.querySelector('.cart-checkout-button')?.disabled,checkoutType:document.querySelector('.cart-checkout-button')?.type};
            })()`);
            assert.ok(state.glass&&state.header&&state.headerBlur.includes('blur(20px)')&&Math.abs(state.cover+state.headerHeight)<2&&state.overflow<=3&&state.rows.length===3&&state.checkout&&state.checkoutType==='button','cart glass/no overflow/no fake checkout '+JSON.stringify(state));
            assert.equal(state.final,state.rows.reduce((n,x)=>n+x.total,0),'actual server row amounts sum');
            if(width>1180){assert.ok(state.list.left>state.summary.left&&Math.abs(state.list.top-state.summary.top)<2&&state.list.width>state.summary.width*1.9,'desktop aligned two panels');}
            else {assert.ok(state.summary.top>=state.list.bottom&&Math.abs(state.list.width-state.summary.width)<2,'stacked panels');}
            for(const row of state.rows){assert.ok(Math.abs(row.photo[0]-row.photo[1])<2&&Math.abs(row.qty[0]-row.qty[1])<2&&row.remove,'square image, symmetric quantity and removal');if(width>740)assert.ok(Math.abs(row.height-state.rows[0].height)<2,'uniform desktop rows');}
            const metrics=await command('Page.getLayoutMetrics');
            const full=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,fromSurface:true,clip:{x:0,y:0,width:metrics.cssContentSize.width,height:metrics.cssContentSize.height,scale:1}});
            await writeFile(join(screenshots,'cart-glass-full-'+width+'.png'),Buffer.from(full.data,'base64'));
            console.log('PASS: cart glass '+width+'px');
        }
        // Remove an actual line; no checkout flow or stock reservation is created.
        await click('.cart-remove-icon');
        await eventually(()=>evaluate("document.querySelectorAll('.cart-line').length===2"),'actual removable line');
        console.log('PASS: clean empty, three real lines, disabled checkout and native removal');
    } else {

    await viewport(1366,900);
    await navigate('/account/login');
    // Credentials are ephemeral, masked and kept inside the isolated browser. Never capture the login form with values.
    await evaluate(`(()=>{document.querySelector('[name="Input.Email"]').value=${JSON.stringify(process.env.AdminBootstrap__Email)};
        document.querySelector('[name="Input.Password"]').value=${JSON.stringify(process.env.AdminBootstrap__Password)};
        document.querySelector('form').requestSubmit();return true;})()`);
    await eventually(()=>evaluate("location.pathname.toLowerCase()==='/admin'&&document.readyState==='complete'"),'administrator login');
    await evaluate('document.fonts.ready.then(()=>true)');
    await layout('admin-dashboard-desktop',1366,true);
    // Purchase invoice browser: actual form assembly, responsive rows, native cancel.
    await navigate('/admin/inventory/purchases');await layout('admin-purchase-desktop',1366,true);
    await evaluate(`(()=>{for(const name of ['VariantId','WarehouseId']){const s=document.querySelector('select[name="'+name+'"]');s.value=[...s.options].find(o=>o.value&&!o.disabled).value;s.dispatchEvent(new Event('change',{bubbles:true}));}return true;})()`);
    await click('button[formaction*="handler=Add"]');
    await eventually(()=>evaluate("!!document.querySelector('input[name=\"Input.Lines[0].VariantId\"]')"),'purchase line added');
    await layout('admin-purchase-line-desktop',1366,true);await screenshot('admin-purchase-line-desktop');
    await viewport(390,844);await layout('admin-purchase-line-mobile',390,true);await screenshot('admin-purchase-line-mobile');
    await evaluate(`(()=>{const f=document.querySelector('.admin-content form.admin-form');const values={'Input.SupplierName':'CI browser supplier','Input.Lines[0].Quantity':'2'};for(const [name,v] of Object.entries(values)){f.elements[name].value=v;f.elements[name].dispatchEvent(new Event('input',{bubbles:true}));}const price=f.querySelector('input[data-admin-price]');price.value='۳۷۰۰';price.dispatchEvent(new Event('input',{bubbles:true}));return true;})()`);
    assert.deepEqual(await evaluate(`(()=>{const f=document.querySelector('.admin-content form.admin-form');return [...f.elements].filter(e=>e.willValidate&&!e.validity.valid).map(e=>e.name||e.id);})()`),[],'purchase draft native validation passes');
    await click('button[formaction*="handler=Post"]');
    await eventually(()=>evaluate("document.getElementById('admin-confirmation').open"),'purchase receipt explicit confirmation');
    await click('#admin-confirmation button[value="cancel"]');
    await eventually(()=>evaluate("!document.getElementById('admin-confirmation').open"),'purchase confirmation canceled');
    assert.ok(await evaluate("!!document.querySelector('input[name=\"Input.Lines[0].VariantId\"]')"),'cancel retained purchase draft');
    await click('button[formaction*="handler=Remove"]');
    await eventually(()=>evaluate("!document.querySelector('input[name=\"Input.Lines[0].VariantId\"]')"),'purchase draft line removed');
    await viewport(1366,900);
    console.log('PASS: actual purchase receipt form, responsive desktop/mobile, native cancel and line removal.');
    await navigate('/admin/products?q=CI-VIDEO-SKU');await layout('admin-products-desktop',1366,true);
    async function checkFilterGrid(mobile){
        assert.ok(await evaluate(`(()=>{
            const f=document.querySelector('.admin-filter'), fields=[...f.querySelectorAll(':scope > .admin-field')], b=f.querySelector(':scope > .admin-button');
            const a=fields[0].getBoundingClientRect(), c=fields[1].getBoundingClientRect(), r=f.getBoundingClientRect(), br=b.getBoundingClientRect();
            const style=getComputedStyle(f), left=parseFloat(style.paddingLeft)+parseFloat(style.borderLeftWidth),right=parseFloat(style.paddingRight)+parseFloat(style.borderRightWidth);
            const aligned=${mobile}?c.top>=a.bottom&&Math.abs(a.width-c.width)<2:Math.abs(a.top-c.top)<2&&Math.abs(a.width-c.width)<2;
            return aligned&&Math.abs(br.left-r.left-left)<3&&Math.abs(r.right-br.right-right)<3&&Math.abs(left-right)<2;
        })()`),'filter grid has equal columns, even edge spacing and full-width action');
    }
    await checkFilterGrid(false);

    const id=await evaluate("document.querySelector('tr[data-product-id]')?.dataset.productId");assert.ok(id);
    // Previous integration test deliberately unpublished this fixture; republish solely inside this disposable browser test.
    await evaluate(`(()=>{const row=document.querySelector('tr[data-product-id]');const form=[...row.querySelectorAll('form')].find(f=>f.querySelector('[name=action][value=publish]'));form.requestSubmit();return true;})()`);
    await eventually(()=>evaluate("document.querySelector('tr[data-product-id]')?.dataset.status==='published'"),'browser publish');
    await navigate('/admin/products/edit/'+id);await layout('admin-editor-desktop',1366,true);
    assert.ok(await evaluate(`(()=>{
        const form=document.querySelector('[data-product-panel] .admin-form');
        const grid=form.querySelector('.admin-editor-grid');
        const cells=[...grid.querySelectorAll(':scope > .admin-field')];
        const first=cells[0].getBoundingClientRect(),second=cells[1].getBoundingClientRect();
        const summary=form.querySelector('.admin-validation-summary');
        window.__khatoonEditorShell=document.querySelector('[data-product-workspace]');
        return Math.abs(first.top-second.top)<2&&Math.abs(first.width-second.width)<2&&
            first.width>200&&Math.abs(form.getBoundingClientRect().width-form.parentElement.clientWidth+parseFloat(getComputedStyle(form.parentElement).paddingLeft)+parseFloat(getComputedStyle(form.parentElement).paddingRight))<4&&
            (!summary||getComputedStyle(summary).display==='none');
    })()`),'desktop fields share a row with no empty validation summary');
    // Real admin editor: category toggles post exactly one set of durable IDs,
    // persist through search and save, and are rebuilt by the AJAX workspace.
    const firstEditorRevision=await evaluate("document.querySelector('[data-product-panel] .admin-form').elements['Input.Revision'].value");
    const originalEditor=await evaluate(`(()=>{
        const form=document.querySelector('[data-product-panel] .admin-form'),cat=form.querySelector('select[name="Input.CategoryIds"]');
        const brand=form.querySelector('select[name="Input.BrandId"]');
        return {categories:[...cat.selectedOptions].map(x=>x.value),all:[...cat.options].map(x=>x.value),
            brand:brand.value,otherBrand:[...brand.options].find(x=>x.value&&x.value!==brand.value&&!x.disabled)?.value??null,
            values:Object.fromEntries(['Input.PersianName','Input.EnglishName','Input.ShortDescription','Input.Description','Input.SeoTitle','Input.SeoDescription','Input.Slug','Input.MinimumOrderQuantity'].map(n=>[n,form.elements[n].value]))};
    })()`);
    assert.ok(originalEditor.categories.length>0&&originalEditor.all.length>originalEditor.categories.length,'disposable product has an available second category');
    assert.ok(await evaluate(`(()=>{
        const cat=document.querySelector('#Input_CategoryIds'),selected=[...cat.selectedOptions].map(x=>[...cat.options].indexOf(x));
        selected.forEach(i=>document.querySelector('#Input_CategoryIds-choice-'+i).click());
        const rejected=!cat.checkValidity()&&!document.querySelector('.admin-multi-error').hidden&&document.activeElement?.type==='checkbox'&&
            new FormData(cat.form).getAll(cat.name).length===0;
        selected.forEach(i=>document.querySelector('#Input_CategoryIds-choice-'+i).click());
        return rejected&&cat.checkValidity()&&document.querySelector('.admin-multi-error').hidden;
    })()`),'required category validation remains native and focuses visible controls');
    const additionalCategory=originalEditor.all.find(x=>!originalEditor.categories.includes(x));
    const extraIndex=originalEditor.all.indexOf(additionalCategory);
    const categoryChoice='#Input_CategoryIds-choice-'+extraIndex;
    await click(categoryChoice);
    assert.ok(await evaluate(`(()=>{
        const cat=document.querySelector('#Input_CategoryIds'),search=document.querySelector('#Input_CategoryIds-search');
        search.value='unlikely-no-category-result';search.dispatchEvent(new Event('input',{bubbles:true}));
        const ids=[...cat.selectedOptions].map(x=>x.value),posted=new FormData(cat.form).getAll(cat.name);
        return cat.hidden&&ids.includes(${JSON.stringify(additionalCategory)})&&ids.length===${originalEditor.categories.length+1}&&
            ids.join(',')===posted.join(',')&&document.querySelectorAll('.admin-multi-chip').length===ids.length&&
            [...document.querySelectorAll('.admin-multi-option')].every(row=>row.hidden!==row.querySelector('input').checked);
    })()`),'no Ctrl, selected categories visible and preserved across searching; exact posted IDs');
    await evaluate(`(()=>{
        const form=document.querySelector('[data-product-panel] .admin-form');
        const search=document.querySelector('#Input_CategoryIds-search');search.value='';search.dispatchEvent(new Event('input',{bubbles:true}));
        const brand=form.elements['Input.BrandId'];
        if(${JSON.stringify(originalEditor.otherBrand)}!==null){
            const search=form.querySelector('.admin-select-search[data-target="Input_BrandId"]');
            search.value=[...brand.options].find(x=>x.value===${JSON.stringify(originalEditor.otherBrand)}).textContent;
            search.dispatchEvent(new Event('input',{bubbles:true}));brand.value=${JSON.stringify(originalEditor.otherBrand)};brand.dispatchEvent(new Event('change',{bubbles:true}));
        }
        const fieldValues={'Input.EnglishName':'CI editor field check','Input.ShortDescription':'CI short editor check','Input.Description':'CI long editor check','Input.SeoTitle':'CI SEO editor check','Input.SeoDescription':'CI meta editor check','Input.MinimumOrderQuantity':'2'};
        Object.entries(fieldValues).forEach(([n,v])=>{form.elements[n].value=v;form.elements[n].dispatchEvent(new Event('input',{bubbles:true}));});
        form.requestSubmit();
    })()`);
    await eventually(()=>evaluate(`(()=>{
        const form=document.querySelector('[data-product-panel] .admin-form'),cat=form?.elements['Input.CategoryIds'];
        return document.querySelector('[data-product-panel] .admin-notification')?.textContent.includes('ذخیره شد')&&
            document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'&&form.elements['Input.Revision'].value!==${JSON.stringify(firstEditorRevision)}&&
            !!cat?.hidden&&[...cat.selectedOptions].some(x=>x.value===${JSON.stringify(additionalCategory)})&&
            document.querySelectorAll('.admin-multi-chip').length===${originalEditor.categories.length+1}&&
            form.elements['Input.EnglishName'].value==='CI editor field check'&&form.elements['Input.ShortDescription'].value==='CI short editor check'&&
            form.elements['Input.Description'].value==='CI long editor check'&&form.elements['Input.SeoTitle'].value==='CI SEO editor check'&&
            form.elements['Input.SeoDescription'].value==='CI meta editor check'&&form.elements['Input.MinimumOrderQuantity'].value==='2'&&form.elements['Input.Slug'].readOnly&&
            form.elements['Input.Slug'].value===${JSON.stringify(originalEditor.values['Input.Slug'])}&&
            (${JSON.stringify(originalEditor.otherBrand)}===null||form.elements['Input.BrandId'].value===${JSON.stringify(originalEditor.otherBrand)});
    })()`),'real product fields and category selections persisted to database and re-rendered');
    // MOQ field actually saved by the admin form, rendered through the customer entry
    // point at both viewport sizes and native decrement is blocked at the minimum.
    for(const width of [1366,390]){
        await viewport(width,900);await navigate('/product/'+originalEditor.values['Input.Slug']);
        await layout('minimum-order-product-'+width,width);
        assert.ok(await evaluate(`(()=>{const q=document.querySelector('#quantity'),minus=document.querySelector('[data-detail-step="-1"]'),live=document.querySelector('[data-detail-live-quote]');
            return q.min==='2'&&q.value==='2'&&minus.disabled&&live.dataset.detailMinimum==='2'&&live.dataset.detailQuoteValid==='true';})()`),'minimum order in real product page');
    }
    await viewport(1366,900);await navigate('/admin/products/edit/'+id);
    await evaluate("window.__khatoonEditorShell=document.querySelector('[data-product-workspace]');true");
    // Revert the disposable fixture, exercising deselection and a second save.
    const previousEditorRevision=await evaluate("document.querySelector('[data-product-panel] .admin-form').elements['Input.Revision'].value");
    await click(categoryChoice);
    await evaluate(`(()=>{
        const form=document.querySelector('[data-product-panel] .admin-form');
        for(const [name,value] of Object.entries(${JSON.stringify(originalEditor.values)})) form.elements[name].value=value;
        form.elements['Input.BrandId'].value=${JSON.stringify(originalEditor.brand)};
        form.requestSubmit();
    })()`);
    await eventually(()=>evaluate(`(()=>{
        const form=document.querySelector('[data-product-panel] .admin-form'),cat=form?.elements['Input.CategoryIds'];
        return document.querySelector('[data-product-panel] .admin-notification')?.textContent.includes('ذخیره شد')&&
            document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'&&form.elements['Input.Revision'].value!==${JSON.stringify(previousEditorRevision)}&&
            Object.entries(${JSON.stringify(originalEditor.values)}).every(([name,value])=>form.elements[name].value===value)&&!!cat?.hidden&&[...cat.selectedOptions].map(x=>x.value).sort().join(',')===${JSON.stringify([...originalEditor.categories].sort().join(','))}&&
            document.querySelectorAll('.admin-multi-chip').length===${originalEditor.categories.length}&&form.elements['Input.BrandId'].value===${JSON.stringify(originalEditor.brand)}&&form.elements['Input.MinimumOrderQuantity'].value===${JSON.stringify(originalEditor.values['Input.MinimumOrderQuantity'])};
    })()`),'deselection persisted and fixture restored');
    console.log('PASS: actual admin category checkboxes, search, precise form IDs, selected chips, persisted edit fields and deselection');
    async function productTab(tab, marker) {
        await click('[data-product-tab="'+tab+'"]');
        try{await eventually(()=>evaluate(`(()=>{
            const root=document.querySelector('[data-product-workspace]');
            if(!root)return false;
            const chosen=[...root.querySelectorAll('[data-product-tab][aria-selected="true"]')];
            return root===window.__khatoonEditorShell&&chosen.length===1&&chosen[0].dataset.productTab===${JSON.stringify(tab)}&&
                ['rgb(23, 107, 58)','rgb(16, 72, 43)'].includes(getComputedStyle(chosen[0]).backgroundColor)&&!!root.querySelector(${JSON.stringify(marker)})&&
                root.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false';
        })()`),'product tab '+tab+' updates only the panel');}
        catch(e){console.error('Product tab diagnostics',await evaluate(`(()=>{const root=document.querySelector('[data-product-workspace]'),chosen=root?.querySelector('[aria-selected=true]');return {url:location.pathname+location.search,same:root===window.__khatoonEditorShell,active:chosen?.dataset.productTab,color:chosen?getComputedStyle(chosen).backgroundColor:null,marker:!!root?.querySelector(${JSON.stringify(marker)}),busy:root?.querySelector('[data-product-panel]')?.getAttribute('aria-busy'),feedback:root?.querySelector('[data-product-feedback]')?.textContent};})()`));throw e;}

    }
    await productTab('media','#detail-gallery');await layout('admin-media-tab-desktop',1366,true);
    await productTab('variants','[data-variant-id]');
    // GET filter stays inside the same shell and keeps the selected tab.
    await evaluate("document.querySelector('[data-product-panel] form[method=get]').requestSubmit()");
    await eventually(()=>evaluate("window.__khatoonEditorShell===document.querySelector('[data-product-workspace]')&&new URLSearchParams(location.search).has('q')&&document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'"),'variant filter in place');
    await productTab('specifications','[data-product-panel] .admin-form');
    await evaluate('history.back()');
    await eventually(()=>evaluate("window.__khatoonEditorShell===document.querySelector('[data-product-workspace]')&&document.querySelector('[data-product-workspace]').dataset.activeTab==='variants'"),'browser back restores variant tab');
    await productTab('attributes','[data-product-panel] form');
    await productTab('info','[name="Input.PersianName"]');
    assert.ok(await evaluate("document.querySelector('#Input_CategoryIds').hidden&&document.querySelectorAll('.admin-multi-chip').length>0"),'category checkboxes are initialized on return to info tab');
    // Saving unchanged general information keeps the editor open with server confirmation.
    await evaluate("document.querySelector('[data-product-panel] form').requestSubmit()");
    await eventually(()=>evaluate("window.__khatoonEditorShell===document.querySelector('[data-product-workspace]')&&document.querySelector('[data-product-panel] .admin-notification')?.textContent.includes('ذخیره شد')"),'editor POST stays in workspace');
    await navigate('/admin/media/product/'+id);await layout('admin-media-desktop',1366,true);
    await navigate('/admin/inventory/warehouses');await layout('admin-warehouse-actions-desktop',1366,true);
    assert.ok(await evaluate(`(()=>{
        const rows=[...document.querySelectorAll('tr[data-warehouse-id] .admin-row-actions')];
        const row=rows.find(r=>r.querySelector('a.admin-button')&&r.querySelector('form button.admin-button'));
        if(!row)return false;
        const boxes=[...row.querySelectorAll('.admin-button')].map(b=>b.getBoundingClientRect());
        return boxes.every(b=>Math.abs(b.top-boxes[0].top)<2&&Math.abs(b.height-boxes[0].height)<2);
    })()`),'warehouse links and form actions align on one desktop row');

    // Actual price editor: create a disposable draft, variant and tier through
    // real browser forms. Verify only the canonical decimal is submitted.
    await navigate('/admin/products/create');
    const productPrice='#Input_RetailPriceToman';
    async function enterPrice(selector, text) {
        await evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});e.focus();e.select();return true;})()`);
        await command('Input.insertText',{text});
    }
    async function priceState(selector, name) {
        return evaluate(`(()=>{const e=document.querySelector(${JSON.stringify(selector)});return {shown:e.value,posted:new FormData(e.form).getAll(${JSON.stringify(name)}),valid:e.checkValidity(),type:e.type,mode:e.inputMode,name:e.name};})()`);
    }
    await enterPrice(productPrice,'۹۲۲۳۳۷۲۰۳۶۸۵۴۷۷۵۸۰٫۷');
    assert.deepEqual(await priceState(productPrice,'Input.RetailPriceToman'),{shown:'922,337,203,685,477,580.7',posted:['922337203685477580.7'],valid:true,type:'text',mode:'decimal',name:''},'largest signed 64-bit rial exact');
    await enterPrice(productPrice,'922337203685477580.8');
    assert.equal((await priceState(productPrice,'Input.RetailPriceToman')).valid,false,'overflow rejected exactly');
    await enterPrice(productPrice,'1.23');
    assert.equal((await priceState(productPrice,'Input.RetailPriceToman')).valid,false,'fractional rial rejected');
    await evaluate(`document.querySelector('${productPrice}').select()`);
    await key(productPrice,'Backspace','Backspace',8);
    assert.equal((await priceState(productPrice,'Input.RetailPriceToman')).valid,false,'required still enforced');
    await enterPrice(productPrice,'١٢٣٤٥٦');
    assert.equal((await priceState(productPrice,'Input.RetailPriceToman')).shown,'123,456','Arabic digits normalized');
    await evaluate(`document.querySelector('${productPrice}').setSelectionRange(4,4)`);
    await key(productPrice,'Backspace','Backspace',8);
    assert.equal((await priceState(productPrice,'Input.RetailPriceToman')).shown,'12,456','backspace at separator removes neighboring digit');
    await enterPrice(productPrice,'۱۲۳٬۴۵۶٫۷');
    assert.deepEqual((await priceState(productPrice,'Input.RetailPriceToman')).posted,['123456.7'],'grouped paste posts invariant Toman');
    // Server validation response preserves exact visible price; existing slug is rejected.
    await evaluate(`(()=>{const f=document.querySelector('.admin-form');f.elements['Input.PersianName'].value='CI Price Format Draft';f.elements['Input.Slug'].value='ci-c-test';const c=document.querySelector('#Input_CategoryIds');document.querySelector('#Input_CategoryIds-choice-'+[...c.options].findIndex(x=>!x.disabled)).click();f.requestSubmit();return true;})()`);
    await eventually(()=>evaluate("document.readyState==='complete'&&!!document.querySelector('.validation-summary-errors,.field-validation-error')&&document.querySelector('#Input_RetailPriceToman')?.type==='text'"),'actual duplicate slug response');
    assert.equal((await priceState(productPrice,'Input.RetailPriceToman')).shown,'123,456.7','server error preserves formatted attempted price');
    await evaluate("document.querySelector('.admin-form').elements['Input.Slug'].value='ci-price-format-draft';document.querySelector('.admin-form').requestSubmit()");
    await eventually(()=>evaluate("location.pathname.toLowerCase().startsWith('/admin/media/product/')&&document.readyState==='complete'"),'actual draft create');
    const priceProductId=await evaluate("location.pathname.split('/').filter(Boolean).at(-1)");
    assert.match(priceProductId,/^\d+$/);
    await navigate('/admin/products/variants?scopeId='+priceProductId);
    const originalVariant=await evaluate("document.querySelector('[data-variant-id]').dataset.variantId");
    await navigate('/admin/products/variants?scopeId='+priceProductId+'&editId='+originalVariant);
    assert.equal((await priceState('#Input_RetailToman','Input.RetailToman')).shown,'123,456.7','create value persisted on variant editor');
    await navigate('/admin/products/variants?scopeId='+priceProductId);
    await viewport(390,844);
    await enterPrice('#Input_RetailToman','۲۳۴۵۶۷٫۸');
    assert.deepEqual((await priceState('#Input_RetailToman','Input.RetailToman')).posted,['234567.8'],'variant mobile canonical price');
    await evaluate("document.querySelector('.admin-form').elements['Input.Model'].value='CI Price Format Variant';document.querySelector('.admin-form').requestSubmit()");
    await eventually(()=>evaluate("document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'&&[...document.querySelectorAll('[data-variant-id]')].some(r=>r.textContent.includes('CI Price Format Variant'))"),'actual variant create');
    const formattedVariant=await evaluate("[...document.querySelectorAll('[data-variant-id]')].find(r=>r.textContent.includes('CI Price Format Variant')).dataset.variantId");
    await navigate('/admin/products/variants?scopeId='+priceProductId+'&editId='+formattedVariant);
    assert.equal((await priceState('#Input_RetailToman','Input.RetailToman')).shown,'234,567.8','variant value persisted');
    await click('[data-variant-id="'+formattedVariant+'"] a[href*="/admin/pricing/tiers"]');
    await eventually(()=>evaluate("location.pathname.toLowerCase()==='/admin/pricing/tiers'&&document.querySelector('#Input_PriceToman')?.type==='text'&&document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'"),'actual AJAX tier price enhancement');
    await enterPrice('#Input_PriceToman','۱۰۲۰۳۰٫۴');
    assert.deepEqual((await priceState('#Input_PriceToman','Input.PriceToman')).posted,['102030.4'],'tier price single canonical amount');
    await evaluate("document.querySelector('.admin-form').elements['Input.MinimumQuantity'].value='5';document.querySelector('.admin-form').requestSubmit()");
    await eventually(()=>evaluate(`document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'&&!!document.querySelector('[data-tier-id][data-min="5"]')`),'actual tier created');
    await click('[data-tier-id][data-min="5"] a[href*="editId="]');
    await eventually(()=>evaluate("document.querySelector('#Input_PriceToman')?.value==='102,030.4'&&document.querySelector('[data-product-panel]').getAttribute('aria-busy')==='false'"),'tier value persisted and AJAX reinitialized');
    await screenshot('admin-formatted-price-mobile');
    console.log('PASS: actual create/variant/tier price formatting and persisted decimals, exact range, Arabic/Persian paste, caret deletion, required and server-error retention');

    await viewport(390,844);
    await navigate('/admin/products?q=CI-VIDEO-SKU');await layout('admin-products-mobile',390,true);await checkFilterGrid(true);
    await navigate('/admin/products/edit/'+id);await layout('admin-editor-mobile',390,true);
    assert.ok(await evaluate(`(()=>{
        const cells=[...document.querySelectorAll('[data-product-panel] .admin-editor-grid > .admin-field')];
        const first=cells[0].getBoundingClientRect(),second=cells[1].getBoundingClientRect();
        window.__khatoonEditorShell=document.querySelector('[data-product-workspace]');
        return second.top>first.bottom&&Math.abs(first.width-second.width)<2;
    })()`),'mobile fields stack without overflow');
    await productTab('media','#detail-gallery');await layout('admin-media-tab-mobile',390,true);
    await navigate('/admin/media/product/'+id);await layout('admin-media-mobile',390,true);
    await navigate('/admin/inventory');await layout('admin-inventory-mobile',390,true);
    await navigate('/admin/inventory/warehouses');await layout('admin-warehouse-actions-mobile',390,true);
    for(const width of [1366,390,320]){
        await viewport(width,width<600?844:900);await navigate('/');
        await eventually(()=>evaluate(`(()=>{const b=document.querySelector('.home-brands .brand-grid'),h=document.querySelector('[data-hero-carousel]');return b&&h&&b.dataset.homeMotionVisible==='false'&&h.dataset.homeMotionVisible==='true'&&getComputedStyle(b,'::after').animationPlayState==='paused'&&getComputedStyle(h.querySelector('[data-hero-slide]:not([hidden])')).animationName==='none';})()`),'initial hero static and offscreen brand sweep paused');
        // The narrow prewarm observer prepares nearby logos, but never starts
        // motion before real intersection.
        if(width===1366){
            await evaluate("(()=>{const b=document.querySelector('.home-brands .brand-grid');window.scrollTo({top:window.scrollY+b.getBoundingClientRect().top-innerHeight-150,behavior:'instant'});return true;})()");
            await eventually(()=>evaluate("document.querySelector('.home-brand-tile img')?.dataset.homeImagePrimed==='true'&&getComputedStyle(document.querySelector('.home-brands .brand-grid'),'::after').animationPlayState==='paused'"),'near-viewport logo primes while sweep remains paused');
        }
        await evaluate("document.querySelector('.home-brands .brand-grid').scrollIntoView({block:'center',behavior:'instant'});true");
        await eventually(()=>evaluate(`(()=>{const b=document.querySelector('.home-brands .brand-grid'),h=document.querySelector('[data-hero-carousel]');return b.dataset.homeMotionVisible==='true'&&h.dataset.homeMotionVisible==='false'&&getComputedStyle(b,'::after').animationPlayState==='running';})()`),'brand sweep resumes only while visible');
        if(width===1366){
            const resting=await evaluate("({banner:document.querySelector('[data-home-showcase]').dataset.bannerIndex,category:document.querySelector('[data-category-track]').scrollLeft})");
            // Simulate the visibility event without changing the test runner's active browser tab.
            await evaluate("Object.defineProperty(document,'visibilityState',{configurable:true,get:()=> 'hidden'});document.dispatchEvent(new Event('visibilitychange'));true");
            await eventually(()=>evaluate("getComputedStyle(document.querySelector('.home-brands .brand-grid'),'::after').animationPlayState==='paused'"),'hidden document pauses visible sweep');
            await evaluate("delete document.visibilityState;document.dispatchEvent(new Event('visibilitychange'));true");
            await eventually(()=>evaluate("getComputedStyle(document.querySelector('.home-brands .brand-grid'),'::after').animationPlayState==='running'"),'visible document resumes viewport sweep');
            await delay(6300);
            assert.deepEqual(await evaluate("({banner:document.querySelector('[data-home-showcase]').dataset.bannerIndex,category:document.querySelector('[data-category-track]').scrollLeft})"),resting,'offscreen hero and category autoplay stay idle');
        }
        const brandPanel=await evaluate(`(async()=>{
            const section=document.querySelector('.home-brands'),panel=section?.querySelector('.brand-grid');
            if(!panel)return null;
            section.scrollIntoView({block:'center',behavior:'instant'});
            const cards=[...panel.querySelectorAll('.brand-card')],images=[...panel.querySelectorAll('img')];
            await Promise.all(images.map(async img=>{img.loading='eager';await img.decode()}));
            const rect=e=>e.getBoundingClientRect(),r=rect(panel),title=section.querySelector('h2'),cs=getComputedStyle(panel);
            return {count:cards.length,columns:cs.gridTemplateColumns.split(' ').length,viewport:document.documentElement.clientWidth,scroll:document.documentElement.scrollWidth,
                borderRadius:parseFloat(cs.borderTopLeftRadius),background:cs.backgroundImage,titleColor:getComputedStyle(title).color,titleBefore:getComputedStyle(title,'::before').height,
                cards:cards.map(c=>({w:rect(c).width,t:rect(c).top,l:rect(c).left,r:rect(c).right,divider:getComputedStyle(c).borderInlineStartWidth,
                    tileColor:getComputedStyle(c.querySelector('.home-brand-tile')).backgroundColor,halo:getComputedStyle(c.querySelector('.home-brand-tile')).boxShadow})),
                images:images.map(i=>({src:i.getAttribute('src'),alt:i.alt,w:i.naturalWidth,h:i.naturalHeight,fit:getComputedStyle(i).objectFit})),
                fallback:[...panel.querySelectorAll('.home-brand-name')].map(e=>e.textContent),
                panelInside:r.left>=0&&r.right<=document.documentElement.clientWidth+1,
                placedAfterProducts:section.previousElementSibling?.classList.contains('home-products'),
                shine:{name:getComputedStyle(panel,'::after').animationName,duration:getComputedStyle(panel,'::after').animationDuration,pointer:getComputedStyle(panel,'::after').pointerEvents,gradient:getComputedStyle(panel,'::after').backgroundImage}};
        })()`);
        assert.ok(brandPanel&&brandPanel.count>=4&&brandPanel.columns===(width>640?3:2)&&brandPanel.panelInside&&brandPanel.scroll<=brandPanel.viewport+3&&brandPanel.placedAfterProducts,'real brand panel layout '+JSON.stringify(brandPanel));
        assert.ok(brandPanel.cards.every(c=>Math.abs(c.w-brandPanel.cards[0].w)<2&&c.tileColor==='rgb(248, 239, 217)'&&c.halo.includes('rgba(220, 174, 75'))&&brandPanel.borderRadius>=18&&brandPanel.background.includes('linear-gradient'),'equal ivory tiles and warm static halo');
        assert.equal(brandPanel.cards[0].divider,'0px');assert.equal(brandPanel.cards[1].divider,'1px');
        assert.equal(brandPanel.titleColor,'rgb(255, 255, 255)');assert.equal(brandPanel.titleBefore,'1px');
        assert.ok(brandPanel.images.length>=3&&brandPanel.images.every(i=>i.src.startsWith('/media/')&&i.alt&&i.w>0&&i.h>0&&i.fit==='contain'),'actual DB media, accessible name and contained logos');
        assert.ok(brandPanel.images.some(i=>i.alt==='CI Brand Panel Wide'&&i.w>i.h)&&brandPanel.images.some(i=>i.alt==='CI Brand Panel Tall'&&i.h>i.w),'uploaded wide/tall fixture aspect ratios');
        assert.ok(brandPanel.fallback.includes('CI B Brand Edited'),'real name shown when brand logo absent');
        assert.ok(brandPanel.shine.name==='home-brand-panel-sweep'&&brandPanel.shine.duration==='10s'&&brandPanel.shine.pointer==='none'&&brandPanel.shine.gradient.includes('255, 255, 255'),'single white panel shine animation');
        await screenshot('home-brands-'+width);
        await evaluate("window.scrollTo({top:0,behavior:'instant'});true");
        await eventually(()=>evaluate("getComputedStyle(document.querySelector('.home-brands .brand-grid'),'::after').animationPlayState==='paused'"),'offscreen brand sweep pauses again');
    }
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
    assert.equal(await evaluate("getComputedStyle(document.querySelector('.home-brands .brand-grid'),'::after').animationName"),'none','brand sweep disabled by reduced motion');
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
    await viewport(390,844);
    console.log('PASS: database-backed homepage brand panel, ivory tiles with warm halo, desktop three-column/mobile two-column, white periodic sweep, reduced motion');
    await navigate('/');await layout('store-mobile',390);
    await navigate('/products');await layout('store-catalog-mobile',390);
    async function checkCards(width) {
        // Force lazy thumbnails to load for verification, including the card from the upload test.
        const state=await evaluate(`(async()=>{
            const cards=[...document.querySelectorAll('.product-card')];
            const real=cards.find(c=>c.querySelector('img[src^="/media/"]'));
            const placeholders=cards.filter(c=>c.querySelector('.product-gallery .media svg'));
            if(!real||!placeholders.length)return {error:'expected real uploaded thumbnail and placeholder',count:cards.length};
            const img=real.querySelector('.product-gallery img'),source=img.getAttribute('src');img.loading='eager';await img.decode();
            const rect=e=>e.getBoundingClientRect();
            const placements=()=>cards.map(c=>({row:rect(c).top,frameW:rect(c.querySelector('.product-gallery>.media')).width,frameH:rect(c.querySelector('.product-gallery>.media')).height,height:rect(c).height,title:rect(c.querySelector('.product-card-title')).top-rect(c).top,price:rect(c.querySelector('.product-card-pricing')).top-rect(c).top,cta:rect(c.querySelector('.product-card-details')).top-rect(c).top,priceRight:rect(c.querySelector('.product-card-price-value')).right,ctaLeft:rect(c.querySelector('.product-card-details')).left,cardLeft:rect(c).left,cardRight:rect(c).right,linkWidth:rect(c.querySelector('.product-card-link')).width,linkHeight:rect(c.querySelector('.product-card-link')).height,cardWidth:rect(c).width,shadow:getComputedStyle(c).boxShadow}));
            const initial=placements();const natural=[img.naturalWidth,img.naturalHeight];const fit=getComputedStyle(img).objectFit;const standard=img.classList.contains('product-image--card')&&getComputedStyle(img).filter.includes('drop-shadow');
            const variations=[];
            for(const [w,h] of [[16,12],[720,80],[80,720]]){
                img.src='data:image/svg+xml,'+encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="'+w+'" height="'+h+'"><rect width="100%" height="100%" fill="green"/></svg>');await img.decode();
                variations.push({size:[img.naturalWidth,img.naturalHeight],placement:placements()[cards.indexOf(real)]});
            }
            img.src=source;await img.decode();
            return {initial,natural,fit,standard,variations,index:cards.indexOf(real)};
        })()`);
        assert.ok(!state.error,state.error);assert.ok(state.natural.every(n=>n>0),'uploaded photo decoded');assert.equal(state.fit,'contain');assert.ok(state.standard,'shared card image and natural drop-shadow');
        for(const p of state.initial){assert.ok(Math.abs(p.frameW-p.frameH)<2,'square frame '+JSON.stringify(p));assert.ok(p.priceRight>p.ctaLeft,'RTL price right, CTA left');assert.ok(p.priceRight<=p.cardRight+1&&p.ctaLeft>=p.cardLeft-1,'footer within card');assert.ok(Math.abs(p.linkWidth-p.cardWidth)<1&&Math.abs(p.linkHeight-p.height)<1,'entire card is a link');}
        for(const p of state.initial)for(const other of state.initial.filter(o=>Math.abs(o.row-p.row)<4))for(const property of ['frameW','frameH','height','title','price','cta'])assert.ok(Math.abs(p[property]-other[property])<2,'equal row '+property+' '+JSON.stringify(state.initial));
        const original=state.initial[state.index];
        for(const variation of state.variations)for(const property of ['frameW','frameH','height','title','price','cta'])assert.ok(Math.abs(variation.placement[property]-original[property])<2,'intrinsic image dimensions must not reflow '+property+' '+JSON.stringify(variation));
        console.log('PASS: real uploaded thumbnail, placeholder, tiny/wide/tall images maintain card alignment at '+width+'px');
        await screenshot('product-card-alignment-'+width);
    }
    await checkCards(390);
    await click('a[href="/product/ci-video-product"] .product-card-details');
    await eventually(()=>evaluate("location.pathname==='/product/ci-video-product'&&document.readyState==='complete'"),'card CTA navigates through its single product link');
    await navigate('/product/ci-video-product');await layout('product-detail-mobile',390);
    assert.ok(await evaluate("document.querySelector('[data-gallery-stage] img')?.complete"));
    // Razor may retain empty data-* attributes; target only the actual video button, not photo buttons.
    const film='button[data-gallery-video]:not([data-gallery-video=""])';
    const photo='button[data-gallery-image]:not([data-gallery-image=""])';
    await click(film);
    try{await eventually(()=>evaluate("(()=>{const v=document.querySelector('[data-gallery-stage] video');return v&&v.videoWidth>0&&v.currentTime>0;})()"),'real video starts playing on selection');}
    catch(e){console.error('Video browser diagnostics',await evaluate(`(()=>{const v=document.querySelector('[data-gallery-stage] video');return {gallery:document.querySelector('[data-product-gallery]')?.dataset.productGallery,button:document.querySelector(${JSON.stringify(film)})?.dataset.galleryVideo,stage:document.querySelector('[data-gallery-stage]')?.innerHTML,video:v&&{src:v.currentSrc,ready:v.readyState,network:v.networkState,paused:v.paused,time:v.currentTime,error:v.error?.message,code:v.error?.code,codec:v.canPlayType('video/mp4')}};})()`));throw e;}
    assert.equal(await evaluate(`document.querySelector(${JSON.stringify(film)}).getAttribute('aria-pressed')`),'true');
    await screenshot('video-playing-mobile');
    await click(photo);
    await eventually(()=>evaluate("!!document.querySelector('[data-gallery-stage] img')&&!document.querySelector('[data-gallery-stage] video')"),'touch switches back to image');
    assert.equal(await evaluate(`document.querySelector(${JSON.stringify(photo)}).getAttribute('aria-pressed')`),'true');
    await viewport(320,720);await navigate('/products');await checkCards(320);await navigate('/product/ci-video-product');await layout('product-detail-narrow-mobile',320);
    // Dark homepage acceptance: exact catalogue URLs, 5 requested viewports, real geometry and full-page evidence.
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
    for(const width of [1920,1440,1024,768,390]){
        await viewport(width,width<600?844:1000);
        await navigate('/');
        const state=await evaluate(`(async()=>{
            const root=document.documentElement;
            const cards=[...document.querySelectorAll('.home-product-card')];
            const box=e=>e.getBoundingClientRect();
            const images=[...document.querySelectorAll('.home-product-card img,.home-featured-card img,.home-category-track img,.home-showcase-image.is-current')];
            for(const image of images){image.loading='eager';await image.decode();}
            return {overflow:root.scrollWidth-root.clientWidth, count:cards.length,
                hero:box(document.querySelector('.home-hero')).width,viewport:root.clientWidth,
                columns:getComputedStyle(document.querySelector('.home-products .product-card-grid')).gridTemplateColumns.split(' ').length,
                cards:cards.map(c=>({height:box(c).height,width:box(c).width, top:box(c).top,
                    imageW:box(c.querySelector('.media')).width,imageH:box(c.querySelector('.media')).height,
                    title:box(c.querySelector('.product-card-title')).top-box(c).top,
                    price:box(c.querySelector('.product-card-pricing')).top-box(c).top,
                    fit:c.querySelector('img')?getComputedStyle(c.querySelector('img')).objectFit:'contain'})),
                categoryColumns:Math.round((document.querySelector('[data-category-track]').clientWidth+parseFloat(getComputedStyle(document.querySelector('[data-category-track]')).columnGap))/(box(document.querySelector('[data-category-track] .category')).width+parseFloat(getComputedStyle(document.querySelector('[data-category-track]')).columnGap))),
                visibleSlides:document.querySelectorAll('[data-hero-slide]:not([hidden])').length,
                headerCart:!!document.querySelector('header [data-cart-count]'),
                body:document.body.classList.contains('home-glass')};
        })()`);
        assert.ok(state.body&&state.headerCart&&state.count>=2&&state.visibleSlides===1,JSON.stringify(state));
        assert.ok(state.overflow<=3&&Math.abs(state.hero-state.viewport)<3,'home full-width and no overflow '+JSON.stringify(state));
        assert.equal(state.columns,width>850?3:2);assert.equal(state.categoryColumns,width>700?4:2);
        for(const c of state.cards){
            assert.ok(Math.abs(c.imageW-c.imageH)<2&&c.fit==='contain','square photo');
            for(const other of state.cards.filter(o=>Math.abs(o.top-c.top)<4)){
                for(const key of ['height','width','title','price'])assert.ok(Math.abs(c[key]-other[key])<2,'equal row '+key+' '+JSON.stringify(state));
            }
        }
        const metrics=await command('Page.getLayoutMetrics');
        const full=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,fromSurface:true,clip:{x:0,y:0,width:metrics.cssContentSize.width,height:metrics.cssContentSize.height,scale:1}});
        await writeFile(join(screenshots,'home-glass-full-'+width+'.png'),Buffer.from(full.data,'base64'));
        console.log('PASS: dark homepage '+width+'px');
    }
    await viewport(1440,900);await navigate('/');
    await click('[data-hero-dot="1"]');
    await eventually(()=>evaluate("document.querySelector('[data-hero-dot=\"1\"]').getAttribute('aria-current')==='true'"),'decoded scene selection');
    assert.equal(await evaluate("document.querySelectorAll('[data-hero-slide]:not([hidden])').length"),1);
    assert.ok(await evaluate("document.querySelector('[data-home-showcase]').dataset.bannerIndex==='1'&&document.querySelector('.home-showcase-image.is-current').src.includes('continuous-equipment.webp')&&!document.querySelector('.home-showcase-image.is-incoming')"),'reduced-motion shared backdrop follows actual banner selection');
    await click('[data-category-next]');
    await eventually(()=>evaluate("Math.abs(document.querySelector('[data-category-track]').scrollLeft)>5"),'category carousel next');
    await click('[data-category-prev]');
    await eventually(()=>evaluate("Math.abs(document.querySelector('[data-category-track]').scrollLeft)<5"),'category carousel previous');
    await evaluate("document.querySelector('[data-hero-slide]:not([hidden]) input[type=search]').value='سرنگ';true");
    await click('[data-hero-slide]:not([hidden]) button[type=submit]');
    await eventually(()=>evaluate("location.pathname==='/products'&&location.search.includes('q=')&&document.readyState==='complete'"),'actual homepage search');
    assert.ok(await evaluate("document.body.classList.contains('catalog-glass')&&!!document.querySelector('.catalog-search')&&!document.querySelector('[data-home-showcase]')"),'search uses shared glass catalog, not homepage');
    await navigate('/');
    const destination=await evaluate("document.querySelector('.home-product-card .product-card-link').getAttribute('href')");
    await click('.home-product-card .home-product-bag');
    await eventually(()=>evaluate("location.pathname==="+JSON.stringify(destination)+"&&document.readyState==='complete'"),'card leads to real product selection');
    await command('Emulation.setEmulatedMedia',{features:[]});
    console.log('PASS: home hero controls, category navigation, real search, product destination, scoped design');
    // A persisted variant created using the real admin inventory/tier forms in
    // 006-D. The group is a separate responsive section, not a hardcoded tile.
    const discoveryProduct=await(await fetch(base+'/api/catalog/ci-d-product')).json();
    const discoveryVariant=discoveryProduct.variants[0];
    const discoveryLink='[data-tier-products] [data-tier-price-card=true] a[href="/product/ci-d-product?variantId='+discoveryVariant.id+'"]';
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
    for(const width of [1440,390,320]){
        await viewport(width,width<600?844:900);await navigate('/');
        const state=await evaluate(`(()=>{
            const group=document.querySelector('[data-tier-products]'),card=document.querySelector(${JSON.stringify(discoveryLink)})?.closest('.product-card');
            if(!group||!card)return null;
            const r=group.getBoundingClientRect(),badge=card.querySelector('.tier-price-badge'),a=card.querySelector('a'),root=document.documentElement;
            return {count:group.querySelectorAll('[data-tier-price-card=true]').length,label:badge.textContent.trim(),
                text:document.getElementById(group.getAttribute('aria-describedby'))?.textContent.trim(),cols:getComputedStyle(group.querySelector('.product-card-grid')).gridTemplateColumns.split(' ').length,
                cardVisible:badge.getBoundingClientRect().width>0,inside:r.left>=-1&&r.right<=root.clientWidth+1,overflow:root.scrollWidth-root.clientWidth,
                rtl:getComputedStyle(group).direction,unitLabel:!!card.querySelector('.tier-price-unit-label'),link:a.getAttribute('href'),
                wrong:!!group.querySelector('a[href^="/product/ci-c-test?"]')};
        })()`);
        assert.ok(state&&state.count>=1&&state.count<=6&&state.label==='قیمت پلکانی'&&state.text?.includes('قیمت هر واحد کمتر است')&&state.cols===(width>850?3:2)&&state.cardVisible&&state.inside&&state.overflow<=3&&state.rtl==='rtl'&&state.unitLabel&&!state.wrong,JSON.stringify(state));
        await evaluate("document.querySelector('[data-tier-products]').scrollIntoView({block:'center',behavior:'instant'});true");
        await screenshot('tier-discovery-'+width);
        if(width>850)await key(discoveryLink,'Enter','Enter',13);else await click(discoveryLink);
        await eventually(()=>evaluate("location.pathname==='/product/ci-d-product'&&document.readyState==='complete'&&document.querySelector('[data-detail-live-quote]')?.dataset.detailVariantId==='"+discoveryVariant.id+"'"),'opens qualifying variant');
        assert.equal(await evaluate("document.querySelector('[data-detail-tier-intro] .tier-price-badge').textContent.trim()"),'قیمت پلکانی');
        assert.equal(await evaluate("document.querySelector('[data-quote-unit-irr]').dataset.quoteUnitIrr"),'1000','card links to correct original unit');
        await evaluate("(()=>{const q=document.querySelector('#quantity');q.value='5';q.dispatchEvent(new Event('input',{bubbles:true}));return true;})()");
        await eventually(()=>evaluate("document.querySelector('[data-detail-live-quote]').dataset.detailQuantity==='5'&&!document.querySelector('#add-to-cart').disabled"),'quote refresh at derived tail');
        assert.equal(await evaluate("document.querySelector('[data-quote-unit-irr]').dataset.quoteUnitIrr"),'900');
        assert.equal(await evaluate("document.querySelector('[data-quote-total-irr]').dataset.quoteTotalIrr"),'4500');
        assert.equal(await evaluate("!!document.querySelector('[data-detail-tier-intro]')"),true,'server-rendered explanation persists through quote refresh');
        await screenshot('tier-detail-'+width);
    }
    await command('Emulation.setEmulatedMedia',{features:[]});
    console.log('PASS: real responsive tier discovery, keyboard/touch variant links, live derived-tail quote and accessible explanation');
    await viewport(1366,900);await navigate('/');await layout('store-desktop',1366);
    await navigate('/products');await checkCards(1366);
    // Real glass card hover: 275ms lift/zoom, contour shadow, no sibling movement, reset on exit.
    const hoverSetup=await evaluate(`(()=>{
        const real=[...document.querySelectorAll('.product-card')].find(c=>c.querySelector('img[src^="/media/"]')),sibling=[...document.querySelectorAll('.product-card')].find(c=>c!==real);
        real.scrollIntoView({block:'center'});window.__hoverCard=real;window.__hoverSibling=sibling;
        return true;
    })()`);assert.equal(hoverSetup,true);
    await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:1,y:1});await delay(350);
    const hoverState=()=>evaluate(`(()=>{
        const c=window.__hoverCard,other=window.__hoverSibling,img=c.querySelector('.product-gallery img'),r=c.getBoundingClientRect(),s=other.getBoundingClientRect();
        const style=getComputedStyle(c),imageStyle=getComputedStyle(img),matrix=x=>x==='none'?new DOMMatrix():new DOMMatrix(x);
        return {x:r.x+r.width/2,y:r.y+r.width/2,top:r.top,siblingTop:s.top,siblingLeft:s.left,hover:c.matches(':hover'),hit:document.elementFromPoint(r.x+r.width/2,r.y+r.width/2)?.closest('.product-card')===c,media:[matchMedia('(hover:hover)').matches,matchMedia('(pointer:coarse)').matches,matchMedia('(pointer:fine)').matches],shadow:getComputedStyle(c,'::before').filter,lift:matrix(style.transform).m42,scale:matrix(imageStyle.transform).m11,duration:style.transitionDuration,imageDuration:imageStyle.transitionDuration};
    })()`);
    const normal=await hoverState();assert.match(normal.shadow,/drop-shadow/);assert.equal(normal.lift,0);assert.equal(normal.scale,1);assert.ok(normal.duration.split(',').every(t=>t.trim()==='0.275s'));assert.equal(normal.imageDuration,'0.275s');
    await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:normal.x,y:normal.y});await delay(350);
    const hovered=await hoverState();assert.ok(Math.abs(hovered.lift+5)<.2&&Math.abs(hovered.top-normal.top+5)<.3,'card lifts five pixels '+JSON.stringify({normal,hovered}));assert.ok(hovered.scale>1&&hovered.scale<=1.071,'subtle photo zoom');assert.notEqual(hovered.shadow,normal.shadow);assert.ok(Math.abs(hovered.siblingTop-normal.siblingTop)<.2&&Math.abs(hovered.siblingLeft-normal.siblingLeft)<.2,'neighbor does not move');
    await screenshot('product-card-hover-desktop');
    await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:1,y:1});await delay(350);
    const reset=await hoverState();assert.equal(reset.shadow,normal.shadow);assert.equal(reset.lift,0);assert.equal(reset.scale,1);
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
    await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:reset.x,y:reset.y});await delay(150);const reduced=await hoverState();assert.equal(reduced.lift,0);assert.equal(reduced.scale,1);
    await command('Emulation.setEmulatedMedia',{features:[]});await command('Input.dispatchMouseEvent',{type:'mouseMoved',x:1,y:1});await delay(350);
    console.log('PASS: glass product card hover, 275ms lift/zoom, shadow, no neighbor reflow, reduced motion and reset');
    await navigate('/product/ci-video-product');await layout('product-detail-desktop',1366);
    await click(film);
    await eventually(()=>evaluate("!!document.querySelector('[data-gallery-stage] video')"),'desktop selects film');
    await key(photo,' ','Space',32);
    try{await eventually(()=>evaluate("!!document.querySelector('[data-gallery-stage] img')&&!document.querySelector('[data-gallery-stage] video')"),'keyboard switches back to image');}
    catch(e){console.error('Keyboard diagnostics',await evaluate("({active:document.activeElement?.outerHTML,stage:document.querySelector('[data-gallery-stage]')?.innerHTML})"));throw e;}
    assert.equal(await evaluate(`document.querySelector(${JSON.stringify(photo)}).getAttribute('aria-pressed')`),'true');
    // Verify central confirmation both cancels and can be accepted with the real browser.
    // Detail glass: actual media fixture, two panels, scoped shared theme, real tabs and variants.
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
    for(const width of [1920,1440,1024,768,390]){
        await viewport(width,width<600?844:1000);await navigate('/product/ci-video-product');
        const state=await evaluate(`(async()=>{
            const root=document.documentElement,r=e=>e.getBoundingClientRect();
            const gallery=document.querySelector('.detail-gallery-panel'),purchase=document.querySelector('.detail-purchase-panel'),stage=gallery.querySelector('[data-gallery-stage]');
            const img=stage.querySelector('img');await img.decode();
            const gr=r(gallery),pr=r(purchase),sr=r(stage);
            const buttons=[...document.querySelectorAll('[data-detail-tab]')].map(b=>r(b).width);
            return {overflow:root.scrollWidth-root.clientWidth,glass:document.body.classList.contains('product-detail-glass'),header:!!document.querySelector('.home-header [data-cart-count]'),headerBlur:getComputedStyle(document.querySelector('.home-header')).backdropFilter,cover:Number.parseFloat(getComputedStyle(document.querySelector('main'),'::before').top),headerHeight:r(document.querySelector('.home-header')).height,
                gallery:{left:gr.left,top:gr.top,width:gr.width,height:gr.height,bottom:gr.bottom},purchase:{left:pr.left,top:pr.top,width:pr.width,height:pr.height},
                square:[sr.width,sr.height],fit:getComputedStyle(img).objectFit,standard:img.classList.contains('product-image--detail')&&getComputedStyle(img).filter.includes('drop-shadow'),buttons,tabCount:document.querySelectorAll('[data-detail-tab][aria-selected="true"]').length,
                visiblePanels:document.querySelectorAll('[data-detail-panel]:not([hidden])').length,related:[...document.querySelectorAll('.detail-related .product-card-link')].map(a=>a.getAttribute('href'))};
        })()`);
        assert.ok(state.glass&&state.header&&state.overflow<=3&&state.headerBlur.includes('blur(20px)')&&Math.abs(state.cover+state.headerHeight)<2,'detail glass scoped/no overflow and continuous header '+JSON.stringify(state));
        assert.ok(Math.abs(state.square[0]-state.square[1])<2&&state.fit==='contain'&&state.standard,'fixed square gallery with shared reflection-free shadow');
        assert.equal(state.tabCount,1);assert.equal(state.visiblePanels,1);
        assert.ok(state.buttons.every(n=>Math.abs(n-state.buttons[0])<2),'equal tabs');
        if(width>740){assert.ok(state.gallery.left<state.purchase.left&&Math.abs(state.gallery.top-state.purchase.top)<2&&Math.abs(state.gallery.height-state.purchase.height)<2,'equal gallery/purchase panels');}
        else {assert.ok(state.gallery.bottom<=state.purchase.top&&Math.abs(state.gallery.width-state.purchase.width)<2,'mobile gallery above purchase');}
        assert.ok(state.related.length<=3&&!state.related.includes('/product/ci-video-product'));
        const metrics=await command('Page.getLayoutMetrics');
        const full=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,fromSurface:true,clip:{x:0,y:0,width:metrics.cssContentSize.width,height:metrics.cssContentSize.height,scale:1}});
        await writeFile(join(screenshots,'detail-glass-full-'+width+'.png'),Buffer.from(full.data,'base64'));
        console.log('PASS: detail glass '+width+'px');
    }
    await click('[data-detail-tab="reviews"]');
    assert.equal(await evaluate("document.querySelector('#product-reviews').hidden"),false);
    assert.equal(await evaluate("document.querySelector('#product-intro').hidden"),true);
    await key('[data-detail-tab="reviews"]','ArrowRight','ArrowRight',39);
    assert.equal(await evaluate("document.querySelector('#product-specifications').hidden"),false);
    await navigate('/product/ci-c-test');
    const changedVariant=await evaluate("document.querySelector('[data-detail-variant]:not([aria-pressed=true])').dataset.detailVariant");
    const presentVariant=await evaluate("document.querySelector('[data-detail-variant][aria-pressed=true]').dataset.detailVariant");
    await evaluate("document.querySelector('#quantity').value='0';true");
    await click('[data-detail-variant="'+changedVariant+'"]');
    assert.equal(await evaluate("document.querySelector('#variantId').value"),presentVariant,'invalid quantity cannot silently change submitted SKU');
    await evaluate("document.querySelector('#quantity').value='1';true");
    await click('[data-detail-variant="'+changedVariant+'"]');
    await eventually(()=>evaluate("new URLSearchParams(location.search).get('variantId')==="+JSON.stringify(changedVariant)+"&&document.readyState==='complete'"),'actual variant quote updates');
    assert.equal(await evaluate("document.querySelector('[data-detail-variant][aria-pressed=true]').dataset.detailVariant"),changedVariant);
    const qres=await fetch(base+'/api/catalog/ci-c-test/quote?variantId='+changedVariant+'&quantity=1');assert.equal(qres.status,200);const qexpected=await qres.json();
    assert.equal(await evaluate("Number(document.querySelector('[data-quote-unit-irr]').dataset.quoteUnitIrr)"),qexpected.unitIrr);
    await navigate('/product/injector-5');
    await evaluate("window.__quoteDocument=document.querySelector('.detail-purchase-panel');window.__quoteOrigin=performance.timeOrigin;true");
    await command('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
    const oldTotal=await evaluate("(()=>{const e=document.querySelector('.detail-total-value');return [e.offsetWidth,e.offsetHeight];})()");
    heldDocument=null;holdDocument=true;
    await command('Fetch.enable',{patterns:[{urlPattern:base+'/product/injector-5*quoteFragment=1*',requestStage:'Request'}]});
    try{
        await click('[data-detail-step="1"]');
        await eventually(()=>heldDocument,'real quote request held');
        const busy=await eventually(()=>evaluate(`(()=>{const q=document.querySelector('[data-detail-live-quote]'),s=q.querySelector('.detail-quote-spinner'),a=q.querySelector('.detail-total-value'),style=getComputedStyle(s);return q.getAttribute('aria-busy')==='true'&&Number(style.opacity)>.9?{spin:style.animationName,size:[a.offsetWidth,a.offsetHeight],disabled:document.querySelector('#add-to-cart').disabled,overlay:getComputedStyle(q.querySelector('.detail-price'),'::after').content}:null;})()`),'small quote spinner visible');
        assert.equal(busy.spin,'detail-quote-spin');assert.deepEqual(busy.size,oldTotal);assert.ok(busy.disabled);assert.equal(busy.overlay,'none');
        await screenshot('detail-quote-spinner');
    }finally{
        holdDocument=false;if(heldDocument)await command('Fetch.continueRequest',{requestId:heldDocument});await command('Fetch.disable');heldDocument=null;
    }
    await eventually(()=>evaluate("new URLSearchParams(location.search).get('quantity')==='2'&&document.querySelector('[data-detail-live-quote]').dataset.detailQuantity==='2'&&!document.querySelector('#add-to-cart').disabled"),'quantity step recalculates without navigation');
    assert.equal(await evaluate("window.__quoteDocument===document.querySelector('.detail-purchase-panel')&&window.__quoteOrigin===performance.timeOrigin"),true,'same DOM and navigation epoch');
    assert.equal(await evaluate("Number(document.querySelector('[data-quote-total-irr]').dataset.quoteTotalIrr)"),2*Number(await evaluate("document.querySelector('[data-quote-unit-irr]').dataset.quoteUnitIrr")));
    await eventually(()=>evaluate("Number(getComputedStyle(document.querySelector('.detail-quote-spinner')).opacity)<.02&&Number(getComputedStyle(document.querySelector('.detail-total-amount')).opacity)>.98"),'spinner fades and real total appears');
    await screenshot('detail-quote-amount');console.log('PASS: real delayed quote, small rotating ring, stable reserved price area, no overlay, fade into actual total');
    // Click rapidly and type a later quantity: the latest server fragment wins, no hidden stale-price add.
    await evaluate("(()=>{const q=document.querySelector('#quantity');q.value='3';q.dispatchEvent(new Event('input',{bubbles:true}));q.value='4';q.dispatchEvent(new Event('input',{bubbles:true}));return true;})()");
    await eventually(()=>evaluate("document.querySelector('[data-detail-live-quote]').dataset.detailQuantity==='4'&&!document.querySelector('#add-to-cart').disabled"),'latest typed quantity quote');
    assert.equal(await evaluate("window.__quoteDocument===document.querySelector('.detail-purchase-panel')&&window.__quoteOrigin===performance.timeOrigin"),true);
    assert.equal(await evaluate("Number(document.querySelector('[data-quote-total-irr]').dataset.quoteTotalIrr)"),4*Number(await evaluate("document.querySelector('[data-quote-unit-irr]').dataset.quoteUnitIrr")));
    const realTier=(await(await fetch(base+'/api/catalog/ci-c-test')).json()).variants.find(v=>v.sku==='CI-C-NEW');
    await navigate('/product/ci-c-test?variantId='+realTier.id+'&quantity=1');
    await evaluate("window.__quoteDocument=document.querySelector('.detail-purchase-panel');const q=document.querySelector('#quantity');q.value='5';q.dispatchEvent(new Event('input',{bubbles:true}));true");
    await eventually(()=>evaluate("document.querySelector('[data-detail-live-quote]').dataset.detailQuantity==='5'"),'real tier updates without reload');
    assert.equal(await evaluate("window.__quoteDocument===document.querySelector('.detail-purchase-panel')&&document.querySelector('#add-to-cart').disabled"),true,'unavailable variant remains disabled');
    assert.equal(await evaluate("document.querySelector('[data-quote-total-irr]').dataset.quoteTotalIrr"),'4000');
    console.log('PASS: live detail quantity, in-place exact server fragment, latest request, real tier and stock guard');
    await command('Emulation.setEmulatedMedia',{features:[]});
    console.log('PASS: product details tabs, keyboard, real variant/quantity quote and responsive panels');
    await navigate('/admin/products?q=CI-VIDEO-SKU');
    const archive=await evaluate(`(()=>{const form=[...document.querySelectorAll('tr[data-product-id] form')].find(f=>f.querySelector('[name=action][value=archive]'));if(!form)return false;form.querySelector('button').id='archive-test-button';return true;})()`);assert.equal(archive,true);
    await click('#archive-test-button');await eventually(()=>evaluate("document.getElementById('admin-confirmation').open"),'confirmation opens');
    await screenshot('archive-confirmation-desktop');await click('#admin-confirmation button[value="cancel"]');
    await eventually(()=>evaluate("!document.getElementById('admin-confirmation').open&&document.activeElement?.id==='archive-test-button'"),'confirmation cancel restores focus');
    assert.equal(await evaluate("document.querySelector('tr[data-product-id]').dataset.status"),'published');
    await click('#archive-test-button');await eventually(()=>evaluate("document.getElementById('admin-confirmation').open"),'confirmation reopens');await click('#admin-confirmation button[value="confirm"]');
    await eventually(()=>evaluate("document.querySelector('tr[data-product-id]')?.dataset.status==='archived'"),'confirmed archive');
    assert.equal((await fetch(base+'/product/ci-video-product')).status,404);
    console.log('PASS: 006-F real Chrome desktop/mobile RTL, responsive forms/tables, actual video playback, keyboard selection, confirmation cancel/accept');
    // 008-A: actual browser guest add, responsive cart and quantity controls before OTP.
    await viewport(390,844);await navigate('/product/injector-5');
    await click('[data-detail-step="1"]');
    await eventually(()=>evaluate("document.querySelector('[data-detail-live-quote]').dataset.detailQuantity==='2'&&!document.querySelector('#add-to-cart').disabled"),'current quote before cart add');
    await click('#add-to-cart');
    await eventually(()=>evaluate("location.pathname.toLowerCase()==='/cart'&&document.readyState==='complete'"),'add selected variant to cart');
    for(const width of [320,390,1366]){
        await viewport(width,width<600?844:900);await navigate('/cart');await layout('cart-price-summary-'+width,width);
        assert.ok(await evaluate("(()=>{const s=document.querySelector('.cart-price-summary'),row=document.querySelector('.cart-line');return s?.dataset.cartPricingValid==='true'&&Number(s.dataset.cartFinalIrr)===Number(row.dataset.cartUnitIrr)*Number(row.dataset.cartQuantity);})()"),'real cart summary equals visible line');
    }
    await viewport(390,844);

    await layout('cart-guest-mobile',390);
    assert.ok(await evaluate("(()=>{const b=[...document.querySelectorAll('.cart-quantity-control button')].map(e=>e.getBoundingClientRect());return b.length===2&&Math.abs(b[0].width-b[1].width)<1&&Math.abs(b[0].top-b[1].top)<1&&!!document.querySelector('.cart-update')&&!!document.querySelector('.cart-remove-icon');})()"),'symmetric cart stepper with native update/remove');
    assert.equal(await evaluate("document.querySelector('[data-cart-count]').dataset.cartCount"),'2');
    const increase='.cart-quantity-row button[formaction*="Increase"]';await click(increase);
    await eventually(()=>evaluate("document.querySelector('[data-cart-quantity]')?.dataset.cartQuantity==='3'"),'cart increase');
    await viewport(320,720);await navigate('/cart');await layout('cart-narrow-mobile',320);
    await viewport(1366,900);await navigate('/cart');await layout('cart-desktop',1366);
    console.log('PASS: 008-A actual browser add, increase, header count and RTL cart mobile/desktop');
    if(process.env.CustomerAuth__Provider==='Development'){
        await viewport(390,844);
        await navigate('/customer/login');await layout('customer-login-mobile',390);
        async function authAlignment(){
            assert.ok(await evaluate(`(()=>{
                const f=document.querySelector('.auth-card form'),i=f.querySelector('input:not([type=hidden]):not([type=checkbox])'),b=f.querySelector('button'),r=f.getBoundingClientRect(),ir=i.getBoundingClientRect(),br=b.getBoundingClientRect();
                const summary=f.querySelector('.validation-summary-valid');
                return Math.abs(ir.width-r.width)<3&&Math.abs(br.width-r.width)<3&&Math.abs(ir.left-br.left)<2&&(!summary||getComputedStyle(summary).display==='none');
            })()`),'auth controls stretch evenly and empty validation is hidden');
        }
        await authAlignment();
        let desktopLoginHeight;
        async function authGlassCapture(step,width){
            await viewport(width,width<600?844:1000);
            await layout('customer-auth-'+step+'-'+width,width);
            await authAlignment();
            const state=await evaluate(`(async()=>{
                const r=e=>e.getBoundingClientRect(),panel=document.querySelector('.customer-login-panel'),welcome=document.querySelector('.customer-auth-welcome'),img=document.querySelector('.customer-auth-background');
                await img.decode();const pr=r(panel),wr=r(welcome);
                return {glass:document.body.classList.contains('customer-auth-glass'),header:!!document.querySelector('.home-header [data-cart-count]'),footer:!!document.querySelector('.home-footer'),
                    image:img.naturalWidth,step:panel.dataset.authStep,panel:{left:pr.left,right:pr.right,width:pr.width,height:pr.height},welcome:{left:wr.left,right:wr.right,display:getComputedStyle(welcome).display},
                    viewport:document.documentElement.clientWidth,robots:document.querySelector('meta[name=robots]').content};
            })()`);
            assert.ok(state.glass&&state.header&&state.footer&&state.image>=1200&&state.step===step&&state.robots.includes('noindex'),'actual shared glass auth shell '+JSON.stringify(state));
            if(width>900){
                assert.ok(state.welcome.display!=='none'&&state.welcome.right<=state.panel.left,'welcome left, panel right');
                if(step==='login')desktopLoginHeight=state.panel.height;
                else assert.ok(Math.abs(state.panel.height-desktopLoginHeight)<24,'consistent desktop auth panels '+JSON.stringify({login:desktopLoginHeight,verify:state.panel.height}));
            }
            else assert.ok(state.welcome.display==='none'&&Math.abs(state.panel.left-(state.viewport-state.panel.right))<4,'centered mobile panel');
            const metrics=await command('Page.getLayoutMetrics');
            const full=await command('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,fromSurface:true,clip:{x:0,y:0,width:metrics.cssContentSize.width,height:metrics.cssContentSize.height,scale:1}});
            await writeFile(join(screenshots,'customer-auth-'+step+'-full-'+width+'.png'),Buffer.from(full.data,'base64'));
        }
        await authGlassCapture('login',1440);await authGlassCapture('login',390);
        assert.equal(await evaluate("document.querySelector('[name=Phone]').inputMode"),'tel');
        await evaluate("document.querySelector('[name=Phone]').value='09120000004';true");
        await click('form button[type="submit"]');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/verify'&&document.readyState==='complete'"),'OTP verification page');
        await evaluate('document.fonts.ready.then(()=>true)');
        await layout('customer-verify-mobile',390);await authAlignment();
        const seconds=await evaluate("Number(document.querySelector('[data-auth-resend-seconds]').dataset.authResendSeconds)");
        assert.ok(seconds>0&&seconds<=60,'timer derived from actual OTP resend state');
        const timerText=await evaluate("document.querySelector('[data-auth-countdown]').textContent");
        await eventually(()=>evaluate("document.querySelector('[data-auth-countdown]').textContent!=="+JSON.stringify(timerText)),'actual countdown ticks');
        assert.equal(await evaluate("document.querySelector('[data-auth-resend-link]').hidden"),true,'resend route unavailable during cooldown');
        assert.equal(await evaluate("document.querySelector('[name=Code]').inputMode"),'numeric');
        assert.equal(await evaluate("document.querySelector('[name=Code]').maxLength"),6);
        await authGlassCapture('verify',1440);await authGlassCapture('verify',390);
        console.log('PASS: customer auth glass desktop/mobile, real masked OTP challenge and countdown, fixed shared layout');

        const testOtp=(await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8')).split(/\r?\n/).filter(x=>x.startsWith('+989120000004 ')).at(-1)?.split(' ')[1];
        assert.match(testOtp??'',/^\d{6}$/,'dev provider code for synthetic fixture');
        const wrongOtp=String((Number(testOtp[0])+1)%10)+testOtp.slice(1);
        const typeOtp=code=>evaluate(`(()=>{
            const i=document.querySelector('[name=Code]'),f=i.form,b=f.querySelector('button[type=submit]');
            i.value=${JSON.stringify(code)};i.dispatchEvent(new Event('input',{bubbles:true}));
            const pending=f.getAttribute('aria-busy')==='true';
            return {pending,disabled:b.disabled,readOnly:i.readOnly,duplicateBlocked:pending&&!f.dispatchEvent(new Event('submit',{bubbles:true,cancelable:true}))};
        })()`);
        assert.deepEqual(await typeOtp(wrongOtp.slice(0,5)),{pending:false,disabled:false,readOnly:false,duplicateBlocked:false},'five OTP digits do not submit');
        assert.deepEqual(await typeOtp(wrongOtp),{pending:true,disabled:true,readOnly:true,duplicateBlocked:true},'six digits automatically submit once with loading');
        await eventually(()=>evaluate("document.readyState==='complete'&&document.querySelector('.admin-validation-summary')?.textContent.includes('کد نامعتبر')&&document.querySelector('[name=Code]')?.value===''") ,'invalid OTP response allows a fresh entry');
        assert.deepEqual(await typeOtp(testOtp.replace(/[0-9]/g,x=>String.fromCharCode(0x6f0+Number(x)))),{pending:true,disabled:true,readOnly:true,duplicateBlocked:true},'Persian six-digit input submits the same native verification POST');
        await eventually(()=>evaluate("location.pathname.toLowerCase()==='/customer/display-name'&&document.readyState==='complete'"),'verified OTP opens one-time name choice');
        await evaluate('document.fonts.ready.then(()=>true)');
        await layout('customer-display-name-skip-mobile',390);
        await click('.display-name-skip-form button[type="submit"]');
        await eventually(()=>evaluate("location.pathname==='/'&&document.readyState==='complete'"),'storefront home after verified OTP and optional skip');
        await evaluate('document.fonts.ready.then(()=>true)');
        await layout('customer-home-after-login-mobile',390);
        assert.equal(await evaluate("document.querySelector('[data-cart-count]').dataset.cartCount"),'3','guest browser cart preserved after OTP');
        for(const width of [390,1366]){
            await viewport(width,width<600?844:900);await navigate('/');
            assert.ok(await evaluate("!!document.querySelector('[data-store-dropdown=account]')&&!document.querySelector('.store-account-guest')&&!document.querySelector('[data-store-dropdown=account]').open"),'authenticated disclosure replaces guest link');
            const trigger='[data-store-dropdown=account] summary';
            const arrowClosed=await evaluate("(()=>{const e=document.querySelector('[data-store-dropdown=account] .glass-dropdown-chevron');return {path:e.querySelector('path').getAttribute('d'),matrix:new DOMMatrixReadOnly(getComputedStyle(e).transform).m11};})()");
            assert.equal(arrowClosed.path,'M5 14l7-7 7 7');assert.ok(arrowClosed.matrix>.99,'profile closed chevron points up');

            if(width===390)await click(trigger);else await key(trigger,'Enter','Enter',13);
            await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=account]').open"),'actual native disclosure opens');
            await delay(280);
            const menu=await evaluate(`(()=>{const m=document.querySelector('.store-account-dropdown'),r=m.getBoundingClientRect();return {path:location.pathname,blur:getComputedStyle(m).backdropFilter,inside:r.left>=0&&r.right<=document.documentElement.clientWidth+1&&r.top>=0&&r.bottom<=innerHeight+1,links:[...m.querySelectorAll('a')].map(a=>a.getAttribute('href')),post:m.querySelector('form').method,token:!!m.querySelector('[name=__RequestVerificationToken]')};})()`);
            assert.equal(menu.path,'/');assert.ok(menu.blur.includes('blur(20px)')&&menu.inside&&menu.token&&menu.post==='post',JSON.stringify(menu));
            assert.deepEqual(menu.links,['/customer/orders','/customer/addresses','/customer/reviews','/customer']);
            const accountStyle=await evaluate("(()=>{const p=document.querySelector('[data-store-dropdown=account] .glass-dropdown-panel'),a=p.querySelector('a.glass-dropdown-item'),ps=getComputedStyle(p),as=getComputedStyle(a);return {panel:[ps.borderRadius,ps.borderColor,ps.backgroundImage,ps.boxShadow,ps.backdropFilter,ps.padding,ps.width,ps.scrollbarWidth],row:[as.minHeight,as.gap,as.borderRadius,as.fontSize,as.fontWeight,as.padding],arrow:new DOMMatrixReadOnly(getComputedStyle(document.querySelector('[data-store-dropdown=account] .glass-dropdown-chevron')).transform).m11};})()");
            assert.ok(accountStyle.arrow<-.99,'profile open chevron points down');
            await layout('customer-header-menu-'+width,width);
            await key(trigger,'Escape','Escape',27);
            const categoryTrigger='[data-store-dropdown=category] summary';
            await click(categoryTrigger);await eventually(()=>evaluate("document.querySelector('[data-store-dropdown=category]').open"),'shared category disclosure opens');
            await delay(280);
            const categoryStyle=await evaluate("(()=>{const p=document.querySelector('[data-store-dropdown=category] .glass-dropdown-panel'),a=[...p.querySelectorAll('a.category-menu-item')].find(x=>x.dataset.categoryDepth==='0'),ps=getComputedStyle(p),as=getComputedStyle(a);return {panel:[ps.borderRadius,ps.borderColor,ps.backgroundImage,ps.boxShadow,ps.backdropFilter,ps.padding,ps.width,ps.scrollbarWidth],row:[as.minHeight,as.gap,as.borderRadius,as.fontSize,as.fontWeight,as.padding],arrow:new DOMMatrixReadOnly(getComputedStyle(document.querySelector('[data-store-dropdown=category] .glass-dropdown-chevron')).transform).m11};})()");
            assert.deepEqual(categoryStyle.panel,accountStyle.panel,'same glass parent panel design');
            assert.deepEqual(categoryStyle.row,accountStyle.row,'same row spacing, font and radius');
            assert.ok(categoryStyle.arrow<-.99,'category open chevron points down');
            await screenshot('shared-category-menu-'+width);
            await key(categoryTrigger,'Escape','Escape',27);

            assert.equal(await evaluate("document.querySelector('[data-store-dropdown=account]').open"),false);
            await click(trigger);await delay(280);
            // Real click/tap a visible, outside header control; suppress its navigation
            // only in the test so the disclosure's actual dismissal is observable.
            await evaluate("document.querySelector('.home-header .logo').addEventListener('click',e=>e.preventDefault(),{once:true});true");
            await click('.home-header .logo');
            await eventually(()=>evaluate("location.pathname==='/'&&!document.querySelector('[data-store-dropdown=account]').open"),'outside closes account menu');
            await click(trigger);await delay(280);
        }
        await viewport(390,844);await navigate('/');await click('[data-store-dropdown=account] summary');await delay(280);
        await click('.store-account-dropdown a[href="/customer"]');
        await eventually(()=>evaluate("['/customer','/customer/','/customer/index'].includes(location.pathname.toLowerCase())&&document.readyState==='complete'"),'customer account via header');
        await evaluate('document.fonts.ready.then(()=>true)');
        await layout('customer-account-mobile',390);await authAlignment();
        await viewport(1366,900);await navigate('/customer');await layout('customer-account-desktop',1366);await authAlignment();
        console.log('PASS: 007 actual customer OTP browser sign-in, RTL mobile/desktop account pages');
        // Existing authenticated browser session exercises the real address editor.
        await navigate('/customer/addresses?add=true');
        for(const width of [1366,390]){
            await viewport(width,width<600?844:900);await layout('customer-address-editor-'+width,width);
            const aligned=await evaluate(`(()=>{const a=document.querySelector('#Input_RecipientName').getBoundingClientRect(),b=document.querySelector('#Input_RecipientPhone').getBoundingClientRect(),form=document.querySelector('.address-editor'),panel=form.closest('.address-panel'),fr=form.getBoundingClientRect(),pr=panel.getBoundingClientRect(),ps=getComputedStyle(panel);const left=fr.left-pr.left-parseFloat(ps.paddingLeft)-parseFloat(ps.borderLeftWidth),right=pr.right-fr.right-parseFloat(ps.paddingRight)-parseFloat(ps.borderRightWidth);return Math.abs(left)<2&&Math.abs(right)<2&&Math.abs(a.width-b.width)<2&&(${width}>680?Math.abs(a.top-b.top)<2:b.top>a.bottom);})()`);
            assert.equal(aligned,true,'equal address fields, stacking on mobile');
        }
        const locations=await evaluate(`(async()=>{const r=await fetch('/customer/addresses?add=true'),doc=new DOMParser().parseFromString(await r.text(),'text/html');return {provinces:doc.querySelector('#Input_Province').options.length-1,groups:doc.querySelectorAll('#Input_City optgroup').length,cities:doc.querySelector('#Input_City').options.length-1};})()`);
        assert.deepEqual(locations,{provinces:31,groups:31,cities:1478},'complete server-rendered native location choices without JS');
        await eventually(()=>evaluate("document.querySelector('#Input_City').dataset.addressEnhanced==='true'"),'actual location enhancement initialized');
        assert.ok(await evaluate("document.querySelector('#Input_City').disabled&&document.querySelector('#Input_Province').tagName==='SELECT'"),'select province first, no free text');
        await evaluate("(()=>{const p=document.querySelector('#Input_Province');p.value='زنجان';p.dispatchEvent(new Event('change',{bubbles:true}));return true;})()");
        assert.ok(await evaluate("(()=>{const c=document.querySelector('#Input_City');return !c.disabled&&[...c.options].some(o=>o.value==='ابهر')&&![...c.options].some(o=>o.value==='مشهد');})()"),'only matching cities for selected province');
        await evaluate("(()=>{const s=document.querySelector('#address-city-search');s.value='ابهر';s.dispatchEvent(new Event('input',{bubbles:true}));return true;})()");
        assert.deepEqual(await evaluate("[...document.querySelector('#Input_City').options].map(o=>o.value)"),['','ابهر'],'city search filters only real choices');
        await evaluate("(()=>{const c=document.querySelector('#Input_City');c.value='ابهر';c.dispatchEvent(new Event('change',{bubbles:true}));const p=document.querySelector('#Input_Province');p.value='تهران';p.dispatchEvent(new Event('change',{bubbles:true}));return true;})()");
        assert.ok(await evaluate("(()=>{const c=document.querySelector('#Input_City');return !c.value&&![...c.options].some(o=>o.value==='ابهر')&&[...c.options].some(o=>o.value==='تهران');})()"),'switch province clears prior city');
        await evaluate(`(()=>{const values={Title:'CI browser address',RecipientName:'CI Test',RecipientPhone:'09120000004',Province:'زنجان',City:'زنجان',AddressLine:'Synthetic address only',PostalCode:'1234567890'};for(const [k,v] of Object.entries(values)){const field=document.querySelector('[name="Input.'+k+'"]');field.value=v;if(k==='Province')field.dispatchEvent(new Event('change',{bubbles:true}));}return true;})()`);
        await click('.address-editor button[type="submit"]');
        await eventually(()=>evaluate("document.readyState==='complete'&&!!document.querySelector('.address-card[data-address-default=true]')"),'real browser address persisted');
        await layout('customer-address-list-mobile',390);await viewport(1366,900);await navigate('/customer/addresses');await layout('customer-address-list-desktop',1366);
        console.log('PASS: authenticated address editor, balanced responsive fields and saved default address');

    }

    }
} finally {
    if(socket)socket.close();chrome.kill();
    await delay(200);await rm(profile,{recursive:true,force:true}).catch(()=>{});
}
