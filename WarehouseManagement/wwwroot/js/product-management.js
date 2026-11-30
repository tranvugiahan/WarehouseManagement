const CREATE_PRODUCT_FIELDS = [
    'createSku',
    'createBarcode',
    'createName',
    'createCategoryId',
    'createUnitId',
    'createCostPrice',
    'createExportPrice',
    'createMinimumStock'
];

const EDIT_PRODUCT_FIELDS = [
    'editSku',
    'editBarcode',
    'editName',
    'editCategoryId',
    'editUnitId',
    'editCostPrice',
    'editExportPrice',
    'editMinimumStock'
];

let editingProductRow = null;

function openModal(modalId) {
    const el = document.getElementById(modalId);
    if (el) el.classList.add('show');
}

function closeModal(modalId) {
    const el = document.getElementById(modalId);
    if (el) el.classList.remove('show');
    if (modalId === 'editProductModal') {
        editingProductRow = null;
    }
}

function setProductFieldError(fieldId, message) {
    const input = document.getElementById(fieldId);
    const errEl = document.getElementById(`err-${fieldId}`);
    if (!input) return;

    if (message) {
        input.classList.add('is-invalid');
        if (errEl) {
            errEl.textContent = message;
            errEl.classList.add('show');
        }
    } else {
        input.classList.remove('is-invalid');
        if (errEl) {
            errEl.textContent = '';
            errEl.classList.remove('show');
        }
    }
}

function clearProductErrors(fields) {
    fields.forEach(id => setProductFieldError(id, ''));
}

function openCreateProductModal() {
    const form = document.getElementById('createProductForm');
    if (form) form.reset();
    clearProductErrors(CREATE_PRODUCT_FIELDS);
    openModal('createProductModal');
}

function parseNumberFromCellText(text) {
    const cleaned = String(text || '').replace(/[^\d.,-]/g, '').replace(',', '.').trim();
    const num = Number(cleaned);
    return Number.isNaN(num) ? 0 : num;
}

function findOptionValueByText(selectId, text) {
    const select = document.getElementById(selectId);
    if (!select) return '';
    const target = String(text || '').trim().toLowerCase();
    const match = Array.from(select.options).find(opt => opt.textContent.trim().toLowerCase() === target);
    return match ? match.value : '';
}

function openEditProductModal(btnEl) {
    const row = btnEl?.closest('tr');
    if (!row) return;

    const status = (row.getAttribute('data-status') || 'active').toLowerCase();
    if (status !== 'active') {
        alert('Chỉ được cập nhật sản phẩm đang hoạt động.');
        return;
    }

    editingProductRow = row;
    clearProductErrors(EDIT_PRODUCT_FIELDS);

    const id = row.getAttribute('data-id') || '';
    const sku = row.getAttribute('data-sku') || row.querySelector('td:nth-child(1)')?.textContent.trim() || '';
    const barcode = row.getAttribute('data-barcode') || '';
    const name = row.getAttribute('data-name') || row.querySelector('.col-name')?.textContent.trim() || '';

    const categoryAttr = row.getAttribute('data-category');
    const categoryText = row.querySelector('.col-category')?.textContent.trim() || '';
    const categoryId = categoryAttr || findOptionValueByText('editCategoryId', categoryText);

    const unitAttr = row.getAttribute('data-unit');
    const unitText = row.querySelector('.col-unit')?.textContent.trim() || '';
    const unitId = unitAttr || findOptionValueByText('editUnitId', unitText);

    const costAttr = row.getAttribute('data-cost');
    const costPrice = costAttr !== null && costAttr !== ''
        ? costAttr
        : parseNumberFromCellText(row.querySelector('.col-cost')?.textContent);

    const exportAttr = row.getAttribute('data-export');
    const exportPrice = exportAttr !== null && exportAttr !== ''
        ? exportAttr
        : parseNumberFromCellText(row.querySelector('.col-export')?.textContent);

    const minStockAttr = row.getAttribute('data-min-stock');
    const minimumStock = minStockAttr !== null && minStockAttr !== ''
        ? minStockAttr
        : parseNumberFromCellText(row.querySelector('.col-min-stock')?.textContent);

    const hasExpiryAttr = row.getAttribute('data-has-expiry');
    const hasExpiry = hasExpiryAttr !== null
        ? hasExpiryAttr === 'true'
        : Boolean(row.querySelector('.col-expiry .tag-expiry.yes'));

    document.getElementById('editProductId').value = id;
    document.getElementById('editSku').value = sku;
    document.getElementById('editBarcode').value = barcode;
    document.getElementById('editName').value = name;
    document.getElementById('editCategoryId').value = categoryId;
    document.getElementById('editUnitId').value = unitId;
    document.getElementById('editCostPrice').value = costPrice;
    document.getElementById('editExportPrice').value = exportPrice;
    document.getElementById('editMinimumStock').value = minimumStock;
    document.getElementById('editHasExpiry').checked = hasExpiry;

    openModal('editProductModal');
}

