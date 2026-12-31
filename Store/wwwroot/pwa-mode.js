// Runs before the stylesheet, so an installed iOS web app does not flash browser navigation.
(() => {
    const mode=matchMedia('(display-mode:standalone)');
    const sync=()=>{
        const standalone=mode.matches||navigator.standalone===true;
        document.documentElement.toggleAttribute('data-pwa-standalone',standalone);
        const viewport=document.querySelector('meta[name=viewport]');
        if(viewport)viewport.content='width=device-width, initial-scale=1'+(standalone?', viewport-fit=cover':'');
    };
    sync();mode.addEventListener?.('change',sync);window.addEventListener('pageshow',sync);
})();
