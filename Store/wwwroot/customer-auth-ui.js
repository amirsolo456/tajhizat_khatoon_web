// Preserve the native OTP POST, antiforgery, cookie and redirect as the only authority.
document.querySelectorAll('[data-customer-auth-form]').forEach(form=>{
    let pending=false;
    const step=form.closest('[data-auth-step]').dataset.authStep;
    const button=form.querySelector('button[type="submit"]');
    const label=form.querySelector('[data-auth-button-text]');
    const status=form.querySelector('[data-auth-submit-status]');
    const code=step==='verify'?form.querySelector('[name="Code"]'):null;
    const initial=label.textContent, initiallyDisabled=button.disabled;
    form.addEventListener('submit',event=>{
        if(pending||initiallyDisabled){event.preventDefault();return;}
        pending=true;form.setAttribute('aria-busy','true');
        button.disabled=true;
        if(code)code.readOnly=true;
        label.textContent=step==='verify'?'در حال بررسی کد…':'در حال درخواست کد…';
        status.textContent=label.textContent;
    });
    if(code&&typeof form.requestSubmit==='function'){
        // Input (including paste/autofill) only: never submit on page load or retry a failed code.
        const complete=event=>{
            if(pending||button.disabled||event.isComposing)return;
            if(/^[0-9۰-۹٠-٩]{6}$/.test(code.value))form.requestSubmit(button);
        };
        code.addEventListener('input',complete);
        code.addEventListener('change',complete);
        code.addEventListener('compositionend',complete);
    }
    window.addEventListener('pageshow',event=>{
        pending=false;form.removeAttribute('aria-busy');button.disabled=initiallyDisabled;
        if(code){code.readOnly=false;if(event.persisted)code.value='';}
        label.textContent=initial;status.textContent='';
    });
});
const resend=document.querySelector('[data-auth-resend-seconds]');
if(resend){
    const initial=Math.max(0,Number(resend.dataset.authResendSeconds)||0);
    const started=performance.now(), digits=new Intl.NumberFormat('fa-IR',{useGrouping:false,minimumIntegerDigits:2});
    const wait=resend.querySelector('[data-auth-resend-wait]'),countdown=resend.querySelector('[data-auth-countdown]'),link=resend.querySelector('[data-auth-resend-link]');
    function render(){
        const remaining=Math.max(0,initial-Math.floor((performance.now()-started)/1000));
        wait.hidden=remaining===0;link.hidden=remaining>0;
        countdown.textContent=digits.format(Math.floor(remaining/60))+':'+digits.format(remaining%60);
        if(remaining===0&&timer!==undefined)clearInterval(timer);
    }
    let timer=setInterval(render,1000);render();
}
