import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci'||!process.env.Media__StoragePath)throw new Error('Disposable SQL and media only');
const base='http://127.0.0.1:5187',path='/admin/categories',cookies=new Map();
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>k+'='+v).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function field(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes('name="'+name+'"'));assert.ok(m,name);return m[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
function url(path,params={}){return path+'?'+new URLSearchParams(params);}
async function html(p){const r=await request(p);assert.equal(r.status,200,p);return r.text();}
async function row(slug){const h=await html(url(path,{q:slug}));const m=h.match(/<tr data-metadata-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(m,slug);return {id:m[1],status:m[2],revision:field(m[3],'revision'),token:token(h)};}
async function save(slug,name,sort,parent='',editId=''){
    const h=await html(url(path,{scopeId:'',editId}));
    const form={scopeId:'',editId,'Input.Revision':field(h,'Input.Revision'),'Input.Name':name,'Input.Slug':slug,'Input.SortOrder':String(sort),'Input.ParentId':parent,__RequestVerificationToken:token(h)};
    assert.equal((await request(url(path,{handler:'Save'}),form)).status,302,slug);
    return row(slug);
}
async function transition(slug,action,status){const r=await row(slug);assert.equal((await request(url(path,{handler:'Transition'}),{scopeId:'',id:r.id,revision:r.revision,action,__RequestVerificationToken:r.token})).status,302);assert.equal((await row(slug)).status,status);}
function menu(h){
    const panel=h.match(/<div class="glass-dropdown-panel home-nav-menu" data-glass-dropdown-panel[^>]*>([\s\S]*?)<\/div>/)?.[1];
    assert.ok(panel,'shared category panel');assert.match(panel,/href="\/#categories"/);
    return [...panel.matchAll(/<a[^>]*data-category-menu-slug="([^"]+)"[^>]*data-category-depth="(\d+)"[^>]*data-category-group="([^"]+)"[^>]*>/g)].map(m=>({slug:m[1],depth:Number(m[2]),group:m[3]==='true',tag:m[0]}));
}
const initial=menu(await html('/'));assert.ok(initial.length>0);assert.equal(new Set(initial.map(x=>x.slug)).size,initial.length);
assert.equal((await request(path)).status,302,'anonymous admin route');
const login=await html('/account/login');
assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(login)})).status,302);
const parent=await save('ci-menu-parent','گروه آزمایشی منو',0);
const first=await save('ci-menu-first','زیرگروه آزمایشی دوم',20,parent.id);
const last=await save('ci-menu-last','دسته آزمایشی اول',10,parent.id);
await save('ci-menu-nested','دسته آزمایشی تو در تو',1,first.id);
await save('ci-menu-inactive','دسته آزمایشی غیرفعال',30,parent.id);
await save('ci-menu-archived','دسته آزمایشی بایگانی',40,parent.id);
const fixtures=items=>items.filter(x=>x.slug.startsWith('ci-menu-'));
const ordering=items=>fixtures(items).map(x=>[x.slug,x.depth,x.group]);
assert.deepEqual(ordering(menu(await html('/'))),[['ci-menu-parent',0,true],['ci-menu-last',1,false],['ci-menu-first',1,true],['ci-menu-nested',2,false],['ci-menu-inactive',1,false],['ci-menu-archived',1,false]]);
await save('ci-menu-first','زیرگروه جدید آزمایشی',5,parent.id,first.id);
await transition('ci-menu-inactive','deactivate','inactive');
await transition('ci-menu-archived','archive','archived');
const expected=[['ci-menu-parent',0,true],['ci-menu-first',1,true],['ci-menu-nested',2,false],['ci-menu-last',1,false]];
for(const p of ['/','/products','/category/ci-menu-parent','/category/ci-menu-first','/cart','/customer/login']){
    const items=menu(await html(p));assert.deepEqual(ordering(items),expected,p+' real active hierarchy');
    assert.deepEqual(items.filter(x=>!x.slug.startsWith('ci-menu-')).map(x=>x.slug),initial.map(x=>x.slug),p+' existing routes preserved');
    for(const entry of fixtures(items))assert.ok(entry.tag.includes('href="/category/'+entry.slug+'"'),entry.slug+' original category route');
}
assert.equal((await request('/category/ci-menu-inactive')).status,404);
assert.equal((await request('/category/ci-menu-archived')).status,404);
const existingMedia=(await html('/')).match(/data-category-menu-slug="ci-e-category"(?:(?!<\/a>)[\s\S])*?<img src="([^"]+)"[^>]*data-category-menu-image/);
assert.ok(existingMedia&&existingMedia[1].startsWith('/media/'),'real uploaded category thumbnail takes precedence');
assert.equal((await request(existingMedia[1])).status,200);
const browser=spawnSync(process.execPath,['checks/catalog-browser-006f.mjs','--category-menu-preview'],{stdio:'inherit',env:process.env,timeout:120000});
assert.equal(browser.status,0,'Chrome category menu acceptance');
for(const slug of ['ci-menu-nested','ci-menu-first','ci-menu-last','ci-menu-parent'])await transition(slug,'archive','archived');
assert.deepEqual(menu(await html('/')).map(x=>x.slug),initial.map(x=>x.slug),'fixture cleanup restores original visible categories');
console.log('PASS: database-driven renamed/sorted category groups, active and nested links, hidden inactive/archive, uploaded image, preserved existing routes and disposable fixture cleanup');
