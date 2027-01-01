// Deterministic interaction check, without a network or real OTP. The actual
// native browser/server path is also exercised by catalog-browser-006f.mjs.
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {runInNewContext} from 'node:vm';
const script=await readFile(new URL('../Store/wwwroot/customer-auth-ui.js',import.meta.url),'utf8');
function fixture({step='verify',disabled=false,requestSubmit=true}={}){
 const window=new EventTarget(),code=new EventTarget(),form=new EventTarget(),button={disabled},label={textContent:step==='verify'?'تأیید و ورود':'دریافت کد تأیید'},status={textContent:''},attrs=new Map();
 Object.assign(code,{value:'',readOnly:false});
 let nativePosts=0;
 function post(){const ok=form.dispatchEvent(new Event('submit',{cancelable:true}));if(ok)nativePosts++;return ok;}
 Object.assign(form,{closest:()=>({dataset:{authStep:step}}),querySelector:s=>({'button[type="submit"]':button,'[data-auth-button-text]':label,'[data-auth-submit-status]':status,'[name="Code"]':code}[s]),setAttribute:(k,v)=>attrs.set(k,v),removeAttribute:k=>attrs.delete(k)});
 if(requestSubmit)form.requestSubmit=b=>{assert.equal(b,button);if(!button.disabled)post()};
 runInNewContext(script,{document:{querySelectorAll:()=>[form],querySelector:()=>null},window});
 return {code,form,button,label,status,attrs,post,count:()=>nativePosts,enter:(value,event='input')=>{code.value=value;code.dispatchEvent(new Event(event));},back:()=>{const e=new Event('pageshow');Object.defineProperty(e,'persisted',{value:true});window.dispatchEvent(e);}};
}
const otp=fixture();
for(const incomplete of ['','1','12345','12345a','123 56','1234567','۱۲۳۴۵x']){otp.enter(incomplete);assert.equal(otp.count(),0);}
assert.equal(otp.attrs.has('aria-busy'),false);
otp.enter('۱۲۳۴۵۶');assert.equal(otp.count(),1);assert.equal(otp.attrs.get('aria-busy'),'true');assert.equal(otp.button.disabled,true);assert.equal(otp.code.readOnly,true);assert.equal(otp.status.textContent,'در حال بررسی کد…');
otp.enter('۱۲۳۴۵۶','change');otp.enter('۱۲۳۴۵۶','compositionend');assert.equal(otp.count(),1);assert.equal(otp.post(),false);assert.equal(otp.count(),1);
otp.back();assert.equal(otp.attrs.has('aria-busy'),false);assert.equal(otp.code.value,'');assert.equal(otp.code.readOnly,false);assert.equal(otp.button.disabled,false);assert.equal(otp.status.textContent,'');assert.equal(otp.count(),1);
otp.enter('١٢٣٤٥٦','change');assert.equal(otp.count(),2);
const off=fixture({disabled:true});off.enter('123456');assert.equal(off.count(),0);assert.equal(off.post(),false);off.back();assert.equal(off.button.disabled,true);
const noAuto=fixture({requestSubmit:false});noAuto.enter('123456');assert.equal(noAuto.count(),0);assert.equal(noAuto.post(),true);assert.equal(noAuto.count(),1);
const phone=fixture({step:'login'});phone.enter('123456');assert.equal(phone.count(),0);assert.equal(phone.post(),true);assert.equal(phone.status.textContent,'در حال درخواست کد…');assert.equal(phone.post(),false);
console.log('PASS: incomplete or invalid digits, Persian/Arabic auto-submit, loading, duplicate prevention, back navigation, disabled provider, native submit fallback and manual phone entry.');
