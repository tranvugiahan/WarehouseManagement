// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

function handleSessionResponse(status, expiredReason) {
    if (status !== 401) return;
    const loginUrl = new URL('/Auth/Login', window.location.origin);
    if (expiredReason === 'idle') loginUrl.searchParams.set('reason', 'idle');
    window.location.assign(loginUrl.href);
}

if (typeof window.fetch === 'function') {
    const originalFetch = window.fetch;
    window.fetch = async function (...args) {
        const response = await originalFetch.apply(this, args);
        handleSessionResponse(response.status, response.headers.get('X-Session-Expired'));
        return response;
    };
}

if (typeof document.addEventListener === 'function') {
    document.addEventListener('DOMContentLoaded', () => {
        if (window.jQuery) {
            window.jQuery(document).ajaxError((_, xhr) => {
                handleSessionResponse(xhr.status, xhr.getResponseHeader('X-Session-Expired'));
            });
        }
    });
}

document.querySelectorAll('.password-toggle').forEach(button => {
    button.addEventListener('click', () => {
        const input = document.getElementById(button.dataset.target);
        if (!input) return;

        const visible = input.type === 'password';
        input.type = visible ? 'text' : 'password';
        button.setAttribute('aria-pressed', String(visible));
        const label = `${visible ? 'Ẩn' : 'Hiện'} ${button.dataset.label}`;
        button.setAttribute('aria-label', label);
        button.title = label;
        button.querySelector('i').classList.toggle('fa-eye', !visible);
        button.querySelector('i').classList.toggle('fa-eye-slash', visible);
    });
});

// Tự động gắn class active cho menu Sidebar
function normalizeMenuPath(path) {
    const normalized = path.replace(/\/+$/, '').replace(/\/index$/i, '').toLowerCase();
    return normalized === '/home' ? '' : normalized;
}

const currentPath = normalizeMenuPath(window.location.pathname);
document.querySelectorAll('.sidebar-menu a').forEach(link => {
    const href = normalizeMenuPath(new URL(link.href, window.location.origin).pathname);
    const active = href === currentPath;
    link.classList.toggle('active', active);
    if (active) link.setAttribute('aria-current', 'page');
    else link.removeAttribute('aria-current');
});

// Đóng/mở menu tài khoản ở Header
const accountMenu = document.getElementById('accountMenu');
if (accountMenu) {
    document.addEventListener('click', event => {
        if (!accountMenu.contains(event.target)) accountMenu.open = false;
    });
    accountMenu.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            accountMenu.open = false;
            accountMenu.querySelector('summary').focus();
        }
    });
}
