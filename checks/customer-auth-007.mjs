import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {execFileSync} from 'node:child_process';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL only');
const base='http://127.0.0.1:5187';
function session(){
    const cookies=new Map();
    const request=async(path,fields)=>{
        const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');
        const response=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});
        for(const cookie of response.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}
        return response;
    };return {request,cookies};
}
function token(html){const m=html.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
async function page(s,path){const r=await s.request(path);assert.equal(r.status,200,path);return r.text();}
async function issue(s,phone){const h=await page(s,'/customer/login');return s.request('/customer/login',{Phone:phone,__RequestVerificationToken:token(h)});}
async function code(phone){const log=await readFile(process.env.CustomerAuth__DevelopmentOtpFile,'utf8');const line=log.split(/\r?\n/).filter(x=>x.startsWith(phone+' ')).at(-1);assert.ok(line,'dev OTP emitted');const value=line.split(' ')[1];assert.match(value,/^\d{6}$/);return value;}
async function verify(s,value){const h=await page(s,'/customer/verify');assert.ok(!h.includes('value="'+value+'"'),'OTP never echoed');return s.request('/customer/verify',{Code:value,__RequestVerificationToken:token(h)});}
const sql=mode=>execFileSync('dotnet',['run','--project','checks/Store.Checks/Store.Checks.csproj','--configuration','Release','--no-build','--','--customer-'+mode+'-sql'],{stdio:'ignore'});
const guest=session();
assert.equal((await guest.request('/customer')).status,302);
assert.equal((await guest.request('/customer/orders')).status,302);
assert.equal((await guest.request('/customer/verify')).status,302);
assert.equal((await guest.request('/customer/login',{Phone:'09120000001'})).status,400);
assert.equal((await issue(guest,'1234')).status,200);
const attempts=session();
assert.equal((await issue(attempts,'۰۹۱۲۰۰۰۰۰۰۱')).status,302);
const first=await code('+989120000001');
assert.equal((await issue(attempts,'09120000001')).status,200,'cooldown enforced');
const bad=first==='123456'?'654321':'123456';
for(let n=0;n<5;n++){const failed=await verify(attempts,bad);assert.equal(failed.status,200);if(n===0){const html=await failed.text();assert.match(html,/validation-summary-errors/);assert.ok(!html.includes('value="'+bad+'"'),'invalid OTP is never reflected');}}
assert.equal((await verify(attempts,first)).status,200,'max attempts invalidate OTP');
const expiry=session();assert.equal((await issue(expiry,'+989120000002')).status,302);const expired=await code('+989120000002');sql('expire');assert.equal((await verify(expiry,expired)).status,200,'expired code denied');
sql('prepare-display');
const customer=session();assert.equal((await issue(customer,'00989120000003')).status,302);const valid=await code('+989120000003'),opaque=customer.cookies.get('Khatoon.CustomerOtp');assert.ok(opaque&&!opaque.includes(valid));
let r=await verify(customer,valid);assert.equal(r.status,302);assert.equal(r.headers.get('location')?.toLowerCase(),'/customer/display-name','first verified login asks for a display-name decision');assert.ok(r.headers.getSetCookie().some(c=>c.startsWith('Khatoon.Customer=')&&/httponly/i.test(c)));
assert.equal((await guest.request('/customer/display-name')).status,302,'guest cannot access name prompt');
assert.equal((await customer.request('/admin')).status,302,'customer cannot enter admin');
let before=await customer.request('/');assert.match(before.headers.get('cache-control')??'',/no-store/);
let beforeHtml=await before.text();assert.ok(!beforeHtml.includes('Legacy private identity')&&!beforeHtml.includes('989120000003'),'private name/phone not exposed in header before decision');
let prompt=await page(customer,'/customer/display-name');
assert.ok(prompt.includes('Legacy private identity'),'authenticated existing private name can be suggested');
assert.match((await customer.request('/customer/display-name')).headers.get('cache-control')??'',/no-store/);
assert.equal((await customer.request('/customer/display-name',{DisplayName:'Synthetic display'})).status,400,'display name requires CSRF');
assert.equal((await customer.request('/customer/display-name',{DisplayName:'09120000003',PublicConsent:'true',__RequestVerificationToken:token(prompt)})).status,200,'phone cannot be display name');
assert.equal((await customer.request('/customer/display-name',{DisplayName:'<script>alert(1)</script>',PublicConsent:'true',__RequestVerificationToken:token(prompt)})).status,200,'markup not accepted');
r=await customer.request('/customer/display-name',{DisplayName:'Synthetic display',PublicConsent:'true',CustomerId:'1',Phone:'09120000004',Name:'not private',__RequestVerificationToken:token(prompt)});
assert.equal(r.status,302);assert.equal(r.headers.get('location'),'/','completing prompt returns homepage');
const ownerHome=await customer.request('/');assert.match(ownerHome.headers.get('cache-control')??'',/no-store/);
const ownerHtml=await ownerHome.text();assert.match(ownerHtml,/data-customer-display-name[^>]*>Synthetic display</);
assert.ok(!ownerHtml.includes('Legacy private identity')&&!ownerHtml.includes('989120000003'),'header exposes only chosen display label');
assert.equal((await customer.request('/customer/display-name')).headers.get('location'),'/','completed prompt never repeats');
const guestHome=await page(guest,'/');assert.ok(!guestHome.includes('Synthetic display')&&!guestHome.includes('Legacy private identity'),'other visitor gets no owner label');
sql('display-consent');
let h=await page(customer,'/customer');assert.ok(/(?:\+|&#x2B;|&#43;)989120000003/i.test(h),'verified normalized phone displayed');assert.match((await customer.request('/customer')).headers.get('cache-control'),/no-store/);
assert.equal((await customer.request('/customer',{Name:'Test customer'})).status,400);
assert.equal((await customer.request('/customer',{Name:'Synthetic customer',Phone:'09120000004',Id:'1',IsActive:'false',__RequestVerificationToken:token(h)})).status,302);
h=await page(customer,'/customer');assert.ok(h.includes('Synthetic customer'));assert.ok(/(?:\+|&#x2B;|&#43;)989120000003/i.test(h),'phone remains verified and unchanged');
assert.equal((await customer.request('/customer/logout')).status,302);assert.equal((await customer.request('/customer')).status,200,'GET does not sign out');
assert.equal((await customer.request('/customer/logout',{})).status,400);
assert.equal((await customer.request('/customer/logout',{__RequestVerificationToken:token(h)})).status,302);
assert.equal((await customer.request('/customer')).status,302);
customer.cookies.set('Khatoon.CustomerOtp',opaque);
assert.equal((await verify(customer,valid)).status,200,'OTP cannot be replayed');
sql('resend');
assert.equal((await issue(customer,'09120000003')).status,302);const repeat=await verify(customer,await code('+989120000003'));assert.equal(repeat.status,302);assert.equal(repeat.headers.get('location'),'/','returning customer starts at storefront');
assert.equal((await customer.request('/customer/login')).headers.get('location'),'/','already authenticated customer goes home');
h=await page(customer,'/customer');assert.ok(h.includes('Synthetic customer'),'normalized repeated login retains profile');
assert.ok(h.includes('Synthetic display'),'returning user retains separate display label');
const displayRevision=html=>html.match(/<input[^>]*name="DisplayRevision"[^>]*value="([^"]*)"/)?.[1]??'';
const revision=displayRevision(h);assert.ok(revision);
assert.equal((await customer.request('/customer?handler=DisplayName',{DisplayName:'Edited display',PublicConsent:'false',DisplayRevision:revision,__RequestVerificationToken:token(h)})).status,302);
let changedHome=await page(customer,'/');assert.match(changedHome,/data-customer-display-name[^>]*>Edited display</);
sql('display-withdrawn');
h=await page(customer,'/customer');
const latestRevision=displayRevision(h);assert.notEqual(latestRevision,revision);
assert.equal((await customer.request('/customer?handler=DisplayName',{DisplayName:'Stale overwrite',PublicConsent:'true',DisplayRevision:revision,__RequestVerificationToken:token(h)})).status,200,'stale edit does not overwrite decision');
assert.equal((await customer.request('/customer?handler=DisplayName',{DisplayName:'',PublicConsent:'false',DisplayRevision:latestRevision,__RequestVerificationToken:token(h)})).status,302,'owner may clear display label and withdraw consent');
assert.ok(!(await page(customer,'/')).includes('data-customer-display-name'),'cleared label no longer appears in header');
assert.equal((await customer.request('/customer/display-name')).headers.get('location'),'/','clearing does not repeat one-time prompt');
h=await page(customer,'/customer');
assert.ok(h.includes('/customer/orders'),'account link to order history');
const adminLogin=await page(customer,'/account/login');
assert.equal((await customer.request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(adminLogin)})).status,302);
assert.equal((await customer.request('/admin')).status,200);
h=await page(customer,'/customer');assert.equal((await customer.request('/customer/logout',{__RequestVerificationToken:token(h)})).status,302);
assert.equal((await customer.request('/admin')).status,200,'customer logout does not end admin cookie');
assert.equal((await customer.request('/customer/orders')).status,302,'customer logout hides order history even with admin cookie');
sql('check');
console.log('PASS: 007 isolated mobile customer auth: normalize, cooldown, expiry, failed attempts, one-time OTP, confidential challenge, CSRF, account profile/ownership, separate admin cookie and logout');
