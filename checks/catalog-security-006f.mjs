import assert from 'node:assert/strict';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL only');
const base='http://127.0.0.1:5187';
function session(){
    const cookies=new Map();
    return async (path,fields)=>{
        const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>`${k}=${v}`).join('; ');
        const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});
        for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}
        return r;
    };
}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function field(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes(`name="${name}"`));assert.ok(m,name);return m[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
async function login(request,email,password,returnUrl=''){
    const path='/account/login'+(returnUrl?'?returnUrl='+encodeURIComponent(returnUrl):'');
    const h=await (await request(path)).text();
    return request(path,{'Input.Email':email,'Input.Password':password,__RequestVerificationToken:token(h)});
}
const routes=['/admin','/admin/products','/admin/products/create','/admin/products/edit/1','/admin/products/variants?scopeId=1','/admin/products/specifications?scopeId=1','/admin/products/attributes?scopeId=1','/admin/categories','/admin/brands','/admin/attributes','/admin/attributes/values?scopeId=1','/admin/pricing','/admin/pricing/tiers?variantId=1','/admin/inventory','/admin/inventory/warehouses','/admin/inventory/movements','/admin/inventory/adjust','/admin/orders','/admin/orders/1','/admin/orders/settings','/admin/media/product/1','/admin/media/video/1','/admin/media/file/'+'a'.repeat(32)+'.webp','/admin/media/video-file/'+'a'.repeat(32)+'.mp4'];
const guest=session();
for(const route of routes){const r=await guest(route);assert.ok([302,401].includes(r.status),route);if(r.status===302)assert.match(r.headers.get('location'),/\/account\/login/i);}
// The real storefront middleware must not replace endpoint no-referrer
// with strict-origin-when-cross-origin. Even a same-origin callback redirect
// otherwise permits its authority-bearing query to become a Referer.
// Loopback HTTP is intentionally noncanonical, so no provider is invoked.
for(const [path,fields,allowed] of [
    ['/payments/zibal/callback?trackId=123456789&success=1',null,[404]],
    ['/payments/zarinpal/callback?Authority=A'+'F'.repeat(35)+'&Status=OK',null,[404]],
    ['/PAYMENTS/ZIBAL/CALLBACK?trackId=123456789&success=1',null,[404]],
    ['/payments/zarinpal/start',{Number:'KH-'+'A'.repeat(32)},[302,401,404]],
    ['/payments/no-such-route',null,[404]]
]){
    const response=await guest(path,fields);
    assert.ok(allowed.includes(response.status),path+' must be refused on noncanonical loopback');
    assert.equal(response.headers.get('referrer-policy'),'no-referrer',path+' prevents query referrer disclosure');
    assert.match(response.headers.get('cache-control')??'',/private.*no-store/);
    assert.match(response.headers.get('x-robots-tag')??'',/noindex.*nofollow/);
    assert.equal(response.headers.get('x-frame-options'),'DENY');
    assert.match(response.headers.get('content-security-policy')??'',/frame-ancestors 'none'/);
}
assert.equal((await guest('/')).headers.get('referrer-policy'),'strict-origin-when-cross-origin','public referrer policy unchanged');
console.log('PASS: real payment routes preserve no-referrer, private/no-store, noindex and frame denial on disabled and denied responses');
const limited=session();
let r=await login(limited,'ci-nonadmin@example.invalid',process.env.KHATOON_CI_NONADMIN_PASSWORD);
assert.equal(r.status,302);assert.ok(r.headers.getSetCookie().some(c=>c.startsWith('Khatoon.Admin=')&&/httponly/i.test(c)),'authenticated nonadmin cookie');
for(const route of routes){const r=await limited(route);assert.ok([302,403].includes(r.status),route);if(r.status===302)assert.match(r.headers.get('location'),/\/account\/access-denied/i);}
for(const path of ['/admin/products/create','/admin/products?handler=Transition','/admin/inventory/adjust','/admin/orders/1?handler=Cancel','/admin/media/video/1?handler=Save']){
    r=await limited(path,{'Input.PersianName':'Unauthorized'});
    assert.ok([302,403].includes(r.status),path);
}
const admin=session();
r=await login(admin,process.env.AdminBootstrap__Email,process.env.AdminBootstrap__Password,'https://example.invalid/evil');
assert.equal(r.status,302);assert.match(r.headers.get('location'),/\/admin$/i);assert.ok(!r.headers.get('location').includes('example.invalid'));
r=await admin('/admin/products');
assert.equal(r.status,200);assert.equal(r.headers.get('x-content-type-options'),'nosniff');assert.match(r.headers.get('cache-control'),/no-store/);
assert.match(r.headers.get('content-security-policy'),/script-src 'self'/);assert.doesNotMatch(r.headers.get('content-security-policy'),/trustseal\.enamad\.ir/);assert.equal(r.headers.get('x-frame-options'),'DENY');
const h=await (await admin('/admin/products/create')).text(),cat=h.match(/<select[^>]*name="Input.CategoryIds"[^>]*>[\s\S]*?<option[^>]*value="(\d+)"/);assert.ok(cat);
const payload='<script id="xss-ci">alert(1)</script>',seo='<img src=x onerror=alert(1)> SEO';
const fields={'Input.PersianName':payload,'Input.Slug':'ci-f-secure','Input.Sku':'CI-F-SECURITY','Input.RetailPriceToman':'100.1','Input.CategoryIds':cat[1],
    'Input.IsPublished':'true','Input.IsArchived':'true','Input.Id':'1','Input.SeoTitle':seo,'Input.SeoDescription':payload,'Input.Description':payload};
assert.equal((await admin('/admin/products/create',fields)).status,400,'missing token');
r=await admin('/admin/products/create',{...fields,__RequestVerificationToken:token(h)});assert.equal(r.status,302,'authorized fractional exact Toman create');
assert.equal((await fetch(base+'/api/catalog/ci-f-secure')).status,404,'overposted publication ignored');
const list=await (await admin('/admin/products?q=CI-F-SECURITY')).text(),row=list.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);
assert.ok(row);assert.notEqual(row[1],'1');assert.equal(row[2],'draft');assert.ok(!list.includes(payload));assert.match(row[3],/&lt;script/);
assert.equal((await admin('/admin/products?handler=Transition',{id:row[1],revision:field(row[3],'revision'),action:'publish',__RequestVerificationToken:token(list)})).status,302);
const product=await (await fetch(base+'/api/catalog/ci-f-secure')).json();assert.equal(product.irr,1001);assert.equal(product.seoTitle,seo);
const publicHtml=await(await fetch(base+'/product/ci-f-secure')).text();assert.ok(!publicHtml.includes(payload));assert.ok(!publicHtml.includes(seo));assert.match(publicHtml,/&lt;img src=x onerror=alert\(1\)&gt; SEO/);
assert.match(publicHtml,/name="description" content="&lt;script/);
r=await admin('/account/logout');assert.equal(r.status,302);assert.equal((await admin('/admin')).status,200,'GET logout does not sign out');
assert.equal((await admin('/account/logout',{})).status,400,'logout requires CSRF');
const adminHtml=await(await admin('/admin')).text();
r=await admin('/account/logout',{__RequestVerificationToken:token(adminHtml)});assert.equal(r.status,302);assert.equal((await admin('/admin')).status,302);
console.log('PASS: 006-F anonymous and authenticated non-admin denied, CSRF, overposting, XSS encoding, SEO, exact create-price, safe redirect, private admin headers and logout');
