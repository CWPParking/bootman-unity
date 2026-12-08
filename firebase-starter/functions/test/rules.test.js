'use strict';
// Firestore/Storage security rules: owner-only private data, public read-only ranks/config, no client writes.
const { test, before, after, beforeEach } = require('node:test');
const fs = require('node:fs');
const path = require('node:path');
const { initializeTestEnvironment, assertFails, assertSucceeds } = require('@firebase/rules-unit-testing');
const { doc, getDoc, setDoc, deleteDoc, updateDoc } = require('firebase/firestore');

let env;
before(async () => {
  env = await initializeTestEnvironment({
    projectId: 'demo-bootman',
    firestore: { rules: fs.readFileSync(path.join(__dirname, '../../firestore.rules'), 'utf8') },
  });
});
after(async () => { await env?.cleanup(); });
beforeEach(async () => {
  await env.clearFirestore();
  await env.withSecurityRulesDisabled(async ctx => {
    const db = ctx.firestore();
    await setDoc(doc(db, 'players/alice'), { nickname: 'Ali' });
    await setDoc(doc(db, 'players/alice/saves/main'), { revision: 3, statePayload: '{}' });
    await setDoc(doc(db, 'players/alice/entitlements/fast-pass'), { kind: 'fastPass', grantId: 'g1', credits: 50000 });
    await setDoc(doc(db, 'leaderboards/career-paid/entries/alice'), { name: 'Ali', score: 4 });
    await setDoc(doc(db, 'gameConfig/public'), { minClient: 1 });
  });
});

const alice = () => env.authenticatedContext('alice').firestore();
const bob = () => env.authenticatedContext('bob').firestore();
const anon = () => env.unauthenticatedContext().firestore();

test('a player can read their own profile, save and entitlements', async () => {
  await assertSucceeds(getDoc(doc(alice(), 'players/alice')));
  await assertSucceeds(getDoc(doc(alice(), 'players/alice/saves/main')));
  await assertSucceeds(getDoc(doc(alice(), 'players/alice/entitlements/fast-pass')));
});

test('other users and signed-out clients cannot read private saves or entitlements', async () => {
  await assertFails(getDoc(doc(bob(), 'players/alice')));
  await assertFails(getDoc(doc(bob(), 'players/alice/saves/main')));
  await assertFails(getDoc(doc(bob(), 'players/alice/entitlements/fast-pass')));
  await assertFails(getDoc(doc(anon(), 'players/alice/saves/main')));
});

test('clients can never write saves, entitlements, claims or their own profile directly', async () => {
  await assertFails(setDoc(doc(alice(), 'players/alice/saves/main'), { revision: 99, statePayload: '{}' }));
  await assertFails(updateDoc(doc(alice(), 'players/alice/saves/main'), { revision: 4 }));
  await assertFails(setDoc(doc(alice(), 'players/alice/entitlements/fast-pass'), { kind: 'fastPass', credits: 999999 }));
  await assertFails(setDoc(doc(alice(), 'players/alice/claims/x'), { kind: 'fastPass' }));
  await assertFails(setDoc(doc(alice(), 'players/alice'), { nickname: 'x' }));
  await assertFails(deleteDoc(doc(alice(), 'players/alice/saves/main')));
});

test('public ranks and config are readable by anyone but writable by no client', async () => {
  await assertSucceeds(getDoc(doc(anon(), 'leaderboards/career-paid/entries/alice')));
  await assertSucceeds(getDoc(doc(bob(), 'gameConfig/public')));
  await assertFails(setDoc(doc(alice(), 'leaderboards/career-paid/entries/alice'), { name: 'Ali', score: 100000 }));
  await assertFails(setDoc(doc(bob(), 'leaderboards/career-paid/entries/bob'), { name: 'Bob', score: 1 }));
  await assertFails(setDoc(doc(alice(), 'gameConfig/public'), { minClient: 0 }));
});

test('unknown collections are closed', async () => {
  await assertFails(getDoc(doc(alice(), 'payments/anything')));
  await assertFails(setDoc(doc(alice(), 'payments/anything'), { ok: true }));
});
