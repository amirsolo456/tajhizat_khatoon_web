// Local-only browser checks using the generated storefront CSS and production
// OTP script. Razor markup is rendered as a small synthetic fixture here;
// catalog-browser-006f separately exercises native login POST with actual SQL.
import assert from 'node:assert/strict';
import {readFile,mkdtemp,writeFile,rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {spawn} from 'node:child_process';
import {createServer} from 'node:http';
const css=await readFile(new URL('../Store/wwwroot/theme.css',import.meta.url),'utf8');
const otp=await readFile(new URL('../Store/wwwroot/customer-auth-ui.js',import.meta.url),'utf8');
const razor=await readFile(new URL('../Store/Pages/Checkout.cshtml',import.meta.url),'utf8');
const verify=await readFile(new URL('../Store/Pages/Customer/Verify.cshtml',import.meta.url),'utf8');
const quoteSource=razor.match(/<form[^>]*class="order-live-quote-form"[\s\S]*?<\/form>/)?.[0];
assert.ok(quoteSource,'live form is present');
function quote(hasAddress,hasMethod){
    return quoteSource.replace('disabled="@(Model.Addresses.Count==0)"',hasAddress?'':'disabled')
        .replace('disabled="@(Model.Methods.Count==0)"',hasMethod?'':'disabled')
        .replace('disabled="@(Model.Addresses.Count==0||Model.Methods.Count==0)"',hasAddress&&hasMethod?'':'disabled')
        .replace(/@foreach\(var a in Model.Addresses\)\{<option[^]*?<\/option>\}/,hasAddress?'<option value="1">خانه · زنجان، زنجان</option>':'')
        .replace(/@foreach\(var method in Model.Methods\)\{<option[^]*?<\/option>\}/,hasMethod?'<option value="1">تست پرداخت خاتون - 0123456789ab</option>':'')
        .replace(/@if\(Model.Addresses.Count==0\)\{(<p[^]*?<\/p>)\}/,hasAddress?'':'$1')
        .replace(/@if\(Model.Methods.Count==0\)\{(<p[^]*?<\/p>)\}/,hasMethod?'':'$1')
        .replace('@(Model.Addresses.Count==0?"افزودن آدرس تحویل":"مدیریت آدرس‌ها")',hasAddress?'مدیریت آدرس‌ها':'افزودن آدرس تحویل')
        .replace('asp-page="/Customer/Addresses"','href="/customer/addresses"');
}
const codeSource=verify.match(/<input asp-for="Code"[^>]+\/>/)?.[0];
assert.ok(codeSource?.includes('pattern='));
const code=codeSource.replace('asp-for="Code"','name="Code" id="Code"');
const verifyButton=verify.match(/<button class="button customer-auth-submit"[^]*?<\/button>/)?.[0];
const login=await readFile(new URL('../Store/Pages/Customer/Login.cshtml',import.meta.url),'utf8');
const loginButton=login.match(/<button class="button customer-auth-submit"[^]*?<\/button>/)?.[0];
assert.ok(verifyButton&&loginButton);
const head='<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><style>'+css+'</style></head>';
const documentFor=(body,content)=>head+`<body class="${body}"><main>${content}</main></body></html>`;
const checkout=(address,method)=>documentFor('home-glass cart-glass',`<section class="order-page"><div class="order-checkout-form"><section class="cart-glass-panel order-address-panel"><h2>آدرس و روش تحویل</h2>${quote(address,method)}</section><section class="cart-glass-panel order-summary"><h2>اقلام و مبلغ سفارش</h2><form class="order-live-action-form"><button class="cart-checkout-button purchase-cta" type="button">تأیید مبلغ و رزرو سفارش</button></form></section></div></section>`);
const auth=(enabled=true,step='verify')=>documentFor('home-glass customer-auth-glass',`<section class="auth-card customer-login-panel" data-auth-step="${step}"><form method="post" data-customer-auth-form>${step==='verify'?code:'<input name="Phone" required>'}${(step==='verify'?verifyButton:loginButton).replace('disabled="@(!Model.Enabled)"',enabled?'':'disabled')}<span data-auth-submit-status role="status"></span></form></section><script>window.submissions=[];document.querySelector('form').addEventListener('submit',e=>{window.submissions.push(!e.defaultPrevented);e.preventDefault()});</script><script>${otp}</script>`);
const testPage=`<!doctype html><html><meta charset="utf-8"><body><pre id="result">PENDING</pre><script>
(async()=>{
const checks=[];function check(x,m){if(!x)throw Error(m);checks.push(m)};
function frame(path,width){return new Promise(resolve=>{const f=document.createElement('iframe');f.style.width=width+'px';f.style.height='800px';f.onload=()=>resolve(f);f.src=path;document.body.append(f)})}
for(const width of [320,390,760,1440]){
  const f=await frame('/checkout',width),d=f.contentDocument,w=f.contentWindow,form=d.querySelector('.order-live-quote-form'),panel=form.parentNode;
  const rect=e=>e.getBoundingClientRect(),style=e=>w.getComputedStyle(e),fields=[...form.querySelectorAll('select')],labels=[...form.querySelectorAll('label')],btn=form.querySelector('button'),action=d.querySelector('.order-live-action-form'),aBtn=action.querySelector('button');
  check(style(form).display==='grid'&&style(form).backgroundColor==='rgba(0, 0, 0, 0)'&&style(action).backgroundColor==='rgba(0, 0, 0, 0)','dark transparent stacked forms '+width);
  check(fields.every(e=>style(e).color==='rgb(255, 255, 255)'&&style(e).backgroundColor==='rgb(32, 50, 26)'&&rect(e).height>=48&&Math.abs(rect(e).width-rect(form).width)<2),'high contrast full-width selects '+width);
  check(labels.every(e=>style(e).color==='rgb(255, 255, 255)'&&rect(e).height<60&&rect(e).width>100),'legible labels '+width);
  check(rect(labels[0]).bottom<=rect(fields[0]).top&&rect(fields[0]).bottom<=rect(labels[1]).top&&rect(labels[1]).bottom<=rect(fields[1]).top&&rect(fields[1]).bottom<=rect(btn).top,'reading order address then delivery '+width);
  check(Math.abs(rect(btn).width-rect(form).width)<2&&rect(btn).height>=48&&rect(btn).height<100&&Math.abs(rect(aBtn).width-rect(action).width)<2,'full-width horizontal buttons '+width);
  check(rect(form).left>=rect(panel).left&&rect(form).right<=rect(panel).right&&d.documentElement.scrollWidth<=d.documentElement.clientWidth+2,'no horizontal overflow '+width);
  f.remove();
}
for(const [path,selector] of [['/missing-address','#live-address'],['/missing-method','#live-method']]){
 const f=await frame(path,390),d=f.contentDocument,notice=d.querySelector('.order-live-guidance');
 check(d.querySelector(selector).disabled&&d.querySelector('.order-live-quote-form button').disabled&&notice&&notice.textContent.length>12,'clear empty state '+path);f.remove();
}
const authFrame=await frame('/otp',390),w=authFrame.contentWindow,d=authFrame.contentDocument,c=d.querySelector('[name=Code]'),form=c.form,b=form.querySelector('button');
function set(v){c.value=v;c.dispatchEvent(new w.Event('input',{bubbles:true}))}
set('12345');check(!form.hasAttribute('aria-busy')&&w.submissions.length===0,'five digits not submitted');
set('12345a');check(!form.hasAttribute('aria-busy')&&w.submissions.length===0&&!c.validity.valid,'non-digits not submitted');
set('۱۲۳۴۵۶');check(form.getAttribute('aria-busy')==='true'&&c.readOnly&&b.disabled&&w.submissions.length===1&&form.querySelector('[role=status]').textContent.includes('بررسی'),'Persian six digits trigger loading once');
c.dispatchEvent(new w.Event('change',{bubbles:true}));check(w.submissions.length===1,'change after input cannot resubmit');
// Listener ordering here: test cancel listener runs before production handler.
form.dispatchEvent(new w.Event('submit',{bubbles:true,cancelable:true}));check(form.getAttribute('aria-busy')==='true'&&b.disabled,'duplicate remains guarded');
w.dispatchEvent(new w.PageTransitionEvent('pageshow',{persisted:true}));check(c.value===''&&!b.disabled&&!c.readOnly&&!form.hasAttribute('aria-busy'),'BFCache return permits fresh entry without submitting old code');
set('١٢٣٤٥٦');check(form.getAttribute('aria-busy')==='true'&&c.readOnly&&b.disabled,'Arabic six digits submit');authFrame.remove();
const manual=await frame('/otp',390),mw=manual.contentWindow,mc=manual.contentDocument.querySelector('[name=Code]');mc.value='123456';mc.form.querySelector('button').click();check(mw.submissions.length===1&&mc.form.getAttribute('aria-busy')==='true','native manual submit fallback');manual.remove();
const off=await frame('/disabled',390),ow=off.contentWindow,oc=off.contentDocument.querySelector('[name=Code]');oc.value='123456';oc.dispatchEvent(new ow.Event('input',{bubbles:true}));check(oc.form.querySelector('button').disabled&&ow.submissions.length===0,'disabled provider cannot auto-submit');off.remove();
const phone=await frame('/login',390),pw=phone.contentWindow,pi=phone.contentDocument.querySelector('[name=Phone]');pi.value='09120000000';pi.dispatchEvent(new pw.Event('input',{bubbles:true}));check(pw.submissions.length===0,'phone entry never auto-submits');phone.remove();
document.getElementById('result').textContent='PASS '+checks.length+' checks: '+checks.join('; ');
})().catch(e=>{document.getElementById('result').textContent='FAIL '+e.message});</script>`;
const profile=await mkdtemp(join(tmpdir(),'khatoon-checkout-css-'));const server=createServer(async(req,res)=>{
 try{
 const pages={'/':testPage,'/checkout':checkout(true,true),'/missing-address':checkout(false,true),'/missing-method':checkout(true,false),'/otp':auth(),'/disabled':auth(false),'/login':auth(true,'login')};
 if(req.url==='/vazir.woff2'){res.setHeader('content-type','font/woff2');res.end(await readFile(new URL('../Store/wwwroot/vazir.woff2',import.meta.url)));return}
 res.setHeader('content-type','text/html; charset=utf-8');res.end(pages[req.url]||'');
 }catch{res.statusCode=500;res.end()}
});
await new Promise(r=>server.listen(0,'127.0.0.1',r));
try{
 const chrome=process.env.CHROME_BIN||'chromium';const child=spawn(chrome,['--headless=new','--no-sandbox','--disable-dev-shm-usage','--disable-gpu','--user-data-dir='+profile,'--virtual-time-budget=15000','--dump-dom',`http://127.0.0.1:${server.address().port}/`],{stdio:['ignore','pipe','ignore']});
 let out='';child.stdout.on('data',x=>out+=x);
 const exit=await new Promise((resolve,reject)=>{const timeout=setTimeout(()=>{child.kill();reject(Error('Chrome fixture timed out'))},25000);child.on('error',e=>{clearTimeout(timeout);reject(e)});child.on('exit',code=>{clearTimeout(timeout);resolve(code)})});
 assert.equal(exit,0);const result=out.match(/<pre id="result">([^<]*)<\/pre>/)?.[1];assert.match(result??'',/^PASS \d+ checks:/,result||'fixture did not finish');console.log(result);
}finally{await new Promise(r=>server.close(r));await rm(profile,{recursive:true,force:true})}
