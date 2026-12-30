document.querySelectorAll('[data-product-gallery="true"]').forEach(gallery=>{
    const stage=gallery.querySelector('[data-gallery-stage]');
    if(!stage)return;
    const buttons=gallery.querySelectorAll('.gallery-select');
    buttons.forEach(button=>button.addEventListener('click',()=>{
        const image=document.createElement('img');image.src=button.dataset.galleryImage;
        image.alt=button.dataset.galleryAlt||'';image.width=640;image.height=640;image.decoding='async';
        stage.replaceChildren(image);buttons.forEach(b=>b.setAttribute('aria-pressed',String(b===button)));
    }));
});
