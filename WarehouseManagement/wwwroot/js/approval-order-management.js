(function () {
    function openModalById(modalId) {
        const modal = document.getElementById(modalId);
        if (!modal) return;
        modal.classList.add('show');
        modal.style.display = 'flex';
    }

    function closeModalById(modalId) {
        const modal = document.getElementById(modalId);
        if (!modal) return;
        modal.classList.remove('show');
        modal.style.display = 'none';
    }

    window.openApprovalModal = openModalById;
    window.closeApprovalModal = closeModalById;

    window.clearApprovalFieldError = function (inputEl) {
        if (!inputEl) return;
        inputEl.classList.remove('is-invalid');
        const errorEl = document.getElementById(inputEl.id + 'Error');
        if (errorEl) {
            errorEl.textContent = '';
        }
    };

    function setApprovalFieldError(inputId, message) {
        const inputEl = document.getElementById(inputId);
        const errorEl = document.getElementById(inputId + 'Error');
        if (inputEl) {
            inputEl.classList.add('is-invalid');
        }
        if (errorEl) {
            errorEl.textContent = message;
        }
    }

    // Duyệt phiếu Chờ duyệt (FR5.3, FR7.3, UI-07, UI-08, UI-09)
    window.openApproveOrderModal = function (buttonEl, config) {
        const row = buttonEl ? buttonEl.closest('tr') : null;
        if (!row) return;

        const id = row.dataset.id || '';
        const code = row.dataset.code || '';
        const quantity = Number(row.dataset.quantity || 0);
        const availableStock = Number(row.dataset.availableStock || 0);
        const checkStock = Boolean(config && config.checkStock);

        const idInput = document.getElementById(config.idInputId);
        const codeLabel = document.getElementById(config.codeLabelId);
        const stockAlert = document.getElementById(config.stockAlertId);
        const submitBtn = document.getElementById(config.submitBtnId);

        if (idInput) idInput.value = id;
        if (codeLabel) codeLabel.textContent = code;
        if (stockAlert) {
            stockAlert.style.display = 'none';
            stockAlert.textContent = '';
        }
        if (submitBtn) {
            submitBtn.disabled = false;
            submitBtn.style.opacity = '1';
            submitBtn.style.cursor = 'pointer';
        }

        if (checkStock && quantity > availableStock) {
            const msg = `Không đủ tồn kho để duyệt phiếu ${code} (Yêu cầu: ${quantity}, Tồn khả dụng: ${availableStock}).`;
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

    // Từ chối phiếu Chờ duyệt (FR5.4, BR-07, UI-07, UI-08)
    window.openRejectOrderModal = function (buttonEl, config) {
        const row = buttonEl ? buttonEl.closest('tr') : null;
        if (!row) return;

        const idInput = document.getElementById(config.idInputId);
        const codeLabel = document.getElementById(config.codeLabelId);
        const reasonInput = document.getElementById(config.reasonInputId);

        if (idInput) idInput.value = row.dataset.id || '';
        if (codeLabel) codeLabel.textContent = row.dataset.code || '';
        if (reasonInput) {
            reasonInput.value = '';
            window.clearApprovalFieldError(reasonInput);
        }

        openModalById(config.modalId);
    };

    window.validateRejectOrderForm = function (event, reasonInputId) {
        const reasonInput = document.getElementById(reasonInputId);
        const reasonValue = reasonInput ? reasonInput.value.trim() : '';

        if (!reasonValue) {
            if (event) event.preventDefault();
            setApprovalFieldError(reasonInputId, 'Vui lòng nhập lý do từ chối phiếu (BR-07).');
            if (reasonInput) reasonInput.focus();
            return false;
        }

        window.clearApprovalFieldError(reasonInput);
        return true;
    };

    // Trả phiếu Bị từ chối về Nháp (FR5.5)
    window.openReturnToDraftModal = function (buttonEl, config) {
        const row = buttonEl ? buttonEl.closest('tr') : null;
        if (!row) return;

        const idInput = document.getElementById(config.idInputId);
        const codeLabel = document.getElementById(config.codeLabelId);
        const rejectReasonLabel = document.getElementById(config.rejectReasonLabelId);

        if (idInput) idInput.value = row.dataset.id || '';
        if (codeLabel) codeLabel.textContent = row.dataset.code || '';
        if (rejectReasonLabel) {
            rejectReasonLabel.textContent = row.dataset.rejectReason || 'Không có ghi chú lý do';
        }

        openModalById(config.modalId);
    };

    document.addEventListener('click', function (e) {
        if (e.target && e.target.classList.contains('modal-overlay')) {
            closeModalById(e.target.id);
        }
    });
})();