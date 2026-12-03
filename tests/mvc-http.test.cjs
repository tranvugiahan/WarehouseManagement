// Diagnostic client only; the application frontend uses native HTML forms.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const base = process.env.WAREHOUSE_SMOKE_URL || 'http://127.0.0.1:5187';
if (!['127.0.0.1', 'localhost'].includes(new URL(base).hostname)) throw new Error('Localhost only.');

test('Login is served as HTML with a native MVC form', async () => {
    const response = await fetch(base + '/Auth/Login');
    assert.equal(response.status, 200);
    const html = await response.text();
    assert.match(html, /action="\/Auth\/Login"/);
    assert.match(html, /name="UsernameOrEmail"/);
    assert.match(html, /__RequestVerificationToken/);
    assert.doesNotMatch(html, /api-client|login\.js|\/api\//);
});

test('Former API and Swagger routes return 404', async () => {
    for (const path of ['/api/auth/login', '/api/auth/session', '/api/users', '/api/products',
        '/api/categories', '/api/units', '/api/suppliers', '/api/health', '/swagger', '/swagger/v1/swagger.json']) {
        const response = await fetch(base + path, { redirect: 'manual' });
        assert.equal(response.status, 404, path);
    }
});

test('Protected MVC pages redirect anonymous requests to Login', async () => {
    for (const path of ['/User/Index', '/Product/Index', '/Account/Profile']) {
        const response = await fetch(base + path, { redirect: 'manual' });
        assert.equal(response.status, 302, path);
        assert.match(response.headers.get('location'), /\/Auth\/Login/);
    }
});

test('Login and logout POST reject missing antiforgery before database access', async () => {
    for (const path of ['/Auth/Login', '/Auth/Logout']) {
        const response = await fetch(base + path, { method: 'POST', redirect: 'manual',
            body: new URLSearchParams({ UsernameOrEmail: '', Password: '' }) });
        assert.equal(response.status, 400, path);
    }
});
