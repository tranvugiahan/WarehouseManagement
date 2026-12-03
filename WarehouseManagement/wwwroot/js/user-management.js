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
    clearFormValidation(['editFullName', 'editEmail', 'editRole', 'editNewPassword', 'editConfirmPassword']);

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
    const username = (document.getElementById('editUsername')?.value || editingUserRow.getAttribute('data-username') || '').trim();
    const fullName = document.getElementById('editFullName').value.trim();
    const email = document.getElementById('editEmail').value.trim();
    const role = document.getElementById('editRole').value;
    const newPassword = document.getElementById('editNewPassword')?.value || '';
    const confirmPassword = document.getElementById('editConfirmPassword')?.value || '';

    const payload = {
        fullName,
        username,
        email,
        role
    };

    if (newPassword || confirmPassword) {
        if (newPassword.length < 6) {
            alert('Mật khẩu mới phải có ít nhất 6 ký tự.');
            return;
        }
        if (newPassword !== confirmPassword) {
            alert('Xác nhận mật khẩu mới không khớp.');
            return;
        }
        payload.newPassword = newPassword;
    }

    const { update } = getUserUrls();
    const separator = update.includes('?') ? '&' : '?';
    const targetUrl = `${update}${separator}id=${encodeURIComponent(id)}`;

    isSavingUser = true;
    try {
        const res = await fetch(targetUrl, {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'RequestVerificationToken': getAntiForgeryToken()
            },
            body: JSON.stringify(payload)
        });

        if (!res.ok) {
            const msg = await parseErrorMessage(res, 'Không thể cập nhật tài khoản.');
            alert(msg);
            return;
        }

        editingUserRow.setAttribute('data-username', username);
        editingUserRow.setAttribute('data-fullname', fullName);
        editingUserRow.setAttribute('data-email', email);
        editingUserRow.setAttribute('data-role', role);

        const fullNameCell = editingUserRow.querySelector('.col-fullname');
        const emailCell = editingUserRow.querySelector('.col-email');
        const roleCell = editingUserRow.querySelector('.col-role');

        if (fullNameCell) fullNameCell.textContent = fullName;
        if (emailCell) emailCell.textContent = email;
        if (roleCell) roleCell.innerHTML = getRoleBadgeHtml(role);

        closeModal('editUserModal');
        editingUserRow = null;
        filterUsers();
        alert(`Cập nhật thông tin tài khoản "${username}" thành công!`);
    } catch {
        alert('Lỗi kết nối máy chủ khi cập nhật tài khoản.');
    } finally {
        isSavingUser = false;
    }
}

// --- GÁN VAI TRÒ CHO TÀI KHOẢN (FR2.4) ---
function openAssignRoleModal(button) {
    editingUserRow = button.closest('tr');
    if (!editingUserRow) return;

    const currentRole = editingUserRow.getAttribute('data-role') || 'EMPLOYEE';
    const username = editingUserRow.getAttribute('data-username') || '';
    const selectEl = document.getElementById('assignRoleSelect');
    const labelEl = document.getElementById('assignRoleUsername');

    if (selectEl) selectEl.value = currentRole;
    if (labelEl) labelEl.textContent = username;

    openModal('assignRoleModal');
}

function onAssignAccountChange() {
    const selectEl = document.getElementById('assignAccountSelect');
    if (!selectEl || !selectEl.value) return;
    const row = document.querySelector(`#userTableBody tr[data-id="${selectEl.value}"]`);
    if (row) {
        editingUserRow = row;
        const roleEl = document.getElementById('assignRoleSelect');
        if (roleEl) roleEl.value = row.getAttribute('data-role') || 'EMPLOYEE';
    }
}

function selectRoleOption(role) {
    const roleEl = document.getElementById('assignRoleSelect');
    if (roleEl) roleEl.value = role;
    document.querySelectorAll('.role-option-card').forEach(card => {
        card.classList.toggle('selected', card.dataset.role === role);
    });
}

async function confirmAssignRole() {
    if (!editingUserRow || isSavingUser) return;
    const roleEl = document.getElementById('assignRoleSelect');
    const newRole = roleEl ? roleEl.value : editingUserRow.getAttribute('data-role');
    const id = editingUserRow.getAttribute('data-id');
    const username = editingUserRow.getAttribute('data-username') || '';
    const fullName = editingUserRow.getAttribute('data-fullname') || '';
    const email = editingUserRow.getAttribute('data-email') || '';

    const { update } = getUserUrls();
    const separator = update.includes('?') ? '&' : '?';
    const targetUrl = `${update}${separator}id=${encodeURIComponent(id)}`;

    isSavingUser = true;
    try {
        const res = await fetch(targetUrl, {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'RequestVerificationToken': getAntiForgeryToken()
            },
            body: JSON.stringify({ fullName, username, email, role: newRole })
        });

        if (!res.ok) {
            const msg = await parseErrorMessage(res, 'Không thể cập nhật vai trò.');
            alert(msg);
            return;
        }

        editingUserRow.setAttribute('data-role', newRole);
        const roleCell = editingUserRow.querySelector('.col-role');
        if (roleCell) roleCell.innerHTML = getRoleBadgeHtml(newRole);

        closeModal('assignRoleModal');
        editingUserRow = null;
        filterUsers();
        alert(`Đã cập nhật vai trò cho "${username}" thành ${getRoleLabel(newRole)}.`);
    } catch {
        alert('Lỗi kết nối máy chủ khi cập nhật vai trò.');
    } finally {
        isSavingUser = false;
    }
}

