function setOrderFieldError(input, errorEl, message) {
    if (input) input.classList.toggle('is-invalid', !!message);
    if (errorEl) {
        errorEl.textContent = message;
        errorEl.classList.toggle('show', !!message);
    }
}

function openRejectOrderModal(button) {
    const row = button.closest('tr.order-row');
    if (row?.dataset.status !== 'pending') return;

    const form = document.getElementById('rejectOrderForm');
    const reason = form.elements.namedItem('reason');
    form.reset();
    form.elements.namedItem('id').value = row.dataset.id;
    document.getElementById('rejectOrderCode').textContent = row.dataset.code;
    setOrderFieldError(reason, document.getElementById('rejectOrderReasonError'), '');
    openDraftModal('rejectOrderModal');
    reason.focus();
}

function validateRejectOrderForm() {
    const reason = document.getElementById('rejectOrderReason');
    const error = document.getElementById('rejectOrderReasonError');
    const value = reason.value.trim();
    let message = '';
    if (!value) {
        message = 'Vui lòng nhập lý do từ chối.';
    } else if (value.length > 500) {
        message = 'Lý do từ chối tối đa 500 ký tự.';
    }
    setOrderFieldError(reason, error, message);
    return !message;
}

function openCancelOrderModal(button) {
    const row = button.closest('tr.order-row');
    if (row?.dataset.status !== 'approved') return;

    const form = document.getElementById('cancelOrderForm');
    const reason = form.elements.namedItem('reason');
    form.reset();
    form.elements.namedItem('id').value = row.dataset.id;
    document.getElementById('cancelOrderCode').textContent = row.dataset.code;
    setOrderFieldError(reason, document.getElementById('cancelOrderReasonError'), '');
    openDraftModal('cancelOrderModal');
    reason.focus();
}

function validateCancelOrderForm() {
    const reason = document.getElementById('cancelOrderReason');
    const error = document.getElementById('cancelOrderReasonError');
    const value = reason.value.trim();
    let message = '';
    if (!value) {
        message = 'Vui lòng nhập lý do hủy phiếu.';
    } else if (value.length > 500) {
        message = 'Lý do hủy tối đa 500 ký tự.';
    }
    setOrderFieldError(reason, error, message);
    return !message;
}

function clearOrderFormErrors(container) {
    if (!container) return;
    container.querySelectorAll('.is-invalid').forEach(el => el.classList.remove('is-invalid'));
    container.querySelectorAll('.validation-error').forEach(el => {
        el.textContent = '';
        el.classList.remove('show');
    });
}

function getTodayDateString() {
    const now = new Date();
    const year = now.getFullYear();
    const month = String(now.getMonth() + 1).padStart(2, '0');
    const day = String(now.getDate()).padStart(2, '0');
    return year + '-' + month + '-' + day;
}

function formatCurrencyVnd(value) {
    return Math.round(value).toLocaleString('vi-VN') + ' ₫';
}

function openCreateImportModal() {
    const form = document.getElementById('createImportForm');
    if (form) {
        form.reset();
        clearOrderFormErrors(form);
    }
    const dateInput = document.getElementById('createImportDate');
    if (dateInput && !dateInput.value) dateInput.value = getTodayDateString();
    openDraftModal('createImportModal');
}

function openCreateExportModal() {
    const form = document.getElementById('createExportForm');
    if (form) {
        form.reset();
        clearOrderFormErrors(form);
    }
    const dateInput = document.getElementById('createExportDate');
    if (dateInput && !dateInput.value) dateInput.value = getTodayDateString();
    openDraftModal('createExportModal');
}

function openCreateDamagedModal() {
    const form = document.getElementById('createDamagedForm');
    if (form) {
        form.reset();
        clearOrderFormErrors(form);
    }
    const dateInput = document.getElementById('createDamagedDate');
    if (dateInput && !dateInput.value) dateInput.value = getTodayDateString();
    openDraftModal('createDamagedModal');
}

function validateCreateImportField(id) {
    const input = document.getElementById(id);
    const err = document.getElementById('err-' + id);
    if (!input) return true;
    const value = input.value.trim();
    let message = '';
    if (id === 'createImportCode' && value.length > 30) {
        message = 'Số phiếu nhập tối đa 30 ký tự.';
    } else if (id === 'createImportSupplierId' && !value) {
        message = 'Vui lòng chọn nhà cung cấp.';
    } else if (id === 'createImportDate' && !value) {
        message = 'Vui lòng chọn ngày nhập.';
    }
    setOrderFieldError(input, err, message);
    return !message;
}

