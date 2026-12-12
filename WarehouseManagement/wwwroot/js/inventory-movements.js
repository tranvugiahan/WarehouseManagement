(() => {
    const modal = document.getElementById('stockMovementModal');
    if (!modal) return;

    const skuEl = document.getElementById('stockMovementSku');
    const nameEl = document.getElementById('stockMovementProductName');
    const metaEl = document.getElementById('stockMovementMeta');
    const currentQtyEl = document.getElementById('stockMovementCurrentQty');
    const unitEl = document.getElementById('stockMovementUnit');
    const minQtyEl = document.getElementById('stockMovementMinQty');
    const statusBadgeEl = document.getElementById('stockMovementStatusBadge');
    const loadingEl = document.getElementById('stockMovementLoading');
    const errorEl = document.getElementById('stockMovementError');
    const errorTextEl = document.getElementById('stockMovementErrorText');
    const retryBtn = document.getElementById('stockMovementRetryBtn');
    const emptyEl = document.getElementById('stockMovementEmpty');
    const emptyTextEl = document.getElementById('stockMovementEmptyText');
    const tableWrapEl = document.getElementById('stockMovementTableWrap');
    const tableBodyEl = document.getElementById('stockMovementTableBody');
    const exportActionsEl = document.getElementById('stockMovementExportActions');
    const exportXlsxEl = document.getElementById('stockMovementExportXlsx');
    const exportPdfEl = document.getElementById('stockMovementExportPdf');
    const closeTopBtn = document.getElementById('stockMovementCloseTop');
    const closeBottomBtn = document.getElementById('stockMovementCloseBottom');

    let activeController = null;
    let lastRequest = null;

    function formatNumber(value) {
        const numeric = Number(value);
        if (!Number.isFinite(numeric)) return '—';
        return numeric.toLocaleString('vi-VN');
    }

    function setVisibility(state) {
        if (loadingEl) loadingEl.hidden = state !== 'loading';
        if (errorEl) errorEl.hidden = state !== 'error';
        if (emptyEl) emptyEl.hidden = state !== 'empty';
        if (tableWrapEl) tableWrapEl.hidden = state !== 'table';
    }

    function updateHeader(info) {
        if (skuEl) {
            const sku = (info.sku || '').trim();
            skuEl.textContent = sku;
            skuEl.hidden = !sku;
        }
        if (nameEl) {
            nameEl.textContent = (info.name || '').trim() || `Sản phẩm #${info.id || ''}`;
        }

        const hasQty = info.quantity !== undefined && info.quantity !== null && info.quantity !== '';
        if (metaEl) metaEl.hidden = !hasQty;
        if (hasQty) {
            if (currentQtyEl) currentQtyEl.textContent = formatNumber(info.quantity);
            if (unitEl) unitEl.textContent = (info.unitName || '').trim();
            if (minQtyEl) minQtyEl.textContent = formatNumber(info.minimumStock);
            if (statusBadgeEl) {
                const statusKey = (info.statusKey || '').trim();
                const statusLabel = (info.statusLabel || '').trim();
                statusBadgeEl.className = statusKey ? `low-stock-level-badge is-${statusKey}` : 'low-stock-level-badge';
                statusBadgeEl.textContent = statusLabel;
                statusBadgeEl.hidden = !statusLabel;
            }
        }
    }

    function updateExportLinks(productId) {
        const baseUrl = modal.dataset.exportMovementsUrl;
        if (!baseUrl || !exportActionsEl) return;

        const hasValidId = Number.isInteger(productId) && productId > 0;
        exportActionsEl.hidden = !hasValidId;
        if (!hasValidId) return;

        const filter = modal.dataset.filter || 'all';
        const buildUrl = format => {
            const url = new URL(baseUrl, window.location.origin);
            url.searchParams.set('format', format);
            url.searchParams.set('productId', String(productId));
            url.searchParams.set('filter', filter);
            return url.pathname + url.search;
        };

        if (exportXlsxEl) exportXlsxEl.href = buildUrl('xlsx');
        if (exportPdfEl) exportPdfEl.href = buildUrl('pdf');
    }

    function createMovementRow(movement) {
        const tr = document.createElement('tr');

        const timeCell = document.createElement('td');
        timeCell.className = 'font-mono col-nowrap';
        timeCell.textContent = movement.timestamp || '—';

        const typeCell = document.createElement('td');
        typeCell.textContent = movement.typeLabel || movement.type || '—';

        const refCell = document.createElement('td');
        refCell.textContent = movement.referenceLabel || movement.referenceType || 'Chứng từ';
        if (movement.referenceId !== undefined && movement.referenceId !== null) {
            refCell.append(' ');
            const code = document.createElement('span');
            code.className = 'inventory-muted-code';
            code.textContent = `#${movement.referenceId}`;
            refCell.append(code);
        }

        const qty = Number(movement.quantity) || 0;
        const changeCell = document.createElement('td');
        changeCell.className = `col-num ${qty >= 0 ? 'diff-positive' : 'diff-negative'}`;
        changeCell.textContent = `${qty >= 0 ? '+' : ''}${formatNumber(qty)}`;

        const beforeCell = document.createElement('td');
        beforeCell.className = 'col-num';
        beforeCell.textContent = formatNumber(movement.quantityBefore);

        const afterCell = document.createElement('td');
        afterCell.className = 'col-num';
        const afterStrong = document.createElement('strong');
        afterStrong.textContent = formatNumber(movement.quantityAfter);
        afterCell.append(afterStrong);

        const actorCell = document.createElement('td');
        actorCell.textContent = movement.createdByName || '—';

        tr.append(timeCell, typeCell, refCell, changeCell, beforeCell, afterCell, actorCell);
        return tr;
    }

    function renderMovements(movements, productInfo) {
        if (!tableBodyEl) return;
        if (!Array.isArray(movements) || movements.length === 0) {
            tableBodyEl.replaceChildren();
            if (emptyTextEl) {
                const label = productInfo?.sku
                    ? `${productInfo.sku} - ${productInfo.name || ''}`.trim()
                    : (productInfo?.name || 'Sản phẩm này');
                emptyTextEl.textContent = `${label} chưa có bản ghi biến động tồn.`;
            }
            setVisibility('empty');
            return;
        }

        tableBodyEl.replaceChildren(...movements.map(createMovementRow));
        setVisibility('table');
    }

    function openModal() {
        modal.classList.add('show');
    }

    function closeModal() {
        if (activeController) {
            activeController.abort();
            activeController = null;
        }
        modal.classList.remove('show');
    }

    async function loadMovements(requestInfo) {
        const productId = Number(requestInfo.id);
        if (!Number.isInteger(productId) || productId <= 0) return;

        lastRequest = requestInfo;
        updateHeader(requestInfo);
        updateExportLinks(productId);
        setVisibility('loading');
        openModal();

        if (activeController) activeController.abort();
        const controller = new AbortController();
        activeController = controller;

        const baseUrl = modal.dataset.movementsUrl || '/Inventory/Movements';
        const url = new URL(baseUrl, window.location.origin);
        url.searchParams.set('productId', String(productId));

        try {
            const response = await fetch(url.pathname + url.search, {
                cache: 'no-store',
                headers: { Accept: 'application/json' },
                signal: controller.signal
            });

            if (response.status === 401) {
                closeModal();
                return;
            }

            let payload = null;
            try { payload = await response.json(); } catch { /* Non-JSON error body */ }

            if (!response.ok) {
                const message = payload?.message || 'Không thể tải lịch sử biến động tồn.';
                if (errorTextEl) errorTextEl.textContent = message;
                setVisibility('error');
                return;
            }

            if (activeController !== controller) return;

            const product = payload?.product || requestInfo;
            updateHeader(product);
            updateExportLinks(product.id || productId);
            renderMovements(payload?.movements || [], product);
        } catch (err) {
            if (err && err.name === 'AbortError') return;
            if (errorTextEl) errorTextEl.textContent = 'Lỗi kết nối khi tải lịch sử biến động tồn. Vui lòng thử lại.';
            setVisibility('error');
        } finally {
            if (activeController === controller) activeController = null;
        }
    }

    document.addEventListener('click', event => {
        const trigger = event.target?.closest?.('[data-movement-trigger="true"]');
        if (!trigger) return;
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
            return;
        }

        const productId = Number(trigger.dataset.productId);
        if (!Number.isInteger(productId) || productId <= 0) return;

        event.preventDefault();
        loadMovements({
            id: productId,
            sku: trigger.dataset.productSku || '',
            name: trigger.dataset.productName || '',
            quantity: trigger.dataset.productQty,
            minimumStock: trigger.dataset.productMin,
            unitName: trigger.dataset.productUnit || '',
            statusKey: trigger.dataset.productStatusKey || '',
            statusLabel: trigger.dataset.productStatusLabel || ''
        });
    });

    closeTopBtn?.addEventListener('click', closeModal);
    closeBottomBtn?.addEventListener('click', closeModal);
    retryBtn?.addEventListener('click', () => {
        if (lastRequest) loadMovements(lastRequest);
    });
    modal.addEventListener('click', event => {
        if (event.target === modal) closeModal();
    });

    // If opened directly with #stock-movement-history and server pre-rendered a product, show modal immediately.
    if (window.location.hash === '#stock-movement-history' && modal.dataset.selectedProductId) {
        openModal();
        if (window.history && typeof window.history.replaceState === 'function') {
            window.history.replaceState(null, '', window.location.pathname + window.location.search);
        }
    }

    // Tab switching & anchor/notification-bell auto-activation on /Inventory/Index
    const tabList = typeof document.querySelector === 'function' ? document.querySelector('[data-inventory-tabs]') : null;
    const tabButtons = tabList && typeof tabList.querySelectorAll === 'function'
        ? Array.from(tabList.querySelectorAll('[data-inventory-tab]'))
        : [];
    const tabPanels = typeof document.querySelectorAll === 'function'
        ? Array.from(document.querySelectorAll('[data-inventory-panel]'))
        : [];
    const validTabs = new Set(tabButtons.map(btn => btn.dataset.inventoryTab).filter(Boolean));

    function activateInventoryTab(tabName, options = {}) {
        if (!tabName || !validTabs.has(tabName)) return false;

        for (const btn of tabButtons) {
            const isSelected = btn.dataset.inventoryTab === tabName;
            btn.classList.toggle('active', isSelected);
            btn.setAttribute('aria-selected', isSelected ? 'true' : 'false');
        }
        for (const panel of tabPanels) {
            const isSelected = panel.dataset.inventoryPanel === tabName;
            panel.classList.toggle('active', isSelected);
        }

        if (options.updateUrl && window.history && typeof window.history.replaceState === 'function') {
            const nextHash = tabName === 'inventory' ? '' : `#${tabName}`;
            window.history.replaceState(null, '', window.location.pathname + window.location.search + nextHash);
        }
        return true;
    }

    function syncTabFromHash() {
        const hash = (window.location.hash || '').replace(/^#/, '').trim().toLowerCase();
        if (hash && validTabs.has(hash)) {
            activateInventoryTab(hash, { updateUrl: false });
        } else if (hash === 'stock-movement-history' && modal.dataset.selectedProductId) {
            openModal();
        }
    }

    if (tabList && tabButtons.length) {
        tabList.addEventListener('click', event => {
            const btn = event.target?.closest?.('[data-inventory-tab]');
            if (!btn) return;
            activateInventoryTab(btn.dataset.inventoryTab, { updateUrl: true });
        });

        tabList.addEventListener('keydown', event => {
            const current = event.target?.closest?.('[data-inventory-tab]');
            if (!current) return;
            const index = tabButtons.indexOf(current);
            if (index < 0) return;

            let nextIndex = -1;
            if (event.key === 'ArrowRight') nextIndex = (index + 1) % tabButtons.length;
            else if (event.key === 'ArrowLeft') nextIndex = (index - 1 + tabButtons.length) % tabButtons.length;
            else if (event.key === 'Home') nextIndex = 0;
            else if (event.key === 'End') nextIndex = tabButtons.length - 1;

            if (nextIndex >= 0) {
                event.preventDefault();
                const target = tabButtons[nextIndex];
                activateInventoryTab(target.dataset.inventoryTab, { updateUrl: true });
                if (typeof target.focus === 'function') target.focus();
            }
        });

        syncTabFromHash();
        if (typeof window.addEventListener === 'function') {
            window.addEventListener('hashchange', syncTabFromHash);
        }
    }
})();
