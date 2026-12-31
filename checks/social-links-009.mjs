import assert from 'node:assert/strict';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||!process.env.Media__StoragePath)throw new Error('Disposable SQL and media only');
const base='http://127.0.0.1:5187',path='/admin/settings/social',cookies=new Map();
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function field(h,name){const tag=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes('name="'+name+'"'));assert.ok(tag,name);return tag[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
async function html(p){const r=await request(p);assert.equal(r.status,200,p);return r.text();}
const logo=h=>h.match(/<img\b[^>]*class="store-brand-logo"[^>]*src="([^"]+)"/)?.[1];
const fixture={Instagram:'https://www.instagram.com/khatoon_ci_fixture/',WhatsApp:'https://wa.me/989120000000',YouTube:'https://www.youtube.com/@khatoon_ci_fixture',Rubika:'https://rubika.ir/khatoon_ci_fixture'};
const platforms=Object.keys(fixture).map(x=>x.toLowerCase());
function expectedLinks(expected){return Object.entries(expected).map(([k,v])=>[k.toLowerCase(),v]);}
function checkCards(markup,expected){
    const cards=[...markup.matchAll(/<(a|div|span)\b[^>]*data-social-platform="([^"]+)"[^>]*>/g)];
    assert.deepEqual(cards.map(m=>m[2]),platforms);
    const active=cards.filter(m=>m[1]==='a');assert.deepEqual(active.map(m=>[m[2],m[0].match(/href="([^"]+)"/)?.[1]]),expectedLinks(expected));
    for(const card of active){assert.match(card[0],/data-social-state="saved"/);assert.match(card[0],/target="_blank" rel="noopener noreferrer"/);}
    for(const card of cards.filter(m=>m[1]!=='a')){assert.match(card[0],/data-social-state="missing"/);assert.match(card[0],/aria-disabled="true"/);assert.doesNotMatch(card[0],/\bhref=|\btabindex=|\bonclick=/);}
}
function checkHome(h,expected){const start=h.indexOf('class="home-section home-social-hub"'),reviews=h.indexOf('class="home-section home-reviews"'),footer=h.indexOf('<footer');assert.ok(reviews>=0&&start>reviews&&footer>start,'hub after reviews above footer');assert.doesNotMatch(h,/class="wrap footer-social-links"/);checkCards(h.slice(start,footer),expected);}
function checkFooter(h,expected){const row=h.match(/<nav[^>]*class="wrap footer-social-links"[\s\S]*?<\/nav>/)?.[0];assert.ok(row,'interior footer');assert.doesNotMatch(h,/social-instagram-card/);checkCards(row,expected);}
const initial=await html('/');checkHome(initial,{});checkFooter(await html('/products'),{});assert.equal((await request(path)).status,302);
const login=await html('/account/login');
assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:field(login,'__RequestVerificationToken')})).status,302);
let form=await html(path),revision=field(form,'Revision'),csrf=field(form,'__RequestVerificationToken');
assert.equal((form.match(/data-social-preview-state="missing"/g)||[]).length,4);
const data={...fixture,Revision:revision,__RequestVerificationToken:csrf};
assert.equal((await request(path,{...fixture,Revision:revision})).status,400);
assert.equal((await request(path,{...data,Instagram:'https://instagram.com.evil.example/test'})).status,200);
checkHome(await html('/'),{});
assert.equal((await request(path,data)).status,302);
const home=await html('/');assert.equal(logo(initial),logo(home));checkHome(home,fixture);checkFooter(await html('/products'),fixture);
assert.equal((await request(path,{...data,Instagram:''})).status,200,'stale revision');
form=await html(path);assert.equal((form.match(/data-social-preview-state="saved"/g)||[]).length,4);assert.doesNotMatch(form,/<a[^>]*data-social-preview=/);revision=field(form,'Revision');csrf=field(form,'__RequestVerificationToken');
assert.equal((await request(path,{...fixture,Instagram:'',Revision:revision,__RequestVerificationToken:csrf})).status,302);
const partial={WhatsApp:fixture.WhatsApp,YouTube:fixture.YouTube,Rubika:fixture.Rubika};
checkHome(await html('/'),partial);checkFooter(await html('/products'),partial);
form=await html(path);assert.equal((form.match(/data-social-preview-state="missing"/g)||[]).length,1);assert.equal((form.match(/data-social-preview-state="saved"/g)||[]).length,3);
assert.equal((await request(path,{Instagram:'',WhatsApp:'',YouTube:'',Rubika:'',Revision:field(form,'Revision'),__RequestVerificationToken:field(form,'__RequestVerificationToken')})).status,302);
checkHome(await html('/'),{});checkFooter(await html('/products'),{});
console.log('PASS: validated active social links and visible honest inert placeholders, admin anti-forgery and stale reject, no duplicate home footer row, existing logo intact');