function validateCreateImportForm() {
    const codeInput = document.getElementById('createImportCode');
    if (codeInput) codeInput.value = codeInput.value.trim();
    const validCode = validateCreateImportField('createImportCode');
    const validSupplier = validateCreateImportField('createImportSupplierId');
    const validDate = validateCreateImportField('createImportDate');
    return validCode && validSupplier && validDate;
}

function validateCreateExportField(id) {
    const input = document.getElementById(id);
    const err = document.getElementById('err-' + id);
    if (!input) return true;
    const value = input.value.trim();
    let message = '';
    if (id === 'createExportCode') {
        if (!value) message = 'Vui lòng nhập mã phiếu xuất.';
        else if (value.length > 30) message = 'Mã phiếu xuất tối đa 30 ký tự.';
    } else if (id === 'createExportDestination') {
        if (!value) message = 'Vui lòng nhập nơi nhận hàng.';
        else if (value.length > 255) message = 'Nơi nhận tối đa 255 ký tự.';
    } else if (id === 'createExportDate' && !value) {
        message = 'Vui lòng chọn ngày xuất.';
    }
    setOrderFieldError(input, err, message);
    return !message;
}

function validateCreateExportForm() {
    const validCode = validateCreateExportField('createExportCode');
    const validDestination = validateCreateExportField('createExportDestination');
    const validDate = validateCreateExportField('createExportDate');
    return validCode && validDestination && validDate;
}

function validateCreateDamagedField(id) {
    const input = document.getElementById(id);
    const err = document.getElementById('err-' + id);
    if (!input) return true;
    const value = input.value.trim();
    let message = '';
    if (id === 'createDamagedType' && value !== 'DAMAGE' && value !== 'EXPIRED') {
        message = 'Vui lòng chọn loại phiếu xuất hủy/hết hạn.';
    } else if (id === 'createDamagedDate' && !value) {
        message = 'Vui lòng chọn ngày lập phiếu.';
    } else if (id === 'createDamagedReason') {
        if (!value) message = 'Vui lòng nhập lý do hủy / hết hạn.';
        else if (value.length > 500) message = 'Lý do tối đa 500 ký tự.';
    }
    setOrderFieldError(input, err, message);
    return !message;
}

function validateCreateDamagedForm() {
    const validType = validateCreateDamagedField('createDamagedType');
    const validDate = validateCreateDamagedField('createDamagedDate');
    const validReason = validateCreateDamagedField('createDamagedReason');
    return validType && validDate && validReason;
}

function openAddDetailsModal(button, modalId, isImport) {
    const row = button.closest('tr');
    const orderId = row.dataset.id;
    const orderCode = row.dataset.code;

    const idField = document.getElementById(isImport ? 'addImportDetailsOrderId' : 'addExportDetailsOrderId');
    const codeLabel = document.getElementById(isImport ? 'addImportDetailsCodeLabel' : 'addExportDetailsCodeLabel');
    const tbodyId = isImport ? 'importDetailsBody' : 'exportDetailsBody';
    const form = document.getElementById(isImport ? 'addImportDetailsForm' : 'addExportDetailsForm');

    if (idField) idField.value = orderId;
    if (codeLabel) codeLabel.textContent = orderCode;
    if (form) clearOrderFormErrors(form);
    const serverErr = document.getElementById(isImport ? 'importDetailsServerError' : 'exportDetailsServerError');
    if (serverErr) serverErr.textContent = '';

    const tbody = document.getElementById(tbodyId);
    tbody.replaceChildren();
    addOrderDetailRow(tbodyId, isImport);
    openDraftModal(modalId);
}

