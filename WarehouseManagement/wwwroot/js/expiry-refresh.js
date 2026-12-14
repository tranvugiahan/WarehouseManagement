(() => {
    const AUTO_REFRESH_PARAM = 'autoRefresh';
    let pending = false;
    let edited = false;

    function stripAutoRefreshParam() {
        try {
            const url = new URL(window.location.href);
            if (!url.searchParams.has(AUTO_REFRESH_PARAM)) return;
            url.searchParams.delete(AUTO_REFRESH_PARAM);
            const clean = url.pathname + url.search + url.hash;
            window.history?.replaceState?.(window.history.state, '', clean);
        } catch {
            /* Ignore malformed URL or restricted History API. */
        }
    }

    function buildRefreshUrl() {
        const url = new URL(window.location.href);
        url.searchParams.set(AUTO_REFRESH_PARAM, '1');
        return url.toString();
    }

    function refreshWhenSafe() {
        if (!pending || document.hidden || edited) return;
        if (document.querySelector('.modal-overlay.show')) return;
        if (document.querySelector('details[open]')) return;
        if (document.activeElement?.matches('input, select, textarea, [contenteditable="true"]')) return;
        pending = false;
        window.location.replace(buildRefreshUrl());
    }

    stripAutoRefreshParam();
    document.addEventListener('input', () => { edited = true; });
    document.addEventListener('change', () => { edited = true; });
    document.addEventListener('visibilitychange', refreshWhenSafe);
    document.addEventListener('toggle', refreshWhenSafe, true);
    document.addEventListener('focusout', () => window.setTimeout(refreshWhenSafe, 0));
    window.setInterval(() => {
        pending = true;
        refreshWhenSafe();
    }, 5 * 60 * 1000);
})();
