// Native modal navigation on narrow screens. Without JS, the links remain ordinary routes.
(() => {
    const mobile=matchMedia('(max-width:700px)'), reduced=matchMedia('(prefers-reduced-motion: reduce)');
    if(typeof HTMLDialogElement==='undefined'||typeof HTMLDialogElement.prototype.showModal!=='function')return;
    const standalone=()=>document.documentElement.hasAttribute('data-pwa-standalone');
    let active=null,opener=null,closing=null,oldOverflow='',socialObserver=null;
    const setExpanded=(id,value)=>document.querySelectorAll('[data-mobile-open="'+id+'"]').forEach(a=>a.setAttribute('aria-expanded',String(value)));
    const unlock=()=>{document.documentElement.style.overflow=oldOverflow;};
    function clean(dialog,restore=true){
        clearTimeout(closing);closing=null;delete dialog.dataset.closing;
        socialObserver?.disconnect();socialObserver=null;
        dialog.querySelectorAll('[data-mobile-social-entered]').forEach(x=>delete x.dataset.mobileSocialEntered);
        setExpanded(dialog.id,false);
        if(dialog.open)dialog.close();
        if(active===dialog){active=null;unlock();}
        const target=opener;opener=null;
        if(restore&&target?.isConnected&&target.getClientRects().length)target.focus({preventScroll:true});
    }
    function close(immediate=false,restore=true){
        if(!active)return;
        const dialog=active;
        if(immediate||reduced.matches){clean(dialog,restore);return;}
        if(closing)return;
        dialog.dataset.closing='true';
        closing=setTimeout(()=>clean(dialog,restore),225);
    }
    function motion(dialog){
        if(reduced.matches||typeof IntersectionObserver!=='function')return;
        socialObserver=new IntersectionObserver(entries=>{
            for(const e of entries)if(e.isIntersecting&&e.intersectionRatio>=.2){
                socialObserver?.unobserve(e.target);e.target.dataset.mobileSocialEntered='true';
            }
        },{root:dialog.querySelector('.mobile-dialog-scroll'),threshold:.2});
        dialog.querySelectorAll('[data-mobile-social]').forEach(card=>socialObserver.observe(card));
    }
    function show(id,trigger){
        if(!mobile.matches||!standalone())return;
        const dialog=document.getElementById(id);
        if(!(dialog instanceof HTMLDialogElement))return;
        if(active===dialog&&!closing)return;
        if(active){const previous=opener;clean(active,false);opener=previous;}
        else opener=trigger;
        if(!opener?.isConnected||!opener.getClientRects().length)opener=document.querySelector('.mobile-bottom-nav [data-mobile-open="'+id+'"]')||document.querySelector('.mobile-header-action');
        oldOverflow=document.documentElement.style.overflow;
        document.documentElement.style.overflow='hidden';
        try{dialog.showModal();}catch{unlock();opener=null;return;}
        active=dialog;setExpanded(id,true);
        const scroll=dialog.querySelector('.mobile-dialog-scroll');if(scroll)scroll.scrollTop=0;
        dialog.querySelector('[data-mobile-close]')?.focus({preventScroll:true});
        motion(dialog);
    }
    document.addEventListener('click',event=>{
        const trigger=event.target.closest?.('[data-mobile-open]');
        if(trigger&&mobile.matches&&standalone()&&!event.ctrlKey&&!event.metaKey&&!event.shiftKey&&!event.altKey&&event.button===0){
            event.preventDefault();show(trigger.dataset.mobileOpen,trigger);return;
        }
        if(!active)return;
        if(event.target.closest?.('[data-mobile-close]')){close();return;}
        if(event.target===active){
            const r=active.getBoundingClientRect();
            if(event.clientX<r.left||event.clientX>r.right||event.clientY<r.top||event.clientY>r.bottom)close();
        }
        const link=event.target.closest?.('a[href]');
        if(link&&active.contains(link)&&link.hash&&link.pathname===location.pathname&&link.origin===location.origin)close(true,false);
    });
    for(const dialog of document.querySelectorAll('.mobile-dialog')){
        dialog.addEventListener('cancel',e=>{e.preventDefault();close();});
        dialog.addEventListener('close',()=>{if(active===dialog)clean(dialog);});
    }
    mobile.addEventListener('change',()=>{if(!mobile.matches)close(true,false);});
    matchMedia('(display-mode:standalone)').addEventListener('change',()=>{if(!standalone())close(true,false);});
    reduced.addEventListener('change',()=>{if(reduced.matches&&closing)close(true);});
    window.addEventListener('pagehide',()=>close(true,false));
    const filter=document.querySelector('#mobile-category-filter');
    if(filter){
        const panel=document.querySelector('#mobile-categories'),rows=[...panel.querySelectorAll('[data-category-menu-slug]')],empty=panel.querySelector('[data-category-empty]');
        const norm=s=>s.normalize('NFKC').toLowerCase().replace(/ي/g,'ی').replace(/ك/g,'ک').replace(/[\u200c\u064b-\u065f]/g,'').trim();
        filter.addEventListener('input',()=>{
            const q=norm(filter.value),stack=[],included=new Set();
            for(const row of rows){
                const depth=Number(row.dataset.categoryTreeDepth);
                while(stack.length&&stack.at(-1).depth>=depth)stack.pop();
                const match=norm(row.textContent).includes(q),ancestor=stack.some(x=>x.match);
                if(match||ancestor){included.add(row);for(const parent of stack)included.add(parent.row);}
                stack.push({row,depth,match});
            }
            rows.forEach(row=>row.hidden=!included.has(row));
            empty.hidden=included.size>0;
        });
    }
})();