function addOrderDetailRow(tbodyId, isImport) {
    const tbody = document.getElementById(tbodyId);
    const template = document.getElementById(isImport ? 'importProductOptionsTemplate' : 'exportProductOptionsTemplate');
    if (!tbody || !template) return;

    const tr = document.createElement('tr');
    tr.className = 'order-detail-row';

    const productTd = document.createElement('td');
    const productSelect = document.createElement('select');
    productSelect.className = 'form-select detail-product';
    productSelect.appendChild(template.content.cloneNode(true));
    productSelect.onchange = () => {
        onDetailProductChange(productSelect, isImport);
        validateDetailRow(tr, isImport);
    };
    const productErr = document.createElement('span');
    productErr.className = 'validation-error detail-product-error';
    productTd.append(productSelect, productErr);

    const qtyTd = document.createElement('td');
    const qtyInput = document.createElement('input');
    qtyInput.type = 'number';
    qtyInput.className = 'form-input detail-qty';
    qtyInput.min = '1';
    qtyInput.step = '1';
    qtyInput.value = '1';
    qtyInput.oninput = () => {
        recalculateOrderTotals(tbodyId);
        if (!isImport) refreshExportStockBadges(tbodyId);
        validateDetailRow(tr, isImport);
    };
    const qtyErr = document.createElement('span');
    qtyErr.className = 'validation-error detail-qty-error';
    qtyTd.append(qtyInput, qtyErr);

    const canEditExportPrice = isImport
        || document.getElementById('addExportDetailsForm')?.dataset.canEditPrice !== 'false';

    const priceTd = document.createElement('td');
    const priceInput = document.createElement('input');
    priceInput.type = 'number';
    priceInput.className = 'form-input detail-price';
    priceInput.min = '0';
    priceInput.step = 'any';
    priceInput.value = '0';
    if (!canEditExportPrice) {
        priceInput.readOnly = true;
        priceInput.title = 'Chỉ Admin / Quản lý kho mới được sửa đơn giá xuất';
        priceInput.style.backgroundColor = '#f8fafc';
        priceInput.style.cursor = 'not-allowed';
    } else {
        priceInput.oninput = () => {
            recalculateOrderTotals(tbodyId);
            validateDetailRow(tr, isImport);
        };
    }
    const priceErr = document.createElement('span');
    priceErr.className = 'validation-error detail-price-error';
    priceTd.append(priceInput, priceErr);

    if (!isImport) {
        const stockTd = document.createElement('td');
        const stockBadge = document.createElement('span');
        stockBadge.className = 'order-stock-badge detail-stock';
        stockBadge.textContent = '—';
        stockTd.appendChild(stockBadge);
        tr.append(productTd, stockTd, qtyTd, priceTd);
    } else {
        tr.append(productTd, qtyTd, priceTd);
    }

    if (isImport) {
        const mfgTd = document.createElement('td');
        const mfgInput = document.createElement('input');
        mfgInput.type = 'date';
        mfgInput.className = 'form-input detail-mfg';
        mfgInput.onchange = () => validateDetailRow(tr, true);
        mfgTd.appendChild(mfgInput);

        const expTd = document.createElement('td');
        const expInput = document.createElement('input');
        expInput.type = 'date';
        expInput.className = 'form-input detail-exp';
        expInput.onchange = () => validateDetailRow(tr, true);
        const expErr = document.createElement('span');
        expErr.className = 'validation-error detail-exp-error';
        expTd.append(expInput, expErr);

        tr.append(mfgTd, expTd);
    }

    const subtotalTd = document.createElement('td');
    const subtotalSpan = document.createElement('span');
    subtotalSpan.className = 'order-line-subtotal';
    subtotalSpan.textContent = '0 ₫';
    subtotalTd.appendChild(subtotalSpan);

    const actionTd = document.createElement('td');
    actionTd.className = 'text-right';
    const removeBtn = document.createElement('button');
    removeBtn.type = 'button';
    removeBtn.className = 'btn-action delete';
    removeBtn.title = 'Xóa dòng';
    const trashIcon = document.createElement('i');
    trashIcon.className = 'fa-solid fa-trash-can';
    trashIcon.style.color = '#ef4444';
    removeBtn.appendChild(trashIcon);
    removeBtn.onclick = () => removeOrderDetailRow(removeBtn, tbodyId);
    actionTd.appendChild(removeBtn);

    tr.append(subtotalTd, actionTd);
    tbody.appendChild(tr);

    if (isImport) {
        syncImportExpiryInputs(tr);
    }

    const emptyErr = document.getElementById(isImport ? 'err-importDetailsRows' : 'err-exportDetailsRows');
    if (emptyErr) {
        emptyErr.textContent = '';
        emptyErr.classList.remove('show');
    }
    recalculateOrderTotals(tbodyId);
}

