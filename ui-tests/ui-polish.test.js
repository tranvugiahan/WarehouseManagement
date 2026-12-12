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

test('inventory movement trigger opens modal and renders movements without page jump', async () => {
    function makeEl(id = '', dataset = {}) {
        const classes = new Set();
        const listeners = {};
        const el = {
            id,
            dataset,
            hidden: false,
            textContent: '',
            href: '',
            className: '',
            children: [],
            classList: {
                add: (...names) => names.forEach(n => classes.add(n)),
                remove: (...names) => names.forEach(n => classes.delete(n)),
                contains: name => classes.has(name)
            },
            addEventListener: (type, fn) => { listeners[type] = fn; },
            dispatch: (type, event = {}) => listeners[type]?.(event),
            append: (...nodes) => el.children.push(...nodes),
            replaceChildren: (...nodes) => { el.children = [...nodes]; }
        };
        return el;
    }

    const elements = {
        stockMovementModal: makeEl('stockMovementModal', {
            movementsUrl: '/Inventory/Movements',
            exportMovementsUrl: '/Inventory/ExportMovements',
            filter: 'all'
        }),
        stockMovementSku: makeEl('stockMovementSku'),
        stockMovementProductName: makeEl('stockMovementProductName'),
        stockMovementMeta: makeEl('stockMovementMeta'),
        stockMovementCurrentQty: makeEl('stockMovementCurrentQty'),
        stockMovementUnit: makeEl('stockMovementUnit'),
        stockMovementMinQty: makeEl('stockMovementMinQty'),
        stockMovementStatusBadge: makeEl('stockMovementStatusBadge'),
        stockMovementLoading: makeEl('stockMovementLoading'),
        stockMovementError: makeEl('stockMovementError'),
        stockMovementErrorText: makeEl('stockMovementErrorText'),
        stockMovementRetryBtn: makeEl('stockMovementRetryBtn'),
        stockMovementEmpty: makeEl('stockMovementEmpty'),
        stockMovementEmptyText: makeEl('stockMovementEmptyText'),
        stockMovementTableWrap: makeEl('stockMovementTableWrap'),
        stockMovementTableBody: makeEl('stockMovementTableBody'),
        stockMovementExportActions: makeEl('stockMovementExportActions'),
        stockMovementExportXlsx: makeEl('stockMovementExportXlsx'),
        stockMovementExportPdf: makeEl('stockMovementExportPdf'),
        stockMovementCloseTop: makeEl('stockMovementCloseTop'),
        stockMovementCloseBottom: makeEl('stockMovementCloseBottom')
    };

    const docListeners = {};
    const document = {
        getElementById: id => elements[id] ?? null,
        createElement: tag => makeEl(tag),
        addEventListener: (type, fn) => { docListeners[type] = fn; }
    };

    const fetchCalls = [];
    const fetch = async url => {
        fetchCalls.push(url);
        return {
            ok: true,
            status: 200,
            json: async () => ({
                product: {
                    id: 7, sku: 'DRK-007', name: 'Nước khoáng 500ml',
                    unitName: 'Chai', quantity: 4, minimumStock: 10,
                    statusKey: 'below-minimum', statusLabel: 'Dưới ngưỡng'
                },
                movements: [
                    {
                        id: 1, timestamp: '12/12/2026 10:00:00',
                        type: 'IMPORT', typeLabel: 'Nhập kho',
                        referenceType: 'IMPORT_ORDER', referenceLabel: 'Phiếu nhập', referenceId: 42,
                        quantity: 4, quantityBefore: 0, quantityAfter: 4, createdByName: 'Quản trị'
                    }
                ]
            })
        };
    };

    const windowObj = {
        location: { origin: 'https://localhost:8443', pathname: '/Inventory/Index', search: '', hash: '' },
        history: { replaceState: () => {} }
    };

    const context = vm.createContext({ document, window: windowObj, fetch, URL, AbortController });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/inventory-movements.js'), context);

    let prevented = false;
    const trigger = {
        dataset: {
            productId: '7', productSku: 'DRK-007', productName: 'Nước khoáng 500ml',
            productQty: '4', productMin: '10', productUnit: 'Chai',
            productStatusKey: 'below-minimum', productStatusLabel: 'Dưới ngưỡng'
        }
    };

    docListeners.click({
        button: 0,
        defaultPrevented: false,
        preventDefault: () => { prevented = true; },
        target: { closest: selector => selector === '[data-movement-trigger="true"]' ? trigger : null }
    });

    assert.equal(prevented, true);
    assert.equal(elements.stockMovementModal.classList.contains('show'), true);
    await new Promise(resolve => setImmediate(resolve));

    assert.deepEqual(fetchCalls, ['/Inventory/Movements?productId=7']);
    assert.equal(elements.stockMovementSku.textContent, 'DRK-007');
    assert.equal(elements.stockMovementProductName.textContent, 'Nước khoáng 500ml');
    assert.equal(elements.stockMovementTableWrap.hidden, false);
    assert.equal(elements.stockMovementTableBody.children.length, 1);
    assert.equal(elements.stockMovementExportXlsx.href, '/Inventory/ExportMovements?format=xlsx&productId=7&filter=all');
    assert.equal(elements.stockMovementExportPdf.href, '/Inventory/ExportMovements?format=pdf&productId=7&filter=all');

    elements.stockMovementCloseBottom.dispatch('click');
    assert.equal(elements.stockMovementModal.classList.contains('show'), false);
});

