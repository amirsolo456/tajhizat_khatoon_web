import assert from 'node:assert/strict';

if (process.env.KHATOON_INTEGRATION_TEST !== 'disposable-ci')
  throw new Error('Run only against the disposable CI database.');
const base = 'http://127.0.0.1:5187';
const cookies = new Map();
async function request(path, fields) {
  const headers = {};
  if (cookies.size) headers.cookie = [...cookies].map(([key, value]) => key + '=' + value).join('; ');
  const options = {headers, redirect: 'manual'};
  if (fields) {
    options.method = 'POST';
    options.body = new URLSearchParams(fields);
  }
  const response = await fetch(base + path, options);
  for (const cookie of response.headers.getSetCookie()) {
    const [pair] = cookie.split(';');
    const equals = pair.indexOf('=');
    const key = pair.slice(0, equals);
    const value = pair.slice(equals + 1);
    if (value) cookies.set(key, value);
    else cookies.delete(key);
  }
  return response;
}
function token(html) {
  const match = html.match(/<input[^>]*name="__RequestVerificationToken"[^>]*value="([^"]+)"/);
  assert.ok(match, 'CSRF token must be rendered');
  return match[1];
}
let response = await request('/admin');
assert.equal(response.status, 302);
assert.match(response.headers.get('location') ?? '', /\/account\/login/i);
response = await request('/account/login');
assert.equal(response.status, 200);
const loginToken = token(await response.text());
response = await request('/account/login', {
  'Input.Email': process.env.AdminBootstrap__Email,
  'Input.Password': process.env.AdminBootstrap__Password,
  '__RequestVerificationToken': loginToken
});
assert.equal(response.status, 302, 'valid administrator login');
response = await request('/admin');
assert.equal(response.status, 200, 'dashboard authorized');
if (process.env.KHATOON_VERIFY_EXISTING_DRAFT === 'true') {
  response = await request('/admin/products?q=CI-TEST');
  assert.equal(response.status, 200);
  assert.ok((await response.text()).includes('CI-TEST'), 'legacy draft preserved');
  response = await request('/product/ci-draft');
  assert.equal(response.status, 404, 'legacy draft remains private');
  console.log('PASS: existing administrator can log in and existing draft survived migration');
  process.exit(0);
}
response = await request('/admin/products/create');
assert.equal(response.status, 200, 'create form authorized');
let html = await response.text();
let csrf = token(html);
const category = html.match(/<option value="(\d+)"/);
assert.ok(category, 'active category option exists');
const draft = {
  'Input.PersianName': 'CI draft',
  'Input.Slug': 'ci-draft',
  'Input.Sku': 'CI-TEST',
  'Input.RetailPriceToman': '123456',
  'Input.CategoryId': category[1],
  '__RequestVerificationToken': csrf
};
response = await request('/admin/products/create', {...draft, 'Input.CategoryId': '0'});
assert.equal(response.status, 200, 'invalid category rejected');
response = await request('/admin/products/create', draft);
assert.equal(response.status, 302, 'draft saved');
response = await request('/product/ci-draft');
assert.equal(response.status, 404, 'draft is not publicly visible');
response = await request('/admin/products?q=CI-TEST');
assert.equal(response.status, 200);
html = await response.text();
assert.ok(html.includes('CI-TEST'), 'admin search finds the draft');
response = await request('/admin/products/create', draft);
assert.equal(response.status, 200, 'duplicate draft rejected');
response = await request('/admin');
assert.equal(response.status, 200);
html = await response.text();
csrf = token(html);
response = await request('/account/logout', {'__RequestVerificationToken': csrf});
assert.equal(response.status, 302, 'CSRF-protected logout');
response = await request('/admin');
assert.equal(response.status, 302, 'admin session removed after logout');
console.log('PASS: database-backed admin auth, draft validation, search, visibility and logout');
