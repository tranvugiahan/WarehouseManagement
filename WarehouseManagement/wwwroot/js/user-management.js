let targetUserRow = null;
let editingUserRow = null;
let isSavingUser = false;

function openModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.add('show');
}

function closeModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.remove('show');
}

function getAntiForgeryToken() {
    const input = document.querySelector('input[name="__RequestVerificationToken"]');
    return input ? input.value : '';
}

function getUserUrls() {
    const tbody = document.getElementById('userTableBody');
    return {
        create: tbody?.dataset.createUrl || '/User/Create',
        update: tbody?.dataset.updateUrl || '/User/Update',
        deactivate: tbody?.dataset.deactivateUrl || '/User/Deactivate',
        activate: tbody?.dataset.activateUrl || '/User/Activate',
        currentUserId: Number(tbody?.dataset.currentUserId || 0)
    };
}

function getRoleLabel(role) {
    if (role === 'ADMIN') return 'Quản trị viên';
    if (role === 'MANAGER') return 'Quản lý kho';
    return 'Nhân viên kho';
}

function getRoleBadgeHtml(role) {
    const normalized = (role || 'EMPLOYEE').toLowerCase();
    return `<span class="badge role-${normalized}">${getRoleLabel(role)}</span>`;
}

function getStatusBadgeHtml(isActive) {
    return isActive
        ? '<span class="status-badge status-active">Hoạt động</span>'
        : '<span class="status-badge status-inactive">Đã khóa</span>';
}

function setFieldError(fieldId, message) {
    const input = document.getElementById(fieldId);
    const errorEl = document.getElementById(`err-${fieldId}`);
    if (!input) return;

    if (message) {
        input.classList.add('is-invalid');
        if (errorEl) {
            errorEl.textContent = message;
            errorEl.classList.add('show');
        }
    } else {
        input.classList.remove('is-invalid');
        if (errorEl) {
            errorEl.textContent = '';
            errorEl.classList.remove('show');
        }
    }
}

function clearFormValidation(ids) {
    ids.forEach(id => setFieldError(id, ''));
}

async function parseErrorMessage(response, fallbackMessage) {
    try {
        const data = await response.json();
        return data?.error || data?.message || fallbackMessage;
    } catch {
        return fallbackMessage;
    }
}

function updatePaginationInfo() {
    const infoEl = document.getElementById('paginationInfo');
    if (!infoEl) return;
    const rows = Array.from(document.querySelectorAll('#userTableBody tr'));
    const total = rows.length;
    const visible = rows.filter(r => r.style.display !== 'none').length;
    infoEl.textContent = visible === total
        ? `Hiển thị ${total} trên ${total} tài khoản`
        : `Hiển thị ${visible} trên ${total} tài khoản (đang lọc)`;
}

function formatTodayDdMmYyyy() {
    const now = new Date();
    const dd = String(now.getDate()).padStart(2, '0');
    const mm = String(now.getMonth() + 1).padStart(2, '0');
    const yyyy = now.getFullYear();
    return `${dd}/${mm}/${yyyy}`;
}

function buildActionButtonsHtml(username, isActive) {
    const lockButtonHtml = isActive
        ? `<button type="button" class="btn-action delete" title="Vô hiệu hóa tài khoản" onclick="openDeactivateModal(this)"><i class="fa-solid fa-user-slash"></i></button>`
        : `<button type="button" class="btn-action" title="Kích hoạt lại tài khoản" aria-label="Kích hoạt lại ${username}" onclick="activateUser(this)"><i class="fa-solid fa-lock-open"></i></button>`;

    return `
        <button type="button" class="btn-action edit" title="Chỉnh sửa" onclick="openEditUserModal(this)"><i class="fa-solid fa-pen-to-square"></i></button>
        <button type="button" class="btn-action" title="Gán vai trò" onclick="openAssignRoleModal(this)"><i class="fa-solid fa-user-shield"></i></button>
        ${lockButtonHtml}
    `;
}

// --- TẠO TÀI KHOẢN (FR2.1) ---
function openCreateUserModal() {
    const form = document.getElementById('createUserForm');
    if (form) form.reset();
    clearFormValidation(['createFullName', 'createUsername', 'createEmail', 'createPassword', 'createRole']);
    openModal('createUserModal');
}

function validateCreateField(fieldId) {
    const el = document.getElementById(fieldId);
    const val = el ? el.value.trim() : '';

    if (fieldId === 'createFullName') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập họ và tên.'); return false; }
        setFieldError(fieldId, '');
        return true;
    }
    if (fieldId === 'createUsername') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập tên đăng nhập.'); return false; }
        setFieldError(fieldId, '');
        return true;
    }
    if (fieldId === 'createEmail') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập email.'); return false; }
        if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(val)) {
            setFieldError(fieldId, 'Email không đúng định dạng.');
            return false;
        }
        setFieldError(fieldId, '');
        return true;
    }
    if (fieldId === 'createPassword') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập mật khẩu ban đầu.'); return false; }
        if (val.length < 6) { setFieldError(fieldId, 'Mật khẩu phải có ít nhất 6 ký tự.'); return false; }
        setFieldError(fieldId, '');
        return true;
    }
    if (fieldId === 'createRole') {
        if (!val) { setFieldError(fieldId, 'Vui lòng chọn vai trò phân quyền.'); return false; }
        setFieldError(fieldId, '');
        return true;
    }
    return true;
}

