const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

function makeEl(id = '', dataset = {}) {
    const classes = new Set();
    const listeners = {};
    const attrs = {};
    const el = {
        id,
        dataset,
        hidden: false,
        disabled: false,
        value: '',
        textContent: '',
        innerHTML: '',
        className: '',
        style: {},
        children: [],
        focused: false,
        classList: {
            add: (...names) => names.forEach(n => classes.add(n)),
            remove: (...names) => names.forEach(n => classes.delete(n)),
            toggle: (name, force) => force ? classes.add(name) : classes.delete(name),
            contains: name => classes.has(name)
        },
        setAttribute: (k, v) => { attrs[k] = v; },
        getAttribute: k => attrs[k] ?? null,
        addEventListener: (type, fn) => { listeners[type] = fn; },
        dispatch: (type, event = {}) => listeners[type]?.(event),
        append: (...nodes) => el.children.push(...nodes),
        replaceChildren: (...nodes) => { el.children = [...nodes]; },
        focus: () => { el.focused = true; },
        querySelector: () => null,
        querySelectorAll: () => []
    };
    return el;
}

test('StockTake "+ Tạo phiếu kiểm kê" opens modal with GET preview only and never POSTs on open/cancel', async () => {
    const elements = {
        createStockTakeModal: makeEl('createStockTakeModal', { previewUrl: '/StockTake/PreviewProducts' }),
        createStockTakeCategory: makeEl('createStockTakeCategory'),
        createStockTakeCloseTop: makeEl('createStockTakeCloseTop'),
        createStockTakeCancelBtn: makeEl('createStockTakeCancelBtn'),
        confirmCreateStockTakeBtn: makeEl('confirmCreateStockTakeBtn'),
        createStockTakePreviewLoading: makeEl('createStockTakePreviewLoading'),
        createStockTakePreviewError: makeEl('createStockTakePreviewError'),
        createStockTakePreviewErrorText: makeEl('createStockTakePreviewErrorText'),
        createStockTakePreviewRetryBtn: makeEl('createStockTakePreviewRetryBtn'),
        createStockTakePreviewEmpty: makeEl('createStockTakePreviewEmpty'),
        createStockTakePreviewSummary: makeEl('createStockTakePreviewSummary'),
        createStockTakeProductCount: makeEl('createStockTakeProductCount'),
        createStockTakeSampleList: makeEl('createStockTakeSampleList')
    };

    const docListeners = {};
    const document = {
        getElementById: id => elements[id] ?? null,
        createElement: tag => makeEl(tag),
        addEventListener: (type, fn) => { docListeners[type] = fn; }
    };

    const fetchCalls = [];
    const fetch = async (url, init = {}) => {
        fetchCalls.push({ url, method: init.method || 'GET' });
        if (url.includes('categoryId=9')) {
            return { ok: true, status: 200, json: async () => ({ totalItems: 0, products: [] }) };
        }
        return {
            ok: true,
            status: 200,
            json: async () => ({
                totalItems: 2,
                products: [
                    { productId: 1, sku: 'DRK-001', productName: 'Nước suối 500ml', systemQuantity: 20 },
                    { productId: 2, sku: 'DRY-001', productName: 'Mì gói hộp', systemQuantity: 15 }
                ]
            })
        };
    };

    const windowObj = {
        location: { origin: 'https://localhost:8443', pathname: '/StockTake/Index', search: '' },
        history: { replaceState: () => {} }
    };

    const context = vm.createContext({ document, window: windowObj, fetch, URL, AbortController });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/stock-take.js'), context);

    // Click "+ Tạo phiếu kiểm kê"
    let prevented = false;
    const createBtn = { dataset: { openCreateStocktake: 'true' } };
    docListeners.click({
        button: 0,
        defaultPrevented: false,
        preventDefault: () => { prevented = true; },
        target: { closest: sel => sel === '[data-open-create-stocktake="true"]' ? createBtn : null }
    });

    assert.equal(prevented, true);
    assert.equal(elements.createStockTakeModal.classList.contains('show'), true);
    await new Promise(resolve => setImmediate(resolve));

    assert.deepEqual(fetchCalls, [{ url: '/StockTake/PreviewProducts', method: 'GET' }]);
    assert.equal(elements.createStockTakeProductCount.textContent, '2');
    assert.equal(elements.confirmCreateStockTakeBtn.disabled, false);
    assert.equal(elements.createStockTakePreviewSummary.hidden, false);

    // Switch category to one with 0 products -> disables submit button, still read-only GET
    elements.createStockTakeCategory.value = '9';
    elements.createStockTakeCategory.dispatch('change');
    await new Promise(resolve => setImmediate(resolve));

    assert.equal(fetchCalls.length, 2);
    assert.equal(fetchCalls[1].url, '/StockTake/PreviewProducts?categoryId=9');
    assert.equal(fetchCalls[1].method, 'GET');
    assert.equal(elements.createStockTakePreviewEmpty.hidden, false);
    assert.equal(elements.confirmCreateStockTakeBtn.disabled, true);

    // Cancel closes modal without any POST
    elements.createStockTakeCancelBtn.dispatch('click');
    assert.equal(elements.createStockTakeModal.classList.contains('show'), false);
    assert.equal(fetchCalls.every(c => c.method === 'GET'), true);
});

