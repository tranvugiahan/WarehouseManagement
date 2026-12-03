const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const { runInNewContext } = require('node:vm');

const script = readFileSync(join(__dirname, '../WarehouseManagement/wwwroot/js/site.js'), 'utf8');
const paths = ['/Home/Index', '/User/Index', '/Product/Index', '/ExportOrder/Index', '/ExportOrder/Damaged'];

function activeLinks(pathname) {
    const links = paths.map(href => {
        const classes = new Set(['active']);
        return { href, classes, classList: { add: name => classes.add(name), remove: name => classes.delete(name) } };
    });
    runInNewContext(script, {
        URL,
        window: { location: { pathname, origin: 'http://localhost' } },
        document: {
            querySelectorAll: selector => selector === '.sidebar-menu a' ? links : [],
            getElementById: () => null
        }
    });
    return links.filter(link => link.classes.has('active')).map(link => link.href);
}

test('MVC short URLs and explicit Index URLs select the same sidebar item', () => {
    for (const controller of ['User', 'Product']) {
        for (const path of [`/${controller}`, `/${controller}/Index`, `/${controller}/`, `/${controller.toLowerCase()}/index/`]) {
            assert.deepEqual(activeLinks(path), [`/${controller}/Index`], path);
        }
    }
});

test('Dashboard aliases select Home', () => {
    for (const path of ['/', '/Home', '/Home/Index', '/home/']) {
        assert.deepEqual(activeLinks(path), ['/Home/Index'], path);
    }
});

test('Export and damaged export remain separate sidebar items', () => {
    assert.deepEqual(activeLinks('/ExportOrder'), ['/ExportOrder/Index']);
    assert.deepEqual(activeLinks('/ExportOrder/Damaged'), ['/ExportOrder/Damaged']);
    assert.deepEqual(activeLinks('/Account/Profile'), []);
});
