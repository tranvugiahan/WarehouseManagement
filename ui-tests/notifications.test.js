const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '../WarehouseManagement/wwwroot/js/notifications.js'), 'utf8');

function mount(initial) {
    function element() {
        const classes = new Set();
        return {
            dataset: {}, listeners: {}, children: [], classes,
            classList: {
                toggle: (name, enabled) => enabled ? classes.add(name) : classes.delete(name),
                remove: name => classes.delete(name)
            },
            addEventListener(type, fn) { this.listeners[type] = fn; },
            setAttribute(name, value) { this[name] = value; },
            contains(target) { return this.children.includes(target); },
            append(...children) { this.children.push(...children); },
            replaceChildren(...children) { this.children = children; },
            focus() { this.focused = true; }
        };
    }

    const menu = element();
    menu.dataset = { summary: '/Notification/Summary', stream: '/Notification/Stream', user: '1', base: '/wms' };
    const controls = {};
    menu.querySelector = selector => controls[selector] ??= element();
    const document = { ...element(), createElement: element, getElementById: () => menu };
    const stream = element();
    stream.close = () => { stream.closed = true; };
    function EventSource() { return stream; }
    const window = { ...element(), EventSource };
    const state = { result: initial, status: 200 };
    vm.runInNewContext(source, {
        window, document, EventSource, AbortController, setTimeout, clearTimeout,
        setInterval: () => 1, clearInterval() {},
        localStorage: { getItem() {}, setItem(key, value) { state.seen = { key, value }; } },
        fetch: async () => ({ ok: state.status === 200, status: state.status, json: async () => state.result })
    });
    return { menu, controls, document, stream, state };
}

const settle = () => new Promise(resolve => setImmediate(resolve));
const empty = { totalCount: 0, criticalCount: 0, signature: '', items: [] };

test('bell renders safe links, marks groups seen and refreshes after an SSE change', async () => {
    const { menu, controls, stream, state } = mount(empty);
    await settle();
    const badge = controls['.notification-badge'];
    const list = controls['.notification-list'];
    assert.equal(badge.hidden, true);
    assert.match(controls['[role="status"]'].textContent, /Không có/);
    state.result = {
        totalCount: 1, criticalCount: 1, signature: 'abc',
        items: [{ key: 'expiry-expired', title: '<b>Hết hạn</b>', count: 7, severity: 'critical',
            url: '/Inventory/Index?filter=expired#expiry-alerts' }]
    };
    await stream.listeners['notifications-changed']();
    assert.equal(badge.hidden, false);
    assert.equal(badge.textContent, 1);
    assert.ok(menu.classes.has('has-critical') && menu.classes.has('is-new'));
    assert.equal(list.children[0].href, '/wms/Inventory/Index?filter=expired#expiry-alerts');
    assert.equal(list.children[0].children[1].children[0].textContent, '<b>Hết hạn</b>');
    menu.open = true;
    menu.listeners.toggle();
    await settle();
    assert.deepEqual(state.seen, { key: 'wms.notifications.seen.1', value: 'abc' });
    assert.ok(!menu.classes.has('is-new'));
    menu.listeners.keydown({ key: 'Escape' });
    assert.ok(!menu.open && controls.summary.focused);
});

test('bell handles request failure and stops when access is revoked', async () => {
    const { menu, controls, state, stream } = mount(empty);
    await settle();
    state.status = 500;
    await controls.button.listeners.click();
    assert.match(controls['[role="status"]'].textContent, /Không thể/);
    state.status = 403;
    await controls.button.listeners.click();
    assert.ok(menu.hidden && stream.closed);
});
