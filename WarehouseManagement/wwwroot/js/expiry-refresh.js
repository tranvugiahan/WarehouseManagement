(() => {
    let pending = false;
    let edited = false;

    function refreshWhenSafe() {
        if (!pending || document.hidden || edited) return;
        if (document.querySelector('.modal-overlay.show')) return;
        if (document.activeElement?.matches('input, select, textarea, [contenteditable="true"]')) return;
        pending = false;
        window.location.reload();
    }

    document.addEventListener('input', () => { edited = true; });
    document.addEventListener('change', () => { edited = true; });
    document.addEventListener('visibilitychange', refreshWhenSafe);
    document.addEventListener('focusout', () => window.setTimeout(refreshWhenSafe, 0));
    window.setInterval(() => {
        pending = true;
        refreshWhenSafe();
    }, 5 * 60 * 1000);
})();
