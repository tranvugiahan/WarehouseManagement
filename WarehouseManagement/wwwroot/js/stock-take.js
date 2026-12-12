(() => {
    const filterForm = document.getElementById('stockTakeFilterForm');
    const fromDateInput = document.getElementById('stockTakeFromDate');
    const toDateInput = document.getElementById('stockTakeToDate');
    const filterDateError = document.getElementById('stockTakeClientDateError');

    if (filterForm && fromDateInput && toDateInput && filterDateError) {
        const validateDateRange = () => {
            const fromVal = fromDateInput.value;
            const toVal = toDateInput.value;
            if (fromVal && toVal && fromVal > toVal) {
                filterDateError.textContent = 'Từ ngày không được lớn hơn đến ngày.';
                filterDateError.style.display = 'inline-block';
                return false;
            }
            filterDateError.textContent = '';
            filterDateError.style.display = 'none';
            return true;
        };

        fromDateInput.addEventListener('change', validateDateRange);
        toDateInput.addEventListener('change', validateDateRange);
        filterForm.addEventListener('submit', event => {
            if (!validateDateRange()) {
                event.preventDefault();
            }
        });
    }

    // Live difference preview while editing a DRAFT stock take (server still validates & computes authoritatively).
    const updateForm = document.getElementById('stockTakeUpdateForm');
    const submitForm = document.getElementById('stockTakeSubmitForm');
    const dirtyWarning = document.getElementById('stockTakeUnsavedWarning');
    let hasUnsavedChanges = false;

    if (updateForm) {
        const inputs = updateForm.querySelectorAll('input[data-actual-input="true"]');
        inputs.forEach(input => {
            input.addEventListener('input', () => {
                hasUnsavedChanges = true;
                if (dirtyWarning) dirtyWarning.style.display = 'inline-flex';

                const row = input.closest('tr[data-product-id]');
                if (!row) return;
                const sysCell = row.querySelector('[data-system-qty]');
                const diffCell = row.querySelector('[data-difference]');
                if (!sysCell || !diffCell) return;

                const systemQty = Number.parseInt(sysCell.getAttribute('data-system-qty') || '0', 10);
                const rawVal = input.value.trim();

                diffCell.classList.remove('st-diff-pos', 'st-diff-neg', 'st-diff-zero');
                if (rawVal === '') {
                    diffCell.textContent = '—';
                    diffCell.setAttribute('data-difference', '');
                    diffCell.classList.add('st-diff-zero');
                    row.classList.remove('st-row-discrepancy');
                    return;
                }

                const actualQty = Number.parseInt(rawVal, 10);
                if (Number.isNaN(actualQty) || actualQty < 0) {
                    diffCell.textContent = 'Không hợp lệ';
                    diffCell.setAttribute('data-difference', '');
                    diffCell.classList.add('st-diff-neg');
                    return;
                }

                const diff = actualQty - systemQty;
                diffCell.setAttribute('data-difference', String(diff));
                diffCell.textContent = diff > 0 ? `+${diff}` : String(diff);
                if (diff > 0) {
                    diffCell.classList.add('st-diff-pos');
                    row.classList.add('st-row-discrepancy');
                } else if (diff < 0) {
                    diffCell.classList.add('st-diff-neg');
                    row.classList.add('st-row-discrepancy');
                } else {
                    diffCell.classList.add('st-diff-zero');
                    row.classList.remove('st-row-discrepancy');
                }
            });
        });
    }

    if (submitForm) {
        submitForm.addEventListener('submit', event => {
            if (hasUnsavedChanges) {
                event.preventDefault();
                window.alert('Bạn vừa thay đổi số lượng thực tế nhưng chưa bấm "Lưu số thực tế". Vui lòng lưu trước khi gửi duyệt.');
            }
        });
    }

    // Approval & Rejection confirmation modals (rendered only for Admin/Manager on PENDING stock takes).
    const openModal = id => {
        const modal = document.getElementById(id);
        if (modal) modal.classList.add('show');
    };

    const closeModal = id => {
        const modal = document.getElementById(id);
        if (modal) modal.classList.remove('show');
    };

    document.querySelectorAll('[data-open-stocktake-modal]').forEach(button => {
        button.addEventListener('click', () => {
            openModal(button.getAttribute('data-open-stocktake-modal'));
        });
    });

    document.querySelectorAll('[data-close-stocktake-modal]').forEach(button => {
        button.addEventListener('click', () => {
            closeModal(button.getAttribute('data-close-stocktake-modal'));
        });
    });

    document.querySelectorAll('.modal-overlay').forEach(overlay => {
        overlay.addEventListener('click', event => {
            if (event.target === overlay) {
                overlay.classList.remove('show');
            }
        });
    });

    const rejectForm = document.getElementById('rejectStockTakeForm');
    const rejectReason = document.getElementById('rejectStockTakeReason');
    const rejectError = document.getElementById('rejectStockTakeReasonError');

    if (rejectForm && rejectReason && rejectError) {
        rejectReason.addEventListener('input', () => {
            if (rejectReason.value.trim().length > 0 && rejectReason.value.trim().length <= 500) {
                rejectError.textContent = '';
                rejectError.style.display = 'none';
            }
        });

        rejectForm.addEventListener('submit', event => {
            const val = rejectReason.value.trim();
            if (!val) {
                event.preventDefault();
                rejectError.textContent = 'Vui lòng nhập lý do từ chối phiếu kiểm kê (BR-07).';
                rejectError.style.display = 'block';
                rejectReason.focus();
                return;
            }
            if (val.length > 500) {
                event.preventDefault();
                rejectError.textContent = 'Lý do từ chối không được vượt quá 500 ký tự.';
                rejectError.style.display = 'block';
                rejectReason.focus();
            }
        });
    }
})();
