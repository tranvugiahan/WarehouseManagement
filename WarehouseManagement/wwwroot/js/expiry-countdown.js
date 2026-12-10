(() => {
    const elements = Array.from(document.querySelectorAll('[data-expiry-date]'));
    const dayMs = 24 * 60 * 60 * 1000;

    function update() {
        const now = Date.now();
        for (const element of elements) {
            const date = element.dataset.expiryDate;
            if (!/^\d{4}-\d{2}-\d{2}$/.test(date || '')) continue;
            const end = Date.parse(`${date}T00:00:00+07:00`) + dayMs;
            if (!Number.isFinite(end)) continue;
            const remaining = end - now;
            if (remaining <= 0) {
                element.textContent = 'Đã hết hạn';
            } else if (remaining <= dayMs) {
                const seconds = Math.ceil(remaining / 1000);
                const hours = Math.floor(seconds / 3600);
                const minutes = Math.floor((seconds % 3600) / 60);
                const second = seconds % 60;
                element.textContent = `Còn ${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}:${String(second).padStart(2, '0')}`;
            } else {
                element.textContent = `Còn ${Math.ceil(remaining / dayMs) - 1} ngày`;
            }
        }
    }

    if (elements.length) {
        update();
        window.setInterval(update, 1000);
        document.addEventListener('visibilitychange', () => { if (!document.hidden) update(); });
    }
})();