function removeOrderDetailRow(button, tbodyId) {
    const tbody = document.getElementById(tbodyId);
    if (!tbody) return;
    button.closest('tr').remove();
    recalculateOrderTotals(tbodyId);
    if (tbodyId === 'exportDetailsBody') refreshExportStockBadges(tbodyId);
}

function refreshExportStockBadges(tbodyId) {
    const tbody = document.getElementById(tbodyId);
    if (!tbody) return;

    const rows = Array.from(tbody.querySelectorAll('tr.order-detail-row'));
    const requestedByProduct = new Map();
    rows.forEach(row => {
        const pid = row.querySelector('.detail-product')?.value || '';
        const qty = Number(row.querySelector('.detail-qty')?.value);
        if (pid && Number.isFinite(qty) && qty > 0) {
            requestedByProduct.set(pid, (requestedByProduct.get(pid) || 0) + qty);
        }
    });

    rows.forEach(row => {
        const badge = row.querySelector('.detail-stock');
        const select = row.querySelector('.detail-product');
        if (!badge || !select) return;

        const option = select.options[select.selectedIndex];
        badge.classList.remove('stock-ok', 'stock-low');
        if (!option || !option.value) {
            badge.textContent = '—';
            badge.title = '';
            return;
        }

        const rawStock = option.dataset.stock;
        if (rawStock === undefined || rawStock === '') {
            badge.textContent = 'Kiểm tra khi lưu';
            badge.title = 'Tồn kho khả dụng sẽ được kiểm tra từ hệ thống khi lưu phiếu';
            return;
        }

        const stock = Number(rawStock);
        const requested = requestedByProduct.get(option.value) || 0;
        const formattedStock = Number.isFinite(stock) ? stock.toLocaleString('vi-VN') : '0';

        if (!Number.isFinite(stock) || stock <= 0 || requested > stock) {
            badge.classList.add('stock-low');
            badge.textContent = stock > 0 && requested > stock
                ? formattedStock + ' (Vượt tồn)'
                : '0 (Hết tồn)';
            badge.title = 'Tồn kho khả dụng: ' + formattedStock + ', tổng số lượng đang chọn: ' + requested.toLocaleString('vi-VN');
        } else {
            badge.classList.add('stock-ok');
            badge.textContent = formattedStock;
            badge.title = 'Tồn kho khả dụng: ' + formattedStock;
        }
    });
}

function syncImportExpiryInputs(row) {
    const productSelect = row.querySelector('.detail-product');
    const mfgInput = row.querySelector('.detail-mfg');
    const expInput = row.querySelector('.detail-exp');
    const expErr = row.querySelector('.detail-exp-error');
    if (!productSelect || !mfgInput || !expInput) return;

    const option = productSelect.options[productSelect.selectedIndex];
    const hasExpiry = Boolean(option && option.value && option.dataset.hasExpiry === 'true');

    mfgInput.disabled = !hasExpiry;
    expInput.disabled = !hasExpiry;
    expInput.required = hasExpiry;
    mfgInput.classList.toggle('detail-expiry-disabled', !hasExpiry);
    expInput.classList.toggle('detail-expiry-disabled', !hasExpiry);

    if (!hasExpiry) {
        mfgInput.value = '';
        expInput.value = '';
        mfgInput.title = 'Sản phẩm này không quản lý hạn sử dụng';
        expInput.title = 'Sản phẩm này không quản lý hạn sử dụng';
        setOrderFieldError(expInput, expErr, '');
    } else {
        mfgInput.title = 'Ngày sản xuất (không bắt buộc)';
        expInput.title = 'Hạn sử dụng (bắt buộc)';
    }
}

function onDetailProductChange(select, isImport) {
    const row = select.closest('tr');
    const option = select.options[select.selectedIndex];
    const priceInput = row.querySelector('.detail-price');
    if (option && option.value) {
        const defaultPrice = isImport ? option.dataset.cost : option.dataset.export;
        if (defaultPrice !== undefined && defaultPrice !== '') {
            priceInput.value = defaultPrice;
        }
    }
    if (isImport) {
        syncImportExpiryInputs(row);
    } else {
        refreshExportStockBadges(row.closest('tbody').id);
    }
    recalculateOrderTotals(row.closest('tbody').id);
}

