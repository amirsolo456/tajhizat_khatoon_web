// Display-only countdown from server UTC. Never changes the order, inventory
// or authoritative expiry. No request or automatic cancellation on zero.
const clocks=[...document.querySelectorAll('[data-reservation-clock]')].map(element=>({
    element,remaining:element.querySelector('[data-reservation-remaining]'),ended:element.querySelector('[data-reservation-ended]'),
    deadline:Date.parse(element.dataset.expires),serverNow:Date.parse(element.dataset.serverNow),started:performance.now()
})).filter(c=>c.remaining&&Number.isFinite(c.deadline)&&Number.isFinite(c.serverNow));
const fa=value=>String(value).padStart(2,'0').replace(/[0-9]/g,d=>'۰۱۲۳۴۵۶۷۸۹'[Number(d)]);
function tick(){
    let active=false;
    for(const c of clocks){
        const seconds=Math.max(0,Math.ceil((c.deadline-c.serverNow-(performance.now()-c.started))/1000));
        c.remaining.textContent=fa(Math.floor(seconds/3600))+':'+fa(Math.floor(seconds%3600/60))+':'+fa(seconds%60);
        if(seconds>0)active=true;
        else if(c.ended)c.ended.hidden=false;
    }
    if(!active&&timer!==null){clearInterval(timer);timer=null;}
}
let timer=clocks.length?setInterval(tick,1000):null;
tick();
