// Native antiforgery forms remain authoritative; prevent accidental repeat submission during navigation.
const forms=[...document.querySelectorAll('.cart-page form[method="post"]')];
let pending=false;
forms.forEach(form=>form.addEventListener('submit',event=>{
    if(pending){event.preventDefault();return;}
    pending=true;form.setAttribute('aria-busy','true');
    const status=form.querySelector('[data-cart-progress]');
    if(status)status.textContent='در حال به‌روزرسانی سبد خرید';
    // Do not disable the submitter or change its formaction: browser sends the existing handler.
}));
window.addEventListener('pageshow',()=>{
    pending=false;
    forms.forEach(form=>{
        form.removeAttribute('aria-busy');
        const status=form.querySelector('[data-cart-progress]');if(status)status.textContent='';
    });
});