function recalculateOrderTotals(tbodyId) {
    const isImport = tbodyId === 'importDetailsBody';
    const tbody = document.getElementById(tbodyId);
    if (!tbody) return;

    let totalQty = 0;
    let totalAmount = 0;

    tbody.querySelectorAll('tr.order-detail-row').forEach(row => {
        const qtyRaw = row.querySelector('.detail-qty').value;
        const priceRaw = row.querySelector('.detail-price').value;
        const qty = Number(qtyRaw);
        const price = Number(priceRaw);

        const validQty = Number.isFinite(qty) && qty > 0 ? qty : 0;
        const validPrice = Number.isFinite(price) && price >= 0 ? price : 0;
        const subtotal = validQty * validPrice;

        row.querySelector('.order-line-subtotal').textContent = formatCurrencyVnd(subtotal);
        totalQty += validQty;
        totalAmount += subtotal;
    });

    const totalQtyEl = document.getElementById(isImport ? 'importDetailsTotalQty' : 'exportDetailsTotalQty');
    const totalAmountEl = document.getElementById(isImport ? 'importDetailsTotalAmount' : 'exportDetailsTotalAmount');
    if (totalQtyEl) totalQtyEl.textContent = totalQty.toLocaleString('vi-VN');
    if (totalAmountEl) totalAmountEl.textContent = formatCurrencyVnd(totalAmount);
}

function validateDetailRow(row, isImport) {
    let valid = true;

    const productSelect = row.querySelector('.detail-product');
    const productErr = row.querySelector('.detail-product-error');
    const selectedOption = productSelect.options[productSelect.selectedIndex];
    if (!productSelect.value) {
        setOrderFieldError(productSelect, productErr, 'Vui lòng chọn sản phẩm.');
        valid = false;
    } else {
        setOrderFieldError(productSelect, productErr, '');
    }

    const qtyInput = row.querySelector('.detail-qty');
    const qtyErr = row.querySelector('.detail-qty-error');
    const qtyValue = Number(qtyInput.value);
    if (!qtyInput.value || !Number.isInteger(qtyValue) || qtyValue <= 0) {
        setOrderFieldError(qtyInput, qtyErr, 'Số lượng phải lớn hơn 0.');
        valid = false;
    } else {
        setOrderFieldError(qtyInput, qtyErr, '');
    }

    const priceInput = row.querySelector('.detail-price');
    const priceErr = row.querySelector('.detail-price-error');
    const priceValue = Number(priceInput.value);
    if (priceInput.value === '' || !Number.isFinite(priceValue) || priceValue < 0) {
        setOrderFieldError(priceInput, priceErr, 'Đơn giá không được âm.');
        valid = false;
    } else {
        setOrderFieldError(priceInput, priceErr, '');
    }

    if (isImport) {
        const mfgInput = row.querySelector('.detail-mfg');
        const expInput = row.querySelector('.detail-exp');
        const expErr = row.querySelector('.detail-exp-error');
        const hasExpiry = selectedOption && selectedOption.dataset.hasExpiry === 'true';
        let expMsg = '';

        if (hasExpiry && !expInput.value) {
            expMsg = 'Sản phẩm quản lý HSD phải nhập ngày hết hạn.';
        } else if (mfgInput.value && expInput.value && expInput.value <= mfgInput.value) {
            expMsg = 'HSD phải lớn hơn NSX.';
        }

        setOrderFieldError(expInput, expErr, expMsg);
        if (expMsg) valid = false;
    }

    return valid;
}

