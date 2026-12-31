// Home-only progressive enhancement. Links, search and scrolling work without JS.
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const visible = () => document.visibilityState === 'visible';
const hero = document.querySelector('[data-hero-carousel]');
const showcase = document.querySelector('[data-home-showcase]');
if (hero) {
    const slides = [...hero.querySelectorAll('[data-hero-slide]')];
    const dots = [...hero.querySelectorAll('[data-hero-dot]')];
    const controls = hero.querySelector('[data-hero-controls]');
    const pause = hero.querySelector('[data-hero-pause]');
    let index = 0, paused = false, interacting = false;
    function show(i) {
        index = (i + slides.length) % slides.length;
        if (showcase) showcase.dataset.bannerIndex = String(index);
        slides.forEach((s, n) => { s.hidden = n !== index; });
        dots.forEach((d, n) => d.setAttribute('aria-current', String(n === index)));
    }
    controls.hidden = slides.length < 2;
    dots.forEach((d, i) => d.addEventListener('click', () => { show(i); paused=true; updatePause(); }));
    function updatePause() {
        pause.setAttribute('aria-pressed', String(paused));
        pause.setAttribute('aria-label', paused ? 'پخش اسلایدر' : 'توقف اسلایدر');
        pause.textContent = paused ? '▶' : 'Ⅱ';
    }
    pause.addEventListener('click', () => { paused = !paused; updatePause(); });
    hero.addEventListener('pointerenter', () => interacting = true);
    hero.addEventListener('pointerleave', () => interacting = false);
    setInterval(() => {
        if (!paused && !interacting && !reduced.matches && visible() && !hero.contains(document.activeElement)) show(index+1);
    }, 5000);
}
const categories = document.querySelector('[data-category-carousel]');
if (categories) {
    const track = categories.querySelector('[data-category-track]');
    const controls = categories.querySelector('[data-category-controls]');
    const slides = [...track.children];
    let interacting = false, manualUntil = 0;
    const perPage = () => Math.max(1, Math.round((track.clientWidth + parseFloat(getComputedStyle(track).columnGap)) / ((slides[0]?.getBoundingClientRect().width || 1) + parseFloat(getComputedStyle(track).columnGap))));
    const max = () => Math.max(0, track.scrollWidth-track.clientWidth);
    const step = direction => {
        if (!slides.length || max()<2) return;
        const pageWidth = (slides[0].getBoundingClientRect().width + parseFloat(getComputedStyle(track).columnGap))*perPage();
        let target = Math.abs(track.scrollLeft) + direction*pageWidth;
        if (direction > 0 && Math.abs(track.scrollLeft) >= max()-3) target=0;
        if (direction < 0 && Math.abs(track.scrollLeft)<3) target=max();
        track.scrollTo({left: -Math.max(0, Math.min(max(),target)), behavior: reduced.matches ? 'instant' : 'smooth'});
    };
    const manual = direction => { manualUntil=Date.now()+15000; step(direction); };
    controls.querySelector('[data-category-prev]').addEventListener('click', () => manual(-1));
    controls.querySelector('[data-category-next]').addEventListener('click', () => manual(1));
    categories.addEventListener('pointerenter', () => interacting=true);
    categories.addEventListener('pointerleave', () => interacting=false);
    track.addEventListener('pointerdown', () => manualUntil=Date.now()+15000);
    track.addEventListener('wheel', () => manualUntil=Date.now()+15000, {passive:true});
    const update = () => { controls.hidden=max()<2; };
    new ResizeObserver(update).observe(track);
    update();
    setInterval(() => {
        if (visible()&&!reduced.matches&&!interacting&&Date.now()>manualUntil&&!categories.contains(document.activeElement)) step(1);
    }, 6000);
}

// Reveal the large featured cards once as they enter the viewport. No hidden
// markup or scroll listeners: if JS/animation is unavailable all cards stay visible.
if ('IntersectionObserver' in window && typeof Element.prototype.animate === 'function' && !reduced.matches) {
    const cards = [...document.querySelectorAll('.home-featured-card')];
    const running = new Map();
    const observer = new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            const card = entry.target;
            observer.unobserve(card);
            if (reduced.matches || card.contains(document.activeElement)) continue;
            const rect = card.getBoundingClientRect();
            // Keep the entire moving card within the page, including at 320px.
            const gutter = Math.max(0, Math.min(rect.left, document.documentElement.clientWidth - rect.right) - 2);
            const distance = Math.min(64, gutter);
            const x = cards.indexOf(card) % 2 === 0 ? distance : -distance;
            const animation = card.animate([
                {transform: `translate(${x}px, 16px)`, opacity: .18},
                {transform: 'translate(0px, 0px)', opacity: 1}
            ], {duration: 580, easing: 'cubic-bezier(.18,.72,.24,1)'});
            running.set(card, animation);
            const clear = () => running.delete(card);
            animation.onfinish = clear;
            animation.oncancel = clear;
        }
    }, {threshold: .12});
    for (const card of cards) {
        // Already visible content should never disappear on initial load.
        if (card.getBoundingClientRect().top >= document.documentElement.clientHeight) observer.observe(card);
        card.addEventListener('focusin', () => { observer.unobserve(card); running.get(card)?.cancel(); });
    }
    reduced.addEventListener('change', () => {
        if (!reduced.matches) return;
        observer.disconnect();
        for (const animation of running.values()) animation.cancel();
        running.clear();
    });
}
