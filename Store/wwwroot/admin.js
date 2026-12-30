// Admin-only component behavior. Public storefront never loads this script.
document.addEventListener('input', event => {
    const search = event.target.closest('.admin-select-search');
    if (!search) return;
    const select = document.getElementById(search.dataset.target);
    if (!(select instanceof HTMLSelectElement)) return;
    const normalize = value => value.trim().toLocaleLowerCase('fa').replace(/[يى]/g, 'ی').replace(/ك/g, 'ک');
    const query = normalize(search.value);
    for (const option of select.options) {
        option.hidden = Boolean(query && option.value && !option.selected && !normalize(option.textContent).includes(query));
    }
});
const confirmation=document.getElementById('admin-confirmation');
const confirmed=new WeakSet();
let pending=null;
function resolveConfirmation(confirmedAction){
    const current=pending;
    pending=null;
    if(confirmation.open)confirmation.close(confirmedAction?'confirm':'cancel');
    if(!current)return;
    if(confirmedAction&&current.button.form===current.form){
        confirmed.add(current.button);current.form.requestSubmit(current.button);
    }else current.button.focus();
}
document.addEventListener('submit',event=>{
    if(confirmation&&event.target.closest('#admin-confirmation')===confirmation){
        event.preventDefault();
        resolveConfirmation(event.submitter?.value==='confirm');
        return;
    }
    const button=event.submitter,action=button?.dataset.confirm;
    if(!action)return;
    if(confirmed.has(button)){confirmed.delete(button);return;}
    event.preventDefault();
    if(!(confirmation instanceof HTMLDialogElement)||typeof confirmation.showModal!=='function'){
        if(window.confirm(action)){confirmed.add(button);event.target.requestSubmit(button);}
        return;
    }
    if(confirmation.open)return;
    pending={form:event.target,button};
    confirmation.querySelector('[data-modal-message]').textContent=action;
    confirmation.returnValue='cancel';
    confirmation.showModal();
});
confirmation?.addEventListener('cancel',event=>{
    event.preventDefault();
    resolveConfirmation(false);
});
