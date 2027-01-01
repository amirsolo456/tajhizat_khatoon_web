// Home-only progressive enhancement. Links, search and scrolling work without JS.
const reduced = matchMedia('(prefers-reduced-motion: reduce)');
const visible = () => document.visibilityState === 'visible';
const hero = document.querySelector('[data-hero-carousel]');
const showcase = document.querySelector('[data-home-showcase]');
// Decode only the first viewport for the initial gate; near cards are primed
// separately. Far-offscreen product images stay lazy and low priority.
// No wait for below-fold images, videos, external seals, or subsequent banners.
function decodeWithin(images, limit) {
    if (!images.length) return Promise.resolve();
    let timer;
    return Promise.race([
        Promise.all(images.map(image => {
            if (typeof image.decode !== 'function') return Promise.resolve();
            return image.decode().catch(() => {});
        })),
        new Promise(resolve => { timer = setTimeout(resolve, limit); })
    ]).finally(() => clearTimeout(timer));
}
const inViewport = element => {
    const rect = element.getBoundingClientRect();
    return rect.bottom > 0 && rect.top < document.documentElement.clientHeight &&
        rect.right > 0 && rect.left < document.documentElement.clientWidth;
};
// Actual intersection is separate from the near-viewport image prewarm.
// No decorative motion while the page is hidden or the target is offscreen.
const motionTargets = [hero, showcase, document.querySelector('[data-category-carousel]'),
    document.querySelector('.home-brands .brand-grid')].filter(Boolean);
const motionVisible = element => Boolean(element && visible() &&
    element.dataset.homeMotionVisible === 'true');
function updateMotion(element, intersecting) {
    const active = visible() && intersecting;
    if (!active && element.dataset.homeMotionVisible === 'true' && element.matches('[data-category-carousel]')) {
        const track = element.querySelector('[data-category-track]');
        // Cancel an in-flight decorative smooth scroll at its current position.
        if (track) track.scrollTo({left:track.scrollLeft, behavior:'instant'});
    }
    element.dataset.homeMotionVisible = String(active);
}
if ('IntersectionObserver' in window) {
    const motionObserver = new IntersectionObserver(entries => {
        for (const entry of entries) updateMotion(entry.target,
            entry.isIntersecting && entry.intersectionRatio > 0);
    }, {threshold:[0,.001]});
    for (const target of motionTargets) motionObserver.observe(target);
    document.addEventListener('visibilitychange', () => {
        for (const target of motionTargets) updateMotion(target, inViewport(target));
    });
}
// With no observer, the page is static; manual controls still work.
for (const target of motionTargets) updateMotion(target, false);
const firstScene = showcase?.querySelector('.home-showcase-image.is-current');
const criticalImages = [firstScene, ...document.querySelectorAll(
    '.home-categories img, .home-featured-card img, .home-products .product-card img, .home-tier-products .product-card img'
)].filter(image => image && image.getAttribute('src') && (image === firstScene || inViewport(image)));
const primeImage=image=>{
    image.loading='eager';
    image.dataset.homeImagePrimed='true';
    if(typeof image.decode==='function')void image.decode().then(()=>{image.dataset.homeImageDecoded='true';}).catch(()=>{});
};
for(const image of criticalImages)primeImage(image);
if('IntersectionObserver' in window){
    const prewarm=new IntersectionObserver(entries=>{
        for(const entry of entries)if(entry.isIntersecting){prewarm.unobserve(entry.target);primeImage(entry.target);}
    },{rootMargin:'360px 0px'});
    document.querySelectorAll('.home-featured-card img.product-image,.home-products .product-card img.product-image,.home-tier-products .product-card img.product-image,.home-brands .home-brand-tile img').forEach(image=>prewarm.observe(image));
}
document.documentElement.dataset.homeReady = 'pending';
const homeReady = decodeWithin(criticalImages, 1400).then(() => {
    document.documentElement.dataset.homeReady = 'true';
    document.dispatchEvent(new Event('khatoon:home-ready'));
});

