let currentCategoryPage = 1;

function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }

function switchTab(tab) {
    const panelId = tab === 'categories' ? 'tabCategories' : 'tabUnits';
    document.querySelectorAll('.tab-container button[aria-controls]').forEach(button => {
        const active = button.getAttribute('aria-controls') === panelId;
        button.classList.toggle('active', active);
        button.setAttribute('aria-pressed', String(active));
    });

    document.getElementById('tabCategories').classList.remove('active');
    document.getElementById('tabUnits').classList.remove('active');

    if (tab === 'categories') {
        document.getElementById('tabCategories').classList.add('active');
        document.getElementById('btnAddCategory').style.display = 'inline-flex';
        document.getElementById('btnAddUnit').style.display = 'none';
    } else {
        document.getElementById('tabUnits').classList.add('active');
        document.getElementById('btnAddCategory').style.display = 'none';
        document.getElementById('btnAddUnit').style.display = 'inline-flex';
    }
}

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

function isCategoryNameDuplicate(name, excludeId) {
    const normalized = name.trim().toLowerCase();
    return Array.from(document.querySelectorAll('#categoryTableBody tr.category-row')).some(row => {
        if (excludeId && row.dataset.id === String(excludeId)) return false;
        return row.dataset.name.trim().toLowerCase() === normalized;
    });
}

function validateCategoryNameInput(id, excludeId) {
    const value = document.getElementById(id).value.trim();
    let message = '';
    if (!value) {
        message = 'Tên nhóm hàng không được để trống.';
    } else if (value.length > 100) {
        message = 'Tên nhóm hàng tối đa 100 ký tự.';
    } else if (isCategoryNameDuplicate(value, excludeId)) {
        message = 'Tên nhóm hàng đã tồn tại.';
    }
    setFieldError(id, message);
    return !message;
}

function validateCategoryStatusSelect(id) {
    const status = document.getElementById(id).value;
    const message = (status === 'ACTIVE' || status === 'INACTIVE') ? '' : 'Trạng thái không hợp lệ.';
    setFieldError(id, message);
    return !message;
}

function validateCreateCategoryName() {
    return validateCategoryNameInput('createCategoryName', null);
}

function validateCreateCategoryStatus() {
    return validateCategoryStatusSelect('createCategoryStatus');
}

function validateCreateCategoryForm() {
    const validName = validateCreateCategoryName();
    const validStatus = validateCreateCategoryStatus();
    return validName && validStatus;
}

function validateEditCategoryField(id) {
    if (id === 'editCategoryName') {
        const excludeId = document.getElementById('editCategoryId').value || null;
        return validateCategoryNameInput('editCategoryName', excludeId);
    }
    if (id === 'editCategoryStatus') {
        return validateCategoryStatusSelect('editCategoryStatus');
    }
    return true;
}

function validateEditCategoryForm() {
    const validName = validateEditCategoryField('editCategoryName');
    const validStatus = validateEditCategoryField('editCategoryStatus');
    return validName && validStatus;
}

function openCreateCategoryModal() {
    document.getElementById('createCategoryForm').reset();
    document.getElementById('createCategoryName').value = '';
    document.getElementById('createCategoryStatus').value = 'ACTIVE';
    clearFormValidation(['createCategoryName', 'createCategoryStatus']);
    clearModalSummaryError('createCategoryForm');
    openModal('createCategoryModal');
    document.getElementById('createCategoryName').focus();
}

function openEditCategoryModal(button) {
    const row = button.closest('tr');
    clearFormValidation(['editCategoryName', 'editCategoryStatus']);
    clearModalSummaryError('editCategoryForm');
    document.getElementById('editCategoryId').value = row.dataset.id;
    document.getElementById('editCategoryName').value = row.dataset.name;
    document.getElementById('editCategoryStatus').value = row.dataset.status;
    openModal('editCategoryModal');
    document.getElementById('editCategoryName').focus();
}

function openDeactivateCategoryModal(button) {
    const row = button.closest('tr');
    document.getElementById('deactivateCategoryId').value = row.dataset.id;
    document.getElementById('deactivateCategoryName').textContent = row.dataset.name;
    openModal('deactivateCategoryModal');
}

function isUnitNameDuplicate(name, excludeId) {
    const normalized = name.trim().toLowerCase();
    return Array.from(document.querySelectorAll('#unitTableBody tr.unit-row')).some(row => {
        if (excludeId && row.dataset.id === String(excludeId)) return false;
        return row.dataset.name.trim().toLowerCase() === normalized;
    });
}

function validateUnitNameInput(id, excludeId) {
    const value = document.getElementById(id).value.trim();
    let message = '';
    if (!value) {
        message = 'Tên đơn vị tính không được để trống.';
    } else if (value.length > 50) {
        message = 'Tên đơn vị tính tối đa 50 ký tự.';
    } else if (isUnitNameDuplicate(value, excludeId)) {
        message = 'Tên đơn vị tính đã tồn tại.';
    }
    setFieldError(id, message);
    return !message;
}

function validateCreateUnitName() {
    return validateUnitNameInput('createUnitName', null);
}

