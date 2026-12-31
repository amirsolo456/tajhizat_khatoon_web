// Progressive suggestions using only the bounded, published-catalog API.
for(const form of document.querySelectorAll('[data-store-search]')){
    const input=form.querySelector('input[name=q]'),panel=form.querySelector('[data-search-suggestions]');
    const list=panel.querySelector('[data-search-options]'),status=panel.querySelector('[data-search-status]');
    let timer,request,revision=0,active=-1,options=[],composing=false;
    input.setAttribute('role','combobox');
    input.setAttribute('aria-autocomplete','list');
    input.setAttribute('aria-controls',list.id);
    input.setAttribute('aria-expanded','false');
    function clearActive(){
        active=-1;
        input.removeAttribute('aria-activedescendant');
        for(const option of options)option.setAttribute('aria-selected','false');
    }
    function clearOptions(){
        clearActive();options=[];list.replaceChildren();
    }
    function close(){
        revision++;clearTimeout(timer);request?.abort();request=null;
        panel.hidden=true;input.setAttribute('aria-expanded','false');
        clearOptions();status.textContent='';
    }
    function show(message){
        panel.hidden=false;input.setAttribute('aria-expanded','true');status.textContent=message;
    }
    function option(href,title,subtitle,thumbnail){
        const anchor=document.createElement('a');
        anchor.href=href;anchor.id=list.id+'-'+options.length;
        anchor.className='store-search-option';anchor.setAttribute('role','option');
        anchor.setAttribute('aria-selected','false');anchor.tabIndex=-1;
        if(thumbnail){
            const image=document.createElement('img');image.src=thumbnail;image.alt='';image.width=42;image.height=42;image.loading='lazy';anchor.append(image);
        }
        const text=document.createElement('span');text.className='store-search-option-text';
        const label=document.createElement('span');label.textContent=title;text.append(label);
        if(subtitle){const small=document.createElement('small');small.textContent=subtitle;text.append(small);}
        anchor.append(text);list.append(anchor);options.push(anchor);
        return anchor;
    }
    function validThumbnail(value){
        if(typeof value!=='string')return null;
        try{
            const url=new URL(value,location.origin);
            return url.origin===location.origin&&url.pathname.startsWith('/media/')?url.pathname+url.search:null;
        }catch{return null;}
    }
    async function fetchSuggestions(query,requestedRevision){
        if(requestedRevision!==revision||!form.contains(document.activeElement)||form.closest('[hidden]'))return;
        const controller=new AbortController();request=controller;
        show('در حال جستجو…');
        try{
            const url=new URL('/api/catalog',location.origin);
            url.searchParams.set('q',query);url.searchParams.set('pageSize','5');
            const response=await fetch(url,{headers:{Accept:'application/json'},signal:controller.signal});
            if(!response.ok)throw new Error('Search unavailable');
            const rows=await response.json();
            if(requestedRevision!==revision||input.value.trim()!==query||form.closest('[hidden]'))return;
            if(!Array.isArray(rows))throw new Error('Invalid result');
            clearOptions();
            for(const row of rows.slice(0,5)){
                if(!row||typeof row.slug!=='string'||!row.slug||typeof row.name!=='string'||!row.name)continue;
                // Build text nodes, never HTML from catalog data.
                option('/product/'+encodeURIComponent(row.slug),row.name,row.category?.name,validThumbnail(row.cardImage?.thumbnailUrl));
            }
            if(options.length===0){show('محصولی با این عبارت پیدا نشد.');return;}
            const all=new URL('/products',location.origin);all.searchParams.set('q',query);
            option(all.pathname+all.search,'مشاهده همه نتایج جستجو',null,null).classList.add('store-search-all');
            show('پیشنهادهای جستجو');
        }catch(error){
            if(error.name==='AbortError'||requestedRevision!==revision)return;
            clearOptions();show('پیشنهادها در دسترس نیستند؛ جستجو همچنان امکان‌پذیر است.');
        }finally{if(request===controller)request=null;}
    }
    function schedule(){
        close();
        const q=input.value.trim();
        if(composing||q.length<2)return;
        const current=revision;
        timer=setTimeout(()=>void fetchSuggestions(q,current),250);
    }
    input.addEventListener('input',schedule);
    input.addEventListener('focus',()=>{if(panel.hidden)schedule();});
    input.addEventListener('compositionstart',()=>{composing=true;close();});
    input.addEventListener('compositionend',()=>{composing=false;schedule();});
    input.addEventListener('keydown',event=>{
        if(composing||event.isComposing)return;
        if(event.key==='Escape'&&!panel.hidden){event.preventDefault();close();return;}
        if(panel.hidden||!options.length)return;
        if(event.key==='ArrowDown'||event.key==='ArrowUp'){
            event.preventDefault();
            const delta=event.key==='ArrowDown'?1:-1;
            const next=active<0?(delta===1?0:options.length-1):(active+delta+options.length)%options.length;
            clearActive();active=next;
            const selected=options[active];selected.setAttribute('aria-selected','true');
            input.setAttribute('aria-activedescendant',selected.id);
            selected.scrollIntoView({block:'nearest'});
        }else if(event.key==='Enter'&&active>=0){
            event.preventDefault();options[active].click();
        }
    });
    document.addEventListener('pointerdown',event=>{if(!form.contains(event.target))close();});
    document.addEventListener('focusin',event=>{if(!form.contains(event.target))close();});
    window.addEventListener('pagehide',close);
    window.addEventListener('pageshow',close);
}