if (hero) {
    const slides = [...hero.querySelectorAll('[data-hero-slide]')];
    const dots = [...hero.querySelectorAll('[data-hero-dot]')];
    const controls = hero.querySelector('[data-hero-controls]');
    const pause = hero.querySelector('[data-hero-pause]');
    const scenes = showcase ? [...showcase.querySelectorAll('[data-showcase-image]')] : [];
    let index = 0, desired = 0, paused = false, interacting = false, switching = false, manualUntil = 0;
    function render(i) {
        if(i!==index)hero.dataset.homeHeroSwitched='true';
        index = i;
        if (showcase) showcase.dataset.bannerIndex = String(index);
        slides.forEach((s, n) => { s.hidden = n !== index; });
        dots.forEach((d, n) => d.setAttribute('aria-current', String(n === index)));
    }
    async function ready(image) {
        if (!image) return false;
        if (!image.getAttribute('src')) image.src = image.dataset.sceneSource;
        let timer;
        try {
            const loaded = await Promise.race([image.decode().then(() => true),new Promise(resolve => timer=setTimeout(()=>resolve(false),10000))]);
            return loaded && image.naturalWidth > 0;
        } catch { return false; }
        finally { clearTimeout(timer); }
    }
    async function advance() {
        if (switching) return;
        switching = true;
        try {
            while (desired !== index) {
                const next = desired;
                const incoming = scenes[next], previous = scenes[index];
                // Keep the old image on screen until the entire next image is decoded.
                if (!await ready(incoming)) { if (desired === next) desired = index; continue; }
                if (desired !== next) continue;
                if (!previous || reduced.matches || !motionVisible(showcase)) {
                    incoming.classList.add('is-current');previous?.classList.remove('is-current');render(next);continue;
                }
                // Fade the new opaque image in above the old opaque image. Never lower
                // the outgoing opacity during transition: that creates a dark dip.
                incoming.classList.add('is-incoming');
                render(next);
                const animations = typeof incoming.getAnimations === 'function' ? incoming.getAnimations() : [];
                let timer;
                await Promise.race([Promise.all(animations.map(a=>a.finished.catch(()=>{}))),new Promise(resolve=>timer=setTimeout(resolve,1150))]);
                clearTimeout(timer);
                incoming.classList.add('is-current');incoming.classList.remove('is-incoming');previous.classList.remove('is-current');
            }
        } finally { switching = false; }
    }
    function show(i) {
        desired = (i + slides.length) % slides.length;
        if (scenes.length !== slides.length) {render(desired);return;}
        void advance();
    }
    controls.hidden = slides.length < 2;
    dots.forEach((d, i) => d.addEventListener('click', () => { show(i); manualUntil=Date.now()+15000; }));
    function updatePause() {
        pause.setAttribute('aria-pressed', String(paused));
        pause.setAttribute('aria-label', paused ? 'پخش اسلایدر' : 'توقف اسلایدر');
        pause.textContent = paused ? 'پخش اسلایدر' : 'توقف اسلایدر';
    }
    pause.addEventListener('click', () => { paused = !paused; updatePause(); });
    hero.addEventListener('pointerenter', () => interacting = true);
    hero.addEventListener('pointerleave', () => interacting = false);
    setInterval(() => {
        if (!paused && Date.now()>manualUntil && !interacting && !switching && !reduced.matches && motionVisible(hero) && inViewport(hero) && !hero.contains(document.activeElement)) show(index+1);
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
        if (motionVisible(categories)&&inViewport(track)&&!reduced.matches&&!interacting&&Date.now()>manualUntil&&!categories.contains(document.activeElement)) step(1);
    }, 6000);
}

