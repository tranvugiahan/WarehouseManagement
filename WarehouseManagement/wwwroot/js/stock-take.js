(() => {
    // 1. Filter date-range validation
    const filterForm = document.getElementById('stockTakeFilterForm');
    const fromDateInput = document.getElementById('stockTakeFromDate');
    const toDateInput = document.getElementById('stockTakeToDate');
    const filterDateError = document.getElementById('stockTakeClientDateError');

    if (filterForm && fromDateInput && toDateInput && filterDateError) {
        const validateDateRange = () => {
            const fromVal = fromDateInput.value;
            const toVal = toDateInput.value;
            if (fromVal && toVal && fromVal > toVal) {
                filterDateError.textContent = 'Từ ngày không được lớn hơn đến ngày.';
                filterDateError.style.display = 'block';
                return false;
            }
            filterDateError.textContent = '';
            filterDateError.style.display = 'none';
            return true;
        };

        fromDateInput.addEventListener('change', validateDateRange);
        toDateInput.addEventListener('change', validateDateRange);
        filterForm.addEventListener('submit', event => {
            if (!validateDateRange()) {
                event.preventDefault();
            }
        });
    }

    // 2. Create StockTake Modal (never POSTs on open; read-only preview on scope change)
    const createModal = document.getElementById('createStockTakeModal');
    const createCategorySelect = document.getElementById('createStockTakeCategory');
    const createCloseTop = document.getElementById('createStockTakeCloseTop');
    const createCancelBtn = document.getElementById('createStockTakeCancelBtn');
    const createConfirmBtn = document.getElementById('confirmCreateStockTakeBtn');
    const previewLoadingEl = document.getElementById('createStockTakePreviewLoading');
    const previewErrorEl = document.getElementById('createStockTakePreviewError');
    const previewErrorTextEl = document.getElementById('createStockTakePreviewErrorText');
    const previewRetryBtn = document.getElementById('createStockTakePreviewRetryBtn');
    const previewEmptyEl = document.getElementById('createStockTakePreviewEmpty');
    const previewSummaryEl = document.getElementById('createStockTakePreviewSummary');
    const previewCountEl = document.getElementById('createStockTakeProductCount');
    const previewSampleListEl = document.getElementById('createStockTakeSampleList');

    let createPreviewController = null;

    function setCreatePreviewState(state) {
        if (previewLoadingEl) previewLoadingEl.hidden = state !== 'loading';
        if (previewErrorEl) previewErrorEl.hidden = state !== 'error';
        if (previewEmptyEl) previewEmptyEl.hidden = state !== 'empty';
        if (previewSummaryEl) previewSummaryEl.hidden = state !== 'summary';
    }

    function renderCreatePreview(products) {
        const list = Array.isArray(products) ? products : [];
        if (list.length === 0) {
            if (previewCountEl) previewCountEl.textContent = '0';
            if (previewSampleListEl) previewSampleListEl.replaceChildren();
            if (createConfirmBtn) createConfirmBtn.disabled = true;
            setCreatePreviewState('empty');
            return;
        }

        if (previewCountEl) previewCountEl.textContent = String(list.length);
        if (createConfirmBtn) createConfirmBtn.disabled = false;

        if (previewSampleListEl && typeof document.createElement === 'function') {
            const sample = list.slice(0, 4).map(item => {
                const li = document.createElement('li');
                const left = document.createElement('span');
                left.textContent = item.sku ? `${item.sku} · ${item.productName || ''}`.trim() : (item.productName || '');
                const right = document.createElement('span');
                right.className = 'font-mono';
                right.textContent = `Tồn: ${item.systemQuantity ?? 0}`;
                li.append(left, right);
                return li;
            });

            if (list.length > 4) {
                const moreLi = document.createElement('li');
                moreLi.className = 'st-preview-sample-more';
                moreLi.textContent = `... và ${list.length - 4} sản phẩm khác`;
                sample.push(moreLi);
            }

            previewSampleListEl.replaceChildren(...sample);
        }

        setCreatePreviewState('summary');
    }

    async function loadCreatePreview() {
        if (!createModal) return;
        const baseUrl = createModal.dataset?.previewUrl || '/StockTake/PreviewProducts';
        const categoryId = createCategorySelect ? createCategorySelect.value.trim() : '';

        if (createPreviewController) createPreviewController.abort();
        const controller = new AbortController();
        createPreviewController = controller;

        setCreatePreviewState('loading');
        if (createConfirmBtn) createConfirmBtn.disabled = true;

        const url = new URL(baseUrl, window.location.origin);
        if (categoryId) url.searchParams.set('categoryId', categoryId);

        try {
            const response = await fetch(url.pathname + url.search, {
                cache: 'no-store',
                headers: { Accept: 'application/json' },
                signal: controller.signal
            });

            if (response.status === 401) {
                closeCreateModal();
                return;
            }

            let payload = null;
            try { payload = await response.json(); } catch { /* non-JSON body */ }

            if (!response.ok) {
                if (previewErrorTextEl) {
                    previewErrorTextEl.textContent = payload?.message || 'Không thể tải danh sách sản phẩm kiểm kê.';
                }
                setCreatePreviewState('error');
                return;
            }

            if (createPreviewController !== controller) return;
            renderCreatePreview(payload?.products || []);
        } catch (err) {
            if (err && err.name === 'AbortError') return;
            if (previewErrorTextEl) {
                previewErrorTextEl.textContent = 'Lỗi kết nối khi tải phạm vi sản phẩm. Vui lòng thử lại.';
            }
            setCreatePreviewState('error');
        } finally {
            if (createPreviewController === controller) createPreviewController = null;
        }
    }

    function openCreateModal() {
        if (!createModal) return;
        createModal.classList.add('show');
        loadCreatePreview();
    }

    function closeCreateModal() {
        if (createPreviewController) {
            createPreviewController.abort();
            createPreviewController = null;
        }
        createModal?.classList.remove('show');
    }

    createCloseTop?.addEventListener('click', closeCreateModal);
    createCancelBtn?.addEventListener('click', closeCreateModal);
    previewRetryBtn?.addEventListener('click', loadCreatePreview);
    createCategorySelect?.addEventListener('change', loadCreatePreview);
    createModal?.addEventListener('click', event => {
        if (event.target === createModal) closeCreateModal();
    });

    // 3. Detail StockTake Modal (async fetch partial without page reload / scroll jump)
    const detailModal = document.getElementById('stockTakeDetailModal');
    const detailCodeEl = document.getElementById('stockTakeDetailCode');
    const detailStatusBadgeEl = document.getElementById('stockTakeDetailStatusBadge');
    const detailCloseTop = document.getElementById('stockTakeDetailCloseTop');
    const detailLoadingEl = document.getElementById('stockTakeDetailLoading');
    const detailErrorEl = document.getElementById('stockTakeDetailError');
    const detailErrorTextEl = document.getElementById('stockTakeDetailErrorText');
    const detailRetryBtn = document.getElementById('stockTakeDetailRetryBtn');
    const detailHostEl = document.getElementById('stockTakeDetailContentHost');

    let detailController = null;
    let lastDetailRequest = null;

    function statusBadgeClass(status) {
        switch ((status || '').trim().toUpperCase()) {
            case 'PENDING': return 'status-pending';
            case 'APPROVED': return 'status-approved';
            case 'REJECTED': return 'status-rejected';
            case 'CANCELLED': return 'status-cancelled';
            default: return 'status-draft';
        }
    }

    function setDetailVisibility(state) {
        if (detailLoadingEl) detailLoadingEl.hidden = state !== 'loading';
        if (detailErrorEl) detailErrorEl.hidden = state !== 'error';
        if (detailHostEl) detailHostEl.hidden = state !== 'content';
    }

    function updateDetailHeader(info) {
        if (detailCodeEl) {
            const code = (info.code || '').trim();
            detailCodeEl.textContent = code;
            detailCodeEl.hidden = !code;
        }
        if (detailStatusBadgeEl) {
            const label = (info.statusLabel || '').trim();
            const cls = (info.statusClass || statusBadgeClass(info.status)).trim();
            detailStatusBadgeEl.textContent = label;
            detailStatusBadgeEl.className = label ? `status-badge ${cls}` : 'status-badge';
            detailStatusBadgeEl.hidden = !label;
        }
    }

    function cleanUrlIfDirectDetail() {
        if (!detailModal || !window.history || typeof window.history.replaceState !== 'function') return;
        const indexUrl = detailModal.dataset?.indexUrl || '/StockTake/Index';
        const pathname = window.location?.pathname || '';
        if (/\/StockTake\/Index\/\d+\/?$/i.test(pathname)) {
            window.history.replaceState(null, '', indexUrl + (window.location.search || ''));
        }
    }

    function closeDetailModal() {
        if (detailController) {
            detailController.abort();
            detailController = null;
        }
        detailModal?.classList.remove('show');
        cleanUrlIfDirectDetail();
    }

    function bindDetailContent(host, initialIntent = '') {
        if (!host || typeof host.querySelector !== 'function') return;

        // Sync header from server-rendered partial attributes
        const section = host.querySelector('#stockTakeDetailSection');
        if (section && section.dataset) {
            updateDetailHeader({
                code: section.dataset.selectedCode || '',
                status: section.dataset.selectedStatus || '',
                statusLabel: section.dataset.selectedStatusLabel || '',
                statusClass: section.dataset.selectedStatusClass || ''
            });
        }

        // Modal tabs (Chi tiết kiểm đếm / Điều chỉnh tồn / Lịch sử trạng thái)
        const tabButtons = typeof host.querySelectorAll === 'function'
            ? Array.from(host.querySelectorAll('[data-st-tab]'))
            : [];
        const tabPanels = typeof host.querySelectorAll === 'function'
            ? Array.from(host.querySelectorAll('[data-st-panel]'))
            : [];

        function activateTab(tabName) {
            tabButtons.forEach(btn => {
                const active = btn.dataset?.stTab === tabName;
                btn.classList?.toggle?.('active', active);
                btn.setAttribute?.('aria-selected', active ? 'true' : 'false');
            });
            tabPanels.forEach(panel => {
                panel.hidden = panel.dataset?.stPanel !== tabName;
            });
        }

        tabButtons.forEach(btn => {
            btn.addEventListener('click', () => activateTab(btn.dataset?.stTab));
        });

        // Inline Approve & Reject drawers
        const approveDrawer = host.querySelector('#approveStockTakeDrawer');
        const rejectDrawer = host.querySelector('#rejectStockTakeDrawer');
        const rejectReason = host.querySelector('#rejectStockTakeReason');
        const rejectError = host.querySelector('#rejectStockTakeReasonError');
        const rejectForm = host.querySelector('#rejectStockTakeForm');
        const scrollWrap = host.querySelector('.st-detail-scroll');

        function openDrawer(kind) {
            if (approveDrawer) approveDrawer.hidden = kind !== 'approve';
            if (rejectDrawer) rejectDrawer.hidden = kind !== 'reject';
            if (scrollWrap && typeof scrollWrap.scrollTo === 'function') {
                scrollWrap.scrollTo({ top: 0, behavior: 'smooth' });
            }
            if (kind === 'reject' && rejectReason && typeof rejectReason.focus === 'function') {
                rejectReason.focus();
            }
        }

        function closeDrawer(kind) {
            if (kind === 'approve' && approveDrawer) approveDrawer.hidden = true;
            if (kind === 'reject' && rejectDrawer) rejectDrawer.hidden = true;
        }

        if (typeof host.querySelectorAll === 'function') {
            host.querySelectorAll('[data-open-st-drawer]').forEach(btn => {
                btn.addEventListener('click', () => openDrawer(btn.getAttribute('data-open-st-drawer')));
            });
            host.querySelectorAll('[data-close-st-drawer]').forEach(btn => {
                btn.addEventListener('click', () => closeDrawer(btn.getAttribute('data-close-st-drawer')));
            });
            host.querySelectorAll('[data-close-detail-modal="true"]').forEach(btn => {
                btn.addEventListener('click', closeDetailModal);
            });
        }

        if (rejectForm && rejectReason && rejectError) {
            rejectReason.addEventListener('input', () => {
                const len = rejectReason.value.trim().length;
                if (len > 0 && len <= 500) {
                    rejectError.textContent = '';
                    rejectError.style.display = 'none';
                }
            });

            rejectForm.addEventListener('submit', event => {
                const val = rejectReason.value.trim();
                if (!val) {
                    event.preventDefault();
                    rejectError.textContent = 'Vui lòng nhập lý do từ chối phiếu kiểm kê.';
                    rejectError.style.display = 'block';
                    rejectReason.focus?.();
                    return;
                }
                if (val.length > 500) {
                    event.preventDefault();
                    rejectError.textContent = 'Lý do từ chối không được vượt quá 500 ký tự.';
                    rejectError.style.display = 'block';
                    rejectReason.focus?.();
                }
            });
        }

        // Live counting preview & unsaved-changes guard (DRAFT)
        const updateForm = host.querySelector('#stockTakeUpdateForm');
        const submitForm = host.querySelector('#stockTakeSubmitForm');
        const dirtyWarning = host.querySelector('#stockTakeUnsavedWarning');
        const summaryCountedEl = host.querySelector('[data-summary-counted]');
        const summaryDiscrepancyEl = host.querySelector('[data-summary-discrepancy]');
        const summaryNetEl = host.querySelector('[data-summary-net]');
        const summaryDiscrepancyPill = host.querySelector('[data-summary-discrepancy-pill]');
        let hasUnsavedChanges = false;

        if (updateForm && typeof updateForm.querySelectorAll === 'function') {
            const inputs = Array.from(updateForm.querySelectorAll('input[data-actual-input="true"]'));

            const refreshSummary = () => {
                let counted = 0;
                let discrepancies = 0;
                let net = 0;

                inputs.forEach(inp => {
                    const row = inp.closest?.('tr[data-product-id]');
                    const sysCell = row?.querySelector?.('[data-system-qty]');
                    const rawVal = inp.value.trim();
                    if (rawVal === '' || !sysCell) return;

                    const actualQty = Number.parseInt(rawVal, 10);
                    if (Number.isNaN(actualQty) || actualQty < 0) return;

                    const systemQty = Number.parseInt(sysCell.getAttribute('data-system-qty') || '0', 10);
                    const diff = actualQty - systemQty;
                    counted++;
                    net += diff;
                    if (diff !== 0) discrepancies++;
                });

                if (summaryCountedEl) summaryCountedEl.textContent = String(counted);
                if (summaryDiscrepancyEl) summaryDiscrepancyEl.textContent = String(discrepancies);
                if (summaryNetEl) summaryNetEl.textContent = net > 0 ? `+${net}` : String(net);
                if (summaryDiscrepancyPill && summaryDiscrepancyPill.classList) {
                    summaryDiscrepancyPill.classList.remove('st-pill-warn', 'st-pill-ok');
                    summaryDiscrepancyPill.classList.add(discrepancies > 0 ? 'st-pill-warn' : 'st-pill-ok');
                }
            };

            inputs.forEach(input => {
                input.addEventListener('input', () => {
                    hasUnsavedChanges = true;
                    if (dirtyWarning) dirtyWarning.style.display = 'inline-flex';

                    const row = input.closest?.('tr[data-product-id]');
                    if (!row) return;
                    const sysCell = row.querySelector('[data-system-qty]');
                    const diffCell = row.querySelector('[data-difference]');
                    const noteCell = row.querySelector('[data-line-note]');
                    if (!sysCell || !diffCell) return;

                    const systemQty = Number.parseInt(sysCell.getAttribute('data-system-qty') || '0', 10);
                    const rawVal = input.value.trim();

                    diffCell.classList.remove('st-diff-pos', 'st-diff-neg', 'st-diff-zero');
                    noteCell?.classList.remove('st-diff-pos', 'st-diff-neg', 'st-diff-zero');

                    if (rawVal === '') {
                        diffCell.textContent = '—';
                        diffCell.setAttribute('data-difference', '');
                        diffCell.classList.add('st-diff-zero');
                        if (noteCell) {
                            noteCell.textContent = 'Chưa kiểm';
                            noteCell.classList.add('st-diff-zero');
                        }
                        row.classList.remove('st-row-discrepancy');
                        refreshSummary();
                        return;
                    }

                    const actualQty = Number.parseInt(rawVal, 10);
                    if (Number.isNaN(actualQty) || actualQty < 0) {
                        diffCell.textContent = 'Không hợp lệ';
                        diffCell.setAttribute('data-difference', '');
                        diffCell.classList.add('st-diff-neg');
                        if (noteCell) {
                            noteCell.textContent = 'Số lượng âm';
                            noteCell.classList.add('st-diff-neg');
                        }
                        refreshSummary();
                        return;
                    }

                    const diff = actualQty - systemQty;
                    diffCell.setAttribute('data-difference', String(diff));
                    diffCell.textContent = diff > 0 ? `+${diff}` : String(diff);

                    if (diff > 0) {
                        diffCell.classList.add('st-diff-pos');
                        if (noteCell) {
                            noteCell.textContent = `Thừa +${diff}`;
                            noteCell.classList.add('st-diff-pos');
                        }
                        row.classList.add('st-row-discrepancy');
                    } else if (diff < 0) {
                        diffCell.classList.add('st-diff-neg');
                        if (noteCell) {
                            noteCell.textContent = `Thiếu ${diff}`;
                            noteCell.classList.add('st-diff-neg');
                        }
                        row.classList.add('st-row-discrepancy');
                    } else {
                        diffCell.classList.add('st-diff-zero');
                        if (noteCell) {
                            noteCell.textContent = 'Khớp tồn';
                            noteCell.classList.add('st-diff-zero');
                        }
                        row.classList.remove('st-row-discrepancy');
                    }
                    refreshSummary();
                });
            });

            updateForm.addEventListener('submit', event => {
                const invalid = inputs.find(inp => {
                    const raw = inp.value.trim();
                    if (raw === '') return false;
                    const parsed = Number.parseInt(raw, 10);
                    return Number.isNaN(parsed) || parsed < 0;
                });
                if (invalid) {
                    event.preventDefault();
                    invalid.focus?.();
                }
            });
        }

        if (submitForm) {
            submitForm.addEventListener('submit', event => {
                if (hasUnsavedChanges) {
                    event.preventDefault();
                    window.alert?.('Bạn vừa thay đổi số lượng thực tế nhưng chưa bấm "Lưu kiểm đếm". Vui lòng lưu trước khi gửi duyệt.');
                }
            });
        }

        if (initialIntent === 'approve' && approveDrawer) {
            openDrawer('approve');
        } else if (initialIntent === 'reject' && rejectDrawer) {
            openDrawer('reject');
        } else if (updateForm) {
            const firstInput = updateForm.querySelector?.('input[data-actual-input="true"]');
            firstInput?.focus?.();
        }
    }

    async function loadDetail(requestInfo) {
        if (!detailModal) return;
        const stockTakeId = Number(requestInfo.id);
        if (!Number.isInteger(stockTakeId) || stockTakeId <= 0) return;

        lastDetailRequest = requestInfo;
        updateDetailHeader(requestInfo);
        setDetailVisibility('loading');
        detailModal.classList.add('show');

        if (detailController) detailController.abort();
        const controller = new AbortController();
        detailController = controller;

        const baseUrl = detailModal.dataset?.detailUrl || '/StockTake/Detail';
        const url = new URL(`${baseUrl.replace(/\/$/, '')}/${stockTakeId}`, window.location.origin);

        try {
            const response = await fetch(url.pathname + url.search, {
                cache: 'no-store',
                headers: { 'X-Requested-With': 'XMLHttpRequest' },
                signal: controller.signal
            });

            if (response.status === 401) {
                closeDetailModal();
                return;
            }

            if (!response.ok) {
                let message = 'Không thể tải chi tiết phiếu kiểm kê.';
                try {
                    const errPayload = await response.json();
                    if (errPayload?.message) message = errPayload.message;
                } catch { /* ignore non-JSON error */ }
                if (detailErrorTextEl) detailErrorTextEl.textContent = message;
                setDetailVisibility('error');
                return;
            }

            const html = await response.text();
            if (detailController !== controller) return;

            if (detailHostEl) {
                detailHostEl.innerHTML = html;
                setDetailVisibility('content');
                bindDetailContent(detailHostEl, requestInfo.intent || '');
            }
        } catch (err) {
            if (err && err.name === 'AbortError') return;
            if (detailErrorTextEl) {
                detailErrorTextEl.textContent = 'Lỗi kết nối khi tải chi tiết phiếu kiểm kê. Vui lòng thử lại.';
            }
            setDetailVisibility('error');
        } finally {
            if (detailController === controller) detailController = null;
        }
    }

    // Event delegation for "+ Tạo phiếu kiểm kê" and "Kiểm đếm / Xem & Duyệt / Xem" triggers
    document.addEventListener('click', event => {
        const createTrigger = event.target?.closest?.('[data-open-create-stocktake="true"]');
        if (createTrigger) {
            event.preventDefault();
            openCreateModal();
            return;
        }

        const openTrigger = event.target?.closest?.('[data-stocktake-open="true"]');
        if (!openTrigger) return;
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
            return;
        }

        const stockTakeId = Number(openTrigger.dataset?.stocktakeId);
        if (!Number.isInteger(stockTakeId) || stockTakeId <= 0) return;

        event.preventDefault();

        // Close row-action dropdown if triggered from a menu item
        const dropdown = openTrigger.closest?.('[data-row-action-dropdown]');
        if (dropdown) {
            dropdown.classList?.remove?.('is-open');
            const menu = dropdown.querySelector?.('.row-action-menu');
            const triggerBtn = dropdown.querySelector?.('.row-action-more');
            if (menu) menu.hidden = true;
            triggerBtn?.setAttribute?.('aria-expanded', 'false');
        }

        loadDetail({
            id: stockTakeId,
            code: openTrigger.dataset?.stocktakeCode || '',
            status: openTrigger.dataset?.stocktakeStatus || '',
            statusLabel: openTrigger.dataset?.stocktakeStatusLabel || '',
            intent: openTrigger.dataset?.stocktakeIntent || ''
        });
    });

    detailCloseTop?.addEventListener('click', closeDetailModal);
    detailRetryBtn?.addEventListener('click', () => {
        if (lastDetailRequest) loadDetail(lastDetailRequest);
    });
    detailModal?.addEventListener('click', event => {
        if (event.target === detailModal) closeDetailModal();
    });
    if (detailErrorEl && typeof detailErrorEl.querySelectorAll === 'function') {
        detailErrorEl.querySelectorAll('[data-close-detail-modal="true"]').forEach(btn => {
            btn.addEventListener('click', closeDetailModal);
        });
    }

    // 4. Direct URL /StockTake/Index/{id} or post-action redirect -> auto-open Detail Modal
    if (detailModal && detailModal.dataset?.autoOpenId && detailHostEl) {
        bindDetailContent(detailHostEl);
        setDetailVisibility('content');
        detailModal.classList.add('show');
    }
})();
