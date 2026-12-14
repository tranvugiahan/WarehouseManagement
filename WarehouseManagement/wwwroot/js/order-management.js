function setOrderFieldError(input, errorEl, message) {
    if (input) input.classList.toggle('is-invalid', !!message);
    if (errorEl) {
        errorEl.textContent = message;
        errorEl.classList.toggle('show', !!message);
    }
}

// Draft editing is unified with the detail editor. Keep legacy click handlers as aliases
// so rows rendered by older cached Razor markup still open the same modal.
function openAddDetailsModal(button, modalId, isImport) {
    const row = button?.closest('tr');
    if (row) openEditDraftModalById(row.dataset.id, Boolean(isImport));
}
function openEditImportDraftModal(button) {
    const row = button?.closest('tr');
    if (row) openEditDraftModalById(row.dataset.id, true);
}
function openEditExportDraftModal(button) {
    const row = button?.closest('tr');
    if (row) openEditDraftModalById(row.dataset.id, false);
}
function openEditDamagedDraftModal(button) {
    const row = button?.closest('tr');
    if (row) openEditDraftModalById(row.dataset.id, false);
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
    const parts = new Intl.DateTimeFormat('en-US', {
        timeZone: 'Asia/Ho_Chi_Minh',
        year: 'numeric', month: '2-digit', day: '2-digit'
    }).formatToParts(new Date());
    const value = type => parts.find(part => part.type === type).value;
    return `${value('year')}-${value('month')}-${value('day')}`;
}

function formatCurrencyVnd(value) {
    return Math.round(value).toLocaleString('vi-VN') + ' ₫';
}

const DETAIL_TABLE_CONFIGS = {
    importDetailsBody: {
        isImport: true,
        formId: 'editImportOrderForm',
        totalLinesId: null,
        totalQtyId: 'importDetailsTotalQty',
        totalAmountId: 'importDetailsTotalAmount',
        rowsErrorId: 'err-importDetailsRows',
        stockWarningId: null
    },
    exportDetailsBody: {
        isImport: false,
        formId: 'editExportOrderForm',
        totalLinesId: null,
        totalQtyId: 'exportDetailsTotalQty',
        totalAmountId: 'exportDetailsTotalAmount',
        rowsErrorId: 'err-exportDetailsRows',
        stockWarningId: 'exportDetailsStockWarning'
    },
    createImportDetailsBody: {
        isImport: true,
        formId: 'createImportForm',
        totalLinesId: 'createImportTotalLines',
        totalQtyId: 'createImportTotalQty',
        totalAmountId: 'createImportTotalAmount',
        rowsErrorId: 'err-createImportDetailsRows',
        stockWarningId: null
    },
    createExportDetailsBody: {
        isImport: false,
        formId: 'createExportForm',
        totalLinesId: 'createExportTotalLines',
        totalQtyId: 'createExportTotalQty',
        totalAmountId: 'createExportTotalAmount',
        rowsErrorId: 'err-createExportDetailsRows',
        stockWarningId: 'createExportStockWarning'
    },
    createDamagedDetailsBody: {
        isImport: false,
        formId: 'createDamagedForm',
        totalLinesId: 'createDamagedTotalLines',
        totalQtyId: 'createDamagedTotalQty',
        totalAmountId: 'createDamagedTotalAmount',
        rowsErrorId: 'err-createDamagedDetailsRows',
        stockWarningId: 'createDamagedStockWarning'
    }
};

function getDetailTableConfig(tbodyId, isImportFallback) {
    return DETAIL_TABLE_CONFIGS[tbodyId] || {
        isImport: Boolean(isImportFallback),
        formId: isImportFallback ? 'addImportDetailsForm' : 'addExportDetailsForm',
        totalLinesId: null,
        totalQtyId: isImportFallback ? 'importDetailsTotalQty' : 'exportDetailsTotalQty',
        totalAmountId: isImportFallback ? 'importDetailsTotalAmount' : 'exportDetailsTotalAmount',
        rowsErrorId: isImportFallback ? 'err-importDetailsRows' : 'err-exportDetailsRows',
        stockWarningId: isImportFallback ? null : 'exportDetailsStockWarning'
    };
}

function setCreateOrderSubmitMode(hiddenId, submitAfter) {
    const input = document.getElementById(hiddenId);
    if (input) input.value = submitAfter ? 'true' : 'false';
}

function resetCreateOrderDetailsSection(tbodyId, isImport, serverErrorId) {
    const serverError = serverErrorId ? document.getElementById(serverErrorId) : null;
    if (serverError) {
        serverError.textContent = '';
        serverError.classList.remove('show');
    }
    const tbody = document.getElementById(tbodyId);
    if (tbody) {
        tbody.replaceChildren();
        addOrderDetailRow(tbodyId, isImport);
    }
    recalculateOrderTotals(tbodyId);
    if (!isImport) updateExportStockWarnings(tbodyId);
}

function openCreateImportModal() {
    const form = document.getElementById('createImportForm');
    if (form) {
        form.reset();
        clearOrderFormErrors(form);
    }
    setCreateOrderSubmitMode('createImportSubmitAfter', false);
    const dateInput = document.getElementById('createImportDate');
    if (dateInput && !dateInput.value) dateInput.value = getTodayDateString();
    resetCreateOrderDetailsSection('createImportDetailsBody', true, 'createImportServerError');
    openDraftModal('createImportModal');
}

function openCreateExportModal() {
    const form = document.getElementById('createExportForm');
    if (form) {
        form.reset();
        clearOrderFormErrors(form);
    }
    setCreateOrderSubmitMode('createExportSubmitAfter', false);
    const dateInput = document.getElementById('createExportDate');
    if (dateInput && !dateInput.value) dateInput.value = getTodayDateString();
    resetCreateOrderDetailsSection('createExportDetailsBody', false, 'createExportServerError');
    openDraftModal('createExportModal');
}

function openCreateDamagedModal() {
    const form = document.getElementById('createDamagedForm');
    if (form) {
        form.reset();
        clearOrderFormErrors(form);
    }
    setCreateOrderSubmitMode('createDamagedSubmitAfter', false);
    const dateInput = document.getElementById('createDamagedDate');
    if (dateInput && !dateInput.value) dateInput.value = getTodayDateString();
    resetCreateOrderDetailsSection('createDamagedDetailsBody', false, 'createDamagedServerError');
    openDraftModal('createDamagedModal');
}

function isBlankDefaultDetailRow(row, isImport) {
    const productSelect = row.querySelector('.detail-product');
    if (productSelect && productSelect.value) return false;
    const qtyVal = (row.querySelector('.detail-qty')?.value ?? '').trim();
    const priceVal = (row.querySelector('.detail-price')?.value ?? '').trim();
    const qtyDefault = qtyVal === '' || qtyVal === '1';
    const priceDefault = priceVal === '' || priceVal === '0';
    if (!qtyDefault || !priceDefault) return false;
    if (isImport) {
        const mfgVal = (row.querySelector('.detail-mfg')?.value ?? '').trim();
        const expVal = (row.querySelector('.detail-exp')?.value ?? '').trim();
        if (mfgVal || expVal) return false;
    }
    return true;
}

