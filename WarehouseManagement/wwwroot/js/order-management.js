(function () {
    let pageDataCache = null;

    function getPageData() {
        if (pageDataCache) return pageDataCache;
        const el = document.getElementById('orderPageJson');
        if (!el) return { ordersById: {}, products: [], canManage: false };
        try {
            pageDataCache = JSON.parse(el.textContent || '{}');
        } catch {
            pageDataCache = { ordersById: {}, products: [], canManage: false };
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
        return (data.ordersById && (data.ordersById[id] || data.ordersById[String(id)])) || null;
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
                    if (messages.length > 0) msg = messages.join(' ');
                }
            } else {
                const text = (await response.text()).trim();
                if (text) msg = text.replace(/^"|"$/g, '');
            }

            if (response.status === 403 && msg === 'Không thể lưu dữ liệu. Vui lòng kiểm tra lại thông tin.') {
                msg = 'Bạn không có quyền thực hiện thao tác này.';
            }

            setModalError(errorBannerId, msg);
        } catch {
            setModalError(errorBannerId, 'Lỗi kết nối máy chủ. Vui lòng thử lại.');
        } finally {
            if (submitBtn) submitBtn.disabled = false;
        }
    }

    // ================= CREATE MODALS =================
    window.openCreateImportModal = function (todayIso) {
        const form = document.getElementById('createImportForm');
        if (form) form.reset();
        const dateEl = document.getElementById('createImportDate');
        if (dateEl && todayIso) dateEl.value = todayIso;
        setModalError('createImportError', '');
        const container = document.getElementById('createImportLines');
        if (container) {
            container.innerHTML = '';
            window.addOrderDetailRow('createImportLines', 'import');
        }
        window.openOrderModal('createImportModal');
    };

    window.submitCreateImportForm = function (e) {
        e.preventDefault();
        setModalError('createImportError', '');
        const supplierId = document.getElementById('createImportSupplier')?.value || '';
        const importDate = document.getElementById('createImportDate')?.value || '';
        if (!supplierId) {
            setModalError('createImportError', 'Vui lòng chọn nhà cung cấp.');
            return false;
        }
        if (!importDate) {
            setModalError('createImportError', 'Vui lòng chọn ngày nhập.');
            return false;
        }
        window.reindexDetailRows('createImportLines');
        if (!validateDetailLines('createImportLines', 'import', 'createImportError')) return false;
        submitWithModalErrors(e.target, 'createImportError');
        return false;
    };

    window.openCreateExportModal = function (todayIso, defaultType) {
        const form = document.getElementById('createExportForm');
        if (form) form.reset();
        const dateEl = document.getElementById('createExportDate');
        if (dateEl && todayIso) dateEl.value = todayIso;
        const typeEl = document.getElementById('createExportType');
        if (typeEl && defaultType) typeEl.value = defaultType;
        setModalError('createExportError', '');
        const container = document.getElementById('createExportLines');
        if (container) {
            container.innerHTML = '';
            window.addOrderDetailRow('createExportLines', 'export');
        }
        window.openOrderModal('createExportModal');
    };

    window.submitCreateExportForm = function (e, isDamaged) {
        e.preventDefault();
        setModalError('createExportError', '');
        const exportDate = document.getElementById('createExportDate')?.value || '';
        if (!exportDate) {
            setModalError('createExportError', 'Vui lòng chọn ngày xuất.');
            return false;
        }
        if (isDamaged) {
            const type = document.getElementById('createExportType')?.value || '';
            const reason = (document.getElementById('createExportReason')?.value || '').trim();
            if (!type) {
                setModalError('createExportError', 'Vui lòng chọn loại phiếu xuất hủy.');
                return false;
            }
            if (!reason) {
                setModalError('createExportError', 'Vui lòng nhập lý do xuất hủy.');
                return false;
            }
        } else {
            const dest = (document.getElementById('createExportDestination')?.value || '').trim();
            if (!dest) {
                setModalError('createExportError', 'Vui lòng nhập nơi nhận (điểm giao).');
                return false;
            }
        }
        window.reindexDetailRows('createExportLines');
        if (!validateDetailLines('createExportLines', 'export', 'createExportError')) return false;
        submitWithModalErrors(e.target, 'createExportError');
        return false;
    };

    // ================= ADD DETAILS MODAL =================
    window.openAddOrderDetailsModal = function (btn, mode) {
        const row = btn.closest('tr');
        if (!row) return;
        const id = row.dataset.id;
        const code = row.dataset.code || '';
        document.getElementById('addDetailsOrderId').value = id;
        document.getElementById('addDetailsCodeLabel').textContent = code;
        setModalError('addDetailsError', '');
        const container = document.getElementById('addDetailsLines');
        if (container) {
            container.innerHTML = '';
            window.addOrderDetailRow('addDetailsLines', mode);
        }
        window.openOrderModal('addDetailsModal');
    };

    window.submitAddDetailsForm = function (e, mode) {
        e.preventDefault();
        setModalError('addDetailsError', '');
        const container = document.getElementById('addDetailsLines');
        if (!container || container.querySelectorAll('.detail-line-row').length === 0) {
            setModalError('addDetailsError', 'Vui lòng thêm ít nhất 1 sản phẩm.');
            return false;
        }
        window.reindexDetailRows('addDetailsLines');
        if (!validateDetailLines('addDetailsLines', mode, 'addDetailsError')) return false;
        submitWithModalErrors(e.target, 'addDetailsError');
        return false;
    };

    // ================= EDIT DRAFT MODALS =================
    window.openEditImportDraftModal = function (btn) {
        const row = btn.closest('tr');
        if (!row) return;
        const id = row.dataset.id;
        const extra = getOrderExtra(id);
        setModalError('editImportError', '');

        document.getElementById('editImportId').value = id;
        document.getElementById('editImportCodeLabel').textContent = row.dataset.code || '';
        document.getElementById('editImportDate').value = row.dataset.date || '';

        const supplierSelect = document.getElementById('editImportSupplier');
        const currentSupplierId = row.dataset.supplierId || '';
        const currentSupplierName = row.dataset.supplierName || '';
        if (supplierSelect) {
            const exists = Array.from(supplierSelect.options).some(o => o.value === currentSupplierId);
            if (!exists && currentSupplierId) {
                const tempOpt = document.createElement('option');
                tempOpt.value = currentSupplierId;
                tempOpt.textContent = `${currentSupplierName} (Ngừng sử dụng)`;
                supplierSelect.appendChild(tempOpt);
            }
            supplierSelect.value = currentSupplierId;
        }

        const container = document.getElementById('editImportDetailsContainer');
        container.innerHTML = '';
        const details = extra?.details || [];
        if (details.length === 0) {
            container.innerHTML = '<p style="color:#64748b; font-size:13px; margin:0;">Phiếu nháp chưa có dòng sản phẩm nào. Bạn có thể lưu thông tin chung hoặc dùng nút <strong>+ Thêm SP</strong> ở bảng để thêm sản phẩm.</p>';
        } else {
            details.forEach((d, idx) => {
                const item = document.createElement('div');
                item.className = 'edit-detail-row';
                item.dataset.hasExpiry = String(Boolean(d.hasExpiry));
                item.dataset.productName = d.productName || '';
                item.style.cssText = 'border:1px solid #e2e8f0; border-radius:8px; padding:12px; margin-bottom:10px; background:#f8fafc;';
                item.innerHTML = `
                    <input type="hidden" name="Details[${idx}].Id" value="${d.id}" />
                    <div style="font-weight:600; font-size:13px; margin-bottom:8px; color:#0f172a;">
                        ${escapeHtml(d.sku)} - ${escapeHtml(d.productName)} (${escapeHtml(d.unitName)})
                        ${d.hasExpiry ? '<span class="badge badge-gray" style="margin-left:6px;">Có HSD</span>' : ''}
                    </div>
                    <div class="form-row" style="margin-bottom:8px;">
                        <div class="form-group flex-1">
                            <label class="form-label">Số lượng <span class="required">*</span></label>
                            <input type="number" name="Details[${idx}].Quantity" class="form-input edit-qty" min="1" step="1" value="${d.quantity}" />
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Đơn giá nhập <span class="required">*</span></label>
                            <input type="number" name="Details[${idx}].UnitPrice" class="form-input edit-price" min="0" step="0.01" value="${d.unitPrice}" />
                        </div>
                    </div>
                    <div class="form-row" style="margin-bottom:0;">
                        <div class="form-group flex-1">
                            <label class="form-label">NSX</label>
                            <input type="date" name="Details[${idx}].ManufacturingDate" class="form-input edit-mfg" value="${d.manufacturingDate || ''}" />
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">HSD ${d.hasExpiry ? '<span class="required">*</span>' : ''}</label>
                            <input type="date" name="Details[${idx}].ExpiryDate" class="form-input edit-exp" value="${d.expiryDate || ''}" />
                        </div>
                    </div>`;
                container.appendChild(item);
            });
        }

        window.openOrderModal('editImportModal');
    };

    window.submitEditImportForm = function (e) {
        e.preventDefault();
        setModalError('editImportError', '');
        const supplierId = document.getElementById('editImportSupplier')?.value || '';
        const importDate = document.getElementById('editImportDate')?.value || '';
        if (!supplierId) {
            setModalError('editImportError', 'Vui lòng chọn nhà cung cấp.');
            return false;
        }
        if (!importDate) {
            setModalError('editImportError', 'Vui lòng chọn ngày nhập.');
            return false;
        }

        const rows = document.querySelectorAll('#editImportDetailsContainer .edit-detail-row');
        for (let i = 0; i < rows.length; i++) {
            const r = rows[i];
            const name = r.dataset.productName || `Dòng ${i + 1}`;
            const qty = Number(r.querySelector('.edit-qty')?.value);
            const price = Number(r.querySelector('.edit-price')?.value);
            const hasExpiry = r.dataset.hasExpiry === 'true';
            const mfg = r.querySelector('.edit-mfg')?.value || '';
            const exp = r.querySelector('.edit-exp')?.value || '';

            if (!Number.isInteger(qty) || qty <= 0) {
                setModalError('editImportError', `${name}: Số lượng phải là số nguyên lớn hơn 0.`);
                return false;
            }
            if (!Number.isFinite(price) || price < 0) {
                setModalError('editImportError', `${name}: Đơn giá không hợp lệ.`);
                return false;
            }
            if (hasExpiry && !exp) {
                setModalError('editImportError', `${name}: Sản phẩm bắt buộc phải nhập Hạn sử dụng (HSD).`);
                return false;
            }
            if (mfg && exp && exp <= mfg) {
                setModalError('editImportError', `${name}: Hạn sử dụng phải lớn hơn Ngày sản xuất.`);
                return false;
            }
        }

        submitWithModalErrors(e.target, 'editImportError');
        return false;
    };

    window.openEditExportDraftModal = function (btn, isDamaged) {
        const row = btn.closest('tr');
        if (!row) return;
        const id = row.dataset.id;
        const extra = getOrderExtra(id);
        const canManage = Boolean(getPageData().canManage);
        setModalError('editExportError', '');

        document.getElementById('editExportId').value = id;
        document.getElementById('editExportCodeLabel').textContent = row.dataset.code || '';
        document.getElementById('editExportDate').value = row.dataset.date || '';

        if (isDamaged) {
            const typeBadge = document.getElementById('editExportTypeLabel');
            if (typeBadge) {
                typeBadge.textContent = row.dataset.type === 'EXPIRED' ? 'Hết hạn (EXPIRED)' : 'Hư hỏng (DAMAGE)';
            }
            document.getElementById('editExportReason').value = extra?.reason || '';
        } else {
            document.getElementById('editExportDestination').value = row.dataset.destination || '';
        }

        const container = document.getElementById('editExportDetailsContainer');
        container.innerHTML = '';
        const details = extra?.details || [];
        if (details.length === 0) {
            container.innerHTML = '<p style="color:#64748b; font-size:13px; margin:0;">Phiếu nháp chưa có dòng sản phẩm nào. Bạn có thể lưu thông tin chung hoặc dùng nút <strong>+ Thêm SP</strong> ở bảng để thêm sản phẩm.</p>';
        } else {
            details.forEach((d, idx) => {
                const item = document.createElement('div');
                item.className = 'edit-detail-row';
                item.dataset.productId = String(d.productId);
                item.dataset.productName = d.productName || '';
                item.dataset.stock = String(d.availableStock ?? 0);
                item.style.cssText = 'border:1px solid #e2e8f0; border-radius:8px; padding:12px; margin-bottom:10px; background:#f8fafc;';
                item.innerHTML = `
                    <input type="hidden" name="Details[${idx}].Id" value="${d.id}" />
                    <div style="font-weight:600; font-size:13px; margin-bottom:8px; color:#0f172a;">
                        ${escapeHtml(d.sku)} - ${escapeHtml(d.productName)} (${escapeHtml(d.unitName)})
                        <span class="badge badge-gray" style="margin-left:6px;">Tồn kho: ${d.availableStock}</span>
                    </div>
                    <div class="form-row" style="margin-bottom:0;">
                        <div class="form-group flex-1">
                            <label class="form-label">Số lượng xuất <span class="required">*</span></label>
                            <input type="number" name="Details[${idx}].Quantity" class="form-input edit-qty" min="1" step="1" value="${d.quantity}" />
                        </div>
                        <div class="form-group flex-1">
                            <label class="form-label">Đơn giá xuất</label>
                            <input type="number" name="Details[${idx}].UnitPrice" class="form-input edit-price" min="0" step="0.01" value="${d.unitPrice}" ${canManage ? '' : 'readonly style="background:#e2e8f0;"'} />
                        </div>
                    </div>`;
                container.appendChild(item);
            });
        }

        window.openOrderModal('editExportModal');
    };

    window.submitEditExportForm = function (e, isDamaged) {
        e.preventDefault();
        setModalError('editExportError', '');
        const exportDate = document.getElementById('editExportDate')?.value || '';
        if (!exportDate) {
            setModalError('editExportError', 'Vui lòng chọn ngày xuất.');
            return false;
        }
        if (isDamaged) {
            const reason = (document.getElementById('editExportReason')?.value || '').trim();
            if (!reason) {
                setModalError('editExportError', 'Vui lòng nhập lý do hư hỏng/hết hạn.');
                return false;
            }
        } else {
            const dest = (document.getElementById('editExportDestination')?.value || '').trim();
            if (!dest) {
                setModalError('editExportError', 'Vui lòng nhập nơi nhận.');
                return false;
            }
        }

        const rows = document.querySelectorAll('#editExportDetailsContainer .edit-detail-row');
        const stockTotals = new Map();
        const stockMap = new Map();
        const nameMap = new Map();
        for (let i = 0; i < rows.length; i++) {
            const r = rows[i];
            const pid = r.dataset.productId;
            const name = r.dataset.productName || `Dòng ${i + 1}`;
            const qty = Number(r.querySelector('.edit-qty')?.value);
            const price = Number(r.querySelector('.edit-price')?.value);
            if (!Number.isInteger(qty) || qty <= 0) {
                setModalError('editExportError', `${name}: Số lượng phải là số nguyên lớn hơn 0.`);
                return false;
            }
            if (!Number.isFinite(price) || price < 0) {
                setModalError('editExportError', `${name}: Đơn giá không hợp lệ.`);
                return false;
            }
            stockTotals.set(pid, (stockTotals.get(pid) || 0) + qty);
            stockMap.set(pid, Number(r.dataset.stock || 0));
            nameMap.set(pid, name);
        }

        for (const [pid, totalQty] of stockTotals.entries()) {
            const stock = stockMap.get(pid) || 0;
            if (totalQty > stock) {
                setModalError('editExportError', `${nameMap.get(pid)}: Tổng số lượng xuất (${totalQty}) vượt quá tồn kho (${stock}).`);
                return false;
            }
        }

        submitWithModalErrors(e.target, 'editExportError');
        return false;
    };

    // ================= VIEW DETAILS MODAL =================
    window.openViewOrderModal = function (btn, mode) {
        const row = btn.closest('tr');
        if (!row) return;
        const id = row.dataset.id;
        const extra = getOrderExtra(id);

        document.getElementById('viewOrderCode').textContent = row.dataset.code || '';
        document.getElementById('viewOrderStatus').innerHTML = row.dataset.statusLabel || '';
        document.getElementById('viewOrderDate').textContent = row.dataset.dateDisplay || '';
        document.getElementById('viewOrderCreator').textContent = extra?.createdByName || '—';
        document.getElementById('viewOrderTotalAmount').textContent = formatMoney(row.dataset.totalAmount || 0);

        const partnerLabel = document.getElementById('viewOrderPartnerLabel');
        const partnerValue = document.getElementById('viewOrderPartnerValue');
        if (mode === 'import') {
            partnerLabel.textContent = 'Nhà cung cấp';
            partnerValue.textContent = row.dataset.supplierName || '—';
        } else if (mode === 'damaged') {
            partnerLabel.textContent = 'Loại / Lý do';
            const typeText = row.dataset.type === 'EXPIRED' ? 'Hết hạn' : 'Hư hỏng';
            partnerValue.textContent = `${typeText} — ${extra?.reason || '—'}`;
        } else {
            partnerLabel.textContent = 'Nơi nhận';
            partnerValue.textContent = row.dataset.destination || '—';
        }

        const rejWrap = document.getElementById('viewOrderRejectionWrap');
        const rejText = document.getElementById('viewOrderRejectionReason');
        if (extra?.rejectionReason) {
            rejText.textContent = extra.rejectionReason;
            rejWrap.style.display = 'block';
        } else {
            rejText.textContent = '';
            rejWrap.style.display = 'none';
        }

        const tbody = document.getElementById('viewOrderDetailsBody');
        tbody.innerHTML = '';
        const details = extra?.details || [];
        if (details.length === 0) {
            const colSpan = mode === 'import' ? 7 : 5;
            tbody.innerHTML = `<tr><td colspan="${colSpan}" style="text-align:center; color:#64748b;">Phiếu chưa có sản phẩm nào.</td></tr>`;
        } else {
            details.forEach(d => {
                const lineTotal = Number(d.quantity || 0) * Number(d.unitPrice || 0);
                const tr = document.createElement('tr');
                if (mode === 'import') {
                    tr.innerHTML = `
                        <td class="font-mono">${escapeHtml(d.sku)}</td>
                        <td class="font-medium">${escapeHtml(d.productName)}</td>
                        <td>${Number(d.quantity).toLocaleString('vi-VN')} ${escapeHtml(d.unitName)}</td>
                        <td>${formatMoney(d.unitPrice)}</td>
                        <td>${escapeHtml(d.manufacturingDate || '—')}</td>
                        <td>${escapeHtml(d.expiryDate || '—')}</td>
                        <td class="font-medium">${formatMoney(lineTotal)}</td>`;
                } else {
                    tr.innerHTML = `
                        <td class="font-mono">${escapeHtml(d.sku)}</td>
                        <td class="font-medium">${escapeHtml(d.productName)}</td>
                        <td>${Number(d.quantity).toLocaleString('vi-VN')} ${escapeHtml(d.unitName)}</td>
                        <td>${formatMoney(d.unitPrice)}</td>
                        <td class="font-medium">${formatMoney(lineTotal)}</td>`;
                }
                tbody.appendChild(tr);
            });
        }

        window.openOrderModal('viewOrderModal');
    };

    // ================= WORKFLOW MODALS (SUBMIT / APPROVE / REJECT / REOPEN / DELETE) =================
    window.openWorkflowOrderModal = function (btn, config) {
        const row = btn.closest('tr');
        if (!row) return;
        const id = row.dataset.id || '';
        const code = row.dataset.code || '';
        const extra = getOrderExtra(id);

        const idInput = document.getElementById(config.idInputId);
        if (idInput) idInput.value = id;

        if (config.codeLabelIds) {
            config.codeLabelIds.forEach(elId => {
                const el = document.getElementById(elId);
                if (el) el.textContent = code;
            });
        }

        if (config.reasonInputId) {
            const reasonEl = document.getElementById(config.reasonInputId);
            if (reasonEl) reasonEl.value = '';
        }

        if (config.errorBannerId) {
            setModalError(config.errorBannerId, '');
        }

        if (config.rejectReasonTextId) {
            const rEl = document.getElementById(config.rejectReasonTextId);
            if (rEl) rEl.textContent = extra?.rejectionReason || 'Không có ghi chú lý do';
        }

        if (config.checkExportStock) {
            const alertEl = document.getElementById(config.stockAlertId);
            const submitBtn = document.getElementById(config.submitBtnId);
            const details = extra?.details || [];
            const totals = new Map();
            const stockMap = new Map();
            const nameMap = new Map();
            details.forEach(d => {
                totals.set(d.productId, (totals.get(d.productId) || 0) + Number(d.quantity || 0));
                stockMap.set(d.productId, Number(d.availableStock || 0));
                nameMap.set(d.productId, d.productName || '');
            });

            const insufficient = [];
            for (const [pid, qty] of totals.entries()) {
                const avail = stockMap.get(pid) || 0;
                if (qty > avail) {
                    insufficient.push(`${nameMap.get(pid)} (Yêu cầu: ${qty}, Tồn: ${avail})`);
                }
            }

            if (insufficient.length > 0) {
                if (alertEl) {
                    alertEl.textContent = `Không đủ tồn kho để duyệt: ${insufficient.join('; ')}.`;
                    alertEl.style.display = 'block';
                }
                if (submitBtn) submitBtn.disabled = true;
            } else {
                if (alertEl) {
                    alertEl.textContent = '';
                    alertEl.style.display = 'none';
                }
                if (submitBtn) submitBtn.disabled = false;
            }
        }

        window.openOrderModal(config.modalId);
    };

    window.submitRejectOrderForm = function (e, reasonInputId, errorBannerId) {
        e.preventDefault();
        setModalError(errorBannerId, '');
        const reason = (document.getElementById(reasonInputId)?.value || '').trim();
        if (!reason) {
            setModalError(errorBannerId, 'Vui lòng nhập lý do từ chối phiếu.');
            document.getElementById(reasonInputId)?.focus();
            return false;
        }
        if (reason.length > 500) {
            setModalError(errorBannerId, 'Lý do từ chối không được vượt quá 500 ký tự.');
            return false;
        }
        submitWithModalErrors(e.target, errorBannerId);
        return false;
    };

    document.addEventListener('click', function (e) {
        if (e.target && e.target.classList && e.target.classList.contains('modal-overlay')) {
            window.closeOrderModal(e.target.id);
        }
    });
})();
