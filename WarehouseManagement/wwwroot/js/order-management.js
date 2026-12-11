(function () {
    let pageDataCache = null;

    function getPageData() {
        if (pageDataCache) return pageDataCache;
        const el = document.getElementById('orderPageJson');
        if (!el) return { orders: [], suppliers: [], products: [], canManage: false };
        try {
            pageDataCache = JSON.parse(el.textContent || '{}');
        } catch {
            pageDataCache = { orders: [], suppliers: [], products: [], canManage: false };
        }
        return pageDataCache;
    }

    function escapeHtml(value) {
        return String(value ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function formatMoney(value) {
        const num = Number(value || 0);
        return num.toLocaleString('vi-VN') + ' ₫';
    }

    function getOrderExtra(id) {
        const data = getPageData();
        if (Array.isArray(data.orders)) {
            const found = data.orders.find(o => String(o.id) === String(id));
            if (found) return found;
        }
        if (data.ordersById) {
            return data.ordersById[id] || data.ordersById[String(id)] || null;
        }
        return null;
    }

    function getProductsMap() {
        const data = getPageData();
        const map = new Map();
        (data.products || []).forEach(p => map.set(String(p.id), p));
        return map;
    }

    window.openOrderModal = function (id) {
        const modal = document.getElementById(id);
        if (!modal) return;
        modal.classList.add('show');
        modal.style.display = 'flex';
        document.body.classList.add('modal-open');
    };

    window.closeOrderModal = function (id) {
        const modal = document.getElementById(id);
        if (!modal) return;
        modal.classList.remove('show');
        modal.style.display = 'none';
        if (!document.querySelector('.modal-overlay.show')) {
            document.body.classList.remove('modal-open');
        }
    };

    function setModalError(bannerId, message) {
        const el = document.getElementById(bannerId);
        if (!el) return;
        if (message) {
            el.textContent = message;
            el.style.display = 'block';
        } else {
            el.textContent = '';
            el.style.display = 'none';
        }
    }

    window.filterOrderTable = function (searchId, statusId, tbodyId) {
        const keyword = (document.getElementById(searchId)?.value || '').trim().toLowerCase();
        const status = (document.getElementById(statusId)?.value || '').toLowerCase();
        document.querySelectorAll(`#${tbodyId} tr[data-id]`).forEach(row => {
            const textMatch = !keyword || row.innerText.toLowerCase().includes(keyword);
            const statusMatch = !status || (row.dataset.status || '').toLowerCase() === status;
            row.style.display = (textMatch && statusMatch) ? '' : 'none';
        });
    };

    function buildProductOptionsHtml(mode, selectedId) {
        const data = getPageData();
        const products = data.products || [];
        let html = '<option value="">-- Chọn sản phẩm --</option>';
        products.forEach(p => {
            const sel = String(p.id) === String(selectedId || '') ? ' selected' : '';
            const avail = Number(p.availableStock ?? 0);
            const unitLabel = escapeHtml(p.unitName || '');
            const extra = mode === 'export'
                ? ` (Tồn khả dụng: ${avail} ${unitLabel})`
                : ` (${unitLabel}${p.hasExpiry ? ' - Có HSD' : ''})`;
            html += `<option value="${p.id}" data-cost="${p.costPrice ?? 0}" data-export="${p.exportPrice ?? 0}" data-expiry="${Boolean(p.hasExpiry)}" data-stock="${avail}" data-unit="${unitLabel}"${sel}>${escapeHtml(p.sku)} - ${escapeHtml(p.name)}${extra}</option>`;
        });
        return html;
    }

    window.reindexDetailRows = function (containerId) {
        const container = document.getElementById(containerId);
        if (!container) return;
        const rows = container.querySelectorAll('.detail-line-row');
        rows.forEach((row, idx) => {
            row.querySelectorAll('[data-field]').forEach(input => {
                const field = input.getAttribute('data-field');
                input.name = `Details[${idx}].${field}`;
            });
        });
    };

    function refreshExportRowStockHint(row) {
        if (!row) return;
        const selectEl = row.querySelector('.detail-product');
        const qtyInput = row.querySelector('.detail-qty');
        const hintEl = row.querySelector('.stock-availability-hint');
        if (!selectEl || !hintEl) return;

        const opt = selectEl.selectedOptions[0];
        if (!opt || !opt.value) {
            hintEl.textContent = 'Tồn khả dụng: —';
            hintEl.style.color = '#64748b';
            return;
        }

        const stock = Number(opt.dataset.stock ?? 0);
        const unit = opt.dataset.unit || '';
        const qty = Number(qtyInput?.value ?? 0);

        if (Number.isFinite(qty) && qty > stock) {
            hintEl.textContent = `Tồn khả dụng: ${stock} ${unit} — Vượt quá tồn kho (${qty} > ${stock})`;
            hintEl.style.color = '#b91c1c';
        } else {
            hintEl.textContent = `Tồn khả dụng: ${stock} ${unit}`;
            hintEl.style.color = '#0f766e';
        }
    }

    window.addOrderDetailRow = function (containerId, mode) {
        const container = document.getElementById(containerId);
        if (!container) return;
        const data = getPageData();
        const canManage = Boolean(data.canManage);
        const row = document.createElement('div');
        row.className = 'detail-line-row';
        row.style.cssText = 'border:1px solid #e2e8f0; border-radius:8px; padding:12px; margin-bottom:10px; background:#f8fafc;';

        if (mode === 'import') {
            row.innerHTML = `
                <div class="form-row" style="margin-bottom:10px;">
                    <div class="form-group flex-2">
                        <label class="form-label">Sản phẩm <span class="required">*</span></label>
                        <select class="form-select detail-product" data-field="ProductId" onchange="onDetailProductChange(this, 'import')">
                            ${buildProductOptionsHtml('import')}
                        </select>
                    </div>
                    <div class="form-group flex-1">
                        <label class="form-label">Số lượng <span class="required">*</span></label>
                        <input type="number" class="form-input detail-qty" data-field="Quantity" min="1" step="1" value="1" />
                    </div>
                    <div class="form-group flex-1">
                        <label class="form-label">Đơn giá nhập <span class="required">*</span></label>
                        <input type="number" class="form-input detail-price" data-field="UnitPrice" min="0" step="0.01" value="0" />
                    </div>
                </div>
                <div class="form-row" style="align-items:flex-end; margin-bottom:0;">
                    <div class="form-group flex-1">
                        <label class="form-label">Ngày sản xuất (NSX)</label>
                        <input type="date" class="form-input detail-mfg" data-field="ManufacturingDate" />
                    </div>
                    <div class="form-group flex-1">
                        <label class="form-label">Hạn sử dụng (HSD) <span class="required expiry-star" style="display:none;">*</span></label>
                        <input type="date" class="form-input detail-exp" data-field="ExpiryDate" />
                    </div>
                    <div>
                        <button type="button" class="btn btn-secondary" onclick="removeOrderDetailRow(this, '${containerId}')" title="Xóa dòng">
                            <i class="fa-solid fa-trash-can" style="color:#ef4444;"></i>
                        </button>
                    </div>
                </div>`;
        } else {
            row.innerHTML = `
                <div class="form-row" style="align-items:flex-end; margin-bottom:6px;">
                    <div class="form-group flex-2">
                        <label class="form-label">Sản phẩm <span class="required">*</span></label>
                        <select class="form-select detail-product" data-field="ProductId" onchange="onDetailProductChange(this, 'export')">
                            ${buildProductOptionsHtml('export')}
                        </select>
                    </div>
                    <div class="form-group flex-1">
                        <label class="form-label">Số lượng <span class="required">*</span></label>
                        <input type="number" class="form-input detail-qty" data-field="Quantity" min="1" step="1" value="1" oninput="onExportQtyChange(this)" />
                    </div>
                    <div class="form-group flex-1">
                        <label class="form-label">Đơn giá xuất</label>
                        <input type="number" class="form-input detail-price" data-field="UnitPrice" min="0" step="0.01" value="0" ${canManage ? '' : 'readonly style="background:#e2e8f0;"'} />
                    </div>
                    <div>
                        <button type="button" class="btn btn-secondary" onclick="removeOrderDetailRow(this, '${containerId}')" title="Xóa dòng">
                            <i class="fa-solid fa-trash-can" style="color:#ef4444;"></i>
                        </button>
                    </div>
                </div>
                <div class="stock-availability-hint" style="font-size:12.5px; color:#64748b;">Tồn khả dụng: —</div>`;
        }

        container.appendChild(row);
        window.reindexDetailRows(containerId);
    };

    window.removeOrderDetailRow = function (btn, containerId) {
        const row = btn.closest('.detail-line-row');
        if (row) row.remove();
        window.reindexDetailRows(containerId);
    };

    window.onDetailProductChange = function (selectEl, mode) {
        const row = selectEl.closest('.detail-line-row');
        if (!row) return;
        const opt = selectEl.selectedOptions[0];
        const priceInput = row.querySelector('.detail-price');
        if (opt && opt.value && priceInput) {
            priceInput.value = mode === 'import' ? (opt.dataset.cost || '0') : (opt.dataset.export || '0');
        }
        if (mode === 'import') {
            const hasExpiry = opt?.dataset.expiry === 'true';
            const star = row.querySelector('.expiry-star');
            if (star) star.style.display = hasExpiry ? 'inline' : 'none';
        } else {
            refreshExportRowStockHint(row);
        }
    };

    window.onExportQtyChange = function (qtyInput) {
        refreshExportRowStockHint(qtyInput.closest('.detail-line-row'));
    };

    function validateDetailLines(containerId, mode, errorBannerId) {
        const container = document.getElementById(containerId);
        if (!container) return true;
        const rows = Array.from(container.querySelectorAll('.detail-line-row'));
        const productsMap = getProductsMap();
        const exportTotals = new Map();

        for (let i = 0; i < rows.length; i++) {
            const row = rows[i];
            const productId = row.querySelector('.detail-product')?.value || '';
            const qty = Number(row.querySelector('.detail-qty')?.value);
            const priceRaw = row.querySelector('.detail-price')?.value;
            const price = Number(priceRaw);

            if (!productId) {
                setModalError(errorBannerId, `Dòng ${i + 1}: Vui lòng chọn sản phẩm (hoặc xóa dòng trống).`);
                return false;
            }
            if (!Number.isInteger(qty) || qty <= 0) {
                setModalError(errorBannerId, `Dòng ${i + 1}: Số lượng phải là số nguyên lớn hơn 0.`);
                return false;
            }
            if (priceRaw === '' || !Number.isFinite(price) || price < 0) {
                setModalError(errorBannerId, `Dòng ${i + 1}: Đơn giá không hợp lệ.`);
                return false;
            }

            const product = productsMap.get(String(productId));
            if (mode === 'import') {
                const mfg = row.querySelector('.detail-mfg')?.value || '';
                const exp = row.querySelector('.detail-exp')?.value || '';
                if (product?.hasExpiry && !exp) {
                    setModalError(errorBannerId, `Dòng ${i + 1}: Sản phẩm "${product.name}" yêu cầu nhập Hạn sử dụng (HSD).`);
                    return false;
                }
                if (mfg && exp && exp <= mfg) {
                    setModalError(errorBannerId, `Dòng ${i + 1}: Hạn sử dụng (HSD) phải lớn hơn Ngày sản xuất (NSX).`);
                    return false;
                }
            } else {
                const nextTotal = (exportTotals.get(String(productId)) || 0) + qty;
                exportTotals.set(String(productId), nextTotal);
                const stock = Number(product?.availableStock ?? 0);
                if (nextTotal > stock) {
                    setModalError(errorBannerId, `Không đủ tồn kho cho "${product?.name || ''}": tổng xuất ${nextTotal} vượt quá tồn kho khả dụng (${stock}).`);
                    return false;
                }
            }
        }
        return true;
    }

    async function submitWithModalErrors(form, errorBannerId) {
        const submitBtn = form.querySelector('button[type="submit"]');
        if (submitBtn) submitBtn.disabled = true;

        try {
            const response = await fetch(form.action, {
                method: 'POST',
                body: new FormData(form),
                redirect: 'manual',
                headers: { 'X-Requested-With': 'XMLHttpRequest' }
            });

            if (response.type === 'opaqueredirect' || response.ok) {
                window.location.reload();
                return;
            }

            let msg = 'Không thể lưu dữ liệu. Vui lòng kiểm tra lại thông tin.';
            const contentType = response.headers.get('content-type') || '';
            if (contentType.includes('application/json')) {
                const json = await response.json();
                if (typeof json === 'string') {
                    msg = json;
                } else if (json?.detail || json?.title || json?.message) {
                    msg = json.detail || json.title || json.message;
                } else if (json && typeof json === 'object') {
                    const messages = [];
                    Object.values(json).forEach(v => {
                        if (Array.isArray(v)) messages.push(...v);
                        else if (typeof v === 'string') messages.push(v);
                    });
                    if (messages.length > 0) msg = messages.join(' ');
                }
            } else {
                const text = (await response.text() || '').trim();
                if (text) msg = text;
            }

            setModalError(errorBannerId, msg);
        } catch {
            setModalError(errorBannerId, 'Không thể kết nối tới máy chủ. Vui lòng thử lại.');
        } finally {
            if (submitBtn) submitBtn.disabled = false;
        }
    }

    window.openCreateImportModal = function (defaultDate) {
        setModalError('createImportError', '');
        const supplierEl = document.getElementById('createImportSupplier');
        if (supplierEl) supplierEl.value = '';
        const dateEl = document.getElementById('createImportDate');
        if (dateEl && defaultDate) dateEl.value = defaultDate;
        const linesEl = document.getElementById('createImportLines');
        if (linesEl) linesEl.innerHTML = '';
        window.openOrderModal('createImportModal');
    };

    window.submitCreateImportForm = function (event) {
        event.preventDefault();
        const form = event.target;
        setModalError('createImportError', '');

        const supplierId = (document.getElementById('createImportSupplier')?.value || '').trim();
        if (!supplierId) {
            setModalError('createImportError', 'Vui lòng chọn nhà cung cấp.');
            return false;
        }

        const importDate = (document.getElementById('createImportDate')?.value || '').trim();
        if (!importDate) {
            setModalError('createImportError', 'Vui lòng chọn ngày nhập.');
            return false;
        }

        if (!validateDetailLines('createImportLines', 'import', 'createImportError')) {
            return false;
        }

        submitWithModalErrors(form, 'createImportError');
        return false;
    };

    window.openEditImportDraftModal = function (triggerEl) {
        const row = triggerEl?.closest('tr[data-id]');
        if (!row) return;
        setModalError('editImportError', '');
        const id = row.dataset.id || '';
        const extra = getOrderExtra(id) || {};

        const idInput = document.getElementById('editImportId');
        if (idInput) idInput.value = id;

        const codeLabel = document.getElementById('editImportCodeLabel');
        if (codeLabel) codeLabel.textContent = row.dataset.code || '';

        const supplierSelect = document.getElementById('editImportSupplier');
        if (supplierSelect) supplierSelect.value = row.dataset.supplierId || extra.supplierId || '';

        const dateInput = document.getElementById('editImportDate');
        if (dateInput) dateInput.value = row.dataset.date || '';

        const container = document.getElementById('editImportDetailsContainer');
        if (container) {
            container.innerHTML = '';
            const details = extra.details || extra.items || [];
            details.forEach((d, idx) => {
                const lineId = d.id ?? d.Id ?? '';
                const pid = d.productId ?? d.ProductId ?? '';
                const qty = d.quantity ?? d.Quantity ?? 1;
                const price = d.unitPrice ?? d.UnitPrice ?? 0;
                const mfgRaw = d.manufacturingDate ?? d.ManufacturingDate ?? '';
                const expRaw = d.expiryDate ?? d.ExpiryDate ?? '';
                const mfg = String(mfgRaw).slice(0, 10);
                const exp = String(expRaw).slice(0, 10);

                const div = document.createElement('div');
                div.className = 'detail-line-row';
                div.style.cssText = 'border:1px solid #e2e8f0; border-radius:8px; padding:12px; margin-bottom:10px; background:#f8fafc;';
                div.innerHTML = `
                    <input type="hidden" name="Details[${idx}].Id" value="${escapeHtml(lineId)}" />
                    <div class="form-row" style="margin-bottom:10px;">
                        <div class="form-group flex-2">
                            <label class="form-label">Sản phẩm</label>
                            <select class="form-select detail-product" disabled>
                                ${buildProductOptionsHtml('import', pid)}
                            </select>
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Số lượng <span class="required">*</span></label>
                            <input type="number" class="form-input detail-qty" name="Details[${idx}].Quantity" min="1" step="1" value="${escapeHtml(qty)}" />
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Đơn giá nhập <span class="required">*</span></label>
                            <input type="number" class="form-input detail-price" name="Details[${idx}].UnitPrice" min="0" step="0.01" value="${escapeHtml(price)}" />
                        </div>
                    </div>
                    <div class="form-row" style="align-items:flex-end; margin-bottom:0;">
                        <div class="form-group flex-1">
                            <label class="form-label">Ngày sản xuất (NSX)</label>
                            <input type="date" class="form-input detail-mfg" name="Details[${idx}].ManufacturingDate" value="${escapeHtml(mfg)}" />
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Hạn sử dụng (HSD)</label>
                            <input type="date" class="form-input detail-exp" name="Details[${idx}].ExpiryDate" value="${escapeHtml(exp)}" />
                        </div>
                    </div>`;
                container.appendChild(div);
            });
        }

        window.openOrderModal('editImportModal');
    };

    window.submitEditImportForm = function (event) {
        event.preventDefault();
        const form = event.target;
        setModalError('editImportError', '');

        const supplierId = (document.getElementById('editImportSupplier')?.value || '').trim();
        if (!supplierId) {
            setModalError('editImportError', 'Vui lòng chọn nhà cung cấp.');
            return false;
        }

        const importDate = (document.getElementById('editImportDate')?.value || '').trim();
        if (!importDate) {
            setModalError('editImportError', 'Vui lòng chọn ngày nhập.');
            return false;
        }

        const rows = Array.from(document.querySelectorAll('#editImportDetailsContainer .detail-line-row'));
        for (let i = 0; i < rows.length; i++) {
            const row = rows[i];
            const qty = Number(row.querySelector('.detail-qty')?.value);
            const priceRaw = row.querySelector('.detail-price')?.value;
            const price = Number(priceRaw);
            const mfg = row.querySelector('.detail-mfg')?.value || '';
            const exp = row.querySelector('.detail-exp')?.value || '';

            if (!Number.isInteger(qty) || qty <= 0) {
                setModalError('editImportError', `Dòng ${i + 1}: Số lượng phải là số nguyên lớn hơn 0.`);
                return false;
            }
            if (priceRaw === '' || !Number.isFinite(price) || price < 0) {
                setModalError('editImportError', `Dòng ${i + 1}: Đơn giá không hợp lệ.`);
                return false;
            }
            if (mfg && exp && exp <= mfg) {
                setModalError('editImportError', `Dòng ${i + 1}: Hạn sử dụng (HSD) phải lớn hơn Ngày sản xuất (NSX).`);
                return false;
            }
        }

        submitWithModalErrors(form, 'editImportError');
        return false;
    };

    window.openCreateExportModal = function (defaultDate, defaultType) {
        setModalError('createExportError', '');
        const typeEl = document.getElementById('createExportType');
        if (typeEl && defaultType) typeEl.value = defaultType;
        const dateEl = document.getElementById('createExportDate');
        if (dateEl && defaultDate) dateEl.value = defaultDate;
        const destEl = document.getElementById('createExportDestination');
        if (destEl) destEl.value = '';
        const reasonEl = document.getElementById('createExportReason');
        if (reasonEl) reasonEl.value = '';
        const linesEl = document.getElementById('createExportLines');
        if (linesEl) linesEl.innerHTML = '';
        window.openOrderModal('createExportModal');
    };

    window.submitCreateExportForm = function (event, requireReason) {
        event.preventDefault();
        const form = event.target;
        setModalError('createExportError', '');

        if (!requireReason) {
            const dest = (document.getElementById('createExportDestination')?.value || '').trim();
            if (!dest) {
                setModalError('createExportError', 'Vui lòng nhập nơi nhận (điểm giao).');
                return false;
            }
        } else {
            const reason = (document.getElementById('createExportReason')?.value || '').trim();
            if (!reason) {
                setModalError('createExportError', 'Vui lòng nhập lý do xuất hủy / hỏng hàng.');
                return false;
            }
        }

        if (!validateDetailLines('createExportLines', 'export', 'createExportError')) {
            return false;
        }

        submitWithModalErrors(form, 'createExportError');
        return false;
    };

    window.openAddOrderDetailsModal = function (triggerEl, mode) {
        const row = triggerEl?.closest('tr[data-id]');
        if (!row) return;
        setModalError('addDetailsError', '');
        const idInput = document.getElementById('addDetailsOrderId');
        if (idInput) idInput.value = row.dataset.id || '';
        const codeLabel = document.getElementById('addDetailsCodeLabel');
        if (codeLabel) codeLabel.textContent = row.dataset.code || '';
        const linesEl = document.getElementById('addDetailsLines');
        if (linesEl) {
            linesEl.innerHTML = '';
            window.addOrderDetailRow('addDetailsLines', mode);
        }
        window.openOrderModal('addDetailsModal');
    };

    window.submitAddDetailsForm = function (event, mode) {
        event.preventDefault();
        const form = event.target;
        setModalError('addDetailsError', '');
        const container = document.getElementById('addDetailsLines');
        const rows = container ? container.querySelectorAll('.detail-line-row') : [];
        if (rows.length === 0) {
            setModalError('addDetailsError', 'Vui lòng thêm ít nhất một dòng sản phẩm.');
            return false;
        }
        if (!validateDetailLines('addDetailsLines', mode, 'addDetailsError')) {
            return false;
        }
        submitWithModalErrors(form, 'addDetailsError');
        return false;
    };

    window.openEditExportDraftModal = function (triggerEl, isDamaged) {
        const row = triggerEl?.closest('tr[data-id]');
        if (!row) return;
        setModalError('editExportError', '');
        const id = row.dataset.id || '';
        const extra = getOrderExtra(id) || {};

        const idInput = document.getElementById('editExportId');
        if (idInput) idInput.value = id;
        const codeLabel = document.getElementById('editExportCodeLabel');
        if (codeLabel) codeLabel.textContent = row.dataset.code || '';

        const destInput = document.getElementById('editExportDestination');
        if (destInput) destInput.value = row.dataset.destination || extra.destination || '';

        const reasonInput = document.getElementById('editExportReason');
        if (reasonInput) reasonInput.value = extra.reason || '';

        const dateInput = document.getElementById('editExportDate');
        if (dateInput) dateInput.value = row.dataset.date || '';

        const container = document.getElementById('editExportDetailsContainer');
        if (container) {
            container.innerHTML = '';
            const details = extra.details || extra.items || [];
            const canManage = Boolean(getPageData().canManage);
            details.forEach((d, idx) => {
                const pid = d.productId ?? d.ProductId ?? '';
                const qty = d.quantity ?? d.Quantity ?? 1;
                const price = d.unitPrice ?? d.UnitPrice ?? 0;
                const lineId = d.id ?? d.Id ?? '';
                const div = document.createElement('div');
                div.className = 'detail-line-row';
                div.style.cssText = 'border:1px solid #e2e8f0; border-radius:8px; padding:12px; margin-bottom:10px; background:#f8fafc;';
                div.innerHTML = `
                    <input type="hidden" name="Details[${idx}].Id" value="${escapeHtml(lineId)}" />
                    <div class="form-row" style="align-items:flex-end; margin-bottom:6px;">
                        <div class="form-group flex-2">
                            <label class="form-label">Sản phẩm</label>
                            <select class="form-select detail-product" disabled>
                                ${buildProductOptionsHtml('export', pid)}
                            </select>
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Số lượng <span class="required">*</span></label>
                            <input type="number" class="form-input detail-qty" name="Details[${idx}].Quantity" min="1" step="1" value="${escapeHtml(qty)}" oninput="onExportQtyChange(this)" />
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Đơn giá xuất</label>
                            <input type="number" class="form-input detail-price" name="Details[${idx}].UnitPrice" min="0" step="0.01" value="${escapeHtml(price)}" ${canManage ? '' : 'readonly style="background:#e2e8f0;"'} />
                        </div>
                    </div>
                    <div class="stock-availability-hint" style="font-size:12.5px; color:#64748b;">Tồn khả dụng: —</div>`;
                container.appendChild(div);
                refreshExportRowStockHint(div);
            });
        }

        window.openOrderModal('editExportModal');
    };

    window.submitEditExportForm = function (event, requireReason) {
        event.preventDefault();
        const form = event.target;
        setModalError('editExportError', '');

        if (!requireReason) {
            const dest = (document.getElementById('editExportDestination')?.value || '').trim();
            if (!dest) {
                setModalError('editExportError', 'Vui lòng nhập nơi nhận (điểm giao).');
                return false;
            }
        } else {
            const reason = (document.getElementById('editExportReason')?.value || '').trim();
            if (!reason) {
                setModalError('editExportError', 'Vui lòng nhập lý do xuất hủy / hỏng hàng.');
                return false;
            }
        }

        const rows = Array.from(document.querySelectorAll('#editExportDetailsContainer .detail-line-row'));
        const productsMap = getProductsMap();
        const exportTotals = new Map();

        for (let i = 0; i < rows.length; i++) {
            const row = rows[i];
            const productId = row.querySelector('.detail-product')?.value || '';
            const qty = Number(row.querySelector('.detail-qty')?.value);
            const priceRaw = row.querySelector('.detail-price')?.value;
            const price = Number(priceRaw);

            if (!Number.isInteger(qty) || qty <= 0) {
                setModalError('editExportError', `Dòng ${i + 1}: Số lượng phải là số nguyên lớn hơn 0.`);
                return false;
            }
            if (priceRaw === '' || !Number.isFinite(price) || price < 0) {
                setModalError('editExportError', `Dòng ${i + 1}: Đơn giá không hợp lệ.`);
                return false;
            }

            if (productId) {
                const product = productsMap.get(String(productId));
                const nextTotal = (exportTotals.get(String(productId)) || 0) + qty;
                exportTotals.set(String(productId), nextTotal);
                const stock = Number(product?.availableStock ?? 0);
                if (nextTotal > stock) {
                    setModalError('editExportError', `Không đủ tồn kho cho "${product?.name || ''}": tổng xuất ${nextTotal} vượt quá tồn kho khả dụng (${stock}).`);
                    return false;
                }
            }
        }

        submitWithModalErrors(form, 'editExportError');
        return false;
    };

    window.openViewOrderModal = function (triggerEl, mode) {
        const row = triggerEl?.closest('tr[data-id]');
        if (!row) return;
        const id = row.dataset.id || '';
        const extra = getOrderExtra(id) || {};

        const codeEl = document.getElementById('viewOrderCode');
        if (codeEl) codeEl.textContent = row.dataset.code || '';

        const partnerLabel = document.getElementById('viewOrderPartnerLabel');
        const partnerValue = document.getElementById('viewOrderPartnerValue');
        if (mode === 'damaged') {
            if (partnerLabel) partnerLabel.textContent = 'Lý do';
            if (partnerValue) partnerValue.textContent = extra.reason || '—';
        } else {
            if (partnerLabel) partnerLabel.textContent = 'Nơi nhận';
            if (partnerValue) partnerValue.textContent = row.dataset.destination || extra.destination || '—';
        }

        const statusEl = document.getElementById('viewOrderStatus');
        if (statusEl) statusEl.innerHTML = row.dataset.statusLabel || '';

        const dateEl = document.getElementById('viewOrderDate');
        if (dateEl) dateEl.textContent = row.dataset.dateDisplay || '';

        const creatorEl = document.getElementById('viewOrderCreator');
        if (creatorEl) creatorEl.textContent = extra.createdByName || extra.creatorName || '—';

        const rejectWrap = document.getElementById('viewOrderRejectionWrap');
        const rejectReason = document.getElementById('viewOrderRejectionReason');
        const reasonText = extra.rejectReason || extra.rejectionReason || '';
        if (rejectWrap && rejectReason) {
            if (reasonText) {
                rejectReason.textContent = reasonText;
                rejectWrap.style.display = 'block';
            } else {
                rejectReason.textContent = '';
                rejectWrap.style.display = 'none';
            }
        }

        const tbody = document.getElementById('viewOrderDetailsBody');
        const details = extra.details || extra.items || [];
        if (tbody) {
            if (details.length === 0) {
                tbody.innerHTML = '<tr><td colspan="5" style="text-align:center; color:#64748b; padding:18px;">Chưa có chi tiết sản phẩm.</td></tr>';
            } else {
                tbody.innerHTML = details.map(d => {
                    const qty = Number(d.quantity ?? d.Quantity ?? 0);
                    const price = Number(d.unitPrice ?? d.UnitPrice ?? 0);
                    return `
                        <tr>
                            <td class="font-mono">${escapeHtml(d.sku ?? d.Sku ?? '')}</td>
                            <td>${escapeHtml(d.productName ?? d.ProductName ?? '')}</td>
                            <td>${qty.toLocaleString('vi-VN')}</td>
                            <td>${escapeHtml(formatMoney(price))}</td>
                            <td><strong>${escapeHtml(formatMoney(qty * price))}</strong></td>
                        </tr>`;
                }).join('');
            }
        }

        const totalEl = document.getElementById('viewOrderTotalAmount');
        if (totalEl) totalEl.textContent = formatMoney(row.dataset.totalAmount || extra.totalAmount || 0);

        window.openOrderModal('viewOrderModal');
    };

    window.openWorkflowOrderModal = function (triggerEl, opts) {
        const row = triggerEl?.closest('tr[data-id]');
        if (!row || !opts?.modalId) return;

        const id = row.dataset.id || '';
        const code = row.dataset.code || '';
        const idInput = opts.idInputId ? document.getElementById(opts.idInputId) : null;
        if (idInput) idInput.value = id;

        (opts.codeLabelIds || []).forEach(elId => {
            const el = document.getElementById(elId);
            if (el) el.textContent = code;
        });

        if (opts.errorBannerId) setModalError(opts.errorBannerId, '');
        if (opts.reasonInputId) {
            const reasonEl = document.getElementById(opts.reasonInputId);
            if (reasonEl) reasonEl.value = '';
        }
        if (opts.rejectReasonTextId) {
            const extra = getOrderExtra(id);
            const reasonTextEl = document.getElementById(opts.rejectReasonTextId);
            if (reasonTextEl) reasonTextEl.textContent = extra?.rejectReason || extra?.rejectionReason || '—';
        }

        if (opts.checkExportStock) {
            const alertEl = opts.stockAlertId ? document.getElementById(opts.stockAlertId) : null;
            const approveBtn = opts.submitBtnId ? document.getElementById(opts.submitBtnId) : null;
            const extra = getOrderExtra(id);
            const productsMap = getProductsMap();
            const details = extra?.details || extra?.items || [];

            const shortages = [];
            if (Array.isArray(details) && details.length > 0) {
                const neededByProduct = new Map();
                details.forEach(d => {
                    const pid = String(d.productId ?? d.ProductId ?? '');
                    const qty = Number(d.quantity ?? d.Quantity ?? 0);
                    if (pid) neededByProduct.set(pid, (neededByProduct.get(pid) || 0) + qty);
                });
                neededByProduct.forEach((needQty, pid) => {
                    const prod = productsMap.get(pid);
                    const avail = Number(prod?.availableStock ?? prod?.AvailableStock ?? 0);
                    if (needQty > avail) {
                        shortages.push(`${prod?.name || prod?.sku || ('SP #' + pid)}: cần ${needQty}, tồn khả dụng ${avail}`);
                    }
                });
            }

            if (alertEl) {
                if (shortages.length > 0) {
                    alertEl.textContent = 'Cảnh báo thiếu tồn kho: ' + shortages.join('; ') + '. Nếu xác nhận duyệt, hệ thống sẽ kiểm tra lại và từ chối nếu không đủ tồn.';
                    alertEl.style.display = 'block';
                } else {
                    alertEl.textContent = '';
                    alertEl.style.display = 'none';
                }
            }
            if (approveBtn) approveBtn.disabled = false;
        }

        window.openOrderModal(opts.modalId);
    };

    window.submitRejectOrderForm = function (event, reasonInputId, errorBannerId) {
        event.preventDefault();
        const form = event.target;
        setModalError(errorBannerId, '');
        const reason = (document.getElementById(reasonInputId)?.value || '').trim();
        if (!reason) {
            setModalError(errorBannerId, 'Vui lòng nhập lý do từ chối.');
            return false;
        }
        if (reason.length > 500) {
            setModalError(errorBannerId, 'Lý do từ chối không được vượt quá 500 ký tự.');
            return false;
        }
        form.submit();
        return false;
    };
})();