function clearDetailRowInputNames(row) {
    row.querySelector('.detail-product')?.removeAttribute('name');
    row.querySelector('.detail-qty')?.removeAttribute('name');
    row.querySelector('.detail-price')?.removeAttribute('name');
    row.querySelector('.detail-mfg')?.removeAttribute('name');
    row.querySelector('.detail-exp')?.removeAttribute('name');
}

function validateCreateOrderDetailRows(formId, tbodyId, isImport, submitAfterCreate) {
    const cfg = getDetailTableConfig(tbodyId, isImport);
    const tbody = document.getElementById(tbodyId);
    const emptyErr = cfg.rowsErrorId ? document.getElementById(cfg.rowsErrorId) : null;
    const form = document.getElementById(formId);
    const rows = tbody ? Array.from(tbody.querySelectorAll('tr.order-detail-row')) : [];

    const activeRows = [];
    rows.forEach(row => {
        if (isBlankDefaultDetailRow(row, isImport)) {
            clearDetailRowInputNames(row);
            clearOrderFormErrors(row);
        } else {
            activeRows.push(row);
        }
    });

    if (submitAfterCreate && activeRows.length === 0) {
        if (emptyErr) {
            emptyErr.textContent = 'Vui lòng thêm ít nhất 1 dòng sản phẩm hợp lệ để tạo và gửi duyệt.';
            emptyErr.classList.add('show');
        }
        return false;
    }

    if (emptyErr) {
        emptyErr.textContent = '';
        emptyErr.classList.remove('show');
    }

    const canEditExportPrice = isImport || form?.dataset?.canEditPrice !== 'false';
    let allValid = true;
    activeRows.forEach((row, index) => {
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
    const submitAfter = document.getElementById('createImportSubmitAfter')?.value === 'true';
    const validRows = validateCreateOrderDetailRows('createImportForm', 'createImportDetailsBody', true, submitAfter);
    return validCode && validSupplier && validDate && validRows;
}

function validateCreateExportField(id) {
    const input = document.getElementById(id);
    const err = document.getElementById('err-' + id);
    if (!input) return true;
    const value = input.value.trim();
    let message = '';
    if (id === 'createExportCode') {
        if (value.length > 30) message = 'Mã phiếu xuất tối đa 30 ký tự.';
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
    const codeInput = document.getElementById('createExportCode');
    if (codeInput) codeInput.value = codeInput.value.trim();
    const validCode = validateCreateExportField('createExportCode');
    const validDestination = validateCreateExportField('createExportDestination');
    const validDate = validateCreateExportField('createExportDate');
    const submitAfter = document.getElementById('createExportSubmitAfter')?.value === 'true';
    const validRows = validateCreateOrderDetailRows('createExportForm', 'createExportDetailsBody', false, submitAfter);
    return validCode && validDestination && validDate && validRows;
}

function validateCreateDamagedField(id) {
    const input = document.getElementById(id);
    const err = document.getElementById('err-' + id);
    if (!input) return true;
    const value = input.value.trim();
    let message = '';
    if (id === 'createDamagedCode' && value.length > 30) {
        message = 'Mã phiếu xuất hủy tối đa 30 ký tự.';
    } else if (id === 'createDamagedType' && value !== 'DAMAGE' && value !== 'EXPIRED') {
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
    const codeInput = document.getElementById('createDamagedCode');
    if (codeInput) codeInput.value = codeInput.value.trim();
    const validCode = validateCreateDamagedField('createDamagedCode');
    const validType = validateCreateDamagedField('createDamagedType');
    const validDate = validateCreateDamagedField('createDamagedDate');
    const validReason = validateCreateDamagedField('createDamagedReason');
    const submitAfter = document.getElementById('createDamagedSubmitAfter')?.value === 'true';
    const validRows = validateCreateOrderDetailRows('createDamagedForm', 'createDamagedDetailsBody', false, submitAfter);
    return validCode && validType && validDate && validReason && validRows;
}

function getExportOptionStockInfo(option) {
    if (!option || !option.value) {
        return { state: 'none', quantity: null, label: '—' };
    }
    const hasStock = option.dataset.hasStock === 'true';
    const raw = option.dataset.stock;
    if (!hasStock || raw === undefined || raw === '') {
        return { state: 'unknown', quantity: null, label: 'Chưa có dữ liệu' };
    }
    const qty = Number(raw);
    if (!Number.isFinite(qty) || !Number.isInteger(qty)) {
        return { state: 'unknown', quantity: null, label: 'Chưa có dữ liệu' };
    }
    if (qty <= 0) {
        return { state: 'zero', quantity: qty, label: qty.toLocaleString('vi-VN') + ' (Hết hàng)' };
    }
    return { state: 'available', quantity: qty, label: qty.toLocaleString('vi-VN') };
}

function updateExportExistingLinesNote(orderRow) {
    const noteEl = document.getElementById('exportDetailsExistingNote');
    if (!noteEl) return;
    const lineCount = Number(orderRow?.dataset.lineCount || 0);
    if (Number.isFinite(lineCount) && lineCount > 0) {
        noteEl.textContent = 'Đã lưu ' + lineCount + ' dòng. Kiểm tra tồn khả dụng tính cả số lượng đã lưu và số lượng thêm cho mỗi sản phẩm.';
        noteEl.classList.add('show');
    } else {
        noteEl.textContent = '';
        noteEl.classList.remove('show');
    }
}

function updateExportStockWarnings(tbodyId) {
    const cfg = getDetailTableConfig(tbodyId, false);
    if (cfg.isImport) return;
    const tbody = document.getElementById(tbodyId);
    if (!tbody) return;

    const rows = Array.from(tbody.querySelectorAll('tr.order-detail-row'));
    const totalsByProduct = new Map();

    rows.forEach(row => {
        const select = row.querySelector('.detail-product');
        const option = select ? select.options[select.selectedIndex] : null;
        const productId = select ? select.value : '';
        if (!productId || !option) return;

        const qty = Number(row.querySelector('.detail-qty')?.value);
        const validQty = Number.isInteger(qty) && qty > 0 ? qty : 0;
        const stockInfo = getExportOptionStockInfo(option);
        const name = option.dataset.name || option.textContent.trim();

        if (!totalsByProduct.has(productId)) {
            totalsByProduct.set(productId, {
                productId,
                name,
                stockInfo,
                totalQty: 0,
                rowCount: 0
            });
        }
        const entry = totalsByProduct.get(productId);
        entry.totalQty += validQty;
        entry.rowCount += 1;
    });

    const exceededEntries = [];
    const seenExceeded = new Set();

    rows.forEach(row => {
        const select = row.querySelector('.detail-product');
        const option = select ? select.options[select.selectedIndex] : null;
        const productId = select ? select.value : '';
        const stockBadge = row.querySelector('.detail-stock-badge');
        const qtyInput = row.querySelector('.detail-qty');
        const rowWarning = row.querySelector('.detail-stock-warning');
        const stockInfo = getExportOptionStockInfo(option);

        if (stockBadge) {
            stockBadge.textContent = stockInfo.label;
            stockBadge.dataset.stockState = stockInfo.state;
            stockBadge.className = 'stock-badge detail-stock-badge ' + (
                stockInfo.state === 'available' ? 'stock-available' :
                stockInfo.state === 'zero' ? 'stock-zero' :
                stockInfo.state === 'unknown' ? 'stock-unknown' :
                'stock-placeholder'
            );
        }

        let warningMessage = '';
        if (productId && totalsByProduct.has(productId)) {
            const entry = totalsByProduct.get(productId);
            if (entry.stockInfo.quantity !== null && entry.totalQty > entry.stockInfo.quantity) {
                if (entry.rowCount > 1) {
                    warningMessage = 'Tổng SL cùng sản phẩm: ' + entry.totalQty.toLocaleString('vi-VN')
                        + ' / tồn ' + entry.stockInfo.quantity.toLocaleString('vi-VN') + ' (vượt tồn).';
                } else if (entry.stockInfo.quantity <= 0) {
                    warningMessage = 'Sản phẩm đã hết tồn kho (tồn khả dụng: ' + entry.stockInfo.quantity.toLocaleString('vi-VN') + ').';
                } else {
                    warningMessage = 'Vượt tồn khả dụng (' + entry.stockInfo.quantity.toLocaleString('vi-VN') + ').';
                }
                if (!seenExceeded.has(productId)) {
                    seenExceeded.add(productId);
                    exceededEntries.push(entry);
                }
            }
        }

        if (qtyInput) qtyInput.classList.toggle('is-stock-warning', !!warningMessage);
        if (rowWarning) {
            rowWarning.textContent = warningMessage;
            rowWarning.classList.toggle('show', !!warningMessage);
        }
        if (stockBadge && warningMessage) {
            stockBadge.classList.add('stock-exceeded');
        }
    });

    const banner = cfg.stockWarningId ? document.getElementById(cfg.stockWarningId) : null;
    if (!banner) return;
    banner.replaceChildren();
    if (exceededEntries.length === 0) {
        banner.classList.remove('show');
        return;
    }

    const title = document.createElement('div');
    title.className = 'stock-warning-title';
    title.textContent = 'Cảnh báo vượt tồn kho khả dụng:';
    banner.appendChild(title);

    const list = document.createElement('ul');
    list.className = 'stock-warning-list';
    exceededEntries.forEach(entry => {
        const li = document.createElement('li');
        li.textContent = entry.rowCount > 1
            ? entry.name + ': tổng ' + entry.totalQty.toLocaleString('vi-VN') + ' (' + entry.rowCount + ' dòng) vượt tồn khả dụng ' + entry.stockInfo.quantity.toLocaleString('vi-VN') + '.'
            : entry.name + ': số lượng ' + entry.totalQty.toLocaleString('vi-VN') + ' vượt tồn khả dụng ' + entry.stockInfo.quantity.toLocaleString('vi-VN') + '.';
        list.appendChild(li);
    });
    banner.appendChild(list);
    banner.classList.add('show');
}

function openAddDetailsModalById(orderId, orderCode, isImport, matchingRow) {
    return openEditDraftModalById(orderId, isImport);
    /* legacy add-details flow retained below for failed form restoration */
    const modalId = isImport ? 'editImportOrderModal' : 'editExportOrderModal';
    const idField = document.getElementById(isImport ? 'editImportOrderId' : 'editExportOrderId');
    const codeLabel = document.getElementById(isImport ? 'editImportOrderCodeLabel' : 'editExportOrderCodeLabel');
    const tbodyId = isImport ? 'importDetailsBody' : 'exportDetailsBody';
    const form = document.getElementById(isImport ? 'editImportOrderForm' : 'editExportOrderForm');
    const serverError = document.getElementById(isImport ? 'importDetailsServerError' : 'exportDetailsServerError');

    if (idField) idField.value = orderId ?? '';
    if (codeLabel) codeLabel.textContent = orderCode || ('#' + orderId);
    if (form) clearOrderFormErrors(form);
    if (serverError) {
        serverError.textContent = '';
        serverError.classList.remove('show');
    }
    if (!isImport) {
        updateExportExistingLinesNote(matchingRow || null);
    }

    const tbody = document.getElementById(tbodyId);
    tbody.replaceChildren();
    addOrderDetailRow(tbodyId, isImport);
    if (!isImport) {
        updateExportStockWarnings(tbodyId);
    }
    openDraftModal(modalId);
}

async function openEditDraftModalById(orderId, isImport) {
    const prefix = isImport ? 'Import' : 'Export';
    const modalId = isImport ? 'editImportOrderModal' : 'editExportOrderModal';
    const bodyId = isImport ? 'importDetailsBody' : 'exportDetailsBody';
    const error = document.getElementById(isImport ? 'importDetailsServerError' : 'exportDetailsServerError');
    try {
        const response = await fetch('/' + prefix + 'Order/EditData/' + encodeURIComponent(orderId), { headers: { 'Accept': 'application/json' } });
        const data = await response.json();
        if (!response.ok) throw new Error(data.message || 'Không thể nạp phiếu nháp.');
        document.getElementById('edit' + prefix + 'OrderId').value = data.id;
        document.getElementById('edit' + prefix + 'OrderVersion').value = data.version;
        document.getElementById('edit' + prefix + 'OrderCodeLabel').textContent = data.code || ('#' + data.id);
        const submitButton = document.querySelector('#edit' + prefix + 'OrderForm button[name="SubmitAfterSave"]');
        submitButton.hidden = submitButton.disabled = !data.canSubmit;
        if (isImport) {
            const supplier = document.getElementById('editImportSupplier');
            supplier.querySelector('option[data-retained]')?.remove();
            selectDraftOption(supplier, data.supplierId, data.supplierName + ' — Ngừng sử dụng');
            document.getElementById('editImportDate').value = data.orderDate || '';
        } else {
            document.getElementById('editExportType').value = data.type || 'DELIVERY';
            document.getElementById('editExportDate').value = data.orderDate || '';
            document.getElementById('editExportDestination').value = data.destination || '';
            document.getElementById('editExportReason').value = data.reason || '';
        }
        const body = document.getElementById(bodyId);
        body.replaceChildren();
        (data.details || []).forEach(item => {
            addOrderDetailRow(bodyId, isImport);
            const row = body.lastElementChild;
            row.dataset.detailId = item.id || '0';
            row.dataset.originalProductId = item.productId;
            row.dataset.originalUnitPrice = item.unitPrice;
            const product = row.querySelector('.detail-product');
            const selected = selectDraftOption(product, item.productId, item.productName + ' (' + item.productSku + ') — Ngừng kinh doanh');
            if (isImport) selected.dataset.hasExpiry = String(item.hasExpiry);
            else {
                selected.dataset.name = item.productName;
                selected.dataset.hasStock = String(Number.isInteger(item.availableStock));
                selected.dataset.stock = item.availableStock ?? '';
            }
            row.querySelector('.detail-qty').value = item.quantity ?? '';
            row.querySelector('.detail-price').value = item.unitPrice ?? '';
            if (isImport) {
                syncImportExpiryInputs(row);
                row.querySelector('.detail-mfg').value = item.manufacturingDate || '';
                row.querySelector('.detail-exp').value = item.expiryDate || '';
            }
        });
        if (!body.children.length) addOrderDetailRow(bodyId, isImport);
        recalculateOrderTotals(bodyId);
        if (!isImport) updateExportStockWarnings(bodyId);
        if (error) { error.textContent = ''; error.classList.remove('show'); }
        openDraftModal(modalId);
    } catch (e) {
        if (error) { error.textContent = e.message; error.classList.add('show'); }
    }
}

// Retain a catalog item only on the draft field that already references it.
function selectDraftOption(select, id, retainedLabel) {
    let option = Array.from(select.options).find(option => option.value === String(id) && !option.disabled);
    if (!option) {
        option = new Option(retainedLabel, id);
        option.dataset.retained = 'true';
        select.add(option);
    }
    option.selected = true;
    return option;
}

async function submitUnifiedDraftForm(event, isImport) {
    event.preventDefault();
    const form = event.currentTarget;
    if (form.dataset.saving === 'true') return;
    const bodyId = isImport ? 'importDetailsBody' : 'exportDetailsBody';
    const body = document.getElementById(bodyId);
    const rows = body ? Array.from(body.querySelectorAll('tr.order-detail-row')) : [];
    const emptyError = document.getElementById(isImport ? 'err-importDetailsRows' : 'err-exportDetailsRows');
    const emptySubmit = !rows.length && event.submitter?.name === 'SubmitAfterSave';
    setOrderFieldError(null, emptyError, emptySubmit ? 'Phiếu cần ít nhất một dòng sản phẩm để gửi duyệt.' : '');
    if (emptySubmit || rows.map(row => validateDetailRow(row, isImport)).includes(false)) return;
    rows.forEach((row, index) => {
        row.querySelector('.detail-product').name = `Details[${index}].ProductId`;
        row.querySelector('.detail-qty').name = `Details[${index}].Quantity`;
        row.querySelector('.detail-price').name = `Details[${index}].UnitPrice`;
        let id = row.querySelector('.detail-id');
        if (!id) {
            id = document.createElement('input');
            id.type = 'hidden';
            id.className = 'detail-id';
            row.firstElementChild.appendChild(id);
        }
        id.name = `Details[${index}].Id`;
        id.value = row.dataset.detailId || '0';
        if (isImport) { row.querySelector('.detail-mfg').name = `Details[${index}].ManufacturingDate`; row.querySelector('.detail-exp').name = `Details[${index}].ExpiryDate`; }
    });
    const fields = new FormData(form);
    if (event.submitter?.name) fields.append(event.submitter.name, event.submitter.value);
    const error = document.getElementById(isImport ? 'importDetailsServerError' : 'exportDetailsServerError');
    setOrderFieldError(null, error, '');
    form.dataset.saving = 'true';
    try {
        const response = await fetch(form.action, {
            method: 'POST',
            redirect: 'manual',
            headers: { Accept: 'application/json' },
            body: new URLSearchParams(fields)
        });
        if (response.type === 'opaqueredirect') {
            window.location.assign(form.dataset.returnUrl);
            return;
        }
        if (response.status === 409) {
            const { message } = await response.json();
            setOrderFieldError(null, error, message + ' Nội dung đã nhập còn trong biểu mẫu. Hãy sao chép phần cần giữ trước khi đóng và mở lại phiếu.');
            return;
        }
        const message = response.headers.get('content-type')?.startsWith('text/plain') ? await response.text() : '';
        setOrderFieldError(null, error, message || 'Không thể lưu phiếu. Hãy kiểm tra thông tin hoặc mở lại phiếu trước khi thử lại.');
    } catch {
        setOrderFieldError(null, error, 'Không nhận được kết quả lưu. Hãy kiểm tra trạng thái phiếu trước khi thử lại.');
    } finally {
        delete form.dataset.saving;
    }
}

function openLegacyAddDetailsModal(button, modalId, isImport) {
    const row = button.closest('tr');
    openAddDetailsModalById(row.dataset.id, row.dataset.code, isImport, row);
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
    qtyInput.setAttribute('aria-label', isImport ? 'Số lượng nhập' : 'Số lượng xuất');
    if (!isImport && document.getElementById('exportExpiryQuantityHint')) {
        qtyInput.setAttribute('aria-describedby', 'exportExpiryQuantityHint');
    }
    qtyInput.oninput = () => {
        recalculateOrderTotals(tbodyId);
        validateDetailRow(tr, isImport);
        if (!isImport) updateExportStockWarnings(tbodyId);
    };
    const qtyErr = document.createElement('span');
    qtyErr.className = 'validation-error detail-qty-error';
    qtyTd.append(qtyInput, qtyErr);
    if (!isImport) {
        const stockWarn = document.createElement('span');
        stockWarn.className = 'stock-row-warning detail-stock-warning';
        qtyTd.appendChild(stockWarn);
    }

    const cfg = getDetailTableConfig(tbodyId, isImport);
    const canEditExportPrice = isImport
        || document.getElementById(cfg.formId)?.dataset?.canEditPrice !== 'false';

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

    if (isImport) {
        tr.append(productTd, qtyTd, priceTd);
    } else {
        const stockTd = document.createElement('td');
        stockTd.className = 'detail-stock-cell';
        const stockBadge = document.createElement('span');
        stockBadge.className = 'stock-badge detail-stock-badge stock-placeholder';
        stockBadge.dataset.stockState = 'none';
        stockBadge.textContent = '—';
        stockTd.appendChild(stockBadge);
        tr.append(productTd, stockTd, qtyTd, priceTd);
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

    const emptyErr = cfg.rowsErrorId ? document.getElementById(cfg.rowsErrorId) : null;
    if (emptyErr) {
        emptyErr.textContent = '';
        emptyErr.classList.remove('show');
    }
    recalculateOrderTotals(tbodyId);
    if (!isImport) updateExportStockWarnings(tbodyId);
}

function removeOrderDetailRow(button, tbodyId) {
    const tbody = document.getElementById(tbodyId);
    if (!tbody) return;
    button.closest('tr').remove();
    recalculateOrderTotals(tbodyId);
    const cfg = getDetailTableConfig(tbodyId, false);
    if (!cfg.isImport) updateExportStockWarnings(tbodyId);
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
        const defaultPrice = !isImport && priceInput.readOnly && option.value === row.dataset.originalProductId
            ? row.dataset.originalUnitPrice
            : isImport ? option.dataset.cost : option.dataset.export;
        if (defaultPrice !== undefined && defaultPrice !== '') {
            priceInput.value = defaultPrice;
        }
    }
    const tbodyId = row.closest('tbody').id;
    if (isImport) {
        syncImportExpiryInputs(row);
    } else {
        updateExportStockWarnings(tbodyId);
    }
    recalculateOrderTotals(tbodyId);
}

function recalculateOrderTotals(tbodyId) {
    const cfg = getDetailTableConfig(tbodyId, tbodyId === 'importDetailsBody');
    const tbody = document.getElementById(tbodyId);
    if (!tbody) return;

    let totalLines = 0;
    let totalQty = 0;
    let totalAmount = 0;

    tbody.querySelectorAll('tr.order-detail-row').forEach(row => {
        const productSelect = row.querySelector('.detail-product');
        const qtyRaw = row.querySelector('.detail-qty').value;
        const priceRaw = row.querySelector('.detail-price').value;
        const qty = Number(qtyRaw);
        const price = Number(priceRaw);

        const hasProduct = Boolean(productSelect && productSelect.value);
        const validQty = Number.isFinite(qty) && qty > 0 ? qty : 0;
        const validPrice = Number.isFinite(price) && price >= 0 ? price : 0;
        const subtotal = validQty * validPrice;

        row.querySelector('.order-line-subtotal').textContent = formatCurrencyVnd(subtotal);
        if (hasProduct) {
            totalLines += 1;
            totalQty += validQty;
            totalAmount += subtotal;
        } else if (!cfg.totalLinesId) {
            totalQty += validQty;
            totalAmount += subtotal;
        }
    });

    const totalLinesEl = cfg.totalLinesId ? document.getElementById(cfg.totalLinesId) : null;
    const totalQtyEl = cfg.totalQtyId ? document.getElementById(cfg.totalQtyId) : null;
    const totalAmountEl = cfg.totalAmountId ? document.getElementById(cfg.totalAmountId) : null;
    if (totalLinesEl) totalLinesEl.textContent = totalLines.toLocaleString('vi-VN');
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

    const cfg = getDetailTableConfig(tbodyId, isImport);
    const canEditExportPrice = isImport
        || document.getElementById(cfg.formId)?.dataset?.canEditPrice !== 'false';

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

function confirmApproveOrder(code, isImport) {
    if (isImport) {
        return confirm('Duyệt phiếu nhập ' + code + '? Hệ thống sẽ cập nhật tăng tồn kho theo chi tiết phiếu.');
    }
    return confirm('Duyệt phiếu xuất ' + code + '? Hệ thống sẽ kiểm tra lại tồn kho khả dụng và trừ tồn kho nếu đủ.');
}

function confirmReopenOrder(code) {
    return confirm('Trả phiếu ' + code + ' về trạng thái Nháp để chỉnh sửa và gửi duyệt lại?');
}

const ORDER_REASON_MODAL_CONFIGS = {
    reject: {
        modalId: 'orderRejectModal',
        formId: 'orderRejectForm',
        idFieldId: 'orderRejectId',
        codeLabelId: 'orderRejectCodeLabel',
        bodyCodeLabelId: 'orderRejectBodyCodeLabel',
        reasonInputId: 'orderRejectReason',
        errorId: 'err-orderRejectReason',
        serverErrorId: 'orderRejectServerError',
        requiredMessage: 'Vui lòng nhập lý do từ chối.',
        maxLengthMessage: 'Lý do từ chối không được vượt quá 500 ký tự.'
    },
    cancel: {
        modalId: 'orderCancelModal',
        formId: 'orderCancelForm',
        idFieldId: 'orderCancelId',
        codeLabelId: 'orderCancelCodeLabel',
        bodyCodeLabelId: 'orderCancelBodyCodeLabel',
        reasonInputId: 'orderCancelReason',
        errorId: 'err-orderCancelReason',
        serverErrorId: 'orderCancelServerError',
        requiredMessage: 'Vui lòng nhập lý do hủy phiếu.',
        maxLengthMessage: 'Lý do hủy không được vượt quá 500 ký tự.'
    }
};

function openOrderReasonModal(kind, orderId, orderCode, preservedReason, serverErrorMessage) {
    const cfg = ORDER_REASON_MODAL_CONFIGS[kind];
    if (!cfg) return;
    const modal = document.getElementById(cfg.modalId);
    const form = document.getElementById(cfg.formId);
    if (!modal || !form) return;

    clearOrderFormErrors(form);

    const idField = document.getElementById(cfg.idFieldId);
    const codeLabel = document.getElementById(cfg.codeLabelId);
    const bodyCodeLabel = document.getElementById(cfg.bodyCodeLabelId);
    const reasonInput = document.getElementById(cfg.reasonInputId);
    const serverError = document.getElementById(cfg.serverErrorId);

    if (idField) idField.value = orderId ?? '';
    if (codeLabel) codeLabel.textContent = orderCode || '';
    if (bodyCodeLabel) bodyCodeLabel.textContent = orderCode || '';
    if (reasonInput) reasonInput.value = preservedReason ?? '';
    if (serverError) {
        serverError.textContent = serverErrorMessage || '';
        serverError.classList.toggle('show', Boolean(serverErrorMessage));
    }

    openDraftModal(cfg.modalId);
}

function openRejectOrderModal(button) {
    const row = button?.closest('tr');
    if (!row || row.dataset.status !== 'pending') return;
    openOrderReasonModal('reject', row.dataset.id || '', row.dataset.code || '', '', '');
}

function openCancelOrderModal(button) {
    const row = button?.closest('tr');
    if (!row || row.dataset.status !== 'approved') return;
    openOrderReasonModal('cancel', row.dataset.id || '', row.dataset.code || '', '', '');
}

function validateOrderReasonField(kind) {
    const cfg = ORDER_REASON_MODAL_CONFIGS[kind];
    if (!cfg) return true;
    const input = document.getElementById(cfg.reasonInputId);
    const err = document.getElementById(cfg.errorId);
    if (!input) return true;

    const trimmed = input.value.trim();
    let message = '';
    if (!trimmed) {
        message = cfg.requiredMessage;
    } else if (trimmed.length > 500) {
        message = cfg.maxLengthMessage;
    }
    setOrderFieldError(input, err, message);
    return !message;
}

function validateOrderReasonForm(kind) {
    const cfg = ORDER_REASON_MODAL_CONFIGS[kind];
    if (!cfg) return true;
    const valid = validateOrderReasonField(kind);
    if (!valid) {
        document.getElementById(cfg.reasonInputId)?.focus();
    }
    return valid;
}

const ORDER_TABLE_CONFIGS = {
    importTableBody: {
        formId: 'importFilterForm',
        searchId: 'searchImportInput',
        statusId: 'importStatusFilter',
        typeId: null,
        supplierId: 'importSupplierFilter',
        destinationId: null,
        fromDateId: 'importFromDate',
        toDateId: 'importToDate',
        dateErrorId: 'importFilterDateError',
        pageSizeId: 'importPageSize',
        emptyRowId: 'importEmptyRow',
        infoId: 'importPaginationInfo',
        buttonsId: 'importPaginationButtons',
        label: 'phiếu nhập',
        currentPage: 1
    },
    exportTableBody: {
        formId: 'exportFilterForm',
        searchId: 'searchExportInput',
        statusId: 'exportStatusFilter',
        typeId: null,
        supplierId: null,
        destinationId: 'exportDestinationFilter',
        fromDateId: 'exportFromDate',
        toDateId: 'exportToDate',
        dateErrorId: 'exportFilterDateError',
        pageSizeId: 'exportPageSize',
        emptyRowId: 'exportEmptyRow',
        infoId: 'exportPaginationInfo',
        buttonsId: 'exportPaginationButtons',
        label: 'phiếu xuất',
        currentPage: 1
    },
    damagedTableBody: {
        formId: 'damagedFilterForm',
        searchId: 'searchDamagedInput',
        statusId: 'damagedStatusFilter',
        typeId: 'damagedTypeFilter',
        supplierId: null,
        destinationId: null,
        fromDateId: 'damagedFromDate',
        toDateId: 'damagedToDate',
        dateErrorId: 'damagedFilterDateError',
        pageSizeId: 'damagedPageSize',
        emptyRowId: 'damagedEmptyRow',
        infoId: 'damagedPaginationInfo',
        buttonsId: 'damagedPaginationButtons',
        label: 'phiếu xuất hủy',
        currentPage: 1
    }
};

function setOptionalOrderSearchParam(url, key, value) {
    const trimmed = (value || '').trim();
    if (trimmed) url.searchParams.set(key, trimmed);
    else url.searchParams.delete(key);
}

function validateOrderDateRange(tbodyId) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    if (!cfg) return true;
    const fromInput = cfg.fromDateId ? document.getElementById(cfg.fromDateId) : null;
    const toInput = cfg.toDateId ? document.getElementById(cfg.toDateId) : null;
    const errorEl = cfg.dateErrorId ? document.getElementById(cfg.dateErrorId) : null;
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

function initOrderFilterForm(tbodyId) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    if (!cfg) return;
    const form = cfg.formId ? document.getElementById(cfg.formId) : null;
    if (!form) return;

    const fieldIds = [
        cfg.searchId,
        cfg.statusId,
        cfg.typeId,
        cfg.supplierId,
        cfg.destinationId,
        cfg.fromDateId,
        cfg.toDateId
    ].filter(Boolean);

    fieldIds.forEach(id => {
        const el = document.getElementById(id);
        if (!el) return;
        const onFieldUpdate = () => {
            if (id === cfg.fromDateId || id === cfg.toDateId) {
                validateOrderDateRange(tbodyId);
            }
            syncOrderExportLinks(tbodyId);
        };
        el.addEventListener('change', onFieldUpdate);
        if (el.tagName === 'INPUT') {
            el.addEventListener('input', onFieldUpdate);
        }
    });

    form.addEventListener('submit', event => {
        syncOrderExportLinks(tbodyId);
        if (!validateOrderDateRange(tbodyId)) {
            event.preventDefault();
            document.getElementById(cfg.fromDateId)?.focus();
        }
    });

    const links = document.querySelectorAll('a[data-order-export-tbody="' + tbodyId + '"]');
    links.forEach(link => {
        link.addEventListener('click', event => {
            syncOrderExportLinks(tbodyId);
            if (!validateOrderDateRange(tbodyId)) {
                event.preventDefault();
                document.getElementById(cfg.fromDateId)?.focus();
            }
        });
    });
}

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

    const pageSize = parseInt(document.getElementById(cfg.pageSizeId)?.value, 10) || 10;
    const rows = Array.from(document.querySelectorAll('#' + tbodyId + ' tr.order-row'));

    const total = rows.length;
    const totalPages = Math.max(1, Math.ceil(total / pageSize));
    if (cfg.currentPage > totalPages) cfg.currentPage = totalPages;

    const startIndex = (cfg.currentPage - 1) * pageSize;
    const endIndex = startIndex + pageSize;

    rows.forEach((row, index) => {
        row.style.display = (index >= startIndex && index < endIndex) ? '' : 'none';
    });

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
    syncOrderExportLinks(tbodyId);
}

function syncOrderExportLinks(tbodyId) {
    const cfg = ORDER_TABLE_CONFIGS[tbodyId];
    if (!cfg) return;
    const links = document.querySelectorAll('a[data-order-export-tbody="' + tbodyId + '"]');
    if (!links.length) return;

    const keyword = document.getElementById(cfg.searchId)?.value || '';
    const status = document.getElementById(cfg.statusId)?.value || '';
    const type = cfg.typeId ? (document.getElementById(cfg.typeId)?.value || '') : '';
    const supplierId = cfg.supplierId ? (document.getElementById(cfg.supplierId)?.value || '') : '';
    const destination = cfg.destinationId ? (document.getElementById(cfg.destinationId)?.value || '') : '';
    const fromDate = cfg.fromDateId ? (document.getElementById(cfg.fromDateId)?.value || '') : '';
    const toDate = cfg.toDateId ? (document.getElementById(cfg.toDateId)?.value || '') : '';

    links.forEach(link => {
        const url = new URL(link.getAttribute('href') || '', window.location.origin);
        setOptionalOrderSearchParam(url, 'Keyword', keyword);
        setOptionalOrderSearchParam(url, 'Status', status);
        setOptionalOrderSearchParam(url, 'FromDate', fromDate);
        setOptionalOrderSearchParam(url, 'ToDate', toDate);

        if (cfg.typeId) {
            setOptionalOrderSearchParam(url, 'Type', type);
        }
        if (cfg.supplierId) {
            setOptionalOrderSearchParam(url, 'SupplierId', supplierId);
        }
        if (cfg.destinationId) {
            setOptionalOrderSearchParam(url, 'Destination', destination);
        }

        link.setAttribute('href', url.pathname + url.search);
    });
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
        if (document.getElementById(tbodyId)) {
            initOrderFilterForm(tbodyId);
            renderOrderTable(tbodyId);
        }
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
        const matchingRow = document.querySelector('tr.order-row[data-id="' + String(state.orderId) + '"]');
        if (orderId) orderId.value = state.orderId;
        if (codeLabel) codeLabel.textContent = state.orderCode || matchingRow?.dataset.code || ('#' + state.orderId);
        if (message) {
            message.textContent = state.error || '';
            message.classList.toggle('show', !!state.error);
        }
        if (!isImport) {
            updateExportExistingLinesNote(matchingRow);
        }
        body.replaceChildren();
        const restoredRows = Array.isArray(state.rows) && state.rows.length > 0 ? state.rows : [null];
        for (const item of restoredRows) {
            addOrderDetailRow(bodyId, isImport);
            if (!item) continue;
            const row = body.lastElementChild;
            const productSelect = row.querySelector('.detail-product');
            const qtyInput = row.querySelector('.detail-qty');
            const priceInput = row.querySelector('.detail-price');
            productSelect.value = item.productId ? String(item.productId) : '';
            qtyInput.value = item.quantity ?? '';
            if (item.unitPrice !== null && item.unitPrice !== undefined && item.unitPrice !== '') {
                priceInput.value = item.unitPrice;
            } else if (!isImport && productSelect.selectedIndex >= 0) {
                const defaultPrice = productSelect.options[productSelect.selectedIndex]?.dataset.export;
                if (defaultPrice !== undefined && defaultPrice !== '') {
                    priceInput.value = defaultPrice;
                }
            }
            if (isImport) {
                syncImportExpiryInputs(row);
                if (!row.querySelector('.detail-mfg').disabled) {
                    row.querySelector('.detail-mfg').value = item.manufacturingDate ?? '';
                    row.querySelector('.detail-exp').value = item.expiryDate ?? '';
                }
            }
        }
        recalculateOrderTotals(bodyId);
        if (!isImport) updateExportStockWarnings(bodyId);
        openDraftModal(isImport ? 'addImportDetailsModal' : 'addExportDetailsModal');
    }

    const restoreActionEl = document.getElementById('restoreOrderAction');
    if (restoreActionEl) {
        try {
            const state = JSON.parse(restoreActionEl.textContent);
            const action = typeof state?.action === 'string' ? state.action.toLowerCase() : '';
            if (ORDER_REASON_MODAL_CONFIGS[action]) {
                const matchingRow = document.querySelector('tr.order-row[data-id="' + String(state.orderId) + '"]');
                const code = state.orderCode || matchingRow?.dataset.code || (state.orderId ? '#' + state.orderId : '');
                openOrderReasonModal(action, state.orderId, code, state.reason ?? '', state.error ?? '');
            }
        } catch {
            // Ignore malformed restoration payload
        }
    }

    restoreFailedCreateOrderModal('restoreCreateImport', {
        modalId: 'createImportModal',
        formId: 'createImportForm',
        tbodyId: 'createImportDetailsBody',
        isImport: true,
        serverErrorId: 'createImportServerError',
        submitAfterId: 'createImportSubmitAfter',
        applyHeader: order => {
            const codeEl = document.getElementById('createImportCode');
            const supEl = document.getElementById('createImportSupplierId');
            const dateEl = document.getElementById('createImportDate');
            if (codeEl) codeEl.value = order?.code ?? '';
            if (supEl) supEl.value = order?.supplierId ? String(order.supplierId) : '';
            if (dateEl) dateEl.value = order?.importDate || getTodayDateString();
        }
    });

    restoreFailedCreateOrderModal('restoreCreateExport', {
        modalId: 'createExportModal',
        formId: 'createExportForm',
        tbodyId: 'createExportDetailsBody',
        isImport: false,
        serverErrorId: 'createExportServerError',
        submitAfterId: 'createExportSubmitAfter',
        applyHeader: order => {
            const codeEl = document.getElementById('createExportCode');
            const destEl = document.getElementById('createExportDestination');
            const dateEl = document.getElementById('createExportDate');
            if (codeEl) codeEl.value = order?.code ?? '';
            if (destEl) destEl.value = order?.destination ?? '';
            if (dateEl) dateEl.value = order?.exportDate || getTodayDateString();
        }
    });

    restoreFailedCreateOrderModal('restoreCreateDamaged', {
        modalId: 'createDamagedModal',
        formId: 'createDamagedForm',
        tbodyId: 'createDamagedDetailsBody',
        isImport: false,
        serverErrorId: 'createDamagedServerError',
        submitAfterId: 'createDamagedSubmitAfter',
        applyHeader: order => {
            const codeEl = document.getElementById('createDamagedCode');
            const typeEl = document.getElementById('createDamagedType');
            const dateEl = document.getElementById('createDamagedDate');
            const reasonEl = document.getElementById('createDamagedReason');
            if (codeEl) codeEl.value = order?.code ?? '';
            if (typeEl) typeEl.value = order?.type ?? '';
            if (dateEl) dateEl.value = order?.exportDate || getTodayDateString();
            if (reasonEl) reasonEl.value = order?.reason ?? '';
        }
    });

    initOrderDetailModal();
});

function populateOrderDetailRows(tbodyId, isImport, items) {
    const body = document.getElementById(tbodyId);
    if (!body) return;
    body.replaceChildren();
    const rowsToRender = Array.isArray(items) && items.length > 0 ? items : [null];
    for (const item of rowsToRender) {
        addOrderDetailRow(tbodyId, isImport);
        if (!item) continue;
        const row = body.lastElementChild;
        if (!row) continue;
        const productSelect = row.querySelector('.detail-product');
        const qtyInput = row.querySelector('.detail-qty');
        const priceInput = row.querySelector('.detail-price');
        if (productSelect) productSelect.value = item.productId ? String(item.productId) : '';
        if (qtyInput) qtyInput.value = item.quantity ?? '';
        if (priceInput) {
            if (item.unitPrice !== null && item.unitPrice !== undefined && item.unitPrice !== '') {
                priceInput.value = item.unitPrice;
            } else if (!isImport && productSelect && productSelect.selectedIndex >= 0) {
                const defaultPrice = productSelect.options[productSelect.selectedIndex]?.dataset.export;
                if (defaultPrice !== undefined && defaultPrice !== '') {
                    priceInput.value = defaultPrice;
                }
            }
        }
        if (isImport) {
            syncImportExpiryInputs(row);
            const mfgEl = row.querySelector('.detail-mfg');
            const expEl = row.querySelector('.detail-exp');
            if (mfgEl && !mfgEl.disabled) mfgEl.value = item.manufacturingDate ?? '';
            if (expEl && !expEl.disabled) expEl.value = item.expiryDate ?? '';
        }
    }
    recalculateOrderTotals(tbodyId);
    if (!isImport) updateExportStockWarnings(tbodyId);
}

function restoreFailedCreateOrderModal(scriptId, config) {
    const dataEl = document.getElementById(scriptId);
    if (!dataEl) return;
    let payload = null;
    try {
        payload = JSON.parse(dataEl.textContent);
    } catch {
        return;
    }
    const form = document.getElementById(config.formId);
    if (form) clearOrderFormErrors(form);
    const serverError = document.getElementById(config.serverErrorId);
    if (serverError) {
        serverError.textContent = payload?.error || '';
        serverError.classList.toggle('show', Boolean(payload?.error));
    }
    setCreateOrderSubmitMode(config.submitAfterId, Boolean(payload?.order?.submitAfterCreate));
    config.applyHeader(payload?.order || {});
    populateOrderDetailRows(config.tbodyId, config.isImport, payload?.order?.details || []);
    openDraftModal(config.modalId);
}

function orderStatusBadgeClass(status) {
    switch ((status || '').trim().toUpperCase()) {
        case 'PENDING': return 'status-pending';
        case 'APPROVED': return 'status-approved';
        case 'REJECTED': return 'status-rejected';
        case 'CANCELLED': return 'status-cancelled';
        default: return 'status-draft';
    }
}

let orderDetailAbortController = null;
let lastOrderDetailRequest = null;

function setOrderDetailVisibility(state) {
    const loadingEl = document.getElementById('orderDetailLoading');
    const errorEl = document.getElementById('orderDetailError');
    const hostEl = document.getElementById('orderDetailContentHost');
    if (loadingEl) loadingEl.hidden = state !== 'loading';
    if (errorEl) errorEl.hidden = state !== 'error';
    if (hostEl) hostEl.hidden = state !== 'content';
}

function updateOrderDetailHeader(info) {
    const codeEl = document.getElementById('orderDetailCode');
    const typeEl = document.getElementById('orderDetailTypeBadge');
    const statusEl = document.getElementById('orderDetailStatusBadge');
    if (codeEl) {
        const code = (info.code || '').trim();
        codeEl.textContent = code;
        codeEl.hidden = !code;
    }
    if (typeEl) {
        const typeLabel = (info.typeLabel || '').trim();
        typeEl.textContent = typeLabel;
        typeEl.hidden = !typeLabel;
    }
    if (statusEl) {
        const label = (info.statusLabel || '').trim();
        const cls = (info.statusClass || orderStatusBadgeClass(info.status)).trim();
        statusEl.textContent = label;
        statusEl.className = label ? ('status-badge ' + cls) : 'status-badge';
        statusEl.hidden = !label;
    }
}

function closeOrderDetailModal() {
    if (orderDetailAbortController) {
        orderDetailAbortController.abort();
        orderDetailAbortController = null;
    }
    closeDraftModal('orderDetailModal');
}

function bindOrderDetailContent(host) {
    if (!host || typeof host.querySelector !== 'function') return;

    const section = host.querySelector('#orderDetailSection');
    if (section && section.dataset) {
        updateOrderDetailHeader({
            code: section.dataset.orderCode || '',
            typeLabel: section.dataset.orderTypeLabel || '',
            status: section.dataset.orderStatus || '',
            statusLabel: section.dataset.orderStatusLabel || '',
            statusClass: section.dataset.orderStatusClass || ''
        });
    }

    const tabButtons = typeof host.querySelectorAll === 'function'
        ? Array.from(host.querySelectorAll('[data-order-detail-tab]'))
        : [];
    const tabPanels = typeof host.querySelectorAll === 'function'
        ? Array.from(host.querySelectorAll('[data-order-detail-panel]'))
        : [];

    function activateTab(tabName) {
        tabButtons.forEach(btn => {
            const active = btn.dataset?.orderDetailTab === tabName;
            btn.classList?.toggle?.('active', active);
            btn.setAttribute?.('aria-selected', active ? 'true' : 'false');
        });
        tabPanels.forEach(panel => {
            panel.hidden = panel.dataset?.orderDetailPanel !== tabName;
        });
    }

    tabButtons.forEach(btn => {
        btn.addEventListener('click', () => activateTab(btn.dataset?.orderDetailTab));
    });

    if (typeof host.querySelectorAll === 'function') {
        host.querySelectorAll('[data-close-order-detail="true"]').forEach(btn => {
            btn.addEventListener('click', closeOrderDetailModal);
        });

        host.querySelectorAll('[data-detail-action]').forEach(btn => {
            btn.addEventListener('click', () => {
                const action = btn.dataset?.detailAction;
                const orderId = btn.dataset?.orderId || '';
                const orderCode = btn.dataset?.orderCode || '';
                const orderKind = btn.dataset?.orderKind || '';
                const isImport = btn.dataset?.isImport === 'true';
                const matchingRow = document.querySelector('tr.order-row[data-id="' + String(orderId) + '"]');

                closeOrderDetailModal();

                if (action === 'add-details') {
                    openAddDetailsModalById(orderId, orderCode, isImport, matchingRow);
                } else if (action === 'edit-draft') {
                    openEditDraftModalById(orderId, orderKind === 'import');
                } else if (action === 'delete-draft') {
                    const kind = orderKind === 'import' ? 'Import' : (orderKind === 'damaged' ? 'Damaged' : 'Export');
                    openDeleteOrderDraft(kind, orderId, orderCode, btn.dataset.draftVersion);
                } else if (action === 'reject') {
                    openOrderReasonModal('reject', orderId, orderCode, '', '');
                } else if (action === 'cancel') {
                    openOrderReasonModal('cancel', orderId, orderCode, '', '');
                }
            });
        });
    }
}

async function openOrderDetailModal(requestInfo) {
    const modal = document.getElementById('orderDetailModal');
    const hostEl = document.getElementById('orderDetailContentHost');
    const errorTextEl = document.getElementById('orderDetailErrorText');
    if (!modal) return;

    const orderId = Number(requestInfo?.id);
    if (!Number.isInteger(orderId) || orderId <= 0) return;

    lastOrderDetailRequest = requestInfo;
    updateOrderDetailHeader(requestInfo);
    setOrderDetailVisibility('loading');
    openDraftModal('orderDetailModal');

    if (orderDetailAbortController) orderDetailAbortController.abort();
    const controller = new AbortController();
    orderDetailAbortController = controller;

    const baseUrl = modal.dataset?.detailUrl || '/ImportOrder/Detail';
    const url = new URL(baseUrl.replace(/\/$/, '') + '/' + orderId, window.location.origin);

    try {
        const response = await fetch(url.pathname + url.search, {
            cache: 'no-store',
            headers: { 'X-Requested-With': 'XMLHttpRequest' },
            signal: controller.signal
        });

        if (response.status === 401) {
            closeOrderDetailModal();
            return;
        }

        if (!response.ok) {
            let message = response.status === 403
                ? 'Bạn không có quyền xem chi tiết phiếu này.'
                : 'Không thể tải chi tiết phiếu.';
            try {
                const payload = await response.json();
                if (payload?.message) message = payload.message;
            } catch {
                // Ignore non-JSON error
            }
            if (errorTextEl) errorTextEl.textContent = message;
            setOrderDetailVisibility('error');
            return;
        }

        const html = await response.text();
        if (orderDetailAbortController !== controller) return;

        if (hostEl) {
            hostEl.innerHTML = html;
            setOrderDetailVisibility('content');
            bindOrderDetailContent(hostEl);
        }
    } catch (err) {
        if (err && err.name === 'AbortError') return;
        if (errorTextEl) errorTextEl.textContent = 'Lỗi kết nối khi tải chi tiết phiếu. Vui lòng thử lại.';
        setOrderDetailVisibility('error');
    } finally {
        if (orderDetailAbortController === controller) orderDetailAbortController = null;
    }
}

function initOrderDetailModal() {
    const modal = document.getElementById('orderDetailModal');
    if (!modal || modal.dataset.initialized === 'true') return;
    modal.dataset.initialized = 'true';

    document.addEventListener('click', event => {
        const trigger = event.target?.closest?.('[data-order-detail-open="true"]');
        if (!trigger) return;
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
            return;
        }
        const orderId = Number(trigger.dataset?.orderId);
        if (!Number.isInteger(orderId) || orderId <= 0) return;

        event.preventDefault();

        const dropdown = trigger.closest?.('[data-row-action-dropdown]');
        if (dropdown) {
            dropdown.classList?.remove?.('is-open');
            const menu = dropdown.querySelector?.('.row-action-menu');
            const moreBtn = dropdown.querySelector?.('.row-action-more');
            if (menu) menu.hidden = true;
            moreBtn?.setAttribute?.('aria-expanded', 'false');
        }

        openOrderDetailModal({
            id: orderId,
            code: trigger.dataset?.orderCode || '',
            status: trigger.dataset?.orderStatus || '',
            statusLabel: trigger.dataset?.orderStatusLabel || ''
        });
    });

    modal.addEventListener('click', event => {
        if (event.target === modal) closeOrderDetailModal();
    });

    modal.querySelectorAll?.('[data-close-order-detail="true"]')?.forEach(btn => {
        btn.addEventListener('click', closeOrderDetailModal);
    });

    const retryBtn = document.getElementById('orderDetailRetryBtn');
    retryBtn?.addEventListener('click', () => {
        if (lastOrderDetailRequest) openOrderDetailModal(lastOrderDetailRequest);
    });
}
