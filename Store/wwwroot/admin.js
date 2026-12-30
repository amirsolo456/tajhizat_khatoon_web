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
document.addEventListener('submit', event => {
    const action = event.submitter?.dataset.confirm;
    if (action && !window.confirm(action)) event.preventDefault();
});
