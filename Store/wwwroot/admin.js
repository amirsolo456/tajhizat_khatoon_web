// Admin-only component behavior. Public storefront never loads this script.
const normalizeAdminOption = value => value.trim().toLocaleLowerCase('fa').replace(/[يى]/g, 'ی').replace(/ك/g, 'ک');
const adminMultiSelects = new WeakMap();

// Keep the real server-rendered named select as the only posted value. The
// checkbox UI is a progressive enhancement, including after a workspace tab swap.
function enhanceAdminMultiSelects(root) {
    for (const select of root.querySelectorAll('.admin-field select[multiple]')) {
        if (adminMultiSelects.has(select)) continue;
        const field = select.closest('.admin-field');
        const label = field.querySelector('label');
        const searchField = field.querySelector('.admin-select-search');
        const helper = field.querySelector('[data-multi-select-help]');
        if (!label || !helper || !select.id) continue;

        const group = document.createElement('div');
        group.className = 'admin-multi-select';
        group.setAttribute('role', 'group');
        label.id = select.id + '-label';
        group.setAttribute('aria-labelledby', label.id);
        group.setAttribute('aria-describedby', select.id + '-help');
        helper.id = select.id + '-help';
        helper.textContent = 'با لمس یا کلیک هر گزینه، آن را انتخاب یا حذف کنید.';

        const summary = document.createElement('div');
        summary.className = 'admin-multi-summary';
        summary.setAttribute('aria-live', 'polite');
        const choices = document.createElement('div');
        choices.className = 'admin-multi-options';
        const empty = document.createElement('small');
        empty.className = 'admin-multi-empty';
        empty.textContent = 'گزینه‌ای مطابق جستجو پیدا نشد.';
        const error = document.createElement('small');
        error.className = 'validation admin-multi-error';
        error.id = select.id + '-error';
        error.setAttribute('role', 'alert');
        error.hidden = true;
        error.textContent = 'حداقل یک دسته را انتخاب کنید.';
        group.append(summary, choices, empty, error);

        const rows = [...select.options].map((option, index) => {
            const row = document.createElement('label');
            row.className = 'admin-multi-option';
            const check = document.createElement('input');
            check.type = 'checkbox';
            check.id = select.id + '-choice-' + index;
            check.disabled = option.disabled || select.disabled;
            check.checked = option.selected;
            row.htmlFor = check.id;
            const name = document.createElement('span');
            name.textContent = option.textContent.trim();
            row.append(check, name);
            choices.append(row);
            check.addEventListener('change', () => {
                option.selected = check.checked;
                select.dispatchEvent(new Event('change', { bubbles: true }));
            });
            return { option, row, check, name };
        });

        function render(query = normalizeAdminOption(field.querySelector('.admin-select-search')?.value ?? '')) {
            const selected = rows.filter(({option}) => option.selected);
            summary.replaceChildren();
            if (selected.length === 0) summary.textContent = 'هنوز گزینه‌ای انتخاب نشده است.';
            else {
                const count = document.createElement('span');
                count.textContent = selected.length.toLocaleString('fa-IR') + ' انتخاب:';
                summary.append(count);
                for (const {name} of selected) {
                    const chip = document.createElement('span');
                    chip.className = 'admin-multi-chip';
                    chip.textContent = name.textContent;
                    summary.append(chip);
                }
            }
            let visible = 0;
            for (const {option, row, check, name} of rows) {
                check.checked = option.selected;
                row.hidden = Boolean(query && !option.selected && !normalizeAdminOption(name.textContent).includes(query));
                if (!row.hidden) visible++;
            }
            empty.hidden = visible > 0;
            if (selected.length > 0) {
                error.hidden = true;
                group.removeAttribute('aria-invalid');
                group.setAttribute('aria-describedby', helper.id);
            }
        }

        select.after(group);
        if (searchField) {
            searchField.id = select.id + '-search';
            label.htmlFor = searchField.id;
        } else if (rows.length) label.htmlFor = rows[0].check.id;
        select.hidden = true;
        // The native required constraint still blocks empty submission. Prevent
        // focus on its hidden control and send focus to the visible choices.
        select.addEventListener('invalid', event => {
            event.preventDefault();
            error.hidden = false;
            group.setAttribute('aria-invalid', 'true');
            group.setAttribute('aria-describedby', helper.id + ' ' + error.id);
            const first = rows.find(({row,check}) => !row.hidden && !check.disabled);
            (first?.check ?? field.querySelector('.admin-select-search'))?.focus();
        });
        select.addEventListener('change', () => render());
        adminMultiSelects.set(select, render);
        render();
    }
}

