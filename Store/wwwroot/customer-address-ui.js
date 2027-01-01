// Progressive enhancement of the server-rendered, validated province/city selects.
// Without JS all cities stay grouped by province, and the server rejects mismatches.
(() => {
    const province = document.querySelector('[data-address-province]');
    const city = document.querySelector('[data-address-city]');
    const search = document.querySelector('[data-address-city-search]');
    const wrap = document.querySelector('[data-address-city-search-wrap]');
    const status = document.querySelector('[data-address-city-status]');
    if (!province || !city || !search || !wrap || !status) return;
    const groups = new Map([...city.querySelectorAll('optgroup')].map(group =>
        [group.dataset.province, [...group.querySelectorAll("option")].map(option => ({value:option.value,label:option.textContent}))]));
    const normalize = value => value.trim().replace(/[يى]/g,'ی').replace(/ك/g,'ک').replace(/[\s\u200c-]+/g,'');
    function render(selected = city.value) {
        const choices = groups.get(province.value) ?? [];
        const query = normalize(search.value);
        const shown = choices.filter(option => option.value === selected || normalize(option.label).includes(query));
        const first = new Option(province.value ? 'انتخاب شهر' : 'ابتدا استان را انتخاب کنید', '');
        city.replaceChildren(first, ...shown.map(option => new Option(option.label, option.value)));
        city.value = choices.some(option => option.value === selected) ? selected : '';
        city.disabled = !province.value;
        search.disabled = !province.value;
        status.hidden = !province.value;
        status.textContent = shown.length ? shown.length.toLocaleString('fa-IR') + ' شهر قابل انتخاب' : 'شهری با این نام پیدا نشد.';
    }
    wrap.hidden = false;
    render(city.dataset.selectedCity ?? '');
    city.dataset.addressEnhanced='true';
    province.addEventListener('change', () => { search.value = ''; render(''); });
    search.addEventListener('input', () => render());
    city.addEventListener('change', () => { if(search.value){search.value='';render();} });
    province.form?.addEventListener('reset',()=>setTimeout(()=>{search.value='';render(city.dataset.selectedCity??'');},0));
})();
