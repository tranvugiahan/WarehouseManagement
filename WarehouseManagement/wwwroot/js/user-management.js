function openModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.add('show');
}

function closeModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.remove('show');
}

function openCreateUserModal() {
    openModal('createUserModal');
}

function openEditUserModal(button) {
    const row = button.closest('tr');
    if (!row) return;

    const editUserIdEl = document.getElementById('editUserId');
    const editUsernameEl = document.getElementById('editUsername');
    const editFullNameEl = document.getElementById('editFullName');
    const editEmailEl = document.getElementById('editEmail');
    const editRoleEl = document.getElementById('editRole');

    if (editUserIdEl) editUserIdEl.value = row.dataset.id || '';
    if (editUsernameEl) editUsernameEl.value = row.dataset.username || '';
    if (editFullNameEl) editFullNameEl.value = row.dataset.fullname || '';
    if (editEmailEl) editEmailEl.value = row.dataset.email || '';
    if (editRoleEl) editRoleEl.value = row.dataset.role || '';

    ['editNewPassword', 'editConfirmPassword'].forEach(id => {
        const input = document.getElementById(id);
        if (input) input.value = '';
    });

    setEditPasswordVisibility(row.dataset.id || '');
    openModal('editUserModal');
}

function setEditPasswordVisibility(userId) {
    const tableBody = document.getElementById('userTableBody');
    const passwordSection = document.getElementById('editPasswordSection');
    const isSelf = Boolean(tableBody && userId === tableBody.dataset.currentUserId);

    if (passwordSection) passwordSection.hidden = isSelf;
    ['editNewPassword', 'editConfirmPassword'].forEach(id => {
        const input = document.getElementById(id);
        if (input) input.disabled = isSelf;
    });
}

function openAssignRoleModal(button) {
    const row = button.closest('tr');
    if (!row) return;

    const accountSelect = document.getElementById('assignAccountSelect');
    if (accountSelect) accountSelect.value = row.dataset.id || '';

    onAssignAccountChange();
    openModal('assignRoleModal');
}

function onAssignAccountChange() {
    const accountSelect = document.getElementById('assignAccountSelect');
    const roleSelect = document.getElementById('assignRoleSelect');
    if (!accountSelect || !roleSelect) return;

    const id = accountSelect.value;
    const row = Array.from(document.querySelectorAll('#userTableBody tr')).find(item => item.dataset.id === id);
    if (row && row.dataset.role) {
        roleSelect.value = row.dataset.role;
        selectRoleOption(row.dataset.role);
    }
}

function selectRoleOption(role) {
    const roleSelect = document.getElementById('assignRoleSelect');
    if (roleSelect) roleSelect.value = role;
    document.querySelectorAll('.role-option-card').forEach(card => {
        card.classList.toggle('selected', card.dataset.role === role);
    });
}

function openDeactivateModal(button) {
    const row = button.closest('tr');
    if (!row) return;

    const idEl = document.getElementById('deactivateUserId');
    const usernameEl = document.getElementById('deactivateUsername');
    const fullNameEl = document.getElementById('deactivateFullName');

    if (idEl) idEl.value = row.dataset.id || '';
    if (usernameEl) usernameEl.textContent = row.dataset.username || '';
    if (fullNameEl) fullNameEl.textContent = row.dataset.fullname || '';

    openModal('deactivateUserModal');
}

function filterUsers() {
    const keyword = (document.getElementById('searchUserInput')?.value || '').trim().toLowerCase();
    const role = document.getElementById('userRoleFilter')?.value || '';
    const status = document.getElementById('userStatusFilter')?.value || '';
    const rows = document.querySelectorAll('#userTableBody tr');

    let count = 0;
    rows.forEach(row => {
        const text = `${row.dataset.username || ''} ${row.dataset.fullname || ''} ${row.dataset.email || ''}`.toLowerCase();
        const show = text.includes(keyword)
            && (!role || row.dataset.role === role)
            && (!status || row.dataset.status === status);
        row.style.display = show ? '' : 'none';
        if (show) count++;
    });

    const paginationEl = document.getElementById('paginationInfo');
    if (paginationEl) {
        paginationEl.textContent = `Hiển thị ${count} trên ${rows.length} tài khoản`;
    }
}

const userTableBodyEl = document.getElementById('userTableBody');
const userModal = userTableBodyEl?.dataset.openModal;
if (userModal) {
    if (userModal === 'editUserModal') {
        const editUserIdValue = document.getElementById('editUserId')?.value || '';
        setEditPasswordVisibility(editUserIdValue);
    }
    openModal(userModal);
}