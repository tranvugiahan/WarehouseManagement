const UNIT_PAGE_SIZE = 10;
let unitCurrentPage = 1;

function openModal(id) {
    const modalEl = document.getElementById(id);
    if (!modalEl) return;

    modalEl.classList.add('show');
    modalEl.style.display = 'block';
    modalEl.removeAttribute('aria-hidden');
    document.body.classList.add('modal-open');

    if (!document.getElementById('unitModalBackdrop')) {
        const backdrop = document.createElement('div');
        backdrop.id = 'unitModalBackdrop';
        backdrop.className = 'modal-backdrop fade show';
        document.body.appendChild(backdrop);
    }
}

function closeModal(id) {
    const modalEl = document.getElementById(id);
    if (!modalEl) return;

    modalEl.classList.remove('show');
    modalEl.style.display = 'none';
    modalEl.setAttribute('aria-hidden', 'true');

    const anyOpen = document.querySelector('.modal.show');
    if (!anyOpen) {
        document.body.classList.remove('modal-open');
        const backdrop = document.getElementById('unitModalBackdrop');
        if (backdrop) backdrop.remove();
    }
}

function setFieldError(inputId, errorId, message) {
    const inputEl = document.getElementById(inputId);
    const errorEl = document.getElementById(errorId);

    if (inputEl) {
        inputEl.classList.toggle('is-invalid', Boolean(message));
    }
    if (errorEl) {
        errorEl.textContent = message || '';
    }
}

function clearUnitFormErrors(prefix) {
    if (prefix === 'create') {
        setFieldError('createUnitName', 'createUnitNameError', '');
        setFieldError('createUnitStatus', 'createUnitStatusError', '');
    } else if (prefix === 'edit') {
        setFieldError('editUnitName', 'editUnitNameError', '');
        setFieldError('editUnitStatus', 'editUnitStatusError', '');
    }
}

function validateUnitForm(nameInputId, nameErrorId, statusInputId, statusErrorId) {
    const nameEl = document.getElementById(nameInputId);
    const statusEl = document.getElementById(statusInputId);
    const rawName = nameEl ? nameEl.value : '';
    const trimmedName = rawName.trim();
    const statusValue = statusEl ? statusEl.value : '';

    let isValid = true;

    if (!trimmedName) {
        setFieldError(nameInputId, nameErrorId, 'Vui lòng nhập tên đơn vị tính.');
        isValid = false;
    } else if (trimmedName.length > 50) {
        setFieldError(nameInputId, nameErrorId, 'Tên đơn vị tính không được vượt quá 50 ký tự.');
        isValid = false;
    } else {
        setFieldError(nameInputId, nameErrorId, '');
    }

    if (statusValue !== 'ACTIVE' && statusValue !== 'INACTIVE') {
        setFieldError(statusInputId, statusErrorId, 'Trạng thái sử dụng không hợp lệ.');
        isValid = false;
    } else {
        setFieldError(statusInputId, statusErrorId, '');
    }

    if (!isValid && nameEl && nameEl.classList.contains('is-invalid')) {
        nameEl.focus();
    }

    return isValid;
}

function openCreateUnitModal() {
    clearUnitFormErrors('create');
    const form = document.getElementById('createUnitForm');
    if (form) form.reset();

    const statusEl = document.getElementById('createUnitStatus');
    if (statusEl) statusEl.value = 'ACTIVE';

    openModal('createUnitModal');
    const nameEl = document.getElementById('createUnitName');
    if (nameEl) setTimeout(() => nameEl.focus(), 50);
}

function openEditUnitModal(button) {
    const row = button.closest('tr');
    if (!row) return;

    clearUnitFormErrors('edit');

    const routeIdEl = document.getElementById('editUnitRouteId');
    const idEl = document.getElementById('editUnitId');
    const nameEl = document.getElementById('editUnitName');
    const statusEl = document.getElementById('editUnitStatus');

    const unitId = row.dataset.id || '';
    if (routeIdEl) routeIdEl.value = unitId;
    if (idEl) idEl.value = unitId;
    if (nameEl) nameEl.value = row.dataset.name || '';
    if (statusEl) statusEl.value = row.dataset.status || 'ACTIVE';

    openModal('editUnitModal');
    if (nameEl) setTimeout(() => nameEl.focus(), 50);
}

function openDeactivateUnitModal(button) {
    const row = button.closest('tr');
    if (!row) return;

    const idEl = document.getElementById('deactivateUnitId');
    const nameEl = document.getElementById('deactivateUnitName');

    if (idEl) idEl.value = row.dataset.id || '';
    if (nameEl) nameEl.textContent = row.dataset.name || '';

    openModal('deactivateUnitModal');
}

function getMatchingUnitRows() {
    const keyword = (document.getElementById('searchUnitInput')?.value || '').trim().toLowerCase();
    const statusFilter = document.getElementById('unitStatusFilter')?.value || '';
    const rows = Array.from(document.querySelectorAll('#unitTableBody tr'));

    return rows.filter(row => {
        const name = (row.dataset.name || '').toLowerCase();
        const status = row.dataset.status || '';
        const matchKeyword = !keyword || name.includes(keyword);
        const matchStatus = !statusFilter || status === statusFilter;
        return matchKeyword && matchStatus;
    });
}

