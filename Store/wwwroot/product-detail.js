// Progressive enhancement; selection and pricing continue to use existing server handlers.
const form=document.querySelector('[data-detail-quote]');
if(form){
    const select=form.querySelector('[data-variant-native]');
    const options=form.querySelector('[data-variant-options]');
    const quote=form.querySelector('[data-detail-quote-button]');
    const quantity=form.querySelector('#quantity');
    const add=form.querySelector('#add-to-cart');
    const steps=[...form.querySelectorAll('[data-detail-step]')];
    const stock=Number(form.dataset.detailStock);
    let submitting=false;
    const sync=()=>{
        const n=quantity.valueAsNumber, valid=Number.isInteger(n)&&n>=1&&n<=2147483647;
        add.disabled=!valid||stock<=0||n>stock;
        for(const b of steps){b.disabled=!valid||(b.dataset.detailStep==='-1'?n<=1:n>=Math.min(stock,2147483647));}
    };
    if(select&&options){
        select.hidden=true;form.querySelector('[data-variant-label]').hidden=true;
        options.hidden=false;
        options.querySelectorAll('[data-detail-variant]').forEach(button=>button.addEventListener('click',()=>{
            if(submitting||select.value===button.dataset.detailVariant)return;
            // Do not change the submitted SKU behind an invalid quantity or stale displayed quote.
            if(!quantity.reportValidity())return;
            select.value=button.dataset.detailVariant;form.requestSubmit(quote);
        }));
    }
    steps.forEach(button=>{
        button.hidden=false;
        button.addEventListener('click',()=>{
            if(submitting)return;
            if(button.dataset.detailStep==='-1')quantity.stepDown();else quantity.stepUp();
            sync();form.requestSubmit(quote);
        });
    });
    quantity.addEventListener('input',sync);
    form.addEventListener('submit',event=>{
        if(submitting){event.preventDefault();return;}
        submitting=true;form.setAttribute('aria-busy','true');
    });
    window.addEventListener('pageshow',()=>{
        submitting=false;form.removeAttribute('aria-busy');
        if(select&&options){const shown=options.querySelector('[aria-pressed=true]');if(shown)select.value=shown.dataset.detailVariant;}
        sync();
    });
    sync();
}
const tabs=document.querySelector('[data-detail-tabs]');
if(tabs){
    const list=tabs.querySelector('[role=tablist]');
    const buttons=[...list.querySelectorAll('[data-detail-tab]')];
    const panels=[...tabs.querySelectorAll('[data-detail-panel]')];
    function activate(name,focus=false){
        const selected=buttons.find(b=>b.dataset.detailTab===name);
        if(!selected)return;
        buttons.forEach(b=>{b.setAttribute('aria-selected',String(b===selected));b.tabIndex=b===selected?0:-1;});
        panels.forEach(p=>{p.hidden=p.dataset.detailPanel!==name;p.setAttribute('role','tabpanel');p.setAttribute('aria-labelledby','detail-tab-'+p.dataset.detailPanel);});
        if(focus)selected.focus({preventScroll:true});
    }
    list.hidden=false;
    activate(tabs.dataset.defaultTab);
    buttons.forEach((b,i)=>{
        b.addEventListener('click',()=>activate(b.dataset.detailTab));
        b.addEventListener('keydown',e=>{
            let next;
            if(e.key==='ArrowLeft')next=(i+1)%buttons.length;
            if(e.key==='ArrowRight')next=(i+buttons.length-1)%buttons.length;
            if(e.key==='Home')next=0;if(e.key==='End')next=buttons.length-1;
            if(next!==undefined){e.preventDefault();activate(buttons[next].dataset.detailTab,true);}
        });
    });
    document.querySelectorAll('[data-detail-tab-link]').forEach(link=>link.addEventListener('click',e=>{
        activate(link.dataset.detailTabLink); // native anchor then scrolls to the now-visible panel
    }));
}
