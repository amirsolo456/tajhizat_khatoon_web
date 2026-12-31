// Shared header height keeps each existing decorative scene continuous under
// the same frosted toolbar, while its ordinary flow reserves the navigation space.
const sharedHeader=document.querySelector('.home-header');
if(sharedHeader){
    const sync=()=>document.body.style.setProperty('--home-header-cover',sharedHeader.getBoundingClientRect().height+'px');
    sync();
    if(typeof ResizeObserver==='function')new ResizeObserver(sync).observe(sharedHeader);
    window.addEventListener('resize',sync,{passive:true});
}
