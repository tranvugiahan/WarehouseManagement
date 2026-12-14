let currentProductPage = 1;

function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }
function openCreateProductModal() { openModal('createProductModal'); }
function updateProductLengthValidity(input) {
    const maxLength = Number(input.dataset.valLengthMax);
    if (maxLength > 0) {
        // Use the same Unicode whitespace as .NET Trim and count UTF-16 units.
        const value = input.value.replace(/^\p{White_Space}+|(?<!\p{White_Space})\p{White_Space}+$/gu, '');
        input.setCustomValidity(value.length > maxLength ? input.dataset.valLength : '');
    }
}
function validateProductField(id) {
    const input = document.getElementById(id);
    updateProductLengthValidity(input);
    input.reportValidity();
}
function syncInactiveOption(selectId, value, label) {
    const select = document.getElementById(selectId);
    if (!select) return;
    select.querySelectorAll('option[data-inactive-current="true"]').forEach(opt => opt.remove());
    if (!value) return;
    const exists = Array.from(select.options).some(opt => opt.value === String(value));
    if (!exists) {
        const option = document.createElement('option');
        option.value = String(value);
        option.dataset.inactiveCurrent = 'true';
        option.textContent = (label || ('#' + value)) + ' (Ngừng sử dụng)';
        select.appendChild(option);
    }
}
function openEditProductModal(button) {
    const data = button.closest('tr').dataset;
    document.getElementById('editProductId').value = data.id;
    syncInactiveOption('editCategoryId', data.category, data.categoryName);
    syncInactiveOption('editUnitId', data.unit, data.unitName);
    const fields = { Sku: 'sku', Barcode: 'barcode', Name: 'name', CategoryId: 'category',
        UnitId: 'unit', CostPrice: 'cost', ExportPrice: 'export', MinimumStock: 'minStock' };
    Object.entries(fields).forEach(([field, key]) => {
        const input = document.getElementById('edit' + field);
        input.value = data[key] || '';
        updateProductLengthValidity(input);
    });
    document.getElementById('editHasExpiry').checked = data.hasExpiry === 'true';
    openModal('editProductModal');
}

function onProductFilterChange() {
    currentProductPage = 1;
    renderProductTable();
}

function filterProducts() {
    onProductFilterChange();
}

function goToProductPage(page) {
    currentProductPage = page;
    renderProductTable();
}

function renderProductTable() {
    const keyword = (document.getElementById('searchInput')?.value || '').trim().toLowerCase();
    const category = document.getElementById('categoryFilter')?.value || '';
    const status = document.getElementById('statusFilter')?.value || '';
    const pageSize = parseInt(document.getElementById('productPageSize')?.value, 10) || 10;
    const rows = Array.from(document.querySelectorAll('#productTableBody tr.product-row'));

    const matchedRows = rows.filter(row => {
        const matchesKeyword = !keyword || [row.dataset.name, row.dataset.sku, row.dataset.barcode]
            .some(value => (value || '').toLowerCase().includes(keyword));
        return matchesKeyword
            && (!category || row.dataset.category === category)
            && (!status || row.dataset.status === status);
    });

    const total = matchedRows.length;
    const totalPages = Math.max(1, Math.ceil(total / pageSize));
    if (currentProductPage > totalPages) currentProductPage = totalPages;

    const startIndex = (currentProductPage - 1) * pageSize;
    const endIndex = startIndex + pageSize;

    rows.forEach(row => { row.style.display = 'none'; });
    matchedRows.slice(startIndex, endIndex).forEach(row => { row.style.display = ''; });

    const emptyRow = document.getElementById('productEmptyRow');
    if (emptyRow) emptyRow.style.display = total === 0 ? '' : 'none';

    const info = document.getElementById('productPaginationInfo');
    if (info) {
        if (total === 0) {
            info.textContent = 'Không có sản phẩm nào';
        } else {
            const from = startIndex + 1;
            const to = Math.min(endIndex, total);
            info.textContent = 'Hiển thị ' + from + '–' + to + ' trên ' + total + ' sản phẩm';
        }
    }

    renderProductPagination(totalPages, total);
}

function renderProductPagination(totalPages, totalItems) {
    const container = document.getElementById('productPaginationButtons');
    if (!container) return;
    container.replaceChildren();
    if (totalItems === 0) return;

    const prevBtn = document.createElement('button');
    prevBtn.type = 'button';
    prevBtn.className = 'btn-page';
    prevBtn.textContent = 'Trước';
    prevBtn.disabled = currentProductPage <= 1;
    prevBtn.onclick = () => goToProductPage(currentProductPage - 1);
    container.appendChild(prevBtn);

    for (let page = 1; page <= totalPages; page++) {
        const pageBtn = document.createElement('button');
        pageBtn.type = 'button';
        pageBtn.className = 'btn-page' + (page === currentProductPage ? ' active' : '');
        pageBtn.textContent = String(page);
        pageBtn.onclick = () => goToProductPage(page);
        container.appendChild(pageBtn);
    }

    const nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'btn-page';
    nextBtn.textContent = 'Sau';
    nextBtn.disabled = currentProductPage >= totalPages;
    nextBtn.onclick = () => goToProductPage(currentProductPage + 1);
    container.appendChild(nextBtn);
}

renderProductTable();
document.querySelectorAll('#createProductForm [data-val-length-max], #editProductForm [data-val-length-max]')
    .forEach(input => {
        // Razor also emits maxlength, which can truncate pasted text before validation.
        input.removeAttribute('maxlength');
        updateProductLengthValidity(input);
    });
const productModal = document.getElementById('productTableBody')?.dataset.openModal;
if (productModal) openModal(productModal);
