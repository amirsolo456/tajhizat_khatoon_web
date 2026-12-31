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
const accountMenu=document.querySelector('[data-store-account-menu]');
if(accountMenu){
    const summary=accountMenu.querySelector('summary');
    const closeOutside=event=>{
        if(accountMenu.open&&!accountMenu.contains(event.target))accountMenu.open=false;
    };
    document.addEventListener('pointerdown',closeOutside,true);
    document.addEventListener('click',closeOutside,true);
    document.addEventListener('focusin',event=>{
        if(accountMenu.open&&!accountMenu.contains(event.target))accountMenu.open=false;
    });
    document.addEventListener('keydown',event=>{
        if(event.key==='Escape'&&accountMenu.open){accountMenu.open=false;summary.focus();}
    });
    window.addEventListener('pageshow',()=>{accountMenu.open=false;});
}