function renderUnitTableAndPagination() {
    const allRows = Array.from(document.querySelectorAll('#unitTableBody tr'));
    const matchingRows = getMatchingUnitRows();
    const totalMatching = matchingRows.length;
    const totalPages = Math.max(1, Math.ceil(totalMatching / UNIT_PAGE_SIZE));

    if (unitCurrentPage > totalPages) {
        unitCurrentPage = totalPages;
    }
    if (unitCurrentPage < 1) {
        unitCurrentPage = 1;
    }

    const startIndex = (unitCurrentPage - 1) * UNIT_PAGE_SIZE;
    const endIndex = startIndex + UNIT_PAGE_SIZE;
    const pageRowsSet = new Set(matchingRows.slice(startIndex, endIndex));

    allRows.forEach(row => {
        row.style.display = pageRowsSet.has(row) ? '' : 'none';
    });

    const infoEl = document.getElementById('unitPaginationInfo');
    if (infoEl) {
        if (totalMatching === 0) {
            infoEl.textContent = `Hiển thị 0 trên ${allRows.length} đơn vị tính`;
        } else {
            const fromItem = startIndex + 1;
            const toItem = Math.min(endIndex, totalMatching);
            infoEl.textContent = `Hiển thị ${fromItem}–${toItem} trong ${totalMatching} đơn vị tính phù hợp (tổng ${allRows.length})`;
        }
    }

    renderUnitPaginationButtons(totalPages);
}

function renderUnitPaginationButtons(totalPages) {
    const container = document.getElementById('unitPaginationControls');
    if (!container) return;

    container.innerHTML = '';
    if (totalPages <= 1) return;

    const prevBtn = document.createElement('button');
    prevBtn.type = 'button';
    prevBtn.className = 'btn btn-outline-secondary';
    prevBtn.textContent = 'Trước';
    prevBtn.disabled = unitCurrentPage === 1;
    prevBtn.addEventListener('click', () => {
        unitCurrentPage = Math.max(1, unitCurrentPage - 1);
        renderUnitTableAndPagination();
    });
    container.appendChild(prevBtn);

    for (let page = 1; page <= totalPages; page++) {
        const pageBtn = document.createElement('button');
        pageBtn.type = 'button';
        pageBtn.className = page === unitCurrentPage ? 'btn btn-primary' : 'btn btn-outline-secondary';
        pageBtn.textContent = String(page);
        pageBtn.addEventListener('click', () => {
            unitCurrentPage = page;
            renderUnitTableAndPagination();
        });
        container.appendChild(pageBtn);
    }

    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'btn btn-outline-secondary';
    nextBtn.textContent = 'Sau';
    nextBtn.disabled = unitCurrentPage === totalPages;
    nextBtn.addEventListener('click', () => {
        unitCurrentPage = Math.min(totalPages, unitCurrentPage + 1);
        renderUnitTableAndPagination();
    });
    container.appendChild(nextBtn);
}

function filterUnits() {
    unitCurrentPage = 1;
    renderUnitTableAndPagination();
}

function resetUnitFilters() {
    const searchEl = document.getElementById('searchUnitInput');
    const statusEl = document.getElementById('unitStatusFilter');

    if (searchEl) searchEl.value = '';
    if (statusEl) statusEl.value = '';

    unitCurrentPage = 1;
    renderUnitTableAndPagination();
}

function bindUnitEvents() {
    const createForm = document.getElementById('createUnitForm');
    if (createForm) {
        createForm.addEventListener('submit', event => {
            const valid = validateUnitForm(
                'createUnitName',
                'createUnitNameError',
                'createUnitStatus',
                'createUnitStatusError'
            );
            if (!valid) event.preventDefault();
        });
    }

    const editForm = document.getElementById('editUnitForm');
    if (editForm) {
        editForm.addEventListener('submit', event => {
            const valid = validateUnitForm(
                'editUnitName',
                'editUnitNameError',
                'editUnitStatus',
                'editUnitStatusError'
            );
            if (!valid) event.preventDefault();
        });
    }

    document.getElementById('createUnitName')?.addEventListener('input', () => {
        if (document.getElementById('createUnitName')?.classList.contains('is-invalid')) {
            validateUnitForm('createUnitName', 'createUnitNameError', 'createUnitStatus', 'createUnitStatusError');
        }
    });

    document.getElementById('editUnitName')?.addEventListener('input', () => {
        if (document.getElementById('editUnitName')?.classList.contains('is-invalid')) {
            validateUnitForm('editUnitName', 'editUnitNameError', 'editUnitStatus', 'editUnitStatusError');
        }
    });

    document.querySelectorAll('.modal').forEach(modalEl => {
        modalEl.addEventListener('click', event => {
            if (event.target === modalEl) {
                closeModal(modalEl.id);
            }
        });
    });

    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            const openModals = Array.from(document.querySelectorAll('.modal.show'));
            if (openModals.length > 0) {
                closeModal(openModals[openModals.length - 1].id);
            }
        }
    });
}

document.addEventListener('DOMContentLoaded', () => {
    bindUnitEvents();
    renderUnitTableAndPagination();

    const tableBody = document.getElementById('unitTableBody');
    const modalToOpen = tableBody?.dataset.openModal;
    if (modalToOpen) {
        openModal(modalToOpen);
    }
});