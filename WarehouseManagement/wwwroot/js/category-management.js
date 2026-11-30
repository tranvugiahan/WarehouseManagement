let editingCategoryRow = null;
let deactivateCategoryRow = null;
let currentCategoryPage = 1;

function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }

function switchTab(tab) {
    const btns = document.querySelectorAll('.tab-btn');
    btns.forEach(b => b.classList.remove('active'));

    document.getElementById('tabCategories').classList.remove('active');
    document.getElementById('tabUnits').classList.remove('active');

    if (tab === 'categories') {
        btns[0].classList.add('active');
        document.getElementById('tabCategories').classList.add('active');
        document.getElementById('btnAddCategory').style.display = 'inline-flex';
        document.getElementById('btnAddUnit').style.display = 'none';
    } else {
        btns[1].classList.add('active');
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
}

function clearFormValidation(ids) {
    ids.forEach(id => setFieldError(id, ''));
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

function validateCreateCategoryName() {
    return validateCategoryNameInput('createCategoryName', null);
}

function validateEditCategoryField(id) {
    if (id === 'editCategoryName') {
        const excludeId = editingCategoryRow ? editingCategoryRow.dataset.id : null;
        return validateCategoryNameInput('editCategoryName', excludeId);
    }
    if (id === 'editCategoryStatus') {
        const status = document.getElementById('editCategoryStatus').value;
        const message = (status === 'ACTIVE' || status === 'INACTIVE') ? '' : 'Trạng thái không hợp lệ.';
        setFieldError(id, message);
        return !message;
    }
    return true;
}

function createActionButton(className, title, ariaLabel, iconClass, iconColor, onClick) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = className;
    button.title = title;
    button.setAttribute('aria-label', ariaLabel);
    button.onclick = onClick;

    const icon = document.createElement('i');
    icon.className = iconClass;
    if (iconColor) icon.style.color = iconColor;
    button.appendChild(icon);
    return button;
}

function updateRowDisplay(row, name, status) {
    const isActive = status === 'ACTIVE';
    row.dataset.name = name;
    row.dataset.status = status;

    row.querySelector('.col-name').textContent = name;

    const statusBadge = document.createElement('span');
    statusBadge.className = 'status-badge ' + (isActive ? 'status-active' : 'status-inactive');
    statusBadge.textContent = isActive ? 'Đang sử dụng' : 'Ngừng sử dụng';
    row.querySelector('.col-status').replaceChildren(statusBadge);

    const actionCell = row.querySelector('.action-cell');
    actionCell.replaceChildren(
        createActionButton(
            'btn-action edit',
            'Chỉnh sửa nhóm hàng',
            'Chỉnh sửa ' + name,
            'fa-solid fa-pen-to-square',
            '',
            function () { openEditCategoryModal(this); }
        )
    );
    if (isActive) {
        actionCell.appendChild(
            createActionButton(
                'btn-action delete',
                'Ngừng sử dụng nhóm hàng',
                'Ngừng sử dụng ' + name,
                'fa-solid fa-ban',
                '#ef4444',
                function () { openDeactivateCategoryModal(this); }
            )
        );
    }
}

function updateCategoryTotalCount() {
    const countEl = document.getElementById('categoryTotalCount');
    if (countEl) {
        countEl.textContent = String(document.querySelectorAll('#categoryTableBody tr.category-row').length);
    }
}

function getNextCategoryId() {
    const ids = Array.from(document.querySelectorAll('#categoryTableBody tr.category-row'))
        .map(row => parseInt(row.dataset.id, 10) || 0);
    return (ids.length ? Math.max(...ids) : 0) + 1;
}

function openCreateCategoryModal() {
    document.getElementById('createCategoryForm').reset();
    clearFormValidation(['createCategoryName']);
    openModal('createCategoryModal');
    document.getElementById('createCategoryName').focus();
}

function handleCreateCategory(event) {
    event.preventDefault();
    if (!validateCreateCategoryName()) return;

    const name = document.getElementById('createCategoryName').value.trim();
    const id = getNextCategoryId();
    const code = 'CAT-' + String(id).padStart(3, '0');

    const row = document.createElement('tr');
    row.className = 'category-row';
    row.dataset.id = String(id);
    row.dataset.code = code;

    const codeCell = document.createElement('td');
    codeCell.className = 'font-mono';
    const strong = document.createElement('strong');
    strong.textContent = code;
    codeCell.appendChild(strong);

    const nameCell = document.createElement('td');
    nameCell.className = 'font-medium col-name';

    const statusCell = document.createElement('td');
    statusCell.className = 'col-status';

    const actionCell = document.createElement('td');
    actionCell.className = 'text-right action-cell';

    row.append(codeCell, nameCell, statusCell, actionCell);
    updateRowDisplay(row, name, 'ACTIVE');

    const tbody = document.getElementById('categoryTableBody');
    const emptyRow = document.getElementById('categoryEmptyRow');
    tbody.insertBefore(row, emptyRow);

    updateCategoryTotalCount();
    renderCategoryTable();
    closeModal('createCategoryModal');
    alert('Thêm nhóm hàng thành công.');
}

function openEditCategoryModal(button) {
    editingCategoryRow = button.closest('tr');
    document.getElementById('editCategoryForm').reset();
    clearFormValidation(['editCategoryName', 'editCategoryStatus']);
    document.getElementById('editCategoryName').value = editingCategoryRow.dataset.name;
    document.getElementById('editCategoryStatus').value = editingCategoryRow.dataset.status;
    openModal('editCategoryModal');
    document.getElementById('editCategoryName').focus();
}

function handleUpdateCategory(event) {
    event.preventDefault();
    if (!editingCategoryRow) return;

    const validName = validateEditCategoryField('editCategoryName');
    const validStatus = validateEditCategoryField('editCategoryStatus');
    if (!validName || !validStatus) return;

    const name = document.getElementById('editCategoryName').value.trim();
    const status = document.getElementById('editCategoryStatus').value;
    updateRowDisplay(editingCategoryRow, name, status);

    renderCategoryTable();
    closeModal('editCategoryModal');
    alert('Cập nhật nhóm hàng thành công.');
}

function openDeactivateCategoryModal(button) {
    deactivateCategoryRow = button.closest('tr');
    document.getElementById('deactivateCategoryName').textContent = deactivateCategoryRow.dataset.name;
    openModal('deactivateCategoryModal');
}

function confirmDeactivateCategory() {
    if (!deactivateCategoryRow) return;

    updateRowDisplay(deactivateCategoryRow, deactivateCategoryRow.dataset.name, 'INACTIVE');
    renderCategoryTable();
    closeModal('deactivateCategoryModal');
    alert('Đã ngừng sử dụng nhóm hàng.');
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

function handleSaveUnit(e) {
    e.preventDefault();
    alert('Đã lưu đơn vị tính thành công!');
    closeModal('createUnitModal');
}

document.addEventListener('DOMContentLoaded', renderCategoryTable);
