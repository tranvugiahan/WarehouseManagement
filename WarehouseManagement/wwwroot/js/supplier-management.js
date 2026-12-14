let currentSupplierPage = 1;

function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }

function setFieldError(id, message) {
    const input = document.getElementById(id);
    const error = document.getElementById('err-' + id);
    if (!input || !error) return;
    input.classList.toggle('is-invalid', !!message);
    error.textContent = message;
    error.classList.toggle('show', !!message);
    if (!message) error.classList.remove('field-validation-error');
}

function clearFormValidation(ids) {
    ids.forEach(id => setFieldError(id, ''));
}

function clearModalSummaryError(formId) {
    const form = document.getElementById(formId);
    if (!form) return;
    form.querySelectorAll('[role="alert"].validation-error').forEach(el => {
        el.innerHTML = '';
        el.classList.remove('show');
    });
}

function isSupplierNameDuplicate(name, excludeId) {
    const normalized = name.trim().toLowerCase();
    return Array.from(document.querySelectorAll('#supplierTableBody tr.supplier-row')).some(row => {
        if (excludeId && row.dataset.id === String(excludeId)) return false;
        return row.dataset.name.trim().toLowerCase() === normalized;
    });
}

function validateSupplierField(prefix, field) {
    const id = prefix + 'Supplier' + field;
    const input = document.getElementById(id);
    if (!input) return true;
    const value = input.value.trim();
    const excludeId = prefix === 'edit' ? (document.getElementById('editSupplierId').value || null) : null;
    let message = '';

    if (field === 'Name') {
        if (!value) {
            message = 'Tên nhà cung cấp không được để trống.';
        } else if (value.length > 150) {
            message = 'Tên nhà cung cấp tối đa 150 ký tự.';
        } else if (isSupplierNameDuplicate(value, excludeId)) {
            message = 'Tên nhà cung cấp đã tồn tại.';
        }
    } else if (field === 'Phone') {
        const digitCount = (value.match(/[0-9]/g) || []).length;
        if (value && (value.length > 20 || digitCount < 6 || !/^\+?(?:[0-9]|\([0-9]+\))(?:(?:[ ]+|[.-])?(?:[0-9]|\([0-9]+\)))*$/.test(value))) {
            message = 'Số điện thoại không hợp lệ. Nhập ít nhất 6 chữ số và tối đa 20 ký tự kể cả dấu phân cách.';
        }
    } else if (field === 'Email') {
        if (value && (value.length > 150 || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value))) {
            message = 'Email không hợp lệ hoặc quá 150 ký tự.';
        }
    } else if (field === 'Address') {
        if (value.length > 255) {
            message = 'Địa chỉ tối đa 255 ký tự.';
        }
    } else if (field === 'Status') {
        if (value !== 'ACTIVE' && value !== 'INACTIVE') {
            message = 'Trạng thái không hợp lệ.';
        }
    }

    setFieldError(id, message);
    return !message;
}

function validateSupplierForm(prefix) {
    const fields = ['Name', 'Phone', 'Email', 'Address', 'Status'];
    return fields.map(field => validateSupplierField(prefix, field)).every(Boolean);
}

function openCreateSupplierModal() {
    document.getElementById('createSupplierForm').reset();
    document.getElementById('createSupplierName').value = '';
    document.getElementById('createSupplierPhone').value = '';
    document.getElementById('createSupplierEmail').value = '';
    document.getElementById('createSupplierAddress').value = '';
    document.getElementById('createSupplierStatus').value = 'ACTIVE';
    clearFormValidation([
        'createSupplierName',
        'createSupplierPhone',
        'createSupplierEmail',
        'createSupplierAddress',
        'createSupplierStatus'
    ]);
    clearModalSummaryError('createSupplierForm');
    openModal('createSupplierModal');
    document.getElementById('createSupplierName').focus();
}