test('row-actions dropdown opens with fixed positioning, flips above near bottom, and closes on Escape', () => {
    const docListeners = {};
    const winListeners = {};
    const classes = new Set();
    let triggerFocused = false;

    const menuItem = {
        role: 'menuitem',
        focused: false,
        focus: () => { menuItem.focused = true; },
        closest: sel => sel === '.row-action-menu [role="menuitem"]' ? menuItem : null
    };
    const menu = {
        hidden: true,
        offsetWidth: 200,
        offsetHeight: 150,
        style: {},
        querySelectorAll: () => [menuItem],
        contains: node => node === menu || node === menuItem
    };
    const trigger = {
        attrs: { 'aria-expanded': 'false' },
        setAttribute: (k, v) => { trigger.attrs[k] = v; },
        getBoundingClientRect: () => ({ right: 1200, bottom: 700, top: 670 }),
        focus: () => { triggerFocused = true; },
        closest: sel => sel === '.row-action-more' ? trigger : (sel === '[data-row-action-dropdown]' ? dropdown : null)
    };
    const dropdown = {
        classList: {
            add: c => classes.add(c),
            remove: c => classes.delete(c),
            contains: c => classes.has(c)
        },
        querySelector: sel => sel === '.row-action-more' ? trigger : (sel === '.row-action-menu' ? menu : null),
        contains: node => node === dropdown || node === trigger || node === menu || node === menuItem
    };

    const document = {
        activeElement: null,
        addEventListener: (type, fn) => { docListeners[type] = fn; }
    };
    const windowObj = {
        innerWidth: 1280,
        innerHeight: 720,
        addEventListener: (type, fn) => { winListeners[type] = fn; }
    };

    const context = vm.createContext({ document, window: windowObj });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/row-actions.js'), context);

    // Click trigger near bottom edge -> menu opens and flips above trigger (top = 670 - 150 - 6 = 514)
    docListeners.click({ target: trigger, preventDefault: () => {} });
    assert.equal(menu.hidden, false);
    assert.equal(trigger.attrs['aria-expanded'], 'true');
    assert.equal(classes.has('is-open'), true);
    assert.equal(menu.style.left, '1000px');
    assert.equal(menu.style.top, '514px');

    // Escape closes menu and restores focus to trigger
    docListeners.keydown({ key: 'Escape', preventDefault: () => {} });
    assert.equal(menu.hidden, true);
    assert.equal(trigger.attrs['aria-expanded'], 'false');
    assert.equal(triggerFocused, true);
});

test('inventory tabs switch on click and auto-open from notification/dashboard hashes', () => {
    function makeTabEl(tabName, isActive = false) {
        const classes = new Set(isActive ? ['active'] : []);
        const attrs = { 'aria-selected': isActive ? 'true' : 'false' };
        return {
            dataset: { inventoryTab: tabName, inventoryPanel: tabName },
            classList: {
                toggle: (name, force) => force ? classes.add(name) : classes.delete(name),
                contains: name => classes.has(name)
            },
            setAttribute: (k, v) => { attrs[k] = v; },
            getAttribute: k => attrs[k],
            closest: sel => sel === '[data-inventory-tab]' ? tabElMap[tabName] : null
        };
    }

    const tabNames = ['inventory', 'low-stock-alerts', 'expiry-alerts', 'category-inventory-summary'];
    const tabElMap = Object.fromEntries(tabNames.map((n, i) => [n, makeTabEl(n, i === 0)]));
    const panelMap = Object.fromEntries(tabNames.map((n, i) => [n, makeTabEl(n, i === 0)]));
    const tabListeners = {};
    const winListeners = {};
    const historyCalls = [];

    const tabList = {
        querySelectorAll: () => Object.values(tabElMap),
        addEventListener: (type, fn) => { tabListeners[type] = fn; }
    };
    const modal = { dataset: {}, classList: { add: () => {}, remove: () => {} }, addEventListener: () => {} };
    const document = {
        getElementById: id => id === 'stockMovementModal' ? modal : null,
        querySelector: sel => sel === '[data-inventory-tabs]' ? tabList : null,
        querySelectorAll: sel => sel === '[data-inventory-panel]' ? Object.values(panelMap) : [],
        addEventListener: () => {}
    };
    const windowObj = {
        location: { origin: 'https://localhost:8443', pathname: '/Inventory/Index', search: '', hash: '#low-stock-alerts' },
        history: { replaceState: (_, __, url) => historyCalls.push(url) },
        addEventListener: (type, fn) => { winListeners[type] = fn; }
    };

    const context = vm.createContext({ document, window: windowObj, URL, AbortController });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/inventory-movements.js'), context);

    // Initial hash #low-stock-alerts auto-activates low-stock-alerts tab
    assert.equal(tabElMap['low-stock-alerts'].classList.contains('active'), true);
    assert.equal(panelMap['low-stock-alerts'].classList.contains('active'), true);
    assert.equal(panelMap['inventory'].classList.contains('active'), false);

    // Simulated hashchange (e.g. clicking notification bell to #expiry-alerts) switches tab
    windowObj.location.hash = '#expiry-alerts';
    winListeners.hashchange();
    assert.equal(tabElMap['expiry-alerts'].classList.contains('active'), true);
    assert.equal(panelMap['expiry-alerts'].classList.contains('active'), true);
    assert.equal(panelMap['low-stock-alerts'].classList.contains('active'), false);

    // Clicking tab button updates active state and URL
    tabListeners.click({ target: tabElMap['category-inventory-summary'] });
    assert.equal(panelMap['category-inventory-summary'].classList.contains('active'), true);
    assert.equal(historyCalls.at(-1), '/Inventory/Index#category-inventory-summary');
});
