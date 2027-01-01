// Progressive enhancement for the admin product editor only.
// The server-rendered Razor routes, validation, authorization and antiforgery remain authoritative.
(() => {
    const workspace = document.querySelector('[data-product-workspace]');
    if (!workspace || !window.fetch || !window.DOMParser || !window.history?.pushState) return;

    const panel = workspace.querySelector('[data-product-panel]');
    const tabs = Array.from(workspace.querySelectorAll('[data-product-tab]'));
    const feedback = workspace.querySelector('[data-product-feedback]');
    const productId = workspace.dataset.productId;
    if (!panel || !feedback || !tabs.length || !productId) return;

    let currentUrl = location.href;
    let busy = false;
    let dirtyForms = new Set();
    let unsavedValidation = Boolean(panel.querySelector('.validation-summary-errors, .field-validation-error'));
    const warning = 'تغییرات ذخیره‌نشده در این بخش وجود دارد. بدون ذخیره ادامه می‌دهید؟';

    function showFeedback(message, error = false) {
        feedback.hidden = !message;
        feedback.textContent = message;
        feedback.dataset.error = String(error);
    }

    function hasUnsavedChanges(exceptForm = null) {
        return unsavedValidation && !exceptForm ||
            [...dirtyForms].some(form => form !== exceptForm && panel.contains(form));
    }

    function guard(exceptForm = null) {
        return !hasUnsavedChanges(exceptForm) || window.confirm(warning);
    }

    function productRoute(url, postedScopeId = null) {
        if (url.origin !== location.origin) return false;
        const path = url.pathname.toLowerCase().replace(/\/$/, '');
        if (path === '/admin/products/edit/' + productId ||
            path === '/admin/media/product/' + productId ||
            path === '/admin/media/video/' + productId) return true;
        if (['/admin/products/variants', '/admin/products/specifications', '/admin/products/attributes'].includes(path))
            return (url.searchParams.get('scopeId') ?? postedScopeId) === productId;
        // The tier page verifies variant ownership; the response must still match this product.
        return path === '/admin/pricing/tiers';
    }

    function setBusy(value) {
        busy = value;
        panel.setAttribute('aria-busy', String(value));
        // Prevent duplicate saves or edits while the server is processing a request.
        if ('inert' in panel) panel.inert = value;
    }

    function setActive(key) {
        workspace.dataset.activeTab = key;
        for (const tab of tabs) {
            const active = tab.dataset.productTab === key;
            tab.setAttribute('aria-selected', String(active));
            tab.tabIndex = active ? 0 : -1;
        }
        panel.setAttribute('aria-labelledby', 'product-tab-' + key);
    }

    async function load(url, {
        method = 'GET', body = null, push = true, focus = 'panel'
    } = {}) {
        if (busy) return false;
        setBusy(true);
        showFeedback(method === 'POST' ? 'در حال ذخیره…' : 'در حال بارگیری بخش…');
        try {
            const response = await fetch(url.href, {
                method, body,
                credentials: 'same-origin',
                headers: { Accept: 'text/html' },
                cache: 'no-store'
            });

            if (!response.ok) {
                showFeedback(
                    response.status === 401 || response.status === 403
                        ? 'نشست مدیریت معتبر نیست. صفحه را تازه‌سازی کنید.'
                        : method === 'POST'
                            ? 'ذخیره تأیید نشد. پیام خطا و اطلاعات فرم را بررسی کنید.'
                            : 'بارگیری این بخش ممکن نشد. دوباره تلاش کنید.',
                    true
                );
                return false;
            }

            // Do not insert unexpected or cross-product HTML. For legitimate server redirects
            // (e.g. login or archived product), navigate normally instead.
            const finalUrl = new URL(response.url, location.href);
            if (finalUrl.origin !== location.origin) {
                showFeedback('پاسخ غیرمنتظره‌ای دریافت شد.', true);
                return false;
            }
            const nextDocument = new DOMParser().parseFromString(await response.text(), 'text/html');
            const nextWorkspace = nextDocument.querySelector('[data-product-workspace]');
            const nextPanel = nextWorkspace?.querySelector('[data-product-panel]');
            const nextKey = nextWorkspace?.dataset.activeTab;
            if (!nextWorkspace || !nextPanel || nextWorkspace.dataset.productId !== productId ||
                !tabs.some(tab => tab.dataset.productTab === nextKey)) {
                if (response.redirected) {
                    // The write was already sent; never POST it again.
                    dirtyForms.clear();
                    unsavedValidation = false;
                    location.assign(finalUrl.href);
                    return false;
                }
                showFeedback('این بخش قابل نمایش در ویرایش محصول نیست.', true);
                return false;
            }

            // For a validation POST response, keep the original GET address rather than
            // turning a handler-only POST URL into a history entry.
            const destination = method === 'POST' && !response.redirected ? currentUrl : finalUrl.href;
            if (destination !== location.href) {
                if (push) history.pushState({ productWorkspace: productId }, '', destination);
                else history.replaceState({ productWorkspace: productId }, '', destination);
            }
            currentUrl = destination;

            const nextName = nextWorkspace.querySelector('[data-product-name]');
            const name = workspace.querySelector('[data-product-name]');
            if (nextName && name) name.textContent = nextName.textContent;
            document.title = nextDocument.title;
            panel.replaceChildren(...Array.from(nextPanel.childNodes, node => document.importNode(node, true)));
            enhanceAdminMultiSelects(panel);
            enhanceAdminPrices(panel);
            dirtyForms.clear();
            unsavedValidation = Boolean(panel.querySelector('.validation-summary-errors, .field-validation-error'));
            setActive(nextKey);
            showFeedback('');
            setBusy(false);
            if (focus === 'tab') {
                const active = tabs.find(tab => tab.dataset.productTab === nextKey);
                active?.focus({ preventScroll: true });
                active?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
            } else {
                panel.focus({ preventScroll: true });
            }
            return true;
        } catch {
            // A network failure during a write may be ambiguous. Never retry a mutation automatically.
            showFeedback(method === 'POST'
                ? 'نتیجه ارسال مشخص نیست؛ پیش از ارسال مجدد، وضعیت این بخش را تازه‌سازی و بررسی کنید.'
                : 'ارتباط با سرور برقرار نشد. دوباره تلاش کنید.', true);
            return false;
        } finally {
            setBusy(false);
        }
    }

    // Only ordinary same-product editor links are intercepted. Open in a new tab,
    // copy link, and direct URLs keep their original native behavior.
    workspace.addEventListener('click', event => {
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey ||
            event.shiftKey || event.altKey) return;
        const anchor = event.target.closest('a[href]');
        if (!anchor || anchor.target && anchor.target !== '_self' || anchor.hasAttribute('download')) return;
        const isTab = anchor.hasAttribute('data-product-tab');
        if (!isTab && !panel.contains(anchor)) return;
        const url = new URL(anchor.href, location.href);
        if (!productRoute(url)) return;
        event.preventDefault();
        if (busy || url.href === currentUrl || !guard()) return;
        void load(url, { focus: isTab ? 'tab' : 'panel' });
    });

    workspace.addEventListener('keydown', event => {
        const tab = event.target.closest('[data-product-tab]');
        if (!tab || busy) return;
        const index = tabs.indexOf(tab);
        let next;
        // The visual row is RTL, so ArrowLeft advances to the next item.
        if (event.key === 'ArrowLeft') next = (index + 1) % tabs.length;
        else if (event.key === 'ArrowRight') next = (index - 1 + tabs.length) % tabs.length;
        else if (event.key === 'Home') next = 0;
        else if (event.key === 'End') next = tabs.length - 1;
        else if (event.key === ' ' || event.key === 'Enter') {
            event.preventDefault();
            tab.click();
            return;
        } else return;
        event.preventDefault();
        for (const item of tabs) item.tabIndex = -1;
        tabs[next].tabIndex = 0;
        tabs[next].focus();
    });

    function markDirty(event) {
        const field = event.target;
        if (!panel.contains(field) || field.matches('.admin-select-search, [type=hidden]')) return;
        const form = field.closest('form');
        if (form && form.method.toLowerCase() !== 'get') dirtyForms.add(form);
    }
    panel.addEventListener('input', markDirty);
    panel.addEventListener('change', markDirty);

    // Registered after admin.js. A confirmed archive action re-submits through the existing
    // confirmation dialog first; a cancelled action never reaches fetch.
    document.addEventListener('submit', event => {
        const form = event.target;
        if (event.defaultPrevented || !panel.contains(form) || !(form instanceof HTMLFormElement)) return;
        const submitter = event.submitter;
        const url = new URL(submitter?.hasAttribute('formaction') ? submitter.formAction : form.action, location.href);
        const method = (submitter?.hasAttribute('formmethod') ? submitter.formMethod : form.method).toUpperCase();
        if (method !== 'GET' && method !== 'POST') return;
        if ((submitter?.formTarget || form.target) && (submitter?.formTarget || form.target) !== '_self') return;

        let data;
        try { data = new FormData(form, submitter); } catch { data = new FormData(form); }
        if (method === 'GET') {
            url.search = '';
            for (const [key, value] of data) if (typeof value === 'string') url.searchParams.append(key, value);
        }
        const postedScopeId = method === 'POST' ? (data.get('ScopeId') ?? data.get('scopeId')) : null;
        if (!productRoute(url, postedScopeId)) return;
        event.preventDefault();
        if (busy || !guard(method === 'POST' ? form : null)) return;

        // Preserve the actual Razor Page handler, antiforgery token, and input names.
        // Multipart uploads must remain FormData; ordinary forms retain URL encoding.
        const enctype = submitter?.hasAttribute('formenctype') ? submitter.formEnctype : form.enctype;
        const body = method === 'GET' ? null :
            enctype === 'multipart/form-data' ? data : new URLSearchParams(data);
        void load(url, { method, body });
    });

    window.addEventListener('popstate', () => {
        if (busy || !guard()) {
            history.pushState({ productWorkspace: productId }, '', currentUrl);
            return;
        }
        const url = new URL(location.href);
        if (productRoute(url)) {
            void load(url, { push: false }).then(success => {
                if (!success && location.href !== currentUrl)
                    history.replaceState({ productWorkspace: productId }, '', currentUrl);
            });
        } else {
            // A normal browser navigation outside the editor must remain a full navigation.
            location.reload();
        }
    });

    window.addEventListener('beforeunload', event => {
        if (!hasUnsavedChanges()) return;
        event.preventDefault();
        event.returnValue = '';
    });
})();