function openEditSupplierModal(button) {
    const row = button.closest('tr');
    clearFormValidation([
        'editSupplierName',
        'editSupplierPhone',
        'editSupplierEmail',
        'editSupplierAddress',
        'editSupplierStatus'
    ]);
    clearModalSummaryError('editSupplierForm');

    document.getElementById('editSupplierId').value = row.dataset.id;
    document.getElementById('editSupplierName').value = row.dataset.name || '';
    document.getElementById('editSupplierPhone').value = row.dataset.phone || '';
    document.getElementById('editSupplierEmail').value = row.dataset.email || '';
    document.getElementById('editSupplierAddress').value = row.dataset.address || '';
    document.getElementById('editSupplierStatus').value = row.dataset.status || 'ACTIVE';

    openModal('editSupplierModal');
    document.getElementById('editSupplierName').focus();
}

function openDeactivateSupplierModal(button) {
    const row = button.closest('tr');
    document.getElementById('deactivateSupplierId').value = row.dataset.id;
    document.getElementById('deactivateSupplierName').textContent = row.dataset.name;
    document.getElementById('deactivateSupplierCode').textContent = row.dataset.code;
    openModal('deactivateSupplierModal');
}

function onSupplierFilterChange() {
    currentSupplierPage = 1;
    renderSupplierTable();
}

function goToSupplierPage(page) {
    currentSupplierPage = page;
    renderSupplierTable();
}

function renderSupplierTable() {
    const keyword = document.getElementById('searchSupplierInput').value.trim().toLowerCase();
    const statusFilter = document.getElementById('supplierStatusFilter').value;
    const pageSize = parseInt(document.getElementById('supplierPageSize').value, 10) || 10;
    const rows = Array.from(document.querySelectorAll('#supplierTableBody tr.supplier-row'));

    const matchedRows = rows.filter(row => {
        const text = [
            row.dataset.code,
            row.dataset.name,
            row.dataset.phone,
            row.dataset.email,
            row.dataset.address
        ].join(' ').toLowerCase();
        const matchKeyword = !keyword || text.includes(keyword);
        const matchStatus = !statusFilter || row.dataset.status === statusFilter;
        return matchKeyword && matchStatus;
    });

    const total = matchedRows.length;
    const totalPages = Math.max(1, Math.ceil(total / pageSize));
    if (currentSupplierPage > totalPages) currentSupplierPage = totalPages;

    const startIndex = (currentSupplierPage - 1) * pageSize;
    const endIndex = startIndex + pageSize;

    rows.forEach(row => { row.style.display = 'none'; });
    matchedRows.slice(startIndex, endIndex).forEach(row => { row.style.display = ''; });

    const emptyRow = document.getElementById('supplierEmptyRow');
    if (emptyRow) emptyRow.style.display = total === 0 ? '' : 'none';

    const info = document.getElementById('supplierPaginationInfo');
    if (total === 0) {
        info.textContent = 'Không có nhà cung cấp nào';
    } else {
        const from = startIndex + 1;
        const to = Math.min(endIndex, total);
        info.textContent = 'Hiển thị ' + from + '–' + to + ' trên ' + total + ' nhà cung cấp';
    }

    renderSupplierPagination(totalPages, total);
}

function renderSupplierPagination(totalPages, totalItems) {
    const container = document.getElementById('supplierPaginationButtons');
    container.replaceChildren();
    if (totalItems === 0) return;

    const prevBtn = document.createElement('button');
    prevBtn.type = 'button';
    prevBtn.className = 'btn-page';
    prevBtn.textContent = 'Trước';
    prevBtn.disabled = currentSupplierPage <= 1;
    prevBtn.onclick = () => goToSupplierPage(currentSupplierPage - 1);
    container.appendChild(prevBtn);

    for (let page = 1; page <= totalPages; page++) {
        const pageBtn = document.createElement('button');
        pageBtn.type = 'button';
        pageBtn.className = 'btn-page' + (page === currentSupplierPage ? ' active' : '');
        pageBtn.textContent = String(page);
        pageBtn.onclick = () => goToSupplierPage(page);
        container.appendChild(pageBtn);
    }

    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'btn-page';
    nextBtn.textContent = 'Sau';
    nextBtn.disabled = currentSupplierPage >= totalPages;
    nextBtn.onclick = () => goToSupplierPage(currentSupplierPage + 1);
    container.appendChild(nextBtn);
}

document.addEventListener('DOMContentLoaded', () => {
    renderSupplierTable();
    const activeModal = document.getElementById('supplierTableBody')?.dataset.openModal;
    if (activeModal) openModal(activeModal);
});
