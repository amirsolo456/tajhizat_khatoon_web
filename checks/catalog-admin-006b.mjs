import assert from 'node:assert/strict';
if(process.env.KHATOON_INTEGRATION_TEST!=='disposable-ci')throw new Error('Disposable SQL Server only');
const base='http://127.0.0.1:5187',cookies=new Map();
async function request(path,fields){const headers={};if(cookies.size)headers.cookie=[...cookies].map(([k,v])=>`${k}=${v}`).join('; ');const r=await fetch(base+path,{headers,redirect:'manual',...(fields?{method:'POST',body:new URLSearchParams(fields)}:{})});for(const cookie of r.headers.getSetCookie()){const pair=cookie.split(';')[0],i=pair.indexOf('=');if(pair.slice(i+1))cookies.set(pair.slice(0,i),pair.slice(i+1));else cookies.delete(pair.slice(0,i));}return r;}
function token(h){const m=h.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);assert.ok(m,'CSRF');return m[1];}
function field(h,name){const m=[...h.matchAll(/<input\b[^>]*>/g)].find(v=>v[0].includes(`name="${name}"`));assert.ok(m,name);return m[0].match(/\bvalue="([^"]*)"/)?.[1]??'';}
function url(path,params={}){return path+'?'+new URLSearchParams(params);}
async function page(path,params={}){const r=await request(url(path,params));assert.equal(r.status,200,path);return r.text();}
async function save(path,data,{scopeId='',editId='',expected=302}={}){const h=await page(path,{scopeId,editId});const form={scopeId,editId,'Input.Revision':field(h,'Input.Revision'),...data,__RequestVerificationToken:token(h)};const r=await request(url(path,{handler:'Save'}),form);assert.equal(r.status,expected,`${path} ${JSON.stringify(data)}`);return r;}
async function row(path,name,scopeId=''){const h=await page(path,{q:name,scopeId});const m=h.match(/<tr data-metadata-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(m,`${path} ${name}`);return {id:m[1],status:m[2],revision:field(m[3],'revision'),token:token(h)};}
async function transition(path,name,action,expectedStatus,scopeId=''){const r=await row(path,name,scopeId);assert.equal((await request(url(path,{handler:'Transition'}),{scopeId,id:r.id,revision:r.revision,action,__RequestVerificationToken:r.token})).status,302);assert.equal((await row(path,name,scopeId)).status,expectedStatus,action);return r;}
const cat='/admin/categories',brand='/admin/brands',attr='/admin/attributes',values='/admin/attributes/values',specs='/admin/products/specifications',assignment='/admin/products/attributes';
for(const path of [cat,brand,attr,values,specs,assignment])assert.equal((await request(path)).status,302,'anonymous '+path);
let r=await request('/account/login');assert.equal((await request('/account/login',{'Input.Email':process.env.AdminBootstrap__Email,'Input.Password':process.env.AdminBootstrap__Password,__RequestVerificationToken:token(await r.text())})).status,302);
await save(cat,{'Input.Name':'CI B Parent','Input.Slug':'ci-b-parent','Input.SortOrder':'50'});
const parent=await row(cat,'CI B Parent');
await save(cat,{'Input.Name':'CI B Child','Input.Slug':'ci-b-child','Input.SortOrder':'51','Input.ParentId':parent.id});
const child=await row(cat,'CI B Child');
await save(cat,{'Input.Name':'CI B Parent','Input.Slug':'ci-b-parent','Input.SortOrder':'50','Input.ParentId':child.id},{editId:parent.id,expected:200});
await save(cat,{'Input.Name':'CI B Duplicate','Input.Slug':'ci-b-parent','Input.SortOrder':'0'},{expected:200});
await transition(cat,'CI B Parent','archive','published'); // active child prevents archival
await save(brand,{'Input.Name':'CI B Brand','Input.Slug':'ci-b-brand','Input.Country':'Test'});
const b=await row(brand,'CI B Brand');
await save(brand,{'Input.Name':'CI B Brand Edited','Input.Slug':'ci-b-brand','Input.Country':'Dummy'},{editId:b.id});
await transition(brand,'CI B Brand Edited','archive','archived');await transition(brand,'CI B Brand Edited','restore','inactive');await transition(brand,'CI B Brand Edited','activate','published');
await save(attr,{'Input.Name':'CI B Size','Input.Slug':'ci-b-size'});
const a=await row(attr,'CI B Size');
await save(values,{'Input.Name':'CI B Small'},{scopeId:a.id});
await save(values,{'Input.Name':'CI B Large'},{scopeId:a.id});
await save(values,{'Input.Name':'CI B Small'},{scopeId:a.id,expected:200});
const small=await row(values,'CI B Small',a.id),large=await row(values,'CI B Large',a.id);
await save(values,{'Input.Name':'CI B Large Edited'},{scopeId:a.id,editId:large.id});
assert.equal((await row(values,'CI B Large Edited',a.id)).id,large.id,'edit preserves attribute value ID');
let h=await page('/admin/products/create');
assert.equal((await request('/admin/products/create',{'Input.PersianName':'CI B Product','Input.Slug':'ci-b-product','Input.Sku':'CI-B-PRODUCT','Input.RetailPriceToman':'100','Input.CategoryIds':child.id,'Input.BrandId':b.id,__RequestVerificationToken:token(h)})).status,302);
h=await page('/admin/products',{q:'CI-B-PRODUCT'});let match=h.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);assert.ok(match);const productId=match[1];
await save(specs,{'Input.Name':'CI B Capacity','Input.Value':'5','Input.Unit':'L'},{scopeId:productId});
const spec=await row(specs,'CI B Capacity',productId);
await save(specs,{'Input.Name':'CI B Capacity','Input.Value':'6','Input.Unit':'L'},{scopeId:productId,editId:spec.id});
await save(specs,{'Input.Name':'CI B Capacity','Input.Value':'8','Input.Unit':'L'},{scopeId:productId,expected:200});
let vh=await page(assignment,{scopeId:productId});const variantId=field(vh,'VariantId');
const assignmentData=[['ScopeId',productId],['VariantId',variantId],['Revision',field(vh,'Revision')],['__RequestVerificationToken',token(vh)]];
assert.equal((await request(assignment,[...assignmentData,['ValueIds',small.id],['ValueIds',large.id]])).status,200,'one value per definition');
assert.equal((await request(assignment,[...assignmentData,['ValueIds',small.id]])).status,302,'valid attribute assignment');
vh=await page(assignment,{scopeId:productId,variantId});assert.match(vh,new RegExp(`<option[^>]*(?:selected="selected"[^>]*value="${small.id}"|value="${small.id}"[^>]*selected="selected")`),'selected value persisted');
await transition(values,'CI B Small','archive','archived',a.id);
await transition(values,'CI B Small','restore','inactive',a.id);
await transition(values,'CI B Small','activate','published',a.id);
h=await page('/admin/products',{q:'CI-B-PRODUCT'});match=h.match(/<tr data-product-id="(\d+)" data-status="([^"]+)">([\s\S]*?)<\/tr>/);
assert.equal((await request('/admin/products?handler=Transition',{id:productId,revision:field(match[3],'revision'),action:'publish',__RequestVerificationToken:token(h)})).status,302);
async function details(status){const r=await fetch(base+'/api/catalog/ci-b-product');assert.equal(r.status,status);return status===200?await r.json():null;}
let p=await details(200);assert.equal(p.specifications[0].value,'6');assert.equal(p.specifications[0].unit,'L');
await transition(specs,'CI B Capacity','archive','archived',productId);p=await details(200);assert.deepEqual(p.specifications,[]);
await transition(specs,'CI B Capacity','restore','inactive',productId);await transition(specs,'CI B Capacity','activate','published',productId);assert.equal((await details(200)).specifications[0].value,'6');
await transition(cat,'CI B Child','archive','archived');await details(404);
await transition(cat,'CI B Child','restore','inactive');await transition(cat,'CI B Child','activate','published');await details(200);
console.log('PASS: 006-B category hierarchy/cycle, brand, scoped attribute values, variant selection, specs, archive/restore and real storefront');