function normalizeDecimalInput(valueStr) {
    return String(valueStr || '').replace(',', '.').trim();
}

function hasAtMostTwoDecimals(valueStr) {
    const normalized = normalizeDecimalInput(valueStr);
    if (!/^\d+(\.\d+)?$/.test(normalized)) return false;
    const parts = normalized.split('.');
    return !parts[1] || parts[1].length <= 2;
}

function validateProductField(fieldId) {
    const el = document.getElementById(fieldId);
    if (!el) return true;
    const raw = el.value.trim();
    const lower = fieldId.toLowerCase();

    if (lower.endsWith('sku')) {
        if (!raw) {
            setProductFieldError(fieldId, 'Vui lòng nhập mã SKU.');
            return false;
        }
        if (raw.length > 50) {
            setProductFieldError(fieldId, 'Mã SKU tối đa 50 ký tự.');
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    if (lower.endsWith('barcode')) {
        if (raw.length > 50) {
            setProductFieldError(fieldId, 'Barcode tối đa 50 ký tự.');
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    if (lower.endsWith('name')) {
        if (!raw) {
            setProductFieldError(fieldId, 'Vui lòng nhập tên sản phẩm.');
            return false;
        }
        if (raw.length > 200) {
            setProductFieldError(fieldId, 'Tên sản phẩm tối đa 200 ký tự.');
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    if (lower.endsWith('categoryid')) {
        const num = Number(raw);
        if (!raw || !Number.isInteger(num) || num < 1) {
            setProductFieldError(fieldId, 'Vui lòng chọn nhóm hàng.');
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    if (lower.endsWith('unitid')) {
        const num = Number(raw);
        if (!raw || !Number.isInteger(num) || num < 1) {
            setProductFieldError(fieldId, 'Vui lòng chọn đơn vị tính.');
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    if (lower.endsWith('costprice') || lower.endsWith('exportprice')) {
        const label = lower.endsWith('costprice') ? 'Giá nhập' : 'Giá xuất mặc định';
        if (raw === '') {
            setProductFieldError(fieldId, `Vui lòng nhập ${label.toLowerCase()}.`);
            return false;
        }
        const normalized = normalizeDecimalInput(raw);
        const num = Number(normalized);
        if (Number.isNaN(num) || num < 0) {
            setProductFieldError(fieldId, `${label} không được nhỏ hơn 0.`);
            return false;
        }
        if (num > 9999999999999.99) {
            setProductFieldError(fieldId, `${label} vượt quá giới hạn cho phép.`);
            return false;
        }
        if (!hasAtMostTwoDecimals(normalized)) {
            setProductFieldError(fieldId, `${label} chỉ được có tối đa 2 chữ số thập phân.`);
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    if (lower.endsWith('minimumstock')) {
        if (raw === '') {
            setProductFieldError(fieldId, 'Vui lòng nhập tồn tối thiểu.');
            return false;
        }
        const num = Number(raw);
        if (!Number.isInteger(num) || num < 0) {
            setProductFieldError(fieldId, 'Tồn tối thiểu phải là số nguyên không âm.');
            return false;
        }
        setProductFieldError(fieldId, '');
        return true;
    }

    return true;
}

function applyServerValidationErrors(errPayload, prefix = 'create') {
    if (!errPayload) return;

    const fieldMap = {
        sku: `${prefix}Sku`,
        barcode: `${prefix}Barcode`,
        name: `${prefix}Name`,
        categoryid: `${prefix}CategoryId`,
        unitid: `${prefix}UnitId`,
        costprice: `${prefix}CostPrice`,
        exportprice: `${prefix}ExportPrice`,
        minimumstock: `${prefix}MinimumStock`
    };

    if (errPayload.errors && typeof errPayload.errors === 'object') {
        Object.entries(errPayload.errors).forEach(([key, messages]) => {
            const targetId = fieldMap[key.toLowerCase()];
            const msg = Array.isArray(messages) ? messages[0] : String(messages);
            if (targetId && msg) {
                setProductFieldError(targetId, msg);
            }
        });
    }

    const generalMsg = errPayload.error || errPayload.message || '';
    const lowerMsg = generalMsg.toLowerCase();
    if (lowerMsg.includes('sku')) {
        setProductFieldError(`${prefix}Sku`, generalMsg);
    }
    if (lowerMsg.includes('barcode')) {
        setProductFieldError(`${prefix}Barcode`, generalMsg);
    }
}

function formatCurrencyVnd(val) {
    const num = Number(val) || 0;
    return `${num.toLocaleString('vi-VN')} ₫`;
}

async function handleSaveProduct(e) {
    e.preventDefault();

    const sku = document.getElementById('createSku').value.trim();
    const barcodeRaw = document.getElementById('createBarcode').value.trim();
    const existingRows = Array.from(document.querySelectorAll('#productTableBody tr'));

    const duplicateSku = existingRows.some(
        r => (r.getAttribute('data-sku') || '').trim().toLowerCase() === sku.toLowerCase()
    );
    const duplicateBarcode = barcodeRaw
        ? existingRows.some(r => (r.getAttribute('data-barcode') || '').trim().toLowerCase() === barcodeRaw.toLowerCase())
        : false;

    let isValid = true;
    CREATE_PRODUCT_FIELDS.forEach(id => {
        if (!validateProductField(id)) isValid = false;
    });

    if (duplicateSku) {
        setProductFieldError('createSku', 'Mã SKU đã tồn tại trong danh sách.');
        isValid = false;
    }
    if (duplicateBarcode) {
        setProductFieldError('createBarcode', 'Barcode đã tồn tại trong danh sách.');
        isValid = false;
    }

    if (!isValid) return;

    const name = document.getElementById('createName').value.trim();
    const categoryId = Number(document.getElementById('createCategoryId').value);
    const unitId = Number(document.getElementById('createUnitId').value);
    const costPrice = Number(normalizeDecimalInput(document.getElementById('createCostPrice').value));
    const exportPrice = Number(normalizeDecimalInput(document.getElementById('createExportPrice').value));
    const minimumStock = Number(document.getElementById('createMinimumStock').value);
    const hasExpiry = Boolean(document.getElementById('createHasExpiry')?.checked);

    const payload = {
        sku,
        barcode: barcodeRaw || null,
        name,
        categoryId,
        unitId,
        costPrice,
        exportPrice,
        minimumStock,
        hasExpiry
    };

    const tbody = document.getElementById('productTableBody');
    const createUrl = tbody?.dataset.createUrl;
    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';

    let createdId = Date.now();
    if (createUrl) {
        try {
            const res = await fetch(createUrl, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': token
                },
                body: JSON.stringify(payload)
            });

            if (!res.ok) {
                let errData = null;
                try { errData = await res.json(); } catch { /* ignore */ }
                applyServerValidationErrors(errData, 'create');
                if (!errData?.errors && !errData?.error && !errData?.message) {
                    alert('Không thể thêm sản phẩm. Vui lòng kiểm tra lại dữ liệu.');
                }
                return;
            }

            try {
                const created = await res.json();
                if (created?.id) createdId = created.id;
            } catch { /* ignore */ }
        } catch {
            alert('Lỗi kết nối máy chủ khi lưu sản phẩm.');
            return;
        }
    }

    const categoryText = document.querySelector(`#createCategoryId option[value="${categoryId}"]`)?.textContent || '';
    const unitText = document.querySelector(`#createUnitId option[value="${unitId}"]`)?.textContent || '';
    const expiryHtml = hasExpiry
        ? '<span class="tag-expiry yes"><i class="fa-solid fa-check-circle"></i> Có HSD</span>'
        : '<span class="tag-expiry no"><i class="fa-solid fa-circle-xmark"></i> Không</span>';

    if (tbody) {
        const tr = document.createElement('tr');
        tr.setAttribute('data-id', String(createdId));
        tr.setAttribute('data-sku', sku);
        tr.setAttribute('data-barcode', barcodeRaw);
        tr.setAttribute('data-category', String(categoryId));
        tr.setAttribute('data-unit', String(unitId));
        tr.setAttribute('data-cost', String(costPrice));
        tr.setAttribute('data-export', String(exportPrice));
        tr.setAttribute('data-min-stock', String(minimumStock));
        tr.setAttribute('data-has-expiry', String(hasExpiry));
        tr.setAttribute('data-status', 'active');
        tr.innerHTML = `
            <td class="font-mono"><strong>${sku}</strong></td>
            <td class="font-medium col-name">${name}</td>
            <td class="col-category"><span class="badge badge-gray">${categoryText}</span></td>
            <td class="col-unit">${unitText}</td>
            <td class="col-cost">${formatCurrencyVnd(costPrice)}</td>
            <td class="col-export">${formatCurrencyVnd(exportPrice)}</td>
            <td class="col-min-stock"><span class="stock-badge in-stock">${minimumStock}</span></td>
            <td class="col-expiry">${expiryHtml}</td>
            <td><span class="status-badge status-active">Đang bán</span></td>
            <td class="text-right">
                <button type="button" class="btn-action edit" title="Chỉnh sửa" onclick="openEditProductModal(this)">
                    <i class="fa-solid fa-pen-to-square"></i>
                </button>
                <button type="button" class="btn-action delete" title="Xóa"><i class="fa-solid fa-trash-can" style="color:#ef4444;"></i></button>
            </td>
        `;
        tbody.appendChild(tr);
    }

    updateProductPaginationInfo();
    filterProducts();
    closeModal('createProductModal');
}

async function handleUpdateProduct(e) {
    e.preventDefault();
    if (!editingProductRow) return;

    const currentStatus = (editingProductRow.getAttribute('data-status') || 'active').toLowerCase();
    if (currentStatus !== 'active') {
        alert('Chỉ được cập nhật sản phẩm đang hoạt động.');
        return;
    }

    const id = document.getElementById('editProductId').value.trim();
    const sku = document.getElementById('editSku').value.trim();
    const barcodeRaw = document.getElementById('editBarcode').value.trim();

    const otherRows = Array.from(document.querySelectorAll('#productTableBody tr'))
        .filter(r => r !== editingProductRow);

    const duplicateSku = otherRows.some(
        r => (r.getAttribute('data-sku') || '').trim().toLowerCase() === sku.toLowerCase()
    );
    const duplicateBarcode = barcodeRaw
        ? otherRows.some(r => (r.getAttribute('data-barcode') || '').trim().toLowerCase() === barcodeRaw.toLowerCase())
        : false;

    let isValid = true;
    EDIT_PRODUCT_FIELDS.forEach(fieldId => {
        if (!validateProductField(fieldId)) isValid = false;
    });

    if (duplicateSku) {
        setProductFieldError('editSku', 'Mã SKU đã tồn tại ở sản phẩm khác.');
        isValid = false;
    }
    if (duplicateBarcode) {
        setProductFieldError('editBarcode', 'Barcode đã tồn tại ở sản phẩm khác.');
        isValid = false;
    }

    if (!isValid) return;

    const name = document.getElementById('editName').value.trim();
    const categoryId = Number(document.getElementById('editCategoryId').value);
    const unitId = Number(document.getElementById('editUnitId').value);
    const costPrice = Number(normalizeDecimalInput(document.getElementById('editCostPrice').value));
    const exportPrice = Number(normalizeDecimalInput(document.getElementById('editExportPrice').value));
    const minimumStock = Number(document.getElementById('editMinimumStock').value);
    const hasExpiry = Boolean(document.getElementById('editHasExpiry')?.checked);

    const payload = {
        sku,
        barcode: barcodeRaw || null,
        name,
        categoryId,
        unitId,
        costPrice,
        exportPrice,
        minimumStock,
        hasExpiry
    };

    const tbody = document.getElementById('productTableBody');
    const updateBaseUrl = tbody?.dataset.updateUrl;
    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';

    if (updateBaseUrl && id) {
        const targetUrl = `${updateBaseUrl.replace(/\/$/, '')}/${encodeURIComponent(id)}`;
        try {
            const res = await fetch(targetUrl, {
                method: 'PUT',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': token
                },
                body: JSON.stringify(payload)
            });

            if (!res.ok) {
                let errData = null;
                try { errData = await res.json(); } catch { /* ignore */ }
                applyServerValidationErrors(errData, 'edit');
                if (errData?.error) {
                    alert(errData.error);
                } else if (!errData?.errors && !errData?.message) {
                    alert('Không thể cập nhật sản phẩm. Vui lòng kiểm tra lại dữ liệu.');
                }
                return;
            }
        } catch {
            alert('Lỗi kết nối máy chủ khi cập nhật sản phẩm.');
            return;
        }
    }

    const categoryText = document.querySelector(`#editCategoryId option[value="${categoryId}"]`)?.textContent || '';
    const unitText = document.querySelector(`#editUnitId option[value="${unitId}"]`)?.textContent || '';
    const expiryHtml = hasExpiry
        ? '<span class="tag-expiry yes"><i class="fa-solid fa-check-circle"></i> Có HSD</span>'
        : '<span class="tag-expiry no"><i class="fa-solid fa-circle-xmark"></i> Không</span>';

    const stockBadgeEl = editingProductRow.querySelector('.col-min-stock .stock-badge');
    const stockBadgeClass = stockBadgeEl?.className || 'stock-badge in-stock';

    editingProductRow.setAttribute('data-sku', sku);
    editingProductRow.setAttribute('data-barcode', barcodeRaw);
    editingProductRow.setAttribute('data-category', String(categoryId));
    editingProductRow.setAttribute('data-unit', String(unitId));
    editingProductRow.setAttribute('data-cost', String(costPrice));
    editingProductRow.setAttribute('data-export', String(exportPrice));
    editingProductRow.setAttribute('data-min-stock', String(minimumStock));
    editingProductRow.setAttribute('data-has-expiry', String(hasExpiry));

    editingProductRow.innerHTML = `
        <td class="font-mono"><strong>${sku}</strong></td>
        <td class="font-medium col-name">${name}</td>
        <td class="col-category"><span class="badge badge-gray">${categoryText}</span></td>
        <td class="col-unit">${unitText}</td>
        <td class="col-cost">${formatCurrencyVnd(costPrice)}</td>
        <td class="col-export">${formatCurrencyVnd(exportPrice)}</td>
        <td class="col-min-stock"><span class="${stockBadgeClass}">${minimumStock}</span></td>
        <td class="col-expiry">${expiryHtml}</td>
        <td><span class="status-badge status-active">Đang bán</span></td>
        <td class="text-right">
            <button type="button" class="btn-action edit" title="Chỉnh sửa" onclick="openEditProductModal(this)">
                <i class="fa-solid fa-pen-to-square"></i>
            </button>
            <button type="button" class="btn-action delete" title="Xóa"><i class="fa-solid fa-trash-can" style="color:#ef4444;"></i></button>
        </td>
    `;

    filterProducts();
    updateProductPaginationInfo();
    closeModal('editProductModal');
}

function updateProductPaginationInfo() {
    const infoEl = document.getElementById('productPaginationInfo');
    if (!infoEl) return;
    const rows = Array.from(document.querySelectorAll('#productTableBody tr'));
    const total = rows.length;
    const visible = rows.filter(r => r.style.display !== 'none').length;
    infoEl.textContent = visible === total
        ? `Hiển thị ${total} trên ${total} sản phẩm`
        : `Hiển thị ${visible} trên ${total} sản phẩm (đang lọc)`;
}

function filterProducts() {
    const searchText = (document.getElementById('searchInput')?.value || '').trim().toLowerCase();
    const category = document.getElementById('categoryFilter')?.value || '';
    const status = document.getElementById('statusFilter')?.value || '';
    const rows = document.querySelectorAll('#productTableBody tr');

    rows.forEach(row => {
        const sku = (row.getAttribute('data-sku') || '').toLowerCase();
        const text = row.innerText.toLowerCase();
        const rowCat = row.getAttribute('data-category') || '';
        const rowStatus = row.getAttribute('data-status') || '';

        const matchSearch = !searchText || text.includes(searchText) || sku.includes(searchText);
        const matchCategory = !category || rowCat === category;
        const matchStatus = !status || rowStatus === status;

        row.style.display = (matchSearch && matchCategory && matchStatus) ? '' : 'none';
    });

    updateProductPaginationInfo();
}