let targetUserRow = null;
let editingUserRow = null;
let isSavingUser = false;

function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }

}

}
}

    }
    }
    if (fieldId === 'createPassword') {
        if (!val) { setFieldError(fieldId, 'Vui lòng nhập mật khẩu ban đầu.'); return false; }
        if (val.length < 6) { setFieldError(fieldId, 'Mật khẩu phải có ít nhất 6 ký tự.'); return false; }
}
    }
    if (fieldId === 'createRole') {
        if (!val) { setFieldError(fieldId, 'Vui lòng chọn vai trò phân quyền.'); return false; }
}

}
}

// --- CẬP NHẬT TÀI KHOẢN (FR2.2) ---
function openEditUserModal(button) {
    editingUserRow = button.closest('tr');
    document.getElementById('editUserForm').reset();
    clearFormValidation(['editFullName', 'editEmail', 'editRole']);
    openModal('editUserModal');
}
        }
        }
    }
}

function handleUpdateUser(e) {
    e.preventDefault();
    if (!editingUserRow) return;

    const fields = ['editFullName', 'editEmail', 'editRole'];
    let isValid = true;
    fields.forEach(f => {
        if (!validateEditField(f)) isValid = false;
    });
    if (!isValid) return;

    const fullName = document.getElementById('editFullName').value.trim();
    const email = document.getElementById('editEmail').value.trim();
    const role = document.getElementById('editRole').value;

    editingUserRow.setAttribute('data-fullname', fullName);
    editingUserRow.setAttribute('data-email', email);
    editingUserRow.setAttribute('data-role', role);

    editingUserRow.querySelector('.col-fullname').textContent = fullName;
    editingUserRow.querySelector('.col-email').textContent = email;
    editingUserRow.querySelector('.col-role').innerHTML = getRoleBadgeHtml(role);

    const username = editingUserRow.getAttribute('data-username');
    closeModal('editUserModal');
    editingUserRow = null;
    filterUsers();
    alert(`Cập nhật thông tin tài khoản "${username}" thành công!`);
}

// --- GÁN VAI TRÒ CHO TÀI KHOẢN (FR2.4) ---
function openAssignRoleModal(button) {
    });
    openModal('assignRoleModal');
}

function onAssignAccountChange() {
}
}

function selectRoleOption(role) {
    });
}
}

// --- VÔ HIỆU HÓA TÀI KHOẢN (FR2.3) ---
function openDeactivateModal(button) {
    targetUserRow = button.closest('tr');
    openModal('deactivateUserModal');
}

function confirmDeactivateUser() {
    if (!targetUserRow) return;
}

}

// --- TÌM KIẾM & LỌC ---
function filterUsers() {
    const role = document.getElementById('userRoleFilter').value;
    const status = document.getElementById('userStatusFilter').value;
    const rows = document.querySelectorAll('#userTableBody tr');
    rows.forEach(row => {
        row.style.display = show ? '' : 'none';
    });
}