// --- VÔ HIỆU HÓA & KÍCH HOẠT TÀI KHOẢN (FR2.3) ---
function openDeactivateModal(button) {
    targetUserRow = button.closest('tr');
    if (!targetUserRow) return;

    const username = targetUserRow.getAttribute('data-username') || '';
    const nameEl = document.getElementById('deactivateUsername');
    if (nameEl) nameEl.textContent = username;

    openModal('deactivateUserModal');
}

async function confirmDeactivateUser() {
    if (!targetUserRow || isSavingUser) return;

    const id = targetUserRow.getAttribute('data-id');
    const username = targetUserRow.getAttribute('data-username') || '';
    const { deactivate } = getUserUrls();
    const separator = deactivate.includes('?') ? '&' : '?';
    const targetUrl = `${deactivate}${separator}id=${encodeURIComponent(id)}`;

    isSavingUser = true;
    try {
        const res = await fetch(targetUrl, {
            method: 'POST',
            headers: {
                'RequestVerificationToken': getAntiForgeryToken()
            }
        });

        if (!res.ok) {
            const msg = await parseErrorMessage(res, 'Không thể vô hiệu hóa tài khoản.');
            alert(msg);
            return;
        }

        targetUserRow.setAttribute('data-status', 'inactive');
        const statusCell = targetUserRow.querySelector('.status-cell');
        const actionCell = targetUserRow.querySelector('.action-cell');
        if (statusCell) statusCell.innerHTML = getStatusBadgeHtml(false);
        if (actionCell) actionCell.innerHTML = buildActionButtonsHtml(username, false);

        closeModal('deactivateUserModal');
        targetUserRow = null;
        filterUsers();
        alert(`Đã vô hiệu hóa tài khoản "${username}".`);
    } catch {
        alert('Lỗi kết nối máy chủ khi vô hiệu hóa tài khoản.');
    } finally {
        isSavingUser = false;
    }
}

async function activateUser(button) {
    if (isSavingUser) return;
    const row = button.closest('tr');
    if (!row) return;

    const id = row.getAttribute('data-id');
    const username = row.getAttribute('data-username') || '';
    const { activate } = getUserUrls();
    const separator = activate.includes('?') ? '&' : '?';
    const targetUrl = `${activate}${separator}id=${encodeURIComponent(id)}`;

    isSavingUser = true;
    try {
        const res = await fetch(targetUrl, {
            method: 'POST',
            headers: {
                'RequestVerificationToken': getAntiForgeryToken()
            }
        });

        if (!res.ok) {
            const msg = await parseErrorMessage(res, 'Không thể kích hoạt lại tài khoản.');
            alert(msg);
            return;
        }

        row.setAttribute('data-status', 'active');
        const statusCell = row.getAttribute('data-status', 'active');
        const actionCell = row.querySelector('.action-cell');
        if (statusCell) statusCell.innerHTML = getStatusBadgeHtml(true);
        if (actionCell) actionCell.innerHTML = buildActionButtonsHtml(username, true);

        filterUsers();
        alert(`Đã kích hoạt lại tài khoản "${username}".`);
    } catch {
        alert('Lỗi kết nối máy chủ khi kích hoạt tài khoản.');
    } finally {
        isSavingUser = false;
    }
}

// --- TÌM KIẾM & LỌC ---
function filterUsers() {
    const keyword = (document.getElementById('searchUserInput')?.value || '').trim().toLowerCase();
    const role = document.getElementById('userRoleFilter')?.value || '';
    const status = document.getElementById('userStatusFilter')?.value || '';
    const rows = document.querySelectorAll('#userTableBody tr');

    rows.forEach(row => {
        const username = (row.getAttribute('data-username') || '').toLowerCase();
        const fullName = (row.getAttribute('data-fullname') || '').toLowerCase();
        const email = (row.getAttribute('data-email') || '').toLowerCase();
        const rowRole = row.getAttribute('data-role') || '';
        const rowStatus = row.getAttribute('data-status') || '';

        const matchKeyword = !keyword || username.includes(keyword) || fullName.includes(keyword) || email.includes(keyword);
        const matchRole = !role || rowRole === role;
        const matchStatus = !status || rowStatus === status;

        const show = matchKeyword && matchRole && matchStatus;
        row.style.display = show ? '' : 'none';
    });

    updatePaginationInfo();
}

document.addEventListener('DOMContentLoaded', () => {
    updatePaginationInfo();
});