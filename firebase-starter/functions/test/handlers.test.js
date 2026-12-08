'use strict';
// Server handlers on the Firestore emulator: CAS saves, idempotent promotion grants and claims, nickname rules,
// leaderboard opt-in and the rate-limited score trust model.
const { test, before, beforeEach } = require('node:test');
const assert = require('node:assert/strict');
const { initializeApp, getApps } = require('firebase-admin/app');
const { getFirestore } = require('firebase-admin/firestore');
const { makeHandlers, cleanNickname, ANON } = require('../src/handlers');

if (!process.env.FIRESTORE_EMULATOR_HOST) throw new Error('Run through `npm run test:emulators` (needs the Firestore emulator).');
let db, clock, h;
before(() => { if (!getApps().length) initializeApp({ projectId: 'demo-bootman' }); db = getFirestore(); });
beforeEach(async () => {
  await fetch(`http://${process.env.FIRESTORE_EMULATOR_HOST}/emulator/v1/projects/demo-bootman/databases/(default)/documents`, { method: 'DELETE' });
  clock = new Date('2026-12-08T12:00:00Z');
  h = makeHandlers(db, { now: () => clock });
});
const rejects = (p, code) => assert.rejects(p, e => e.code === code);

test('every operation requires an authenticated uid', async () => {
  await rejects(h.saveGame(null, {}), 'unauthenticated');
  await rejects(h.welcomeSpin(undefined, { spin: 1 }), 'unauthenticated');
});

test('saves use compare-and-swap revisions and replayed operations do not double-write', async () => {
  const base = { slot: 'main', schemaVersion: 1, statePayload: JSON.stringify({ Credits: 375 }) };
  assert.deepEqual(await h.saveGame('u1', { ...base, baseRevision: 0, operationId: 'op-1' }), { ok: true, revision: 1 });
  assert.deepEqual(await h.saveGame('u1', { ...base, baseRevision: 0, operationId: 'op-1' }), { ok: true, duplicate: true, revision: 1 });
  const conflict = await h.saveGame('u1', { ...base, baseRevision: 0, operationId: 'op-2' });
  assert.equal(conflict.conflict, true); assert.equal(conflict.serverRevision, 1);
  assert.deepEqual(await h.saveGame('u1', { ...base, baseRevision: 1, operationId: 'op-2' }), { ok: true, revision: 2 });
  const stored = (await db.doc('players/u1/saves/main').get()).data();
  assert.equal(stored.revision, 2); assert.equal(stored.lastOperationId, 'op-2');
  // another user's save is independent
  assert.deepEqual(await h.saveGame('u2', { ...base, baseRevision: 0, operationId: 'op-1' }), { ok: true, revision: 1 });
});

test('malformed saves are rejected', async () => {
  const ok = { slot: 'main', schemaVersion: 1, baseRevision: 0, operationId: 'x', statePayload: '{}' };
  await rejects(h.saveGame('u1', { ...ok, statePayload: '{not json' }), 'invalid-argument');
  await rejects(h.saveGame('u1', { ...ok, statePayload: 'x'.repeat(300 * 1024) }), 'invalid-argument');
  await rejects(h.saveGame('u1', { ...ok, slot: '../other' }), 'invalid-argument');
  await rejects(h.saveGame('u1', { ...ok, baseRevision: -1 }), 'invalid-argument');
  await rejects(h.saveGame('u1', { ...ok, operationId: '' }), 'invalid-argument');
});

test('welcome promotion: spin 1 gives the holiday set, spin 2 waives the Fast Pass fee, each exactly once', async () => {
  await rejects(h.welcomeSpin('u1', { spin: 2 }), 'failed-precondition');
  await rejects(h.welcomeSpin('u1', { spin: 3 }), 'invalid-argument');
  const s1 = await h.welcomeSpin('u1', { spin: 1 });
  assert.equal(s1.stage, 1); assert.equal(s1.holidayCostume, true); assert.equal(s1.fastPass, null);
  const s1b = await h.welcomeSpin('u1', { spin: 1 });
  assert.equal(s1b.duplicate, true); assert.equal(s1b.stage, 1);
  const s2 = await h.welcomeSpin('u1', { spin: 2 });
  assert.equal(s2.stage, 2); assert.equal(s2.fastPass.credits, 50000);
  const s2b = await h.welcomeSpin('u1', { spin: 2 });
  assert.equal(s2b.duplicate, true); assert.equal(s2b.fastPass.grantId, s2.fastPass.grantId);
  const ents = await db.collection('players/u1/entitlements').get();
  assert.equal(ents.size, 2);
  const fp = (await db.doc('players/u1/entitlements/fast-pass').get()).data();
  assert.equal(fp.paymentRecord, false, 'a promo grant never creates a payment record');
});

