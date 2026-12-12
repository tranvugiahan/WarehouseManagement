(() => {
    const form = document.getElementById('auditFilterForm');
    if (!form) return;

    const fromInput = document.getElementById('auditFromDate');
    const toInput = document.getElementById('auditToDate');
    const errorEl = document.getElementById('auditClientDateError');
    const pageSizeSelect = document.getElementById('auditPageSize');

    function validateDateRange() {
        if (!fromInput || !toInput) return true;
        const fromVal = fromInput.value;
        const toVal = toInput.value;
        const invalid = Boolean(fromVal && toVal && fromVal > toVal);

        fromInput.classList.toggle('is-invalid', invalid);
        toInput.classList.toggle('is-invalid', invalid);
        if (errorEl) {
            errorEl.textContent = invalid ? 'Từ ngày không được lớn hơn đến ngày.' : '';
            errorEl.classList.toggle('show', invalid);
        }
        return !invalid;
    }

    fromInput?.addEventListener('change', validateDateRange);
    toInput?.addEventListener('change', validateDateRange);

    form.addEventListener('submit', event => {
        if (!validateDateRange()) {
            event.preventDefault();
            fromInput?.focus();
        }
    });

    pageSizeSelect?.addEventListener('change', () => {
        if (validateDateRange()) {
            form.submit();
        }
    });
})();
