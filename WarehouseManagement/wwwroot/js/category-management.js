let editingCategoryRow = null;
let deactivateCategoryRow = null;
let isSavingCategory = false;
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

function validateCategoryNameInput(id) {
    const value = document.getElementById(id).value.trim();
    let message = '';
    if (!value) {
        message = 'Tên nhóm hàng không được để trống.';
    } else if (value.length > 100) {
        message = 'Tên nhóm hàng tối đa 100 ký tự.';
    }
    setFieldError(id, message);
    return !message;
}

function validateCreateCategoryName() {
    return validateCategoryNameInput('createCategoryName');
}

function validateEditCategoryField(id) {
    if (id === 'editCategoryName') {
        return validateCategoryNameInput('editCategoryName');
    }
    if (id === 'editCategoryStatus') {
        const status = document.getElementById('editCategoryStatus').value;
        const message = (status === 'ACTIVE' || status === 'INACTIVE') ? '' : 'Trạng thái không hợp lệ.';
        setFieldError(id, message);
        return !message;
    }
    return true;
}

async function sendCategoryRequest(url, body) {
    const token = document.querySelector('input[name="__RequestVerificationToken"]').value;
    const options = {
        method: 'POST',
        credentials: 'same-origin',
        headers: { RequestVerificationToken: token }
    };
    if (body !== undefined) {
        options.headers['Content-Type'] = 'application/json';
        options.body = JSON.stringify(body);
    }

    const response = await fetch(url, options);
    if (response.redirected || response.status === 401) {
        return { ok: false, error: 'Phiên đăng nhập đã hết hạn. Hãy đăng nhập lại.' };
    }
    if (response.status === 403) {
        return { ok: false, error: 'Bạn không có quyền quản lý nhóm hàng.' };
    }
    if (!response.ok) {
        const payload = (response.headers.get('content-type') || '').includes('application/json')
            ? await response.json()
            : null;
        return {
            ok: false,
            error: payload && payload.error ? payload.error : 'Không thể lưu thay đổi. Vui lòng thử lại.',
            field: payload ? payload.field : undefined
        };
    }
    return { ok: true };
}

function openCreateCategoryModal() {
    document.getElementById('createCategoryForm').reset();
    clearFormValidation(['createCategoryName']);
    openModal('createCategoryModal');
    document.getElementById('createCategoryName').focus();
}

async function handleCreateCategory(event) {
    event.preventDefault();
    if (isSavingCategory || !validateCreateCategoryName()) return;

    isSavingCategory = true;
    try {
        const url = document.getElementById('categoryTableBody').dataset.createUrl;
        const name = document.getElementById('createCategoryName').value.trim();
        const result = await sendCategoryRequest(url, { name });
        if (!result.ok) {
            if (result.field === 'name') {
                setFieldError('createCategoryName', result.error);
                document.getElementById('createCategoryName').focus();
            } else {
                alert(result.error);
            }
            return;
        }
        alert('Thêm nhóm hàng thành công.');
        window.location.reload();
    } catch {
        alert('Không thể kết nối đến máy chủ.');
    } finally {
        isSavingCategory = false;
    }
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

async function handleUpdateCategory(event) {
    event.preventDefault();
    if (!editingCategoryRow || isSavingCategory) return;

    const validName = validateEditCategoryField('editCategoryName');
    const validStatus = validateEditCategoryField('editCategoryStatus');
    if (!validName || !validStatus) return;

    isSavingCategory = true;
    try {
        const url = document.getElementById('categoryTableBody').dataset.updateUrl + '/' + editingCategoryRow.dataset.id;
        const request = {
            name: document.getElementById('editCategoryName').value.trim(),
            status: document.getElementById('editCategoryStatus').value
        };
        const result = await sendCategoryRequest(url, request);
        if (!result.ok) {
            if (result.field === 'name') {
                setFieldError('editCategoryName', result.error);
                document.getElementById('editCategoryName').focus();
            } else {
                alert(result.error);
            }
            return;
        }
        alert('Cập nhật nhóm hàng thành công.');
        window.location.reload();
    } catch {
        alert('Không thể kết nối đến máy chủ.');
    } finally {
        isSavingCategory = false;
    }
}

function openDeactivateCategoryModal(button) {
    deactivateCategoryRow = button.closest('tr');
    document.getElementById('deactivateCategoryName').textContent = deactivateCategoryRow.dataset.name;
    openModal('deactivateCategoryModal');
}

async function confirmDeactivateCategory() {
    if (!deactivateCategoryRow || isSavingCategory) return;

    isSavingCategory = true;
    try {
        const url = document.getElementById('categoryTableBody').dataset.deactivateUrl + '/' + deactivateCategoryRow.dataset.id;
        const result = await sendCategoryRequest(url);
        if (!result.ok) {
            alert(result.error);
            return;
        }
        alert('Đã ngừng sử dụng nhóm hàng.');
        window.location.reload();
    } catch {
        alert('Không thể kết nối đến máy chủ.');
    } finally {
        isSavingCategory = false;
    }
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
