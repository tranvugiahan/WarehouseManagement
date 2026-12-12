// Quản lý tiêu điểm cho các hộp thoại dùng chung trên các trang MVC.
const dialogs = document.querySelectorAll('.modal-overlay');
let modalOpener = null;
let activeModal = null;
const focusableSelector = 'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';
const modalFocusables = modal => Array.from(modal.querySelectorAll(focusableSelector))
    .filter(element => element.getClientRects().length > 0);

document.addEventListener('click', event => {
    if (!activeModal && event.target.closest('button, a')) {
        const clicked = event.target.closest('button, a');
        const dropdownTrigger = clicked.closest('[data-row-action-dropdown]')?.querySelector('.row-action-more');
        modalOpener = clicked.closest('.row-action-menu') && dropdownTrigger ? dropdownTrigger : clicked;
    }
}, true);

function syncModal(modal) {
    if (modal.classList.contains('show')) {
        if (activeModal === modal) return;
        activeModal = modal;
        const target = modal.querySelector('input:not([type="hidden"]):not([disabled]), select:not([disabled]), textarea:not([disabled])')
            || modalFocusables(modal)[0];
        target?.focus();
    } else if (activeModal === modal) {
        activeModal = null;
        if (modalOpener?.isConnected) modalOpener.focus();
        modalOpener = null;
    }
}

dialogs.forEach(modal => {
    modal.setAttribute('role', 'dialog');
    modal.setAttribute('aria-modal', 'true');
    const title = modal.querySelector('.modal-header h3');
    if (title) {
        title.id ||= `${modal.id}-title`;
        modal.setAttribute('aria-labelledby', title.id);
    }
    const closeButton = modal.querySelector('.modal-close');
    if (closeButton && !closeButton.getAttribute('aria-label')) closeButton.setAttribute('aria-label', 'Đóng');
    new MutationObserver(() => syncModal(modal)).observe(modal, { attributes: true, attributeFilter: ['class'] });
    if (modal.classList.contains('show')) syncModal(modal);
});

document.addEventListener('keydown', event => {
    if (!activeModal) return;
    if (event.key === 'Escape') {
        event.preventDefault();
        activeModal.querySelector('.modal-close')?.click();
        return;
    }
    if (event.key !== 'Tab') return;
    const items = modalFocusables(activeModal);
    if (!items.length) return;
    const index = items.indexOf(document.activeElement);
    if (event.shiftKey && index <= 0) {
        event.preventDefault();
        items[items.length - 1].focus();
    } else if (!event.shiftKey && (index === -1 || index === items.length - 1)) {
        event.preventDefault();
        items[0].focus();
    }
});
