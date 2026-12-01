function openModal(id) { document.getElementById(id).classList.add('show'); }
function closeModal(id) { document.getElementById(id).classList.remove('show'); }
function openCreateProductModal() { openModal('createProductModal'); }
function validateProductField(id) { document.getElementById(id).reportValidity(); }
function openEditProductModal(button) {
    const data = button.closest('tr').dataset;
    document.getElementById('editProductId').value = data.id;
    const fields = { Sku: 'sku', Barcode: 'barcode', Name: 'name', CategoryId: 'category',
        UnitId: 'unit', CostPrice: 'cost', ExportPrice: 'export', MinimumStock: 'minStock' };
    Object.entries(fields).forEach(([field, key]) => document.getElementById('edit' + field).value = data[key] || '');
    document.getElementById('editHasExpiry').checked = data.hasExpiry === 'true';
    openModal('editProductModal');
}
function filterProducts() {
    const keyword = document.getElementById('searchInput').value.trim().toLowerCase();
    const category = document.getElementById('categoryFilter').value;
    const status = document.getElementById('statusFilter').value;
    const rows = document.querySelectorAll('#productTableBody tr');
    let count = 0;
    rows.forEach(row => {
        const show = (row.dataset.sku + ' ' + row.dataset.name).toLowerCase().includes(keyword) &&
            (!category || row.dataset.category === category) && (!status || row.dataset.status === status);
        row.style.display = show ? '' : 'none';
        if (show) count++;
    });
    document.getElementById('productPaginationInfo').textContent = 'Hiển thị ' + count + ' trên ' + rows.length + ' sản phẩm';
}
const productModal = document.getElementById('productTableBody').dataset.openModal;
if (productModal) openModal(productModal);
