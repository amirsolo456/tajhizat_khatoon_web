// Network-only worker; no cached HTML, assets, tokens, user data or offline operations.
// Only public GET navigations get a small static offline response. Sensitive URLs,
// API, mutation requests, external services and downloads remain untouched.
self.addEventListener('install',()=>self.skipWaiting());
self.addEventListener('activate',event=>event.waitUntil(self.clients.claim()));
self.addEventListener('fetch',event=>{
    const request=event.request,url=new URL(request.url);
    if(request.method!=='GET'||request.mode!=='navigate'||url.origin!==self.location.origin)return;
    const path=url.pathname.toLowerCase();
    const publicPage=path==='/'||path==='/products'||/^\/(product|category|brand)\/[^/]+\/?$/.test(path);
    if(!publicPage)return;
    event.respondWith(fetch(request,{cache:'no-store'}).catch(()=>new Response(
        '<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>خاتون | بدون اینترنت</title><body style="background:#1b2316;color:white;font:18px sans-serif;padding:32px;text-align:center"><h1>اتصال اینترنت برقرار نیست</h1><p>برای مشاهده قیمت و موجودی و انجام خرید، دوباره به اینترنت متصل شوید.</p><a style="color:#e6c46a" href="/">تلاش دوباره</a></body></html>',
        {status:503,headers:{'Content-Type':'text/html; charset=utf-8','Cache-Control':'no-store','X-Robots-Tag':'noindex'}})));
});
