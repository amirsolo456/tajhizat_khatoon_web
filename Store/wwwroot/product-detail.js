// Progressive enhancement: fetch the same server-rendered quote fragment, never calculate currency in JavaScript.
const form=document.querySelector('[data-detail-quote]');
if(form){
    const select=form.querySelector('[data-variant-native]');
    const options=form.querySelector('[data-variant-options]');
    const quote=form.querySelector('[data-detail-quote-button]');
    const quantity=form.querySelector('#quantity');
    const add=form.querySelector('#add-to-cart');
    const steps=[...form.querySelectorAll('[data-detail-step]')];
    const variant=form.querySelector('#variantId');
    const status=form.querySelector('[data-detail-quote-status]');
    const stockBadge=document.querySelector('.detail-stock');
    const stockLabel=stockBadge.querySelector('[data-detail-stock-label]');
    const stockDisplay=form.querySelector('[data-detail-available]');
    let live=form.querySelector('[data-detail-live-quote]');
    const pageVariant=live.dataset.detailVariantId;
    let stock=Number(live.dataset.detailStock),minimum=Number(live.dataset.detailMinimum),quotedQuantity=live.dataset.detailQuoteValid==='true'?Number(live.dataset.detailQuantity):null;
    let submitting=false,loading=false,sequence=0,controller,timer;
    const valid=()=>Number.isInteger(quantity.valueAsNumber)&&quantity.valueAsNumber>=minimum&&quantity.valueAsNumber<=2147483647;
    const sync=()=>{
        const n=quantity.valueAsNumber,ok=valid();
        add.disabled=submitting||loading||!ok||quotedQuantity!==n||stock<minimum||n>stock;
        for(const b of steps){b.disabled=submitting||!ok||(b.dataset.detailStep==='-1'?n<=minimum:n>=Math.min(stock,2147483647));}
    };
    function cancel(){
        sequence++;clearTimeout(timer);controller?.abort();controller=null;
        loading=false;live.removeAttribute('aria-busy');
    }
    function updateUrl(n){
        const url=new URL(location.href);url.searchParams.set('quantity',String(n));url.searchParams.set('variantId',pageVariant);url.searchParams.delete('quoteFragment');
        history.replaceState(history.state,'',url);
    }
    async function requestQuote(delay=0){
        cancel();delete live.dataset.quoteSettled;
        if(!valid()){quotedQuantity=null;live.dataset.quoteStale='true';status.textContent='حداقل تعداد سفارش '+minimum.toLocaleString('fa-IR')+' عدد است.';sync();return;}
        const n=quantity.valueAsNumber,revision=sequence;
        loading=true;live.dataset.quoteStale='true';live.setAttribute('aria-busy','true');status.textContent='در حال محاسبه قیمت…';sync();
        timer=setTimeout(async()=>{
            controller=new AbortController();
            const url=new URL(location.href);url.searchParams.set('quoteFragment','1');url.searchParams.set('variantId',pageVariant);url.searchParams.set('quantity',String(n));
            try{
                const response=await fetch(url,{signal:controller.signal,credentials:'same-origin',cache:'no-store',headers:{Accept:'text/html'}});
                if(!response.ok&&response.status!==400)throw new Error('quote response');
                const doc=new DOMParser().parseFromString(await response.text(),'text/html');
                const next=doc.querySelector('[data-detail-live-quote]');
                if(!next||next.dataset.detailVariantId!==pageVariant||Number(next.dataset.detailQuantity)!==n)throw new Error('quote mismatch');
                if(revision!==sequence||quantity.valueAsNumber!==n)return;
                const replacement=document.importNode(next,true);
                // Only cross-fade a spinner that actually became visible, never flash
                // one for an already completed fast response.
                const spinner=live.querySelector('.detail-quote-spinner');
                if(spinner&&Number(getComputedStyle(spinner).opacity)>.08)replacement.dataset.quoteSettled='true';
                live.replaceWith(replacement);live=replacement;
                stock=Number(live.dataset.detailStock);form.dataset.detailStock=live.dataset.detailStock;
                minimum=Number(live.dataset.detailMinimum);quantity.min=String(minimum);
                form.querySelector('[data-detail-minimum-value]').textContent=live.dataset.detailMinimumText;
                stockBadge.classList.toggle('detail-in-stock',stock>=minimum);stockBadge.classList.toggle('detail-out-of-stock',stock<minimum);
                stockLabel.textContent=live.dataset.detailStockLabel;stockDisplay.textContent=live.dataset.detailStockText;
                quotedQuantity=live.dataset.detailQuoteValid==='true'?n:null;
                status.textContent='';if(quotedQuantity!==null)updateUrl(n);
            }catch(error){
                if(revision!==sequence||error.name==='AbortError')return;
                quotedQuantity=null;status.textContent='محاسبه قیمت انجام نشد. دوباره محاسبه کنید.';
            }finally{
                if(revision===sequence){loading=false;live.removeAttribute('aria-busy');sync();}
            }
        },delay);
    }
    if(select&&options){
        select.hidden=true;form.querySelector('[data-variant-label]').hidden=true;
        options.hidden=false;
        options.querySelectorAll('[data-detail-variant]').forEach(button=>button.addEventListener('click',()=>{
            if(submitting||select.value===button.dataset.detailVariant)return;
            if(!quantity.reportValidity())return;
            select.value=button.dataset.detailVariant;form.requestSubmit(quote);
        }));
    }
    steps.forEach(button=>{
        button.hidden=false;
        button.addEventListener('click',()=>{
            if(submitting)return;
            if(button.dataset.detailStep==='-1')quantity.stepDown();else quantity.stepUp();
            requestQuote();
        });
    });
    quantity.addEventListener('input',()=>{if(!submitting)requestQuote(175);});
    form.addEventListener('submit',event=>{
        if(submitting){event.preventDefault();return;}
        if(event.submitter===quote&&variant.value===pageVariant){event.preventDefault();requestQuote();return;}
        if(event.submitter===add&&(loading||!valid()||quotedQuantity!==quantity.valueAsNumber)){
            event.preventDefault();requestQuote();return;
        }
        // Native Quote POST for a different variant and native Add are preserved.
        cancel();submitting=true;form.setAttribute('aria-busy','true');
    });
    window.addEventListener('pageshow',()=>{
        submitting=false;form.removeAttribute('aria-busy');
        if(select&&options){const shown=options.querySelector('[aria-pressed=true]');if(shown)select.value=shown.dataset.detailVariant;}
        if(valid()&&quotedQuantity!==quantity.valueAsNumber)requestQuote();else sync();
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
    activate(location.hash==='#product-reviews'?'reviews':tabs.dataset.defaultTab);
    window.addEventListener('hashchange',()=>{if(location.hash==='#product-reviews')activate('reviews');});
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