function validateCreateUnitStatus() {
    return validateCategoryStatusSelect('createUnitStatus');
}

function validateCreateUnitForm() {
    const validName = validateCreateUnitName();
    const validStatus = validateCreateUnitStatus();
    return validName && validStatus;
}

function validateEditUnitField(id) {
    if (id === 'editUnitName') {
        const excludeId = document.getElementById('editUnitId').value || null;
        return validateUnitNameInput('editUnitName', excludeId);
    }
    if (id === 'editUnitStatus') {
        return validateCategoryStatusSelect('editUnitStatus');
    }
    return true;
}

function validateEditUnitForm() {
    const validName = validateEditUnitField('editUnitName');
    const validStatus = validateEditUnitField('editUnitStatus');
    return validName && validStatus;
}

function openCreateUnitModal() {
    document.getElementById('createUnitForm').reset();
    document.getElementById('createUnitName').value = '';
    document.getElementById('createUnitStatus').value = 'ACTIVE';
    clearFormValidation(['createUnitName', 'createUnitStatus']);
    clearModalSummaryError('createUnitForm');
    openModal('createUnitModal');
    document.getElementById('createUnitName').focus();
}

function openEditUnitModal(button) {
    const row = button.closest('tr');
    clearFormValidation(['editUnitName', 'editUnitStatus']);
    clearModalSummaryError('editUnitForm');
    document.getElementById('editUnitId').value = row.dataset.id;
    document.getElementById('editUnitName').value = row.dataset.name;
    document.getElementById('editUnitStatus').value = row.dataset.status;
    openModal('editUnitModal');
    document.getElementById('editUnitName').focus();
}

function onCategoryFilterChange() {
    currentCategoryPage = 1;
    renderCategoryTable();
}

function goToCategoryPage(page) {
    currentCategoryPage = page;
    renderCategoryTable();
}

function renderCategoryTable() {
    const keyword = document.getElementById('searchCategoryInput').value.trim().toLowerCase();
    const statusFilter = document.getElementById('categoryStatusFilter').value;
    const pageSize = parseInt(document.getElementById('categoryPageSize').value, 10) || 10;
    const rows = Array.from(document.querySelectorAll('#categoryTableBody tr.category-row'));

    const matchedRows = rows.filter(row => {
        const text = (row.dataset.code + ' ' + row.dataset.name).toLowerCase();
        const matchKeyword = !keyword || text.includes(keyword);
        const matchStatus = !statusFilter || row.dataset.status === statusFilter;
        return matchKeyword && matchStatus;
    });

    const total = matchedRows.length;
    const totalPages = Math.max(1, Math.ceil(total / pageSize));
    if (currentCategoryPage > totalPages) currentCategoryPage = totalPages;

    const startIndex = (currentCategoryPage - 1) * pageSize;
    const endIndex = startIndex + pageSize;

    rows.forEach(row => { row.style.display = 'none'; });
    matchedRows.slice(startIndex, endIndex).forEach(row => { row.style.display = ''; });

    const emptyRow = document.getElementById('categoryEmptyRow');
    if (emptyRow) emptyRow.style.display = total === 0 ? '' : 'none';

    const info = document.getElementById('categoryPaginationInfo');
    if (total === 0) {
        info.textContent = 'Không có nhóm hàng nào';
    } else {
        const from = startIndex + 1;
        const to = Math.min(endIndex, total);
        info.textContent = 'Hiển thị ' + from + '–' + to + ' trên ' + total + ' nhóm hàng';
    }

    renderCategoryPagination(totalPages, total);
}

function renderCategoryPagination(totalPages, totalItems) {
    const container = document.getElementById('categoryPaginationButtons');
    container.replaceChildren();
    if (totalItems === 0) return;

    const prevBtn = document.createElement('button');
    prevBtn.type = 'button';
    prevBtn.className = 'btn-page';
    prevBtn.textContent = 'Trước';
    prevBtn.disabled = currentCategoryPage <= 1;
    prevBtn.onclick = () => goToCategoryPage(currentCategoryPage - 1);
    container.appendChild(prevBtn);

    for (let page = 1; page <= totalPages; page++) {
        const pageBtn = document.createElement('button');
        pageBtn.type = 'button';
        pageBtn.className = 'btn-page' + (page === currentCategoryPage ? ' active' : '');
        pageBtn.textContent = String(page);
        pageBtn.onclick = () => goToCategoryPage(page);
        container.appendChild(pageBtn);
    }

    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'btn-page';
    nextBtn.textContent = 'Sau';
    nextBtn.disabled = currentCategoryPage >= totalPages;
    nextBtn.onclick = () => goToCategoryPage(currentCategoryPage + 1);
    container.appendChild(nextBtn);
}

document.addEventListener('DOMContentLoaded', () => {
    renderCategoryTable();
    const tableBody = document.getElementById('categoryTableBody');
    const activeTab = tableBody?.dataset.activeTab;
    if (activeTab === 'units') switchTab('units');
    const activeModal = tableBody?.dataset.openModal;
    if (activeModal) openModal(activeModal);
});
