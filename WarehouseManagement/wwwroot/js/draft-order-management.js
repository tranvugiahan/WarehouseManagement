function openDraftModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.add('show');
}

function closeDraftModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.remove('show');
}

function setDraftFieldError(inputId, errorId, message) {
    const input = document.getElementById(inputId);
    const err = document.getElementById(errorId);
    if (input) input.classList.toggle('is-invalid', Boolean(message));
    if (err) err.textContent = message || '';
}

function clearDraftFieldError(el) {
    if (!el) return;
    el.classList.remove('is-invalid');
    const err = document.getElementById(el.id + 'Error');
    if (err) err.textContent = '';
}

function clearFormErrors(formId) {
    const form = document.getElementById(formId);
    if (!form) return;
    form.querySelectorAll('.is-invalid').forEach(el => el.classList.remove('is-invalid'));
    form.querySelectorAll('.field-error').forEach(el => { el.textContent = ''; });
}

function isDraftRow(row) {
    return Boolean(row && row.dataset.status === 'draft');
}

// ================= UI-07: PHIẾU NHẬP NHÁP =================
function toggleImportExpiryFields(selectEl) {
    const hasExpiry = selectEl?.selectedOptions[0]?.dataset.hasExpiry === 'true';
    const row = document.getElementById('editImportExpiryRow');
    const reqMarks = document.querySelectorAll('#editImportExpiryRow .expiry-req');
    if (row) row.style.opacity = hasExpiry ? '1' : '0.7';
    reqMarks.forEach(m => { m.style.display = hasExpiry ? 'inline' : 'none'; });

    if (!hasExpiry) {
        setDraftFieldError('editImportMfgDate', 'editImportMfgDateError', '');
        setDraftFieldError('editImportExpDate', 'editImportExpDateError', '');
    }
}

function openEditImportDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    clearFormErrors('editImportForm');
    document.getElementById('editImportId').value = row.dataset.id || '';
    document.getElementById('editImportCodeLabel').textContent = row.dataset.code || '';
    document.getElementById('editImportSupplier').value = row.dataset.supplier || '';

    const productSelect = document.getElementById('editImportProduct');
    productSelect.value = row.dataset.product || '';
    toggleImportExpiryFields(productSelect);

    document.getElementById('editImportQuantity').value = row.dataset.quantity || '';
    document.getElementById('editImportPrice').value = row.dataset.price || '';
    document.getElementById('editImportMfgDate').value = row.dataset.mfg || '';
    document.getElementById('editImportExpDate').value = row.dataset.exp || '';
    document.getElementById('editImportNote').value = row.dataset.note || '';

    openDraftModal('editImportModal');
}

function openDeleteImportDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    openDeleteOrderDraft('Import', row.dataset.id, row.dataset.code, row.dataset.draftVersion);
}

function openDeleteOrderDraft(kind, id, code, version) {
    const form = document.getElementById('delete' + kind + 'DraftForm');
    form.elements.namedItem('id').value = id || '';
    form.elements.namedItem('Version').value = version || '';
    document.getElementById('delete' + kind + 'CodeLabel').textContent = code || '';
    openDraftModal('delete' + kind + 'DraftModal');
}

function validateImportDraftForm(e) {
    let valid = true;
    const supplier = document.getElementById('editImportSupplier')?.value.trim() || '';
    const productSelect = document.getElementById('editImportProduct');
    const product = productSelect?.value.trim() || '';
    const qty = Number(document.getElementById('editImportQuantity')?.value);
    const hasExpiry = productSelect?.selectedOptions[0]?.dataset.hasExpiry === 'true';
    const mfg = document.getElementById('editImportMfgDate')?.value || '';
    const exp = document.getElementById('editImportExpDate')?.value || '';

    if (!supplier) {
        setDraftFieldError('editImportSupplier', 'editImportSupplierError', 'Vui lòng chọn nhà cung cấp.');
        valid = false;
    }
    if (!product) {
        setDraftFieldError('editImportProduct', 'editImportProductError', 'Vui lòng chọn sản phẩm.');
        valid = false;
    }
    if (!Number.isFinite(qty) || qty <= 0) {
        setDraftFieldError('editImportQuantity', 'editImportQuantityError', 'Số lượng nhập phải lớn hơn 0.');
        valid = false;
    }
    if (hasExpiry) {
        if (!mfg) {
            setDraftFieldError('editImportMfgDate', 'editImportMfgDateError', 'Vui lòng nhập NSX cho sản phẩm có hạn sử dụng.');
            valid = false;
        }
        if (!exp) {
            setDraftFieldError('editImportExpDate', 'editImportExpDateError', 'Vui lòng nhập HSD cho sản phẩm có hạn sử dụng.');
            valid = false;
        }
        if (mfg && exp && exp < mfg) {
            setDraftFieldError('editImportExpDate', 'editImportExpDateError', 'HSD không được nhỏ hơn NSX.');
            valid = false;
        }
    }

    if (!valid && e) e.preventDefault();
    return valid;
}

