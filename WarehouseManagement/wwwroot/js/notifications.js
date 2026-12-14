(() => {
    const menu = document.getElementById('notificationMenu');
    if (!menu) return;

    const trigger = menu.querySelector('summary');
    const badge = menu.querySelector('.notification-badge');
    const list = menu.querySelector('.notification-list');
    const status = menu.querySelector('[role="status"]');
    const refresh = menu.querySelector('button');
    const storageKey = 'wms.notifications.seen.' + menu.dataset.user;
    let signature;
    let seen;
    let stream;
    let timer;
    let loading = false;
    let queued = false;

    try { seen = localStorage.getItem(storageKey); } catch { /* Storage disabled. */ }

    function markSeen() {
        if (signature === undefined) return;
        seen = signature;
        menu.classList.remove('is-new');
        try { localStorage.setItem(storageKey, seen); } catch { /* Use in-memory state. */ }
    }

    function createItem(item) {
        const link = document.createElement('a');
        link.className = 'notification-item';
        link.dataset.severity = item.severity;
        link.dataset.key = item.key;
        link.href = menu.dataset.base + item.url;

        const icon = document.createElement('i');
        icon.className = 'fa-solid ' + item.icon;
        icon.setAttribute('aria-hidden', 'true');
        const text = document.createElement('span');
        const title = document.createElement('strong');
        title.textContent = item.title;
        const description = document.createElement('small');
        description.textContent = item.description;
        text.append(title, description);
        const count = document.createElement('b');
        count.textContent = item.count;
        count.setAttribute('aria-hidden', 'true');
        link.append(icon, text, count);
        return link;
    }

    function render(summary) {
        const { totalCount, criticalCount, items } = summary;
        if (signature !== summary.signature) {
            const focusedKey = list.contains(document.activeElement) && document.activeElement.dataset.key;
            list.replaceChildren(...items.map(createItem));
            if (focusedKey) {
                const current = Array.from(list.children).find(link => link.dataset.key === focusedKey);
                (current || refresh).focus();
            }
            signature = summary.signature;
        }
        badge.hidden = !totalCount;
        badge.textContent = totalCount;
        menu.classList.toggle('has-critical', criticalCount > 0);
        menu.classList.toggle('is-new', !!totalCount && signature !== seen);
        if (menu.open || !totalCount) markSeen();

        const message = totalCount
            ? totalCount + ' nhóm thông báo' + (criticalCount ? ' · ' + criticalCount + ' nhóm khẩn cấp' : '')
            : 'Không có thông báo cần xử lý.';
        trigger.setAttribute('aria-label', 'Thông báo. ' + message);
        status.textContent = message;
    }

    async function load() {
        if (document.hidden) return;
        if (loading) {
            queued = true;
            return;
        }
        loading = true;
        refresh.disabled = true;
        const controller = new AbortController();
        const timeout = setTimeout(() => controller.abort(), 15000);
        try {
            const response = await fetch(menu.dataset.summary, {
                cache: 'no-store', headers: { Accept: 'application/json' }, signal: controller.signal
            });
            if (response.status === 401 || response.status === 403) {
                stop();
                queued = false;
                menu.hidden = true;
                list.replaceChildren();
                return;
            }
            if (!response.ok) throw new Error();
            render(await response.json());
        } catch {
            status.textContent = 'Không thể cập nhật thông báo. Hãy thử làm mới.';
        } finally {
            clearTimeout(timeout);
            refresh.disabled = false;
            loading = false;
            if (queued) {
                queued = false;
                load();
            }
        }
    }

    function stop() {
        stream?.close();
        stream = null;
        clearInterval(timer);
        timer = null;
    }

    function start() {
        if (menu.hidden || document.hidden || timer) return;
        load();
        // Also catch date changes, missed events and updates from other instances.
        timer = setInterval(load, 60000);
        if (window.EventSource) {
            const currentStream = new EventSource(menu.dataset.stream);
            stream = currentStream;
            currentStream.addEventListener('notifications-changed', load);
            let connected = false;
            currentStream.addEventListener('ready', () => {
                if (connected) load();
                connected = true;
            });
            currentStream.addEventListener('error', () => {
                const closedState = window.EventSource.CLOSED ?? 2;
                if (stream === currentStream && currentStream.readyState === closedState) {
                    currentStream.close();
                    stream = null;
                    load();
                }
            });
        }
    }

    refresh.addEventListener('click', load);
    menu.addEventListener('toggle', () => {
        if (!menu.open) return;
        markSeen();
        if (!loading) load();
    });
    document.addEventListener('click', event => {
        if (!menu.contains(event.target) || event.target.closest('.notification-item')) menu.open = false;
    });
    menu.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            menu.open = false;
            trigger.focus();
        }
    });
    document.addEventListener('visibilitychange', () => document.hidden ? stop() : start());
    window.addEventListener('pagehide', stop);
    window.addEventListener('pageshow', start);
    start();
})();
