import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||!process.env.Media__StoragePath)throw new Error('Disposable SQL and media only');
const base='http://127.0.0.1:5187',path='/admin/settings/branding',cookies=new Map();
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:fields instanceof FormData?fields:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function field(h,name){const tag=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes('name="'+name+'"'));assert.ok(tag,name);return tag[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
function faviconUrl(html){const tag=html.match(/<link\b[^>]*rel="icon"[^>]*>/)?.[0];assert.ok(tag,'shared favicon');return new URL(tag.match(/\bhref="([^"]+)"/)[1].replaceAll('&amp;','&'),base).pathname;}
function logoUrls(html){return [...html.matchAll(/<img\b[^>]*class="store-brand-logo"[^>]*src="([^"]+)"/g)].map(m=>new URL(m[1].replaceAll('&amp;','&'),base).pathname);}
async function html(path){const r=await request(path);assert.equal(r.status,200,path);return r.text();}
const defaultLogo='/images/branding/khatoon-logo.webp';
for(const publicPath of ['/','/products','/product/shears-500','/cart','/customer/login']){
    const response=await fetch(base+publicPath),h=await response.text(),links=logoUrls(h);assert.ok(links.length>=2&&links.every(x=>x===defaultLogo),publicPath+' migrated owner logo '+links);assert.equal(faviconUrl(h),defaultLogo);assert.match(h,/https:\/\/trustseal\.enamad\.ir\/logo\.aspx\?id=9613583&amp;Code=0Brj2IAfGSb9v9C5ZD8C3LCqBKlmelzz/);if(publicPath.startsWith('/cart')||publicPath.startsWith('/customer'))assert.match(response.headers.get('content-security-policy'),/img-src 'self' data: https:\/\/trustseal\.enamad\.ir;/);
}
assert.equal((await request(path)).status,302,'anonymous cannot edit');
const login=await html('/account/login');
assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:field(login,'__RequestVerificationToken')})).status,302);
const source=await readFile('Store/wwwroot/images/branding/khatoon-logo.webp');
let branding=await html(path),revision=field(branding,'Revision'),csrf=field(branding,'__RequestVerificationToken');
assert.ok(revision&&csrf&&branding.includes(defaultLogo));
async function upload(data,name,rev=revision,includeToken=true){
    const body=new FormData();body.set('Revision',rev);body.set('Logo',new Blob([data]),name);
    if(includeToken)body.set('__RequestVerificationToken',csrf);
    return request(path,body);
}
assert.equal((await upload(source,'logo.webp',revision,false)).status,400,'CSRF');
assert.equal((await upload(Buffer.from('<svg xmlns="http://www.w3.org/2000/svg"/>'),'unsafe.svg')).status,200,'SVG rejected');
assert.ok((await html(path)).includes(defaultLogo),'invalid upload retains original');
const tiny=Buffer.from('UklGRkwAAABXRUJQVlA4IEAAAADQAwCdASpAAEAAPm02mEkkIqKhIggAgA2JaQB2AAAgbqagCvELcgAA/ueL///Abr4tpl//87B/Zv70eAAAAAAA','base64');
assert.equal((await upload(tiny,'ci-logo.webp')).status,302);
branding=await html(path);let active=logoUrls(branding)[0];assert.match(active,/^\/media\/[a-f0-9]{32}-thumb\.webp$/);
assert.equal((await fetch(base+active)).status,200,'new public derivative');
for(const publicPath of ['/','/products','/product/shears-500','/cart','/customer/login']){
    const h=await (await fetch(base+publicPath)).text(),links=logoUrls(h);assert.ok(links.length>=2&&links.every(x=>x===active),publicPath+' uses new same reference');assert.equal(faviconUrl(h),active,'favicon follows the same uploaded logo');
}
csrf=field(branding,'__RequestVerificationToken');
assert.equal((await upload(source,'logo.webp',revision)).status,200,'stale revision rejects overwrite');
assert.equal(logoUrls(await html(path))[0],active);
revision=field(branding,'Revision');
assert.equal((await upload(source,'logo.webp',revision)).status,302);
const final=logoUrls(await html(path))[0];assert.match(final,/^\/media\/[a-f0-9]{32}-thumb\.webp$/);assert.notEqual(final,active);
assert.equal((await fetch(base+active)).status,404,'old unreferenced upload hidden');
assert.equal((await fetch(base+final)).status,200);
assert.ok(logoUrls(await (await fetch(base+'/')).text()).every(x=>x===final));
console.log('PASS: database-backed owner logo, admin-only multipart upload, CSRF, SVG/stale rejection, atomic global replacement and old URL hidden');