test('concurrent duplicate spins still create one grant', async () => {
  await h.welcomeSpin('u1', { spin: 1 });
  const results = await Promise.all([1, 2, 3, 4].map(() => h.welcomeSpin('u1', { spin: 2 })));
  assert.equal(new Set(results.map(r => r.fastPass.grantId)).size, 1);
  assert.equal(results.filter(r => !r.duplicate).length, 1);
});

test('a grant is applied to the save once: retries report alreadyApplied', async () => {
  await rejects(h.claimGrant('u1', { kind: 'fast-pass' }), 'not-found');
  await h.welcomeSpin('u1', { spin: 1 }); await h.welcomeSpin('u1', { spin: 2 });
  const first = await h.claimGrant('u1', { kind: 'fast-pass' });
  assert.equal(first.alreadyApplied, false); assert.equal(first.credits, 50000);
  const again = await h.claimGrant('u1', { kind: 'fast-pass' });
  assert.equal(again.alreadyApplied, true);
  await rejects(h.claimGrant('u2', { kind: 'fast-pass' }), 'not-found');
});

test('nicknames: blank is Anonymous Bootman, max 20 characters, trimmed', async () => {
  assert.equal(cleanNickname('   '), null);
  assert.equal(cleanNickname('  Boot   Boss  '), 'Boot Boss');
  assert.throws(() => cleanNickname('x'.repeat(21)), e => e.code === 'invalid-argument');
  assert.throws(() => cleanNickname('<script>'), e => e.code === 'invalid-argument');
  assert.equal((await h.setNickname('u1', { nickname: '' })).displayName, ANON);
  assert.equal((await h.setNickname('u1', { nickname: 'Clamp King' })).displayName, 'Clamp King');
});

test('leaderboard is opt-in, uses the nickname, and leaving removes the public entry', async () => {
  assert.equal((await db.doc('leaderboards/career-paid/entries/u1').get()).exists, false);
  await h.setNickname('u1', { nickname: 'Clamp King' });
  const j = await h.joinLeaderboard('u1', {});
  assert.equal(j.name, 'Clamp King');
  const e = (await db.doc('leaderboards/career-paid/entries/u1').get()).data();
  assert.equal(e.verification, 'rate-limited-client-report');
  assert.equal(Object.keys(e).includes('statePayload'), false, 'no private data in public entries');
  await h.setNickname('u1', { nickname: '' });
  assert.equal((await db.doc('leaderboards/career-paid/entries/u1').get()).data().name, ANON);
  await h.leaveLeaderboard('u1', {});
  assert.equal((await db.doc('leaderboards/career-paid/entries/u1').get()).exists, false);
});

test('reported collections are rate limited, idempotent per report, and demo progress is never ranked', async () => {
  await h.joinLeaderboard('u1', {});
  let r = await h.reportCollections('u1', { count: 1, reportId: 'r1' });
  assert.equal(r.accepted, 1);
  r = await h.reportCollections('u1', { count: 1, reportId: 'r1' });
  assert.equal(r.duplicate, true);
  clock = new Date(clock.getTime() + 3000);
  r = await h.reportCollections('u1', { count: 5, reportId: 'r2' });
  assert.equal(r.accepted, 0, 'five collections in three seconds is impossible');
  clock = new Date(clock.getTime() + 40000);
  r = await h.reportCollections('u1', { count: 5, reportId: 'r3' });
  assert.equal(r.accepted, 5);
  r = await h.reportCollections('u1', { count: 3, reportId: 'r4', demo: true });
  assert.equal(r.accepted, 0);
  assert.equal((await db.doc('leaderboards/career-paid/entries/u1').get()).data().score, 6);
});

test('loadGame returns only the caller\'s own latest save', async () => {
  assert.deepEqual(await h.loadGame('u1', {}), { ok: true, exists: false, revision: 0 });
  await h.saveGame('u1', { slot: 'main', schemaVersion: 1, baseRevision: 0, operationId: 'op-1', statePayload: '{"Credits":375}' });
  const got = await h.loadGame('u1', { slot: 'main' });
  assert.equal(got.exists, true); assert.equal(got.revision, 1); assert.equal(got.statePayload, '{"Credits":375}');
  assert.equal((await h.loadGame('u2', {})).exists, false);
  await rejects(h.loadGame('u1', { slot: '../x' }), 'invalid-argument');
  await rejects(h.loadGame(null, {}), 'unauthenticated');
});

test('topLeaderboard lists opted-in players by score and marks the caller', async () => {
  for (const [uid, n] of [['a', 3], ['b', 1]]) {
    await h.setNickname(uid, { nickname: uid.toUpperCase() });
    await h.joinLeaderboard(uid, {});
    await h.reportCollections(uid, { count: n, reportId: `r-${uid}` });
  }
  const top = await h.topLeaderboard('b', { limit: 5 });
  assert.equal(top.verification, 'rate-limited-client-report');
  assert.deepEqual(top.entries, [{ name: 'A', score: 3, you: false }, { name: 'B', score: 1, you: true }]);
});