test('StockTake row trigger opens Detail Modal via fetch without page jump, honors approve/reject intent, and cleans direct URL on close', async () => {
    const approveDrawer = makeEl('approveStockTakeDrawer');
    approveDrawer.hidden = true;
    const rejectDrawer = makeEl('rejectStockTakeDrawer');
    rejectDrawer.hidden = true;
    const rejectReason = makeEl('rejectStockTakeReason');
    const detailSection = makeEl('stockTakeDetailSection', {
        selectedId: '10',
        selectedCode: 'ST-20261212080001',
        selectedStatus: 'PENDING',
        selectedStatusLabel: 'Chờ duyệt',
        selectedStatusClass: 'status-pending'
    });

    const host = makeEl('stockTakeDetailContentHost');
    host.querySelector = sel => ({
        '#stockTakeDetailSection': detailSection,
        '#approveStockTakeDrawer': approveDrawer,
        '#rejectStockTakeDrawer': rejectDrawer,
        '#rejectStockTakeReason': rejectReason
    })[sel] ?? null;

    const elements = {
        stockTakeDetailModal: makeEl('stockTakeDetailModal', {
            detailUrl: '/StockTake/Detail',
            indexUrl: '/StockTake/Index',
            autoOpenId: ''
        }),
        stockTakeDetailCode: makeEl('stockTakeDetailCode'),
        stockTakeDetailStatusBadge: makeEl('stockTakeDetailStatusBadge'),
        stockTakeDetailCloseTop: makeEl('stockTakeDetailCloseTop'),
        stockTakeDetailLoading: makeEl('stockTakeDetailLoading'),
        stockTakeDetailError: makeEl('stockTakeDetailError'),
        stockTakeDetailErrorText: makeEl('stockTakeDetailErrorText'),
        stockTakeDetailRetryBtn: makeEl('stockTakeDetailRetryBtn'),
        stockTakeDetailContentHost: host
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
        return { ok: true, status: 200, text: async () => '<div id="stockTakeDetailSection"></div>' };
    };

    const historyCalls = [];
    const windowObj = {
        location: { origin: 'https://localhost:8443', pathname: '/StockTake/Index/10', search: '?Status=PENDING' },
        history: { replaceState: (_, __, url) => historyCalls.push(url) }
    };

    const context = vm.createContext({ document, window: windowObj, fetch, URL, AbortController });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/stock-take.js'), context);

    let prevented = false;
    const trigger = {
        dataset: {
            stocktakeId: '10',
            stocktakeCode: 'ST-20261212080001',
            stocktakeStatus: 'PENDING',
            stocktakeStatusLabel: 'Chờ duyệt',
            stocktakeIntent: 'reject'
        },
        closest: () => null
    };

    docListeners.click({
        button: 0,
        defaultPrevented: false,
        preventDefault: () => { prevented = true; },
        target: { closest: sel => sel === '[data-stocktake-open="true"]' ? trigger : null }
    });

    assert.equal(prevented, true);
    assert.equal(elements.stockTakeDetailModal.classList.contains('show'), true);
    await new Promise(resolve => setImmediate(resolve));

    assert.deepEqual(fetchCalls, ['/StockTake/Detail/10']);
    assert.equal(elements.stockTakeDetailCode.textContent, 'ST-20261212080001');
    assert.equal(elements.stockTakeDetailStatusBadge.textContent, 'Chờ duyệt');
    assert.equal(host.hidden, false);
    assert.equal(rejectDrawer.hidden, false);
    assert.equal(approveDrawer.hidden, true);
    assert.equal(rejectReason.focused, true);

    // Closing modal removes .show and strips /10 from URL while keeping query string
    elements.stockTakeDetailCloseTop.dispatch('click');
    assert.equal(elements.stockTakeDetailModal.classList.contains('show'), false);
    assert.deepEqual(historyCalls, ['/StockTake/Index?Status=PENDING']);
});

