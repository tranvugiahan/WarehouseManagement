const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const vm = require('node:vm');

const root = path.resolve(__dirname, '..');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');

test('unified draft editor contracts are present and duplicate edit actions are gone', () => {
    const js = read('WarehouseManagement/wwwroot/js/order-management.js');
    const importView = read('WarehouseManagement/Views/ImportOrder/Index.cshtml');
    const exportView = read('WarehouseManagement/Views/ExportOrder/Index.cshtml');
    const damagedView = read('WarehouseManagement/Views/ExportOrder/Damaged.cshtml');
    const detailView = read('WarehouseManagement/Views/Shared/_OrderDetailContent.cshtml');
    assert.match(js, /fetch\('\/' \+ prefix \+ 'Order\/EditData\/'/);
    assert.match(js, /submitUnifiedDraftForm/);
    for (const html of [importView, exportView, damagedView]) {
        assert.doesNotMatch(html, /edit(?:Import|Export|Damaged)Modal/);
        assert.doesNotMatch(html, /Thêm \/ sửa chi tiết/);
    }
    assert.doesNotMatch(detailView, /Thêm \/ sửa chi tiết/);
});

function makeClassList(initial = []) {
    const classes = new Set(initial);
    return {
        add: (...names) => names.filter(Boolean).forEach(n => classes.add(n)),
        remove: (...names) => names.filter(Boolean).forEach(n => classes.delete(n)),
        toggle: (name, force) => {
            if (force === undefined) {
                if (classes.has(name)) { classes.delete(name); return false; }
                classes.add(name); return true;
            }
            if (force) classes.add(name);
            else classes.delete(name);
            return Boolean(force);
        },
        contains: name => classes.has(name),
        toArray: () => Array.from(classes)
    };
}

function makeNode(tag = 'div', id = '', dataset = {}) {
    const listeners = {};
    const attrs = {};
    const classList = makeClassList();
    const node = {
        tagName: tag.toUpperCase(),
        id,
        dataset: { ...dataset },
        hidden: false,
        disabled: false,
        required: false,
        readOnly: false,
        value: '',
        name: '',
        title: '',
        textContent: '',
        innerHTML: '',
        style: {},
        children: [],
        parentNode: null,
        classList,
        get className() { return classList.toArray().join(' '); },
        set className(val) {
            classList.toArray().forEach(c => classList.remove(c));
            String(val || '').split(/\s+/).filter(Boolean).forEach(c => classList.add(c));
        },
        get lastElementChild() { return node.children[node.children.length - 1] ?? null; },
        get options() { return node.children.filter(c => c.tagName === 'OPTION'); },
        get selectedIndex() {
            const opts = node.options;
            const idx = opts.findIndex(o => o.value === node.value);
            return idx >= 0 ? idx : 0;
        },
        setAttribute: (k, v) => { attrs[k] = String(v); },
        getAttribute: k => attrs[k] ?? null,
        removeAttribute: k => {
            if (k === 'name') node.name = '';
            delete attrs[k];
        },
        addEventListener: (type, fn) => { (listeners[type] ||= []).push(fn); },
        dispatch: (type, event = {}) => (listeners[type] || []).forEach(fn => fn(event)),
        appendChild: child => {
            if (child && child.__isFragment) {
                child.children.forEach(c => node.appendChild(c));
                return child;
            }
            if (child) {
                child.parentNode = node;
                node.children.push(child);
            }
            return child;
        },
        append: (...items) => items.forEach(item => node.appendChild(item)),
        replaceChildren: (...items) => {
            node.children = [];
            items.forEach(item => node.appendChild(item));
        },
        remove: () => {
            if (!node.parentNode) return;
            node.parentNode.children = node.parentNode.children.filter(c => c !== node);
            node.parentNode = null;
        },
        reset: () => {
            walk(node, el => {
                if (el.tagName === 'INPUT' && el.type !== 'hidden' && !el.readOnly) el.value = '';
                if (el.tagName === 'SELECT' || el.tagName === 'TEXTAREA') el.value = '';
            });
        },
        closest: sel => {
            let cur = node;
            while (cur) {
                if (matchesSelector(cur, sel)) return cur;
                cur = cur.parentNode;
            }
            return null;
        },
        querySelector: sel => findAll(node, sel)[0] ?? null,
        querySelectorAll: sel => findAll(node, sel)
    };
    return node;
}

function walk(rootNode, fn) {
    for (const child of rootNode.children || []) {
        fn(child);
        walk(child, fn);
    }
}

function matchesSelector(el, sel) {
    if (!el || !sel) return false;
    if (sel.startsWith('#')) return el.id === sel.slice(1);
    if (sel === 'tr') return el.tagName === 'TR';
    if (sel === 'tbody') return el.tagName === 'TBODY';
    if (sel === 'tr.order-detail-row') return el.tagName === 'TR' && el.classList.contains('order-detail-row');
    if (sel.startsWith('.')) return el.classList.contains(sel.slice(1));
    const attrMatch = sel.match(/^\[([a-z0-9-]+)(?:="([^"]*)")?\]$/i);
    if (attrMatch) {
        const attr = attrMatch[1];
        const expected = attrMatch[2];
        const camel = attr.replace(/^data-/, '').replace(/-([a-z])/g, (_, c) => c.toUpperCase());
        const actual = attr.startsWith('data-') ? el.dataset?.[camel] : el.getAttribute?.(attr);
        return expected === undefined ? actual !== undefined && actual !== null : actual === expected;
    }
    return false;
}

function findAll(rootNode, sel) {
    const out = [];
    walk(rootNode, el => {
        if (matchesSelector(el, sel)) out.push(el);
    });
    return out;
}

function cloneNodeTree(source) {
    const copy = makeNode(source.tagName, source.id, source.dataset);
    copy.value = source.value;
    copy.textContent = source.textContent;
    copy.className = source.className;
    copy.disabled = source.disabled;
    copy.__isFragment = source.__isFragment;
    for (const child of source.children) {
        copy.appendChild(cloneNodeTree(child));
    }
    return copy;
}

test('Order Detail Modal opens via fetch without reload, switches tabs, handles 403 error, and delegates Reject action', async () => {
    const linesTab = makeNode('button', '', { orderDetailTab: 'lines' });
    linesTab.classList.add('active');
    const historyTab = makeNode('button', '', { orderDetailTab: 'history' });
    const linesPanel = makeNode('div', '', { orderDetailPanel: 'lines' });
    const historyPanel = makeNode('div', '', { orderDetailPanel: 'history' });
    historyPanel.hidden = true;
    const rejectBtn = makeNode('button', '', { detailAction: 'reject', orderId: '101', orderCode: 'PN-101' });
    const detailSection = makeNode('div', 'orderDetailSection', {
        orderId: '101',
        orderCode: 'PN-101',
        orderStatus: 'PENDING',
        orderStatusLabel: 'Chờ duyệt',
        orderStatusClass: 'status-pending',
        orderTypeLabel: 'Nhập kho'
    });
    detailSection.append(linesTab, historyTab, linesPanel, historyPanel, rejectBtn);

    const hostEl = makeNode('div', 'orderDetailContentHost');
    hostEl.hidden = true;
    Object.defineProperty(hostEl, 'innerHTML', {
        get: () => hostEl._html || '',
        set: val => {
            hostEl._html = val;
            hostEl.replaceChildren(detailSection);
        }
    });

    const modal = makeNode('div', 'orderDetailModal', { detailUrl: '/ImportOrder/Detail' });
    const closeTop = makeNode('button', 'orderDetailCloseTop', { closeOrderDetail: 'true' });
    const retryBtn = makeNode('button', 'orderDetailRetryBtn');
    const rejectModal = makeNode('div', 'orderRejectModal');
    const rejectForm = makeNode('form', 'orderRejectForm');
    const rejectId = makeNode('input', 'orderRejectId');
    const rejectCode = makeNode('span', 'orderRejectCodeLabel');
    const rejectBodyCode = makeNode('strong', 'orderRejectBodyCodeLabel');
    const rejectReason = makeNode('textarea', 'orderRejectReason');
    const rejectServerErr = makeNode('div', 'orderRejectServerError');

    const elements = {
        orderDetailModal: modal,
        orderDetailCode: makeNode('span', 'orderDetailCode'),
        orderDetailTypeBadge: makeNode('span', 'orderDetailTypeBadge'),
        orderDetailStatusBadge: makeNode('span', 'orderDetailStatusBadge'),
        orderDetailCloseTop: closeTop,
        orderDetailLoading: makeNode('div', 'orderDetailLoading'),
        orderDetailError: makeNode('div', 'orderDetailError'),
        orderDetailErrorText: makeNode('span', 'orderDetailErrorText'),
        orderDetailRetryBtn: retryBtn,
        orderDetailContentHost: hostEl,
        orderRejectModal: rejectModal,
        orderRejectForm: rejectForm,
        orderRejectId: rejectId,
        orderRejectCodeLabel: rejectCode,
        orderRejectBodyCodeLabel: rejectBodyCode,
        orderRejectReason: rejectReason,
        orderRejectServerError: rejectServerErr
    };
    modal.append(closeTop, retryBtn);

    const docListeners = {};
    const document = {
        getElementById: id => elements[id] ?? null,
        createElement: tag => makeNode(tag),
        querySelector: () => null,
        querySelectorAll: () => [],
        addEventListener: (type, fn) => { (docListeners[type] ||= []).push(fn); }
    };

    const fetchCalls = [];
    let nextStatus = 200;
    const fetch = async url => {
        fetchCalls.push(url);
        if (nextStatus === 403) {
            return { ok: false, status: 403, json: async () => ({}) };
        }
        return { ok: true, status: 200, text: async () => '<div id="orderDetailSection"></div>' };
    };

    const windowObj = { location: { origin: 'https://localhost:8443' } };
    const context = vm.createContext({
        document,
        window: windowObj,
        fetch,
        URL,
        AbortController,
        Intl,
        openDraftModal: id => elements[id]?.classList.add('show'),
        closeDraftModal: id => elements[id]?.classList.remove('show')
    });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/order-management.js'), context);
    (docListeners.DOMContentLoaded || []).forEach(fn => fn());

    // 1. Click order code button -> opens modal via fetch without page navigation
    let prevented = false;
    const trigger = makeNode('button', '', {
        orderDetailOpen: 'true',
        orderId: '101',
        orderCode: 'PN-101',
        orderStatus: 'PENDING',
        orderStatusLabel: 'Chờ duyệt'
    });
    (docListeners.click || []).forEach(fn => fn({
        button: 0,
        defaultPrevented: false,
        preventDefault: () => { prevented = true; },
        target: trigger
    }));

    assert.equal(prevented, true);
    assert.equal(modal.classList.contains('show'), true);
    await new Promise(resolve => setImmediate(resolve));

    assert.deepEqual(fetchCalls, ['/ImportOrder/Detail/101']);
    assert.equal(elements.orderDetailCode.textContent, 'PN-101');
    assert.equal(elements.orderDetailTypeBadge.textContent, 'Nhập kho');
    assert.equal(elements.orderDetailStatusBadge.textContent, 'Chờ duyệt');
    assert.equal(hostEl.hidden, false);

    // 2. Switch tabs: Chi tiết mặt hàng -> Lịch sử trạng thái
    assert.equal(linesPanel.hidden, false);
    assert.equal(historyPanel.hidden, true);
    historyTab.dispatch('click');
    assert.equal(linesPanel.hidden, true);
    assert.equal(historyPanel.hidden, false);
    assert.equal(historyTab.classList.contains('active'), true);

    // 3. Footer Reject button closes detail modal and opens orderRejectModal with orderId & code
    rejectBtn.dispatch('click');
    assert.equal(modal.classList.contains('show'), false);
    assert.equal(rejectModal.classList.contains('show'), true);
    assert.equal(rejectId.value, '101');
    assert.equal(rejectCode.textContent, 'PN-101');

    // 4. 403 error renders clear permission error and retry re-fetches cleanly
    nextStatus = 403;
    await context.openOrderDetailModal({ id: 202, code: 'PH-202', status: 'PENDING', statusLabel: 'Chờ duyệt' });
    assert.equal(elements.orderDetailError.hidden, false);
    assert.match(elements.orderDetailErrorText.textContent, /không có quyền/);

    nextStatus = 200;
    retryBtn.dispatch('click');
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(fetchCalls.at(-1), '/ImportOrder/Detail/202');
    assert.equal(hostEl.hidden, false);
});

test('1-step Create Import & Export modals default to 1 blank row, compute totals/stock warnings, and enforce Save Draft vs Create & Submit rules', () => {
    // Build Import & Export product option templates
    const importTemplateFrag = makeNode('fragment');
    importTemplateFrag.__isFragment = true;
    const impOptBlank = makeNode('option'); impOptBlank.value = ''; impOptBlank.textContent = '-- Chọn sản phẩm --';
    const impOpt1 = makeNode('option', '', { cost: '25000', hasExpiry: 'true' }); impOpt1.value = '1'; impOpt1.textContent = 'Sữa tươi - Có HSD';
    const impOpt2 = makeNode('option', '', { cost: '10000', hasExpiry: 'false' }); impOpt2.value = '2'; impOpt2.textContent = 'Thùng giấy';
    importTemplateFrag.append(impOptBlank, impOpt1, impOpt2);

    const exportTemplateFrag = makeNode('fragment');
    exportTemplateFrag.__isFragment = true;
    const expOptBlank = makeNode('option'); expOptBlank.value = ''; expOptBlank.textContent = '-- Chọn sản phẩm --';
    const expOpt1 = makeNode('option', '', { name: 'Nước suối', export: '15000', hasStock: 'true', stock: '5' }); expOpt1.value = '10'; expOpt1.textContent = 'Nước suối — Tồn: 5';
    exportTemplateFrag.append(expOptBlank, expOpt1);

    const elements = {
        importProductOptionsTemplate: { content: { cloneNode: () => cloneNodeTree(importTemplateFrag) } },
        exportProductOptionsTemplate: { content: { cloneNode: () => cloneNodeTree(exportTemplateFrag) } },

        // Create Import modal elements
        createImportModal: makeNode('div', 'createImportModal'),
        createImportForm: makeNode('form', 'createImportForm'),
        createImportCode: makeNode('input', 'createImportCode'),
        createImportSupplierId: makeNode('select', 'createImportSupplierId'),
        createImportDate: makeNode('input', 'createImportDate'),
        createImportSubmitAfter: makeNode('input', 'createImportSubmitAfter'),
        createImportServerError: makeNode('div', 'createImportServerError'),
        createImportDetailsBody: makeNode('tbody', 'createImportDetailsBody'),
        createImportTotalLines: makeNode('span', 'createImportTotalLines'),
        createImportTotalQty: makeNode('span', 'createImportTotalQty'),
        createImportTotalAmount: makeNode('span', 'createImportTotalAmount'),
        'err-createImportCode': makeNode('span', 'err-createImportCode'),
        'err-createImportSupplierId': makeNode('span', 'err-createImportSupplierId'),
        'err-createImportDate': makeNode('span', 'err-createImportDate'),
        'err-createImportDetailsRows': makeNode('span', 'err-createImportDetailsRows'),

        // Create Export modal elements
        createExportModal: makeNode('div', 'createExportModal'),
        createExportForm: makeNode('form', 'createExportForm', { canEditPrice: 'false' }),
        createExportCode: makeNode('input', 'createExportCode'),
        createExportDestination: makeNode('input', 'createExportDestination'),
        createExportDate: makeNode('input', 'createExportDate'),
        createExportSubmitAfter: makeNode('input', 'createExportSubmitAfter'),
        createExportServerError: makeNode('div', 'createExportServerError'),
        createExportStockWarning: makeNode('div', 'createExportStockWarning'),
        createExportDetailsBody: makeNode('tbody', 'createExportDetailsBody'),
        createExportTotalLines: makeNode('span', 'createExportTotalLines'),
        createExportTotalQty: makeNode('span', 'createExportTotalQty'),
        createExportTotalAmount: makeNode('span', 'createExportTotalAmount'),
        'err-createExportCode': makeNode('span', 'err-createExportCode'),
        'err-createExportDestination': makeNode('span', 'err-createExportDestination'),
        'err-createExportDate': makeNode('span', 'err-createExportDate'),
        'err-createExportDetailsRows': makeNode('span', 'err-createExportDetailsRows')
    };

    const document = {
        getElementById: id => elements[id] ?? null,
        createElement: tag => makeNode(tag),
        querySelector: () => null,
        querySelectorAll: () => [],
        addEventListener: () => {}
    };

    const context = vm.createContext({
        document,
        window: { location: { origin: 'https://localhost:8443' } },
        Intl,
        openDraftModal: id => elements[id]?.classList.add('show'),
        closeDraftModal: id => elements[id]?.classList.remove('show')
    });
    vm.runInContext(read('WarehouseManagement/wwwroot/js/order-management.js'), context);

    // 1. Open Create Import Modal -> opens with 1 default blank row and today's date
    context.openCreateImportModal();
    assert.equal(elements.createImportModal.classList.contains('show'), true);
    assert.equal(elements.createImportDetailsBody.children.length, 1);
    assert.match(elements.createImportDate.value, /^\d{4}-\d{2}-\d{2}$/);

    // Fill header only (leave 1 default blank row untouched)
    elements.createImportSupplierId.value = '1';

    // Save Draft (SubmitAfterCreate = false) -> valid even with untouched blank row, strips Details names
    context.setCreateOrderSubmitMode('createImportSubmitAfter', false);
    assert.equal(context.validateCreateImportForm(), true);
    const firstImpRow = elements.createImportDetailsBody.children[0];
    assert.equal(firstImpRow.querySelector('.detail-product').name, '');

    // Create & Submit (SubmitAfterCreate = true) with 0 filled rows -> blocked with clear error
    context.setCreateOrderSubmitMode('createImportSubmitAfter', true);
    assert.equal(context.validateCreateImportForm(), false);
    assert.match(elements['err-createImportDetailsRows'].textContent, /ít nhất 1 dòng sản phẩm/);

    // Pick HasExpiry product #1 -> auto-fills price 25000, enables & requires expiry date
    const impSelect = firstImpRow.querySelector('.detail-product');
    impSelect.value = '1';
    impSelect.onchange();
    assert.equal(firstImpRow.querySelector('.detail-price').value, '25000');
    assert.equal(firstImpRow.querySelector('.detail-exp').disabled, false);
    assert.equal(firstImpRow.querySelector('.detail-exp').required, true);
    assert.equal(elements.createImportTotalLines.textContent, '1');
    assert.equal(elements.createImportTotalQty.textContent, '1');

    // Without expiry date -> rejected
    assert.equal(context.validateCreateImportForm(), false);
    assert.match(firstImpRow.querySelector('.detail-exp-error').textContent, /ngày hết hạn/);

    // Set valid NSX & HSD -> passes and assigns Details[0].* field names
    firstImpRow.querySelector('.detail-qty').value = '4';
    firstImpRow.querySelector('.detail-qty').oninput();
    firstImpRow.querySelector('.detail-mfg').value = '2026-06-01';
    firstImpRow.querySelector('.detail-exp').value = '2026-12-01';
    assert.equal(context.validateCreateImportForm(), true);
    assert.equal(firstImpRow.querySelector('.detail-product').name, 'Details[0].ProductId');
    assert.equal(firstImpRow.querySelector('.detail-qty').name, 'Details[0].Quantity');
    assert.equal(firstImpRow.querySelector('.detail-price').name, 'Details[0].UnitPrice');
    assert.equal(firstImpRow.querySelector('.detail-exp').name, 'Details[0].ExpiryDate');
    assert.equal(elements.createImportTotalQty.textContent, '4');

    // 2. Open Create Export Modal (EMPLOYEE canEditPrice=false) -> blank Code allowed, stock warning triggers, price readonly & omitted from POST
    context.openCreateExportModal();
    assert.equal(elements.createExportDetailsBody.children.length, 1);
    elements.createExportCode.value = '';
    elements.createExportDestination.value = 'Chi nhánh Q1';

    const expRow = elements.createExportDetailsBody.children[0];
    const expSelect = expRow.querySelector('.detail-product');
    expSelect.value = '10';
    expSelect.onchange();
    assert.equal(expRow.querySelector('.detail-price').readOnly, true);
    assert.equal(expRow.querySelector('.detail-price').value, '15000');
    assert.equal(expRow.querySelector('.detail-stock-badge').textContent, '5');

    // Quantity 8 > stock 5 triggers live stock warning banner
    expRow.querySelector('.detail-qty').value = '8';
    expRow.querySelector('.detail-qty').oninput();
    assert.equal(elements.createExportStockWarning.classList.contains('show'), true);

    context.setCreateOrderSubmitMode('createExportSubmitAfter', true);
    assert.equal(context.validateCreateExportForm(), true);
    assert.equal(expRow.querySelector('.detail-product').name, 'Details[0].ProductId');
    assert.equal(expRow.querySelector('.detail-qty').name, 'Details[0].Quantity');
    assert.equal(expRow.querySelector('.detail-price').name, '');
});

test('Order views follow detail modal, clickable code, and 1-step create modal contracts', () => {
    const importHtml = read('WarehouseManagement/Views/ImportOrder/Index.cshtml');
    const exportHtml = read('WarehouseManagement/Views/ExportOrder/Index.cshtml');
    const damagedHtml = read('WarehouseManagement/Views/ExportOrder/Damaged.cshtml');
    const detailModalHtml = read('WarehouseManagement/Views/Shared/_OrderDetailModal.cshtml');
    const detailContentHtml = read('WarehouseManagement/Views/Shared/_OrderDetailContent.cshtml');

    for (const viewHtml of [importHtml, exportHtml, damagedHtml]) {
        assert.match(viewHtml, /class="order-code-btn"[\s\S]*?data-order-detail-open="true"/);
        assert.match(viewHtml, /Xem chi tiết phiếu/);
        assert.match(viewHtml, /_OrderDetailModal\.cshtml/);
        assert.match(viewHtml, /name="SubmitAfterCreate"/);
        assert.match(viewHtml, /Lưu Nháp/);
        assert.match(viewHtml, /Tạo &amp; Gửi duyệt/);
    }

    assert.match(detailModalHtml, /id="orderDetailModal"/);
    assert.match(detailModalHtml, /class="modal-overlay"/);
    assert.match(detailModalHtml, /class="modal-header[\s\S]*?<h3\b/);
    assert.match(detailModalHtml, /class="modal-close"/);

    assert.match(detailContentHtml, /data-order-detail-tab="lines"/);
    assert.match(detailContentHtml, /data-order-detail-tab="history"/);
    assert.match(detailContentHtml, /Duyệt phiếu/);
    assert.match(detailContentHtml, /Từ chối phiếu/);
    assert.match(detailContentHtml, /Mở lại về Nháp/);
    assert.match(detailContentHtml, /Hủy phiếu/);
    assert.match(detailContentHtml, /Sao chép thành Nháp/);
});