// Price fields alone get a formatted, unnamed text editor; only the hidden
// invariant decimal is posted. Without JS the original native number remains.
const normalizeAdminPrice = value => value.replace(/[۰-۹٠-٩]/g, digit =>
    String(digit.charCodeAt(0) - (digit >= '۰' ? 0x06f0 : 0x0660)))
    .replace(/٫/g, '.').replace(/[,٬\s]/g, '');
const adminPriceUnits = value => {
    // All supported Toman price controls have at most one decimal (one rial).
    // No Number conversion: even the largest signed 64-bit rial is exact.
    if (!/^\d+(?:\.\d)?$/.test(value)) return null;
    const [whole, fraction = '0'] = value.split('.');
    return BigInt(whole) * 10n + BigInt(fraction);
};
const formatAdminPrice = value => {
    if (!/^\d*(?:\.\d*)?$/.test(value)) return value;
    const [whole, ...fraction] = value.split('.');
    return whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',') +
        (fraction.length ? '.' + fraction[0] : '');
};
function enhanceAdminPrices(root) {
    for (const field of root.querySelectorAll('input[type="number"][data-admin-price][name]')) {
        const name = field.name;
        const minimum = adminPriceUnits(field.min), maximum = adminPriceUnits(field.max);
        const step = adminPriceUnits(field.step);
        // Current shared component uses 0.1. Preserve the native fallback
        // for an unsupported constraint instead of weakening validation.
        if (minimum === null || maximum === null || step === null || step <= 0n) continue;
        const original = normalizeAdminPrice(field.getAttribute('value') ?? field.value);
        const canonical = document.createElement('input');
        canonical.type = 'hidden';
        canonical.name = name;
        canonical.disabled = field.disabled;
        field.removeAttribute('name');
        field.type = 'text';
        field.inputMode = 'decimal';
        field.autocomplete = 'off';
        field.dir = 'ltr';
        field.after(canonical);
        function update(restoreSelection = false) {
            const raw = field.value;
            const start = normalizeAdminPrice(raw.slice(0, field.selectionStart ?? raw.length)).length;
            const end = normalizeAdminPrice(raw.slice(0, field.selectionEnd ?? raw.length)).length;
            const direction = field.selectionDirection;
            const normalized = normalizeAdminPrice(raw);
            const formatted = formatAdminPrice(normalized);
            const units = adminPriceUnits(normalized);
            let error = '';
            if (normalized !== '') {
                if (units === null) error = 'مبلغ معتبر با حداکثر یک رقم اعشار وارد کنید.';
                else if (units < minimum || units > maximum) error = 'مبلغ خارج از محدوده مجاز است.';
                else if ((units - minimum) % step !== 0n) error = 'مبلغ با دقت مجاز وارد نشده است.';
            }
            field.setCustomValidity(error);
            // Invalid input is preserved visibly, never posted as a different amount.
            canonical.value = !error && units !== null
                ? normalized.replace(/^0+(?=\d)/, '') : '';
            if (raw !== formatted) field.value = formatted;
            if (restoreSelection) {
                function position(count) {
                    if (count === 0) return 0;
                    let seen = 0;
                    for (let i = 0; i < formatted.length; i++) {
                        if (formatted[i] !== ',' && ++seen === count) return i + 1;
                    }
                    return formatted.length;
                }
                field.setSelectionRange(position(start), position(end), direction || 'none');
            }
        }
        field.value = original;
        field.defaultValue = formatAdminPrice(original);
        update();
        canonical.defaultValue = canonical.value;
        field.addEventListener('input', () => update(true));
        // Deleting next to a grouping comma removes the neighboring digit
        // rather than endlessly deleting/reinserting the separator.
        field.addEventListener('beforeinput', event => {
            if (field.readOnly || field.disabled || field.selectionStart !== field.selectionEnd) return;
            const pos = field.selectionStart;
            const back = event.inputType === 'deleteContentBackward' && field.value[pos - 1] === ',';
            const forward = event.inputType === 'deleteContentForward' && field.value[pos] === ',';
            if (!back && !forward) return;
            event.preventDefault();
            field.setRangeText('', back ? pos - 2 : pos, back ? pos : pos + 2, 'start');
            field.dispatchEvent(new Event('input', { bubbles: true }));
        });
        field.form?.addEventListener('reset', () => setTimeout(() => update(), 0));
    }
}
enhanceAdminPrices(document);

enhanceAdminMultiSelects(document);
document.addEventListener('input', event => {
    const search = event.target.closest('.admin-select-search');
    if (!search) return;
    const select = document.getElementById(search.dataset.target);
    if (!(select instanceof HTMLSelectElement)) return;
    const query = normalizeAdminOption(search.value);
    const render = adminMultiSelects.get(select);
    if (render) {
        render(query);
        return;
    }
    for (const option of select.options) {
        option.hidden = Boolean(query && option.value && !option.selected && !normalizeAdminOption(option.textContent).includes(query));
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
