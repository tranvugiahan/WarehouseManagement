(function () {
    function openModalById(modalId) {
        const modal = document.getElementById(modalId);
        if (!modal) return;
        modal.classList.add('show', 'active');
        modal.style.display = 'flex';
        document.body.classList.add('modal-open');
    }

    function closeModalById(modalId) {
        const modal = document.getElementById(modalId);
        if (!modal) return;
        modal.classList.remove('show', 'active');
        modal.style.display = 'none';
        document.body.classList.remove('modal-open');
    }

    window.closeCancelOrderModal = function (modalId) {
        closeModalById(modalId);
    };

    window.clearCancelOrderFieldError = function (inputEl) {
        if (!inputEl) return;
        inputEl.classList.remove('is-invalid');
        const errEl = document.getElementById(inputEl.id + 'Error');
        if (errEl) {
            errEl.textContent = '';
            errEl.style.display = 'none';
        }
    };

    window.openCancelApprovedOrderModal = function (buttonEl, config) {
        const row = buttonEl ? buttonEl.closest('tr') : null;
        if (!row || !config) return;

        const id = row.dataset.id || '';
        const code = row.dataset.code || '';
        const reversalQty = Number(row.dataset.reversalQty || 0);
        const projectedStock = Number(row.dataset.projectedStock ?? 0);
        const hasNegativeStock = Boolean(config.checkReversalStock) && projectedStock < 0;

        const idInput = document.getElementById(config.idInputId);
        const codeLabel = document.getElementById(config.codeLabelId);
        const codeText = config.codeTextId ? document.getElementById(config.codeTextId) : null;
        const reasonInput = document.getElementById(config.reasonInputId);
        const stockAlert = document.getElementById(config.stockAlertId);
        const submitBtn = document.getElementById(config.submitBtnId);

        if (idInput) idInput.value = id;
        if (codeLabel) codeLabel.textContent = code;
        if (codeText) codeText.textContent = code;

        if (reasonInput) {
            reasonInput.value = '';
            window.clearCancelOrderFieldError(reasonInput);
        }

        if (stockAlert) {
            stockAlert.textContent = '';
            stockAlert.style.display = 'none';
        }

        if (submitBtn) {
            submitBtn.disabled = false;
            submitBtn.style.opacity = '1';
            submitBtn.style.cursor = 'pointer';
        }

        if (hasNegativeStock) {
            const msg = `Không thể hủy phiếu ${code} vì hoàn tác ${reversalQty} đơn vị sẽ làm tồn kho âm (Tồn sau hoàn tác dự kiến: ${projectedStock}).`;
            if (stockAlert) {
                stockAlert.textContent = msg;
                stockAlert.style.display = 'block';
            }
            if (submitBtn) {
                submitBtn.disabled = true;
                submitBtn.style.opacity = '0.5';
                submitBtn.style.cursor = 'not-allowed';
            }
        }

        openModalById(config.modalId);
    };

    window.validateCancelApprovedOrderForm = function (event, reasonInputId, alertId) {
        const reasonInput = document.getElementById(reasonInputId);
        const alertEl = alertId ? document.getElementById(alertId) : null;

        if (alertEl && window.getComputedStyle(alertEl).display !== 'none') {
            if (event) event.preventDefault();
            return false;
        }

        if (!reasonInput) return true;
        const reasonValue = (reasonInput.value || '').trim();

        if (!reasonValue) {
            if (event) event.preventDefault();
            reasonInput.classList.add('is-invalid');
            const errEl = document.getElementById(reasonInput.id + 'Error');
            if (errEl) {
                errEl.textContent = 'Vui lòng nhập lý do hủy phiếu đã duyệt.';
                errEl.style.display = 'block';
            }
            reasonInput.focus();
            return false;
        }

        reasonInput.value = reasonValue;
        window.clearCancelOrderFieldError(reasonInput);
        return true;
    };

    document.addEventListener('click', function (e) {
        if (e.target && e.target.classList && e.target.classList.contains('modal-overlay')) {
            closeModalById(e.target.id);
        }
    });
})();