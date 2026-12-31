import assert from 'node:assert/strict';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||!process.env.Media__StoragePath)throw new Error('Disposable SQL and media only');
const base='http://127.0.0.1:5187',path='/admin/settings/social',cookies=new Map();
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function field(h,name){const tag=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes('name="'+name+'"'));assert.ok(tag,name);return tag[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
async function html(p){const r=await request(p);assert.equal(r.status,200,p);return r.text();}
const logo=h=>h.match(/<img\b[^>]*class="store-brand-logo"[^>]*src="([^"]+)"/)?.[1];
const initial=await html('/');assert.doesNotMatch(initial,/data-social-platform=/);assert.doesNotMatch(initial,/footer-social-links/);assert.equal((await request(path)).status,302);
const login=await html('/account/login');
assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:field(login,'__RequestVerificationToken')})).status,302);
const fixture={Instagram:'https://www.instagram.com/khatoon_ci_fixture/',WhatsApp:'https://wa.me/989120000000',YouTube:'https://www.youtube.com/@khatoon_ci_fixture',Rubika:'https://rubika.ir/khatoon_ci_fixture'};
let form=await html(path),revision=field(form,'Revision'),csrf=field(form,'__RequestVerificationToken');
assert.equal((form.match(/data-social-preview-state="missing"/g)||[]).length,4);
const data={...fixture,Revision:revision,__RequestVerificationToken:csrf};
assert.equal((await request(path,{...fixture,Revision:revision})).status,400);
assert.equal((await request(path,{...data,Instagram:'https://instagram.com.evil.example/test'})).status,200);
assert.doesNotMatch(await html('/'),/data-social-platform=/);
assert.equal((await request(path,data)).status,302);
const home=await html('/');assert.equal(logo(initial),logo(home));
function footerLinks(page,expected){const footer=page.match(/<nav[^>]*class="wrap footer-social-links"[\s\S]*?<\/nav>/)?.[0];assert.ok(footer,'shared footer');assert.deepEqual([...footer.matchAll(/data-social-platform="([^"]+)" href="([^"]+)"/g)].map(m=>[m[1],m[2]]),Object.entries(expected).map(([k,v])=>[k.toLowerCase(),v]));assert.equal((footer.match(/rel="noopener noreferrer"/g)||[]).length,Object.keys(expected).length);}
footerLinks(home,fixture);for(const [platform,url] of Object.entries(fixture))assert.equal((home.split('data-social-platform="'+platform.toLowerCase()+'" href="'+url+'"').length-1),2,platform);
assert.match(home,/social-instagram-card/);assert.match(home,/rel="noopener noreferrer"/);
const products=await html('/products');assert.doesNotMatch(products,/social-instagram-card/);footerLinks(products,fixture);
assert.equal((await request(path,{...data,Instagram:''})).status,200,'stale revision');
form=await html(path);assert.equal((form.match(/data-social-preview-state="saved"/g)||[]).length,4);assert.doesNotMatch(form,/<a[^>]*data-social-preview=/);revision=field(form,'Revision');csrf=field(form,'__RequestVerificationToken');
assert.equal((await request(path,{...fixture,Instagram:'',Revision:revision,__RequestVerificationToken:csrf})).status,302);
const partial=await html('/');assert.doesNotMatch(partial,/data-social-platform="instagram"/);footerLinks(partial,{WhatsApp:fixture.WhatsApp,YouTube:fixture.YouTube,Rubika:fixture.Rubika});
form=await html(path);assert.equal((await request(path,{Instagram:'',WhatsApp:'',YouTube:'',Rubika:'',Revision:field(form,'Revision'),__RequestVerificationToken:field(form,'__RequestVerificationToken')})).status,302);
assert.doesNotMatch(await html('/'),/data-social-platform=/);assert.doesNotMatch(await html('/products'),/footer-social-links/);
console.log('PASS: admin-only validated social links, anti-forgery, stale reject, conditional public cards and shared footer, existing logo intact');