// One-time entrance starts on actual viewport intersection, never waiting on
// offscreen media. A slow image keeps its own skeleton; the surrounding card is visible.
function revealCards(selector, featured) {
    if (!('IntersectionObserver' in window) || typeof Element.prototype.animate !== 'function' || reduced.matches) return;
    const cards = [...document.querySelectorAll(selector)];
    const running = new Map(), pending = new Set();
    function reveal(card, initial) {
        if (pending.has(card)) return;
        pending.add(card);
        const image = card.querySelector('img.product-image');
        const slow=image&&!image.dataset.homeImageDecoded&&!image.complete;
        const ready=initial?homeReady:Promise.resolve();
        void ready.then(() => {
            if (!pending.delete(card) || reduced.matches || !visible() ||
                !inViewport(card) || card.contains(document.activeElement)) return;
            let animation;
            if (featured) {
                const rect=card.getBoundingClientRect();
                const gutter=Math.max(0,Math.min(rect.left,document.documentElement.clientWidth-rect.right)-2);
                const x=Math.min(64,gutter)*(cards.indexOf(card)%2===0?1:-1);
                animation=card.animate([
                    {transform: `translate(${x}px, 16px)`,opacity:initial||slow ? .85 : .18},
                    {transform:'translate(0px, 0px)',opacity:1}
                ],{duration:580,easing:'cubic-bezier(.18,.72,.24,1)'});
            } else {
                const cols=getComputedStyle(card.parentElement).gridTemplateColumns.split(' ').length;
                const delay=(cards.indexOf(card)%Math.max(1,cols))*85;
                animation=card.animate([
                    {transform:'translateY(28px)',opacity:initial||slow ? .85 : .2},
                    {transform:'translateY(0px)',opacity:1}
                ],{duration:480,delay,easing:'cubic-bezier(.18,.72,.24,1)',fill:'backwards'});
            }
            card.dataset.homeEntered='true';
            running.set(card,animation);
            const clear=()=>{running.delete(card);observer.unobserve(card);};
            animation.onfinish=clear;animation.oncancel=clear;
        });
    }
    const observer=new IntersectionObserver(entries=>{
        for(const entry of entries)if(!entry.isIntersecting || entry.intersectionRatio===0)running.get(entry.target)?.cancel();
        const entering=entries.filter(e=>e.isIntersecting&&e.intersectionRatio>0).sort((a,b)=>cards.indexOf(a.target)-cards.indexOf(b.target));
        for(const entry of entering)if(entry.target.dataset.homeEntered!=='true')reveal(entry.target,false);
    },{threshold:[0,.12]});
    for(const card of cards){
        observer.observe(card);
        if(inViewport(card)) reveal(card,true);
        card.addEventListener('focusin',()=>{observer.unobserve(card);pending.delete(card);running.get(card)?.cancel();});
    }
    document.addEventListener('visibilitychange',()=>{
        if(!visible()){
            for(const animation of running.values())animation.cancel();
        }else if(!reduced.matches){
            for(const card of cards)if(card.dataset.homeEntered!=='true'&&inViewport(card))reveal(card,false);
        }
    });
    reduced.addEventListener('change',()=>{
        if(!reduced.matches)return;
        observer.disconnect();pending.clear();
        for(const animation of running.values())animation.cancel();
        running.clear();
    });
}
revealCards('.home-featured-card',true);
revealCards('.home-products .product-card',false);
revealCards('.home-tier-products .product-card',false);


// Below-fold social cards remain fully visible without JS. On mobile, give each
// card one gentle entrance as it enters the viewport. No links or click behavior
// are added, including for the deliberately inert "coming soon" cards.
const socialCards=[...document.querySelectorAll('.home-social-hub [data-social-platform]')];
const socialMobile=matchMedia('(max-width:760px)');
let socialObserver;
function prepareSocialMotion(){
    socialObserver?.disconnect();
    socialObserver=null;
    if(reduced.matches||!socialMobile.matches||!visible()||typeof IntersectionObserver!=='function'){
        for(const card of socialCards)card.classList.remove('social-entry-running');
        return;
    }
    socialObserver=new IntersectionObserver(entries=>{
        for(const entry of entries){
            const card=entry.target;
            if(!entry.isIntersecting||entry.intersectionRatio===0){
                card.classList.remove('social-entry-running');
                if(card.dataset.socialEntered==='true')socialObserver?.unobserve(card);
                continue;
            }
            if(entry.intersectionRatio<.2||card.dataset.socialEntered==='true'||reduced.matches||!socialMobile.matches||!visible())continue;
            card.dataset.socialEntered='true';
            card.classList.add('social-entry-running');
            const finish=event=>{
                if(event&&event.target!==card)return;
                card.classList.remove('social-entry-running');
                socialObserver?.unobserve(card);
                card.removeEventListener('animationend',finish);
                card.removeEventListener('animationcancel',finish);
            };
            card.addEventListener('animationend',finish);
            card.addEventListener('animationcancel',finish);
            setTimeout(()=>finish(),700);
        }
    },{threshold:[0,.2]});
    for(const card of socialCards)if(card.dataset.socialEntered!=='true')socialObserver.observe(card);
}
if(socialCards.length){
    prepareSocialMotion();
    reduced.addEventListener('change',prepareSocialMotion);
    socialMobile.addEventListener('change',prepareSocialMotion);
    document.addEventListener('visibilitychange',prepareSocialMotion);
}
