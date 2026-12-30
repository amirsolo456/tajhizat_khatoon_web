// Home-only progressive enhancement. Links, search and scrolling work without JS.
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const visible = () => document.visibilityState === 'visible';
const hero = document.querySelector('[data-hero-carousel]');
if (hero) {
    const slides = [...hero.querySelectorAll('[data-hero-slide]')];
    const dots = [...hero.querySelectorAll('[data-hero-dot]')];
    const controls = hero.querySelector('[data-hero-controls]');
    const pause = hero.querySelector('[data-hero-pause]');
    let index = 0, paused = false, interacting = false;
    function show(i) {
        index = (i + slides.length) % slides.length;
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
