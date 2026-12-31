// Shared header height keeps each existing decorative scene continuous under
// the same frosted toolbar, while its ordinary flow reserves the navigation space.
const sharedHeader=document.querySelector('.home-header');
if(sharedHeader){
    const sync=()=>document.body.style.setProperty('--home-header-cover',sharedHeader.getBoundingClientRect().height+'px');
    sync();
    if(typeof ResizeObserver==='function')new ResizeObserver(sync).observe(sharedHeader);
    window.addEventListener('resize',sync,{passive:true});
}

// Native details keeps links and POST logout usable without script. Close on
// outside interaction, Escape or keyboard focus leaving the disclosure.
for(const menu of document.querySelectorAll('[data-store-account-menu],[data-store-category-menu]')){
    const summary=menu.querySelector('summary');
    const closeOutside=event=>{
        if(menu.open&&!menu.contains(event.target))menu.open=false;
    };
    document.addEventListener('pointerdown',closeOutside,true);
    document.addEventListener('click',closeOutside,true);
    document.addEventListener('focusin',event=>{
        if(menu.open&&!menu.contains(event.target))menu.open=false;
    });
    document.addEventListener('keydown',event=>{
        if(event.key==='Escape'&&menu.open){menu.open=false;summary.focus();}
    });
    window.addEventListener('pageshow',()=>{menu.open=false;});
    // Fit the compact category panel inside the viewport even when the summary is
    // near the left/right edge in narrow RTL layouts. Native details remains usable.
    const panel=menu.querySelector('[data-category-menu-panel]');
    if(panel){
        const fit=()=>{
            if(!menu.open)return;
            panel.style.removeProperty('--category-menu-shift');
            const r=panel.getBoundingClientRect(),width=document.documentElement.clientWidth;
            const shift=r.left<8?8-r.left:r.right>width-8?width-8-r.right:0;
            if(shift)panel.style.setProperty('--category-menu-shift',shift+'px');
        };
        menu.addEventListener('toggle',fit);
        window.addEventListener('resize',fit,{passive:true});
    }
}

// A configured uploaded thumbnail takes priority. A missing file uses the safe
// existing icon without fetching alternative remote artwork.
for(const image of document.querySelectorAll('[data-category-menu-image]')){
    const fallback=image.parentElement?.querySelector('.category-menu-image-fallback');
    const onMissing=()=>{image.hidden=true;if(fallback)fallback.hidden=false;};
    const onLoaded=()=>{image.hidden=false;if(fallback)fallback.hidden=true;};
    image.addEventListener('error',onMissing);
    image.addEventListener('load',onLoaded);
    if(image.complete){if(image.naturalWidth>0)onLoaded();else onMissing();}
}

// The official seal remains the only badge. If its external image fails,
// retain the same official verification link as readable text, not a copied badge.
for(const link of document.querySelectorAll('[data-trust-seal]')){
    const image=link.querySelector('img');
    if(!image)continue;
    const update=()=>{link.dataset.trustSealState=image.complete&&image.naturalWidth>0?'loaded':'unavailable';};
    image.addEventListener('load',update);
    image.addEventListener('error',update);
    if(image.complete)update();
}
