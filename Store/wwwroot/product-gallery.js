document.querySelectorAll('[data-product-gallery="true"]').forEach(gallery=>{
    const stage=gallery.querySelector('[data-gallery-stage]');
    if(!stage)return;
    const buttons=gallery.querySelectorAll('.gallery-select');
    buttons.forEach(button=>button.addEventListener('click',()=>{
        const title=button.dataset.galleryAlt||'';
        let media;
        // A video is not fetched by thumbnail rendering; selecting it creates the player.
        if(button.dataset.galleryVideo){
            media=document.createElement('video');
            media.src=button.dataset.galleryVideo;media.poster=button.dataset.galleryPoster;
            media.controls=true;media.preload='metadata';media.playsInline=true;
            media.setAttribute('aria-label',title);
        }else{
            media=document.createElement('img');
            media.src=button.dataset.galleryImage;media.alt=title;media.className='product-image product-image--detail';media.width=640;media.height=640;media.decoding='async';
        }
        const previous=stage.querySelector('video');
        if(previous){previous.pause();previous.removeAttribute('src');previous.load();}
        stage.replaceChildren(media);
        if(media.tagName==='VIDEO')media.play().catch(()=>{});
        buttons.forEach(b=>b.setAttribute('aria-pressed',String(b===button)));
    }));
});
