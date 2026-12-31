// Progressive visual feedback: native links/GET forms remain native, no intercepted
// navigation, no synthetic success state, no business/authentication changes.
(() => {
    const main = document.querySelector('[data-store-main]');
    const overlay = document.querySelector('[data-store-loading]');
    const status = document.querySelector('[data-store-loading-status]');
    if (!main || !overlay || !status) return;
    const wait = 180, maxWait = 10000;
    let showTimer, clearTimer, busyOwned = false, initialHome = false;
    function clearNavigation() {
        clearTimeout(showTimer);clearTimeout(clearTimer);
        initialHome = false;
        overlay.hidden = true;
        status.textContent = '';
        if (busyOwned) main.removeAttribute('aria-busy');
        busyOwned = false;
    }
    function routeKind(path) {
        if (path === '/') return 'home';
        if (path.startsWith('/product/')) return 'detail';
        if (path === '/cart') return 'cart';
        if (path.startsWith('/customer') || path.startsWith('/account/login')) return 'auth';
        if (path === '/products' || path.startsWith('/category/') || path.startsWith('/brand/')) return 'catalog';
        return 'generic';
    }
    function beginNavigation(url) {
        clearNavigation();
        if (document.visibilityState !== 'visible') return;
        overlay.dataset.loadingKind = routeKind(url.pathname.toLowerCase());
        const header = document.querySelector('body > header');
        const top = header ? Math.max(0, Math.min(innerHeight, header.getBoundingClientRect().bottom)) : 0;
        overlay.style.setProperty('--store-loading-top', `${Math.round(top)}px`);
        // Arm a CSS-delayed visual state while this document is still active;
        // browsers may suspend task timers once a native navigation starts.
        overlay.hidden = false;
        showTimer = setTimeout(() => {
            if (document.visibilityState !== 'visible' || overlay.hidden) return;
            if (!main.hasAttribute('aria-busy')) {main.setAttribute('aria-busy','true');busyOwned = true;}
            status.textContent = 'در حال بارگذاری صفحه…';
        }, wait);
        clearTimer = setTimeout(clearNavigation, maxWait);
    }
    function nativeUrl(href) {
        try {
            const url = new URL(href, location.href);
            if (!['http:','https:'].includes(url.protocol) || url.origin !== location.origin) return null;
            if (url.pathname === location.pathname && url.search === location.search) return null;
            return url;
        } catch { return null; }
    }
    document.addEventListener('click', event => {
        if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        const a = event.target instanceof Element ? event.target.closest('a[href]') : null;
        if (!a || a.hasAttribute('download') || (a.target && a.target !== '_self') || a.relList.contains('external')) return;
        const url = nativeUrl(a.href);
        if (url) queueMicrotask(() => { if (!event.defaultPrevented) beginNavigation(url); });
    });
    document.addEventListener('submit', event => {
        const form = event.target, submitter = event.submitter;
        if (!(form instanceof HTMLFormElement)) return;
        const method = submitter?.getAttribute('formmethod') || form.method;
        const target = submitter?.getAttribute('formtarget') || form.target;
        if (method.toLowerCase() !== 'get' || (target && target !== '_self')) return;
        // Unlike a click, a same-path search with changed fields is still a navigation.
        try {
            const url = new URL(submitter?.getAttribute('formaction') || form.action, location.href);
            if (url.origin === location.origin && ['http:','https:'].includes(url.protocol)) {
                queueMicrotask(() => { if (!event.defaultPrevented) beginNavigation(url); });
            }
        } catch { }
    });
    window.addEventListener('pagehide', clearNavigation);
    window.addEventListener('pageshow', event => {if (event.persisted || !initialHome) clearNavigation();});
    document.addEventListener('visibilitychange', () => {if (document.visibilityState === 'hidden') clearNavigation();});
    document.addEventListener('keydown', event => {if (event.key === 'Escape') clearNavigation();});

    // On a cold home visit reuse the existing delayed skeleton. A fast cache hit
    // remains invisible; the home decode deadline releases it even on slow/error.
    if (document.documentElement.dataset.homeReady === 'pending') {
        beginNavigation(new URL('/',location.href));
        initialHome = true;
        document.addEventListener('khatoon:home-ready', () => {
            if (initialHome) clearNavigation();
        }, {once:true});
        window.addEventListener('scroll',()=>{if(initialHome&&scrollY>innerHeight*.45)clearNavigation();},{passive:true});
    }

    // Only visible, genuinely unfinished catalog media gets a delayed placeholder.
    // Loaded/cached/failed images retain their real dimensions and original pixels.
    const mediaSelector = 'img.product-image, img.home-showcase-image, .brand-card img';
    const watchers = new Map();
    function finish(img) {
        const entry = watchers.get(img);
        if (entry) {clearTimeout(entry.timer);img.removeEventListener('load',entry.done);img.removeEventListener('error',entry.done);watchers.delete(img);}
        img.removeAttribute('data-store-image-loading');observer?.unobserve(img);
    }
    function watch(img) {
        if (!(img instanceof HTMLImageElement) || !img.matches(mediaSelector)) return;
        finish(img);
        if (img.complete) return;
        const entry = {timer:null,done:()=>finish(img)};
        watchers.set(img,entry);
        img.addEventListener('load',entry.done,{once:true});img.addEventListener('error',entry.done,{once:true});
        if (observer) observer.observe(img);else if (img.loading !== 'lazy') showMedia(img);
    }
    function showMedia(img) {
        const entry = watchers.get(img);
        if (!entry || entry.timer != null || img.complete) return;
        entry.timer = setTimeout(() => {if (img.isConnected&&!img.complete)img.dataset.storeImageLoading='true';else finish(img);},wait);
    }
    const observer = 'IntersectionObserver' in window ? new IntersectionObserver(entries => {
        for (const entry of entries) if (entry.isIntersecting) {observer.unobserve(entry.target);showMedia(entry.target);}
    }) : null;
    main.querySelectorAll(mediaSelector).forEach(watch);
    if ('MutationObserver' in window) new MutationObserver(records => {
        for (const record of records) {
            if (record.type === 'attributes') {watch(record.target);continue;}
            for (const node of record.removedNodes) if (node instanceof Element) {
                if (node.matches(mediaSelector) && !node.isConnected) finish(node);
                node.querySelectorAll(mediaSelector).forEach(img=>{if(!img.isConnected)finish(img);});
            }
            for (const node of record.addedNodes) if (node instanceof Element) {
                if (node.matches(mediaSelector)) watch(node);
                node.querySelectorAll(mediaSelector).forEach(watch);
            }
        }
    }).observe(main,{childList:true,subtree:true,attributes:true,attributeFilter:['src','srcset']});
})();
