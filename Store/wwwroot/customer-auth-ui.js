// Display only. The existing native OTP POST, antiforgery, cookie and redirect remain authoritative.
document.querySelectorAll('[data-customer-auth-form]').forEach(form=>{
    let pending=false;
    const label=form.querySelector('[data-auth-button-text]');
    const status=form.querySelector('[data-auth-submit-status]');
    const initial=label.textContent;
    form.addEventListener('submit',event=>{
        if(pending){event.preventDefault();return;}
        pending=true;form.setAttribute('aria-busy','true');
        label.textContent=form.closest('[data-auth-step]').dataset.authStep==='verify'?'در حال بررسی کد…':'در حال درخواست کد…';
        status.textContent=label.textContent;
    });
    window.addEventListener('pageshow',()=>{
        pending=false;form.removeAttribute('aria-busy');label.textContent=initial;status.textContent='';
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