test('StockTake direct URL /StockTake/Index/{id} auto-opens Detail Modal on load', () => {
    const host = makeEl('stockTakeDetailContentHost');
    const detailModal = makeEl('stockTakeDetailModal', {
        detailUrl: '/StockTake/Detail',
        indexUrl: '/StockTake/Index',
        autoOpenId: '10'
    });
    const elements = {
        stockTakeDetailModal: detailModal,
        stockTakeDetailLoading: makeEl('stockTakeDetailLoading'),
        stockTakeDetailError: makeEl('stockTakeDetailError'),
        stockTakeDetailContentHost: host
    };
    const document = {
        getElementById: id => elements[id] ?? null,
        addEventListener: () => {}
    };
    const windowObj = {
        location: { origin: 'https://localhost:8443', pathname: '/StockTake/Index/10', search: '' },
        history: { replaceState: () => {} }
    };

    const context = vm.createContext({ document, window: windowObj, URL, AbortController });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/stock-take.js'), context);

    assert.equal(detailModal.classList.contains('show'), true);
    assert.equal(host.hidden, false);
});

test('StockTake views follow compact table, modal-accessibility, and pinned footer contracts', () => {
    const indexHtml = read('WarehouseManagement/Views/StockTake/Index.cshtml');
    const createModalHtml = read('WarehouseManagement/Views/StockTake/Partials/_CreateStockTakeModal.cshtml');
    const detailModalHtml = read('WarehouseManagement/Views/StockTake/Partials/_StockTakeDetailModal.cshtml');
    const detailContentHtml = read('WarehouseManagement/Views/StockTake/Partials/_StockTakeDetailContent.cshtml');

    assert.doesNotMatch(indexHtml, /Lập phiếu kiểm kê mới/);
    assert.match(indexHtml, /data-open-create-stocktake="true"/);
    assert.match(indexHtml, /data-stocktake-status-tabs/);
    assert.match(indexHtml, /<table class="data-table is-compact" id="stockTakeHistoryTable">/);
    assert.match(indexHtml, /class="font-mono col-nowrap"/);
    assert.match(indexHtml, /class="col-actions"/);
    assert.match(indexHtml, /class="row-actions"/);

    // Modal accessibility contract: .modal-overlay + .modal-header h3 + .modal-close
    for (const modalHtml of [createModalHtml, detailModalHtml]) {
        assert.match(modalHtml, /class="modal-overlay"/);
        assert.match(modalHtml, /<div class="modal-header[\s\S]*?<h3\b/);
        assert.match(modalHtml, /class="modal-close"/);
    }

    // Detail content has pinned footer with Save / Submit / Approve / Reject / Reopen
    assert.match(detailContentHtml, /class="modal-footer st-detail-footer"/);
    assert.match(detailContentHtml, /id="saveStockTakeBtn"/);
    assert.match(detailContentHtml, /id="submitStockTakeBtn"/);
    assert.match(detailContentHtml, /id="openApproveStockTakeBtn"/);
    assert.match(detailContentHtml, /id="openRejectStockTakeBtn"/);
    assert.match(detailContentHtml, /id="reopenStockTakeBtn"/);
});
