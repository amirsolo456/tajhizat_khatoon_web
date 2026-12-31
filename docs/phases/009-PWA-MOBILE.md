# Installed Khatoon web app (PWA)
 
The ordinary mobile browser retains the existing storefront header and layout. The five-tab glass navigation appears only on a narrow device in standalone display mode (including Safari's navigator.standalone), without changing catalog, checkout, payment or SMS. No installation banner, automatic modal, website-owned install CTA or beforeinstallprompt interception is present.
 
## Installation
- Use the canonical HTTPS storefront and Chrome/Edge's browser-owned Install app / Add to Home Screen option when offered. The browser determines eligibility and availability.
- On iPhone/iPad open the site in Safari, use Share > Add to Home Screen, choose Open as Web App where offered, and confirm.
- The manifest has a stable same-origin id and scope, standalone display, Persian RTL metadata, 192/512 PNG icons and separate padded maskable 512 PNG. The 180 PNG Apple touch icon and manifest icons are derived from the exact committed default Khatoon WebP (not another logo). Updating the DB logo does not automatically change OS-installed icon caches; regenerate bundled icons when changing app identity.
- Installed app opens the same live catalog/database. Browser and installed app may have separate cookie storage, especially iOS: login again normally if needed, never copy cookies or tokens. Cart and session use the existing server behavior.
 
## Safety and offline behavior
- The root service worker uses network-only for public GET document navigations and a tiny static Persian 503 offline message only on public home, product, catalog and category/brand pages. It has no CacheStorage, no precache, no cached HTML or personal data, no offline order/checkout, no request replay, and never handles API, authentication, payment, cart, order, customer or admin routes or POST.
- Native install availability requires HTTPS, or secure localhost during development. Verify /manifest.webmanifest (application/manifest+json), icon paths, /sw.js (JavaScript, no-cache) and the existing HTTPS site after planned deployment.
- No migration, DB data or external provider setting changes are required.
 
## Verification
- Chrome CDP checks actual manifest, icon dimensions, registration/control and empty CacheStorage, normal mobile browser layout, narrow standalone emulation with real account/cart/category/social paths and focus/close/RTL geometry. Cold slow-network 390px checks are run in both modes with a held media request. Tests don't claim a real iPhone or Android installation; after release, test real devices with browser-owned install flow.
- Official criteria and browser UI: https://web.dev/articles/install-criteria ; https://developer.mozilla.org/en-US/docs/Web/Progressive_web_apps/Guides/Making_PWAs_installable ; https://developer.mozilla.org/en-US/docs/Web/Progressive_web_apps/How_to/Create_a_standalone_app
