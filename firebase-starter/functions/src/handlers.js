'use strict';
// Server logic for The Bootman, written against the Admin SDK so it can be unit-tested on the Firestore emulator.
// Trust model (see ../README.md): the game itself is local/offline-casual. The server owns entitlements, claims,
// save revisions and public leaderboard entries; clients can never write those documents directly (firestore.rules).

const crypto = require('node:crypto');

const ANON = 'Anonymous Bootman';
const NICK_MAX = 20;
const SAVE_MAX_BYTES = 256 * 1024;
const SLOT_RE = /^[a-z0-9-]{1,32}$/;
const OP_RE = /^[A-Za-z0-9._:-]{1,80}$/;
const FAST_PASS_CREDITS = 50000; // integer tenths = 5,000 displayed credits
const MIN_SECONDS_PER_COLLECTION = 8; // shortest real job: 12s first call wait minus overlap, plus install/removal animations

class HttpsLikeError extends Error {
  constructor(code, message) { super(message); this.code = code; }
}
const fail = (code, message) => { throw new HttpsLikeError(code, message); };

function requireUid(uid) { if (typeof uid !== 'string' || !uid) fail('unauthenticated', 'Sign-in (anonymous is fine) is required.'); return uid; }

function cleanNickname(raw) {
  if (raw === null || raw === undefined) return null;
  if (typeof raw !== 'string') fail('invalid-argument', 'Nickname must be text.');
  const trimmed = raw.normalize('NFKC').replace(/\s+/g, ' ').trim();
  if (!trimmed) return null; // blank clears it: shown as Anonymous Bootman
  if ([...trimmed].length > NICK_MAX) fail('invalid-argument', `Nickname is limited to ${NICK_MAX} characters.`);
  if (/[\u0000-\u001f\u007f<>]/.test(trimmed)) fail('invalid-argument', 'Nickname contains unsupported characters.');
  return trimmed;
}