// ================= UI-08: PHIẾU XUẤT GIAO HÀNG NHÁP =================
function updateExportAvailableStock(selectEl, labelId = 'editExportAvailableStock') {
    const stockLabel = document.getElementById(labelId);
    if (!stockLabel) return;
    const option = selectEl?.selectedOptions?.[0];
    if (!option || !option.value) {
        stockLabel.textContent = 'Chọn sản phẩm để xem tồn khả dụng.';
        stockLabel.className = 'text-muted d-block';
        return;
    }
    const hasStock = option.dataset.hasStock === 'true';
    const raw = option.dataset.stock;
    const qty = Number(raw);
    if (!hasStock || raw === undefined || raw === '' || !Number.isFinite(qty) || !Number.isInteger(qty)) {
        stockLabel.textContent = 'Tồn khả dụng: Chưa có dữ liệu tồn kho';
        stockLabel.className = 'text-muted d-block';
        return;
    }
    if (qty <= 0) {
        stockLabel.textContent = `Tồn khả dụng: ${qty.toLocaleString('vi-VN')} (Hết hàng)`;
        stockLabel.className = 'text-danger d-block';
        return;
    }
    stockLabel.textContent = `Tồn khả dụng: ${qty.toLocaleString('vi-VN')}`;
    stockLabel.className = 'text-muted d-block';
}

function openEditExportDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    clearFormErrors('editExportForm');
    document.getElementById('editExportId').value = row.dataset.id || '';
    document.getElementById('editExportCodeLabel').textContent = row.dataset.code || '';
    document.getElementById('editExportDestination').value = row.dataset.destination || '';

    const productSelect = document.getElementById('editExportProduct');
    productSelect.value = row.dataset.product || '';
    updateExportAvailableStock(productSelect);

    document.getElementById('editExportQuantity').value = row.dataset.quantity || '';
    document.getElementById('editExportNote').value = row.dataset.note || '';

    openDraftModal('editExportModal');
}

function openDeleteExportDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    openDeleteOrderDraft('Export', row.dataset.id, row.dataset.code, row.dataset.draftVersion);
}

function validateExportDraftForm(e) {
    let valid = true;
    const dest = document.getElementById('editExportDestination')?.value.trim() || '';
    const product = document.getElementById('editExportProduct')?.value.trim() || '';
    const qty = Number(document.getElementById('editExportQuantity')?.value);

    if (!dest) {
        setDraftFieldError('editExportDestination', 'editExportDestinationError', 'Vui lòng nhập nơi nhận (destination).');
        valid = false;
    }
    if (!product) {
        setDraftFieldError('editExportProduct', 'editExportProductError', 'Vui lòng chọn sản phẩm xuất.');
        valid = false;
    }
    if (!Number.isFinite(qty) || qty <= 0) {
        setDraftFieldError('editExportQuantity', 'editExportQuantityError', 'Số lượng xuất phải lớn hơn 0.');
        valid = false;
    }

    if (!valid && e) e.preventDefault();
    return valid;
}

// ================= UI-09: PHIẾU HƯ HỎNG / HẾT HẠN NHÁP =================
function openEditDamagedDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    clearFormErrors('editDamagedForm');
    document.getElementById('editDamagedId').value = row.dataset.id || '';
    document.getElementById('editDamagedCodeLabel').textContent = row.dataset.code || '';
    document.getElementById('editDamagedType').value = row.dataset.type || '';
    const productSelect = document.getElementById('editDamagedProduct');
    productSelect.value = row.dataset.product || '';
    updateExportAvailableStock(productSelect, 'editDamagedAvailableStock');
    document.getElementById('editDamagedQuantity').value = row.dataset.quantity || '';
    document.getElementById('editDamagedReason').value = row.dataset.reason || '';
    document.getElementById('editDamagedNote').value = row.dataset.note || '';

    openDraftModal('editDamagedModal');
}

function openDeleteDamagedDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    openDeleteOrderDraft('Damaged', row.dataset.id, row.dataset.code, row.dataset.draftVersion);
}

function validateDamagedDraftForm(e) {
    let valid = true;
    const type = document.getElementById('editDamagedType')?.value.trim() || '';
    const product = document.getElementById('editDamagedProduct')?.value.trim() || '';
    const qty = Number(document.getElementById('editDamagedQuantity')?.value);
    const reason = document.getElementById('editDamagedReason')?.value.trim() || '';

    if (!type) {
        setDraftFieldError('editDamagedType', 'editDamagedTypeError', 'Vui lòng chọn loại phiếu (DAMAGE / EXPIRED).');
        valid = false;
    }
    if (!product) {
        setDraftFieldError('editDamagedProduct', 'editDamagedProductError', 'Vui lòng chọn sản phẩm.');
        valid = false;
    }
    if (!Number.isFinite(qty) || qty <= 0) {
        setDraftFieldError('editDamagedQuantity', 'editDamagedQuantityError', 'Số lượng phải lớn hơn 0.');
        valid = false;
    }
    if (!reason) {
        setDraftFieldError('editDamagedReason', 'editDamagedReasonError', 'Vui lòng nhập lý do hư hỏng/hết hạn.');
        valid = false;
    }

    if (!valid && e) e.preventDefault();
    return valid;
}