function validateAddDetailsForm(formId, tbodyId, isImport) {
    const tbody = document.getElementById(tbodyId);
    const emptyErr = document.getElementById(isImport ? 'err-importDetailsRows' : 'err-exportDetailsRows');
    const rows = tbody ? Array.from(tbody.querySelectorAll('tr.order-detail-row')) : [];

    if (rows.length === 0) {
        if (emptyErr) {
            emptyErr.textContent = 'Vui lòng thêm ít nhất 1 dòng sản phẩm.';
            emptyErr.classList.add('show');
        }
        return false;
    }
    if (emptyErr) {
        emptyErr.textContent = '';
        emptyErr.classList.remove('show');
    }

    const canEditExportPrice = isImport
        || document.getElementById('addExportDetailsForm')?.dataset.canEditPrice !== 'false';

    let allValid = true;
    rows.forEach((row, index) => {
        if (!validateDetailRow(row, isImport)) allValid = false;
        row.querySelector('.detail-product').name = 'Details[' + index + '].ProductId';
        row.querySelector('.detail-qty').name = 'Details[' + index + '].Quantity';
        const priceEl = row.querySelector('.detail-price');
        if (canEditExportPrice) {
            priceEl.name = 'Details[' + index + '].UnitPrice';
        } else {
            priceEl.removeAttribute('name');
        }
        if (isImport) {
            row.querySelector('.detail-mfg').name = 'Details[' + index + '].ManufacturingDate';
            row.querySelector('.detail-exp').name = 'Details[' + index + '].ExpiryDate';
        }
    });

    return allValid;
}

function confirmSubmitOrder(code, lineCount) {
    if (!lineCount || lineCount <= 0) {
        alert('Phiếu ' + code + ' chưa có chi tiết sản phẩm, không thể gửi duyệt.');
        return false;
    }
    return confirm('Gửi duyệt phiếu ' + code + '? Sau khi gửi, phiếu sẽ chuyển sang trạng thái Chờ duyệt.');
}

const ORDER_TABLE_CONFIGS = {
    importTableBody: {
        searchId: 'searchImportInput',
        statusId: 'importStatusFilter',
        typeId: null,
        pageSizeId: 'importPageSize',
        emptyRowId: 'importEmptyRow',
        infoId: 'importPaginationInfo',
        buttonsId: 'importPaginationButtons',
        label: 'phiếu nhập',
        currentPage: 1
    },
    exportTableBody: {
        searchId: 'searchExportInput',
        statusId: 'exportStatusFilter',
        typeId: null,
        pageSizeId: 'exportPageSize',
        emptyRowId: 'exportEmptyRow',
        infoId: 'exportPaginationInfo',
        buttonsId: 'exportPaginationButtons',
        label: 'phiếu xuất',
        currentPage: 1
    },
    damagedTableBody: {
        searchId: 'searchDamagedInput',
        statusId: 'damagedStatusFilter',
        typeId: 'damagedTypeFilter',
        pageSizeId: 'damagedPageSize',
        emptyRowId: 'damagedEmptyRow',
        infoId: 'damagedPaginationInfo',
        buttonsId: 'damagedPaginationButtons',
        label: 'phiếu xuất hủy',
        currentPage: 1
    }
};

function onOrderFilterChange(tbodyId) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    if (!cfg) return;
    cfg.currentPage = 1;
    renderOrderTable(tbodyId);
}

function goToOrderPage(tbodyId, page) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    if (!cfg) return;
    cfg.currentPage = page;
    renderOrderTable(tbodyId);
}

function filterOrderTable(tbodyId) {
    onOrderFilterChange(tbodyId);
}

function renderOrderTable(tbodyId) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    if (!cfg || !document.getElementById(tbodyId)) return;

    const keyword = (document.getElementById(cfg.searchId)?.value || '').trim().toLowerCase();
    const status = document.getElementById(cfg.statusId)?.value || '';
    const type = cfg.typeId ? (document.getElementById(cfg.typeId)?.value || '') : '';
    const pageSize = parseInt(document.getElementById(cfg.pageSizeId)?.value, 10) || 10;

    const rows = Array.from(document.querySelectorAll('#' + tbodyId + ' tr.order-row'));
    const matchedRows = rows.filter(row => {
        const text = (row.textContent || '').toLowerCase();
        const matchText = !keyword || text.includes(keyword);
        const matchStatus = !status || (row.dataset.status || '').toUpperCase() === status.toUpperCase();
        const matchType = !type || row.dataset.type === type;
        return matchText && matchStatus && matchType;
    });

    const total = matchedRows.length;
    const totalPages = Math.max(1, Math.ceil(total / pageSize));
    if (cfg.currentPage > totalPages) cfg.currentPage = totalPages;

    const startIndex = (cfg.currentPage - 1) * pageSize;
    const endIndex = startIndex + pageSize;

    rows.forEach(row => { row.style.display = 'none'; });
    matchedRows.slice(startIndex, endIndex).forEach(row => { row.style.display = ''; });

    const emptyRow = document.getElementById(cfg.emptyRowId);
    if (emptyRow) emptyRow.style.display = total === 0 ? '' : 'none';

    const info = document.getElementById(cfg.infoId);
    if (info) {
        if (total === 0) {
            info.textContent = 'Không có ' + cfg.label + ' nào';
        } else {
            const from = startIndex + 1;
            const to = Math.min(endIndex, total);
            info.textContent = 'Hiển thị ' + from + '–' + to + ' trên ' + total + ' ' + cfg.label;
        }
    }

    renderOrderPagination(tbodyId, totalPages, total);
}

