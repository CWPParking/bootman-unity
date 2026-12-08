'use strict';
// Callable Functions for The Bootman (v2 API). Every call requires Firebase Auth (anonymous is fine).
const { onCall, HttpsError } = require('firebase-functions/v2/https');
const { setGlobalOptions } = require('firebase-functions/v2');
const { initializeApp } = require('firebase-admin/app');
const { getFirestore } = require('firebase-admin/firestore');
const { makeHandlers, HttpsLikeError } = require('./src/handlers');

setGlobalOptions({ region: 'us-central1', maxInstances: 10 });
initializeApp();
const handlers = makeHandlers(getFirestore());

const wrap = name => onCall({ enforceAppCheck: false }, async request => {
  try { return await handlers[name](request.auth?.uid, request.data); }
  catch (e) {
    if (e instanceof HttpsLikeError) throw new HttpsError(e.code, e.message);
    console.error(name, e); throw new HttpsError('internal', 'Something went wrong. Your progress is safe; please retry.');
  }
});

exports.setNickname = wrap('setNickname');
exports.saveGame = wrap('saveGame');
exports.loadGame = wrap('loadGame');
exports.welcomeSpin = wrap('welcomeSpin');
exports.claimGrant = wrap('claimGrant');
exports.joinLeaderboard = wrap('joinLeaderboard');
exports.leaveLeaderboard = wrap('leaveLeaderboard');
exports.topLeaderboard = wrap('topLeaderboard');
exports.reportCollections = wrap('reportCollections');