function makeHandlers(db, { now = () => new Date(), FieldValue } = {}) {
  const ts = () => now().toISOString();
  const player = uid => db.collection('players').doc(uid);
  const boardEntry = (boardId, uid) => db.collection('leaderboards').doc(boardId).collection('entries').doc(uid);
  const BOARDS = new Set(['career-paid']);

  async function setNickname(uid, data) {
    requireUid(uid);
    const nickname = cleanNickname(data?.nickname);
    await db.runTransaction(async tx => {
      const ref = player(uid); const snap = await tx.get(ref);
      const joined = snap.exists ? (snap.get('boards') || []) : [];
      const entrySnaps = await Promise.all(joined.map(b => tx.get(boardEntry(b, uid))));
      tx.set(ref, { nickname, updatedAt: ts() }, { merge: true });
      entrySnaps.forEach((s, i) => { if (s.exists) tx.update(boardEntry(joined[i], uid), { name: nickname || ANON, updatedAt: ts() }); });
    });
    return { nickname, displayName: nickname || ANON };
  }

  // Compare-and-swap private save. The client sends the revision it last saw; a mismatch is a conflict the player
  // resolves explicitly (never merged by adding wallets). A replayed operationId returns the stored result.
  async function saveGame(uid, data) {
    requireUid(uid);
    const slot = data?.slot ?? 'main';
    if (!SLOT_RE.test(slot)) fail('invalid-argument', 'Bad save slot.');
    if (!Number.isSafeInteger(data?.baseRevision) || data.baseRevision < 0) fail('invalid-argument', 'baseRevision required.');
    if (typeof data?.operationId !== 'string' || !OP_RE.test(data.operationId)) fail('invalid-argument', 'operationId required.');
    if (!Number.isSafeInteger(data?.schemaVersion) || data.schemaVersion < 1) fail('invalid-argument', 'schemaVersion required.');
    if (typeof data?.statePayload !== 'string') fail('invalid-argument', 'statePayload must be a JSON string.');
    if (Buffer.byteLength(data.statePayload, 'utf8') > SAVE_MAX_BYTES) fail('invalid-argument', 'Save is too large.');
    try { JSON.parse(data.statePayload); } catch { fail('invalid-argument', 'statePayload is not valid JSON.'); }
    const ref = player(uid).collection('saves').doc(slot);
    return db.runTransaction(async tx => {
      const snap = await tx.get(ref);
      const current = snap.exists ? snap.data() : { revision: 0, lastOperationId: null };
      if (current.lastOperationId === data.operationId) return { ok: true, duplicate: true, revision: current.revision };
      if (current.revision !== data.baseRevision) return { ok: false, conflict: true, serverRevision: current.revision, updatedAt: current.updatedAt || null };
      const revision = current.revision + 1;
      tx.set(ref, {
        schemaVersion: data.schemaVersion, simulationVersion: Number.isSafeInteger(data.simulationVersion) ? data.simulationVersion : null,
        revision, lastOperationId: data.operationId, statePayload: data.statePayload, updatedAt: ts(),
      });
      return { ok: true, revision };
    });
  }

  // Owner-only read of a private save (the client could also read it directly under firestore.rules; the callable
  // keeps one protocol for native and Web builds).
  async function loadGame(uid, data) {
    requireUid(uid);
    const slot = data?.slot ?? 'main';
    if (!SLOT_RE.test(slot)) fail('invalid-argument', 'Bad save slot.');
    const snap = await player(uid).collection('saves').doc(slot).get();
    if (!snap.exists) return { ok: true, exists: false, revision: 0 };
    const d = snap.data();
    return { ok: true, exists: true, revision: d.revision, schemaVersion: d.schemaVersion, statePayload: d.statePayload, updatedAt: d.updatedAt || null };
  }

  // Disclosed, guaranteed welcome promotion (port of /api/fast-pass/spin): spin 1 = holiday set, spin 2 = Fast Pass fee
  // waived. Deterministic grant documents make retries and double taps idempotent; spin 2 requires spin 1.
  async function welcomeSpin(uid, data) {
    requireUid(uid);
    const spin = data?.spin;
    if (spin !== 1 && spin !== 2) fail('invalid-argument', 'Invalid spin request.');
    const promo = player(uid).collection('promotions').doc('welcome');
    const ent = id => player(uid).collection('entitlements').doc(id);
    return db.runTransaction(async tx => {
      const snap = await tx.get(promo);
      const stage = snap.exists ? snap.get('stage') : 0;
      if (spin === 1) {
        if (stage >= 1) return { ok: true, duplicate: true, stage, ...(await view(tx)) };
        const grantId = crypto.randomUUID();
        tx.set(promo, { stage: 1, grantId, createdAt: ts() });
        tx.set(ent('holiday-set'), { kind: 'holidayCostume', source: 'welcome-promotion', grantId, createdAt: ts() });
        return { ok: true, stage: 1, holidayCostume: true, fastPass: null };
      }
      if (stage < 1) fail('failed-precondition', 'Take your first spin before spinning again.');
      if (stage >= 2) return { ok: true, duplicate: true, stage, ...(await view(tx)) };
      const grantId = snap.get('grantId');
      tx.update(promo, { stage: 2, grantedAt: ts() });
      const fastPass = { kind: 'fastPass', source: 'welcome-promotion', grantId, credits: FAST_PASS_CREDITS, priceWaivedCents: 1999, paymentRecord: false, createdAt: ts() };
      tx.set(ent('fast-pass'), fastPass);
      return { ok: true, stage: 2, holidayCostume: true, fastPass: { grantId, credits: FAST_PASS_CREDITS } };
    });
    async function view(tx) {
      const [h, f] = await Promise.all([tx.get(ent('holiday-set')), tx.get(ent('fast-pass'))]);
      return { holidayCostume: h.exists, fastPass: f.exists ? { grantId: f.get('grantId'), credits: f.get('credits') } : null };
    }
  }

  // Applying a grant to the save is a client action, recorded once per grantId so a reload or retry never adds
  // the 5,000 credits twice. Returns alreadyApplied on repeats.
  async function claimGrant(uid, data) {
    requireUid(uid);
    const grantKind = data?.kind;
    if (!['fast-pass', 'holiday-set'].includes(grantKind)) fail('invalid-argument', 'Unknown grant.');
    const entRef = player(uid).collection('entitlements').doc(grantKind);
    return db.runTransaction(async tx => {
      const e = await tx.get(entRef);
      if (!e.exists) fail('not-found', 'No such entitlement for this player.');
      const claimRef = player(uid).collection('claims').doc(`${grantKind}:${e.get('grantId')}`);
      const c = await tx.get(claimRef);
      if (c.exists) return { ok: true, alreadyApplied: true, grantId: e.get('grantId') };
      tx.set(claimRef, { grantId: e.get('grantId'), kind: grantKind, appliedAt: ts() });
      return { ok: true, alreadyApplied: false, grantId: e.get('grantId'), credits: e.get('credits') || 0 };
    });
  }

  // Leaderboard: explicit opt-in only. Score = paid collections accepted by the server under a rate rule
  // (at most one per MIN_SECONDS_PER_COLLECTION of wall-clock time since the previous accepted report).
  // This is "rate-limited client report", NOT cheat-proof; entries say so in `verification`.
  async function joinLeaderboard(uid, data) {
    requireUid(uid);
    const boardId = data?.boardId ?? 'career-paid';
    if (!BOARDS.has(boardId)) fail('invalid-argument', 'Unknown leaderboard.');
    return db.runTransaction(async tx => {
      const pref = player(uid); const p = await tx.get(pref);
      const nickname = p.exists ? p.get('nickname') || null : null;
      const paid = p.exists ? p.get('career.acceptedPaid') || 0 : 0;
      const boards = new Set(p.exists ? p.get('boards') || [] : []); boards.add(boardId);
      tx.set(pref, { boards: [...boards], updatedAt: ts() }, { merge: true });
      tx.set(boardEntry(boardId, uid), { name: nickname || ANON, score: paid, mode: 'normal', rulesVersion: 27, verification: 'rate-limited-client-report', updatedAt: ts() });
      return { ok: true, boardId, name: nickname || ANON, score: paid };
    });
  }

  async function leaveLeaderboard(uid, data) {
    requireUid(uid);
    const boardId = data?.boardId ?? 'career-paid';
    if (!BOARDS.has(boardId)) fail('invalid-argument', 'Unknown leaderboard.');
    await db.runTransaction(async tx => {
      const pref = player(uid); const p = await tx.get(pref);
      const boards = (p.exists ? p.get('boards') || [] : []).filter(b => b !== boardId);
      tx.set(pref, { boards, updatedAt: ts() }, { merge: true });
      tx.delete(boardEntry(boardId, uid));
    });
    return { ok: true };
  }

  // Public top-N view of an opt-in board (entries are public under firestore.rules as well).
  async function topLeaderboard(uid, data) {
    requireUid(uid);
    const boardId = data?.boardId ?? 'career-paid';
    if (!BOARDS.has(boardId)) fail('invalid-argument', 'Unknown leaderboard.');
    const limit = Number.isSafeInteger(data?.limit) ? Math.max(1, Math.min(50, data.limit)) : 20;
    const q = await db.collection('leaderboards').doc(boardId).collection('entries').orderBy('score', 'desc').limit(limit).get();
    return { ok: true, boardId, verification: 'rate-limited-client-report', entries: q.docs.map(d => ({ name: d.get('name'), score: d.get('score'), you: d.id === uid })) };
  }

  async function reportCollections(uid, data) {
    requireUid(uid);
    const count = data?.count; const reportId = data?.reportId;
    if (!Number.isSafeInteger(count) || count < 1 || count > 50) fail('invalid-argument', 'count must be 1-50.');
    if (data?.demo === true) return { ok: true, accepted: 0, reason: 'demo-progress-is-not-ranked' };
    if (typeof reportId !== 'string' || !OP_RE.test(reportId)) fail('invalid-argument', 'reportId required.');
    return db.runTransaction(async tx => {
      const pref = player(uid); const p = await tx.get(pref);
      const career = (p.exists && p.get('career')) || { acceptedPaid: 0, lastAcceptedAt: null, lastReportId: null, rejected: 0 };
      if (career.lastReportId === reportId) return { ok: true, duplicate: true, acceptedPaid: career.acceptedPaid };
      const nowMs = now().getTime();
      const since = career.lastAcceptedAt ? (nowMs - Date.parse(career.lastAcceptedAt)) / 1000 : Infinity;
      const allowed = Math.max(0, Math.min(count, Number.isFinite(since) ? Math.floor(since / MIN_SECONDS_PER_COLLECTION) : count));
      const next = { acceptedPaid: career.acceptedPaid + allowed, lastAcceptedAt: allowed > 0 ? new Date(nowMs).toISOString() : career.lastAcceptedAt, lastReportId: reportId, rejected: (career.rejected || 0) + (count - allowed) };
      const boards = p.exists ? p.get('boards') || [] : [];
      const entries = await Promise.all(boards.map(b => tx.get(boardEntry(b, uid))));
      tx.set(pref, { career: next, updatedAt: ts() }, { merge: true });
      entries.forEach((s, i) => { if (s.exists) tx.update(boardEntry(boards[i], uid), { score: next.acceptedPaid, updatedAt: ts() }); });
      return { ok: true, accepted: allowed, rejected: count - allowed, acceptedPaid: next.acceptedPaid };
    });
  }

  return { setNickname, saveGame, loadGame, welcomeSpin, claimGrant, joinLeaderboard, leaveLeaderboard, topLeaderboard, reportCollections };
}

module.exports = { makeHandlers, cleanNickname, HttpsLikeError, ANON, NICK_MAX, FAST_PASS_CREDITS, MIN_SECONDS_PER_COLLECTION };
