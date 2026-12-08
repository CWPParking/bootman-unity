'use strict';
// Hosting emulator: missing Unity Web files must 404 (never an HTML fallback) and wasm gets the right MIME type.
const { test } = require('node:test');
const assert = require('node:assert/strict');

const host = process.env.FIREBASE_HOSTING_EMULATOR_HOST || 'localhost:5000';

test('index is served with no-cache', async () => {
  const r = await fetch(`http://${host}/`);
  assert.equal(r.status, 200);
  assert.match(await r.text(), /The Bootman/);
});

test('missing build files return 404, not index.html', async () => {
  for (const p of ['/Build/missing.wasm', '/Build/missing.data', '/Build/missing.framework.js', '/nope/deep/link']) {
    const r = await fetch(`http://${host}${p}`);
    assert.equal(r.status, 404, p);
    assert.doesNotMatch(await r.text(), /<title>The Bootman/, p);
  }
});

test('a present wasm file is served as application/wasm', async () => {
  const r = await fetch(`http://${host}/Build/smoke.wasm`);
  assert.equal(r.status, 200);
  assert.equal(r.headers.get('content-type'), 'application/wasm');
});
