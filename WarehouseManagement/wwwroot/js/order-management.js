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
            const extra = mode === 'export'
                ? ` (Tồn: ${p.availableStock} ${escapeHtml(p.unitName)})`
                : ` (${escapeHtml(p.unitName)}${p.hasExpiry ? ' - Có HSD' : ''})`;
            html += `<option value="${p.id}" data-cost="${p.costPrice}" data-export="${p.exportPrice}" data-expiry="${p.hasExpiry}" data-stock="${p.availableStock}"${sel}>${escapeHtml(p.sku)} - ${escapeHtml(p.name)}${extra}</option>`;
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
                <div class="form-row" style="align-items:flex-end; margin-bottom:0;">
                    <div class="form-group flex-2">
                        <label class="form-label">Sản phẩm <span class="required">*</span></label>
                        <select class="form-select detail-product" data-field="ProductId" onchange="onDetailProductChange(this, 'export')">
                            ${buildProductOptionsHtml('export')}
                        </select>
                    </div>
                    <div class="form-group flex-1">
                        <label class="form-label">Số lượng <span class="required">*</span></label>
                        <input type="number" class="form-input detail-qty" data-field="Quantity" min="1" step="1" value="1" />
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
                </div>`;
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
        }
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
                const stock = product ? Number(product.availableStock || 0) : 0;
                if (nextTotal > stock) {
                    setModalError(errorBannerId, `Sản phẩm "${product?.name || ''}" vượt quá tồn kho khả dụng (Yêu cầu: ${nextTotal}, Tồn: ${stock}).`);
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
                } else if (json?.detail || json?.title) {
                    msg = json.detail || json.title;
                } else if (json && typeof json === 'object') {
                    const messages = [];
                    Object.values(json).forEach(v => {
                        if (Array.isArray(v)) messages.push(...v);
                        else if (typeof v === 'string') messages.push(v);
                    });
                    if (messages.length