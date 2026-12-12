const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

test('product search matches name, SKU and barcode when another barcode is missing', () => {
    const rows = [
        { dataset: { name: 'Bút bi', sku: 'PEN-01', barcode: '8931234567890', category: '', status: 'active' }, style: {} },
        { dataset: { name: 'Vở kẻ ngang', sku: 'BOOK-02', barcode: '', category: '', status: 'active' }, style: {} },
        { dataset: { name: 'Thước kẻ', sku: 'RULER-03', category: '', status: 'active' }, style: {} }
    ];
    const search = { value: '' };
    const controls = { searchInput: search, productPageSize: { value: '10' }, productTableBody: { dataset: {} } };
    const document = {
        getElementById: id => controls[id] ?? null,
        querySelectorAll: () => rows,
        createElement: () => ({})
    };
    const context = vm.createContext({ document });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/product-management.js'), context);

    for (const [keyword, expected] of [
        ['8931234567890', [0]], ['Bút', [0]], ['BOOK-02', [1]],
        ['Vở', [1]], ['RULER-03', [2]], ['Thước', [2]]
    ]) {
        search.value = keyword;
        context.onProductFilterChange();
        assert.deepEqual(rows.flatMap((row, index) => row.style.display === '' ? [index] : []), expected);
    }
});

test('today uses GMT+7 across UTC day boundaries', () => {
    const source = read('WarehouseManagement/wwwroot/js/order-management.js');
    const start = source.indexOf('function getTodayDateString()');
    const end = source.indexOf('function formatCurrencyVnd', start);
    assert.ok(start >= 0 && end > start);
    for (const [instant, expected] of [
        ['2026-12-11T16:59:59Z', '2026-12-11'],
        ['2026-12-11T17:00:00Z', '2026-12-12'],
        ['2026-12-31T17:00:00Z', '2027-01-01']
    ]) {
        const FixedDate = class extends Date { constructor() { super(instant); } };
        const context = vm.createContext({ Date: FixedDate, Intl });
        vm.runInContext(source.slice(start, end), context);
        assert.equal(context.getTodayDateString(), expected);
    }
});

test('stock movement display covers all database types and adjustment alias', () => {
    const source = read('WarehouseManagement/Services/InventoryService.cs');
    const mapping = source.slice(source.indexOf('public static string MovementTypeDisplayName'), source.indexOf('public static string ReferenceTypeDisplayName'));
    for (const type of ['IMPORT', 'EXPORT_DELIVERY', 'EXPORT_DAMAGE', 'EXPORT_EXPIRED', 'REVERSAL', 'STOCKTAKE_ADJUST', 'ADJUSTMENT']) {
        assert.match(mapping, new RegExp(`"${type}"`));
    }
});

test('tablet layout and tall modals have scroll and wrapping rules', () => {
    const css = read('WarehouseManagement/wwwroot/css/site.css');
    const tablet = css.slice(css.indexOf('@media (max-width: 1024px)'));
    assert.match(tablet, /\.app-sidebar\s*\{[^}]*width:\s*100%/);
    assert.match(tablet, /\.filters\s*\{[^}]*flex-wrap:\s*wrap/);
    assert.match(css, /\.modal-container\s*\{[^}]*max-height:[^;]+;[^}]*overflow-y:\s*auto/);
});
