function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }
function openCreateUserModal() { openModal('createUserModal'); }

function openEditUserModal(button) {
    const row = button.closest('tr');
    document.getElementById('editUserId').value = row.dataset.id;
    document.getElementById('editUsername').value = row.dataset.username;
    document.getElementById('editFullName').value = row.dataset.fullname;
    document.getElementById('editEmail').value = row.dataset.email;
    document.getElementById('editRole').value = row.dataset.role;
    ['editNewPassword', 'editConfirmPassword'].forEach(id => document.getElementById(id).value = '');
    setEditPasswordVisibility(row.dataset.id);
    openModal('editUserModal');
}
function setEditPasswordVisibility(userId) {
    const isSelf = userId === document.getElementById('userTableBody').dataset.currentUserId;
    document.getElementById('editPasswordSection').hidden = isSelf;
    ['editNewPassword', 'editConfirmPassword'].forEach(id => document.getElementById(id).disabled = isSelf);
}
function openAssignRoleModal(button) {
    document.getElementById('assignAccountSelect').value = button.closest('tr').dataset.id;
    onAssignAccountChange();
    openModal('assignRoleModal');
}
function onAssignAccountChange() {
    const id = document.getElementById('assignAccountSelect').value;
    const row = Array.from(document.querySelectorAll('#userTableBody tr')).find(item => item.dataset.id === id);
    if (row) document.getElementById('assignRoleSelect').value = row.dataset.role;
}
function openDeactivateModal(button) {
    const row = button.closest('tr');
    document.getElementById('deactivateUserId').value = row.dataset.id;
    document.getElementById('deactivateUsername').textContent = row.dataset.username;
    document.getElementById('deactivateFullName').textContent = row.dataset.fullname;
    openModal('deactivateUserModal');
}
function filterUsers() {
    const keyword = document.getElementById('searchUserInput').value.trim().toLowerCase();
    const role = document.getElementById('userRoleFilter').value;
    const status = document.getElementById('userStatusFilter').value;
    const rows = document.querySelectorAll('#userTableBody tr');
    let count = 0;
    rows.forEach(row => {
        const text = (row.dataset.username + ' ' + row.dataset.fullname + ' ' + row.dataset.email).toLowerCase();
        const show = text.includes(keyword) && (!role || row.dataset.role === role) && (!status || row.dataset.status === status);
        row.style.display = show ? '' : 'none';
        if (show) count++;
    });
    document.getElementById('paginationInfo').textContent = 'Hiển thị ' + count + ' trên ' + rows.length + ' tài khoản';
}
const userModal = document.getElementById('userTableBody').dataset.openModal;
if (userModal) {
    if (userModal === 'editUserModal') setEditPasswordVisibility(document.getElementById('editUserId').value);
    openModal(userModal);
}