async function handleCreateUser(e) {
    if (e) e.preventDefault();
    if (isSavingUser) return;

    const fields = ['createFullName', 'createUsername', 'createEmail', 'createPassword', 'createRole'];
    let isValid = true;
    fields.forEach(f => {
        if (!validateCreateField(f)) isValid = false;
    });
    if (!isValid) return;

    const payload = {
        fullName: document.getElementById('createFullName').value.trim(),
        username: document.getElementById('createUsername').value.trim(),
        email: document.getElementById('createEmail').value.trim(),
        password: document.getElementById('createPassword').value,
        role: document.getElementById('createRole').value
    };

    const { create } = getUserUrls();
    isSavingUser = true;

    try {
        const res = await fetch(create, {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'RequestVerificationToken': getAntiForgeryToken()
            },
            body: JSON.stringify(payload)
        });

        if (!res.ok) {
            const msg = await parseErrorMessage(res, 'Không thể tạo tài khoản.');
            alert(msg);
            return;
        }

        const created = await res.json();
        const isActive = (created.status || created.Status || 'ACTIVE').toUpperCase() === 'ACTIVE';
        const role = created.role || created.Role || payload.role;
        const username = created.username || created.Username || payload.username;
        const fullName = created.fullName || created.FullName || payload.fullName;
        const email = created.email || created.Email || payload.email;
        const id = created.id ?? created.Id ?? '';

        const tbody = document.getElementById('userTableBody');
        if (tbody) {
            const tr = document.createElement('tr');
            tr.setAttribute('data-id', id);
            tr.setAttribute('data-username', username);
            tr.setAttribute('data-fullname', fullName);
            tr.setAttribute('data-email', email);
            tr.setAttribute('data-role', role);
            tr.setAttribute('data-status', isActive ? 'active' : 'inactive');
            tr.innerHTML = `
                <td class="font-mono"><strong>${username}</strong></td>
                <td class="font-medium col-fullname">${fullName}</td>
                <td class="col-email">${email}</td>
                <td class="col-role">${getRoleBadgeHtml(role)}</td>
                <td class="status-cell">${getStatusBadgeHtml(isActive)}</td>
                <td>${formatTodayDdMmYyyy()}</td>
                <td class="text-right action-cell">${buildActionButtonsHtml(username, isActive)}</td>
            `;
            tbody.appendChild(tr);
        }

        closeModal('createUserModal');
        filterUsers();
        alert(`Tạo tài khoản "${username}" thành công!`);
    } catch {
        alert('Lỗi kết nối máy chủ khi tạo tài khoản.');
    } finally {
        isSavingUser = false;
    }
}

// --- CẬP NHẬT TÀI KHOẢN (FR2.2) ---
function validateEditField(fieldId) {
    const el = document.getElementById(fieldId);
    const val = el ? el.value.trim() : '';

    if (fieldId === 'editFullName') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập họ và tên.'); return false; }
        setFieldError(fieldId, '');
        return true;
    }
    if (fieldId === 'editEmail') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập email.'); return false; }
        if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(val)) {
            setFieldError(fieldId, 'Email không đúng định dạng.');
            return false;
        }
        setFieldError(fieldId, '');
        return true;
    }
    if (fieldId === 'editRole') {
        if (!val) { setFieldError(fieldId, 'Vui lòng chọn vai trò.'); return false; }
        setFieldError(fieldId, '');
        return true;
    }
    return true;
}

function openEditUserModal(button) {
    editingUserRow = button.closest('tr');
    if (!editingUserRow) return;

    const form = document.getElementById('editUserForm');
    if (form) form.reset();
    clearFormValidation(['editFullName', 'editEmail', 'editRole', 'editPassword']);

    const fullNameInput = document.getElementById('editFullName');
    const emailInput = document.getElementById('editEmail');
    const roleSelect = document.getElementById('editRole');
    const usernameEl = document.getElementById('editUsername');

    if (fullNameInput) fullNameInput.value = editingUserRow.getAttribute('data-fullname') || '';
    if (emailInput) emailInput.value = editingUserRow.getAttribute('data-email') || '';
    if (roleSelect) roleSelect.value = editingUserRow.getAttribute('data-role') || 'EMPLOYEE';
    if (usernameEl) {
        const uname = editingUserRow.getAttribute('data-username') || '';
        if (usernameEl.tagName === 'INPUT') usernameEl.value = uname;
        else usernameEl.textContent = uname;
    }

    openModal('editUserModal');
}

async function handleUpdateUser(e) {
    if (e) e.preventDefault();
    if (!editingUserRow || isSavingUser) return;

    const fields = ['editFullName', 'editEmail', 'editRole'];
    let isValid = true;
    fields.forEach(f => {
        if (!validateEditField(f)) isValid = false;
    });
    if (!isValid) return;

    const id = editingUserRow.getAttribute('data-id');
    const username = editingUserRow.getAttribute('data-username') || '';
    const fullName = document.getElementById('editFullName').value.trim();
    const email = document.getElementById('editEmail').value.trim();
    const role = document.getElementById('editRole').value;
    const passwordInput = document.getElementById('editPassword');
    const newPassword = passwordInput ? passwordInput.value : '';

    const payload = {
        fullName,
        email,
        role
    };
    if (newPassword && newPassword.trim().length > 0) {
        if (newPassword.trim().length < 6) {
            setFieldError('editPassword', 'Mật khẩu mới phải có ít nhất 6 ký tự.');
            return;
        }
        setFieldError('editPassword', '');
        payload.password = newPassword;
    }

    const { update } = getUserUrls();