function renderOrderPagination(tbodyId, totalPages, totalItems) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    const container = cfg ? document.getElementById(cfg.buttonsId) : null;
    if (!container) return;
    container.replaceChildren();
    if (totalItems === 0) return;

    const prevBtn = document.createElement('button');
    prevBtn.type = 'button';
    prevBtn.className = 'btn-page';
    prevBtn.textContent = 'Trước';
    prevBtn.disabled = cfg.currentPage <= 1;
    prevBtn.onclick = () => goToOrderPage(tbodyId, cfg.currentPage - 1);
    container.appendChild(prevBtn);

    for (let page = 1; page <= totalPages; page++) {
        const pageBtn = document.createElement('button');
        pageBtn.type = 'button';
        pageBtn.className = 'btn-page' + (page === cfg.currentPage ? ' active' : '');
        pageBtn.textContent = String(page);
        pageBtn.onclick = () => goToOrderPage(tbodyId, page);
        container.appendChild(pageBtn);
    }

    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'btn-page';
    nextBtn.textContent = 'Sau';
    nextBtn.disabled = cfg.currentPage >= totalPages;
    nextBtn.onclick = () => goToOrderPage(tbodyId, cfg.currentPage + 1);
    container.appendChild(nextBtn);
}

document.addEventListener('DOMContentLoaded', () => {
    Object.keys(ORDER_TABLE_CONFIGS).forEach(tbodyId => {
        if (document.getElementById(tbodyId)) renderOrderTable(tbodyId);
    });
    for (const isImport of [true, false]) {
        const data = document.getElementById(isImport ? 'restoreImportDetails' : 'restoreExportDetails');
        if (!data) continue;
        const state = JSON.parse(data.textContent);
        const bodyId = isImport ? 'importDetailsBody' : 'exportDetailsBody';
        const body = document.getElementById(bodyId);
        const orderId = document.getElementById(isImport ? 'addImportDetailsOrderId' : 'addExportDetailsOrderId');
        const codeLabel = document.getElementById(isImport ? 'addImportDetailsCodeLabel' : 'addExportDetailsCodeLabel');
        const message = document.getElementById(isImport ? 'importDetailsServerError' : 'exportDetailsServerError');
        const matchedRow = document.querySelector('tr.order-row[data-id="' + state.orderId + '"]');
        orderId.value = state.orderId;
        if (codeLabel && matchedRow?.dataset.code) codeLabel.textContent = matchedRow.dataset.code;
        message.textContent = state.error;
        body.replaceChildren();
        for (const item of state.rows) {
            addOrderDetailRow(bodyId, isImport);
            const row = body.lastElementChild;
            const productSelect = row.querySelector('.detail-product');
            productSelect.value = String(item.productId);
            const selectedOption = productSelect.options[productSelect.selectedIndex];
            row.querySelector('.detail-qty').value = item.quantity;
            const fallbackPrice = !isImport && selectedOption?.dataset.export !== undefined
                ? selectedOption.dataset.export
                : '';
            row.querySelector('.detail-price').value = item.unitPrice ?? fallbackPrice;
            if (isImport) {
                syncImportExpiryInputs(row);
                if (!row.querySelector('.detail-mfg').disabled) {
                    row.querySelector('.detail-mfg').value = item.manufacturingDate ?? '';
                    row.querySelector('.detail-exp').value = item.expiryDate ?? '';
                }
            }
        }
        if (!isImport) refreshExportStockBadges(bodyId);
        recalculateOrderTotals(bodyId);
        openDraftModal(isImport ? 'addImportDetailsModal' : 'addExportDetailsModal');
    }
});
