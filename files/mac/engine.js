// Decrade's Hotbar Macro, macOS engine.
// Runs inside "Decrade's Hotbar Macro.app", a JavaScript for Automation applet. The window is a web view showing
// ui/index.html. This file presses the hotbar on timers, walks alt accounts, reads the Roblox screen and chat,
// and talks to the page. Everything runs on one 10 ms timer, with the longer jobs (walking, chat typing, screen
// reads) written as generators so the window never freezes.
// Rebuilt from Syspalk's Boosting Assistance Macro 1.4 (GNU LGPL 2.1).
//
// Test without the app:  osascript -l JavaScript engine.js selftest <folder with defaults.json>
// (no 'use strict' here: the app loads this file with an indirect eval and needs run/idle/quit/reopen to be global)

ObjC.import('Foundation');
ObjC.import('AppKit');
ObjC.import('CoreGraphics');
ObjC.import('WebKit');
ObjC.import('Vision');
ObjC.import('Security');
try { ObjC.import('ApplicationServices'); } catch (e) {}
// these permission checks are missing from the scripting bridge on current macOS, so bind them by hand
for (const n of ['CGPreflightListenEventAccess', 'CGRequestListenEventAccess', 'CGPreflightScreenCaptureAccess', 'CGRequestScreenCaptureAccess']) {
  try { if (typeof $[n] !== 'function') ObjC.bindFunction(n, ['bool', []]); } catch (e) {}
}

var HB_VERSION = '1.0.1';
const LINKS = { discord: 'https://discord.gg/SHFfw6W3hw' };     // the only page the app ever opens
var HB_TEST = false;

const HB = (() => {
  const bundle = ObjC.unwrap($.NSBundle.mainBundle.bundlePath) || '';
  const inApp = /\.app$/.test(bundle);
  const res = inApp ? ObjC.unwrap($.NSBundle.mainBundle.resourcePath) + '/hotbar' : null;
  const home = ObjC.unwrap($.NSHomeDirectory());
  const support = home + "/Library/Application Support/Decrade's Hotbar Macro";
  let tmp = ObjC.unwrap($.NSTemporaryDirectory()) || '/tmp/';
  if (!/\/$/.test(tmp)) tmp += '/';
  return { inApp, res, support, tmp, settings: support + '/settings.json', state: support + '/state.json', logFile: support + '/log.txt' };
})();

// ------------------------------------------------------------------ files
function readText(p) {
  const s = $.NSString.stringWithContentsOfFileEncodingError(p, $.NSUTF8StringEncoding, null);
  return s.isNil() ? null : ObjC.unwrap(s);
}
function writeText(p, txt) {
  $.NSFileManager.defaultManager.createDirectoryAtPathWithIntermediateDirectoriesAttributesError(
    ObjC.unwrap($(p).stringByDeletingLastPathComponent), true, $(), null);
  $(txt).writeToFileAtomicallyEncodingError(p, true, $.NSUTF8StringEncoding, null);
}
function readJSON(p) { try { const t = readText(p); return t ? JSON.parse(t) : null; } catch (e) { return null; } }

// ------------------------------------------------------------------ settings
// Saved settings are laid over the defaults, so a missing or broken file never breaks the app.
function merge(def, val) {
  if (Array.isArray(def)) return def.map((d, i) => merge(d, Array.isArray(val) ? val[i] : undefined));
  if (def && typeof def === 'object') { const o = {}; for (const k in def) o[k] = merge(def[k], val && typeof val === 'object' ? val[k] : undefined); return o; }
  if (val === undefined || val === null) return def;
  if (typeof def === 'number') { const n = +val; return isFinite(n) ? n : def; }
  if (typeof def === 'boolean') return !!val;
  if (typeof def === 'string') return String(val);
  return val;
}
let DEF = null, S = null;
function loadSettings(dir) {
  DEF = readJSON(dir + '/defaults.json');
  if (!DEF) throw new Error('defaults.json is missing from ' + dir);
  const saved = readJSON(HB.settings);
  // slot 1 belongs to the sprinkler since version 2: older saves with 7 slots start from the new slots
  if (saved && (!Array.isArray(saved.slots) || saved.slots.length !== DEF.slots.length)) delete saved.slots;
  S = merge(DEF, saved);
  enforcePremium();
}
function saveSettings() { writeText(HB.settings, JSON.stringify(S, null, 2) + '\n'); }

// ------------------------------------------------------------------ premium
// The alt account is premium. A key looks like DHM1.<buyer name>.<signature>. Only the owner's
// "Make Premium Key" tool can sign one; here it is checked against the owner's public key.
const PREMIUM_PUB = 'BGPCRLBYydxPjCTpMJfOR6pjEnUNiVB8KB46o4oBW/CywXiiI+KigmfhZwdEpWugsiv4Ru78GbjkdoEpb3Mh+NQ=';
const PREM = { on: false, name: '', msg: '', price: '$1.99' };
const B64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
function b64ToBytes(s) { s = s.split('-').join('+').split('_').join('/').replace(/[^A-Za-z0-9+/]/g, ''); const out = []; let buf = 0, bits = 0; for (const c of s) { buf = ((buf << 6) | B64.indexOf(c)) & 0xffffff; bits += 6; if (bits >= 8) { bits -= 8; out.push((buf >> bits) & 255); } } return out; }
function bytesToB64(a) { let s = ''; for (let i = 0; i < a.length; i += 3) { const n = (a[i] << 16) | ((a[i + 1] || 0) << 8) | (a[i + 2] || 0); s += B64[(n >> 18) & 63] + B64[(n >> 12) & 63] + (i + 1 < a.length ? B64[(n >> 6) & 63] : '=') + (i + 2 < a.length ? B64[n & 63] : '='); } return s; }
function bytesToData(a) { return $.NSData.alloc.initWithBase64EncodedStringOptions($(bytesToB64(a)), 0); }
function rawToDer(raw) {
  const int = v => { v = v.slice(); while (v.length > 1 && v[0] === 0 && !(v[1] & 0x80)) v.shift(); if (v[0] & 0x80) v.unshift(0); return [0x02, v.length].concat(v); };
  const body = int(raw.slice(0, 32)).concat(int(raw.slice(32, 64)));
  return [0x30, body.length].concat(body);
}
function premiumPub() {
  const a = $.NSMutableDictionary.dictionary; a.setObjectForKey($('73'), $('type')); a.setObjectForKey($('0'), $('kcls'));
  return $.SecKeyCreateWithData(bytesToData(b64ToBytes(PREMIUM_PUB)), a, null);
}
function checkKey(key) {
  const m = /^DHM1\.([A-Za-z0-9_-]{1,64})\.([A-Za-z0-9_-]{86})$/.exec(String(key || '').replace(/\s+/g, ''));
  if (!m) return null;
  const raw = b64ToBytes(m[2]); if (raw.length !== 64) return null;
  try {
    const nameData = bytesToData(b64ToBytes(m[1]));
    const ns = $.NSString.alloc.initWithDataEncoding(nameData, $.NSUTF8StringEncoding);
    if (!ns || ns.isNil()) return null;
    const name = ObjC.unwrap(ns);
    if (!name || name.length > 32) return null;
    const pub = premiumPub();
    if (!pub) return null;
    const msg = $('DHM1|' + name).dataUsingEncoding($.NSUTF8StringEncoding);
    return $.SecKeyVerifySignature(pub, $('algid:sign:ECDSA:message-X962:SHA256'), msg, bytesToData(rawToDer(raw)), null) === true ? name : null;
  } catch (e) { return null; }
}
function loadPremium() {
  const store = HB.res ? readJSON(HB.res + '/store.json') : null;
  if (store) {
    if (typeof store.price === 'string' && store.price.length <= 12) PREM.price = store.price;
    if (typeof store.buyUrl === 'string' && /^https:\/\/[^\s"'<>\\]+$/.test(store.buyUrl)) LINKS.premium = store.buyUrl;
  }
  if (!LINKS.premium) LINKS.premium = LINKS.discord;
  const name = checkKey(readText(HB.support + '/license.txt'));
  PREM.on = !!name; PREM.name = name || '';
}
function unlockPremium(key) {
  const name = checkKey(key);
  if (!name) { PREM.msg = 'That key doesn\'t work. Copy the whole key, it starts with DHM1.'; return; }
  PREM.on = true; PREM.name = name; PREM.msg = '';
  if (!HB_TEST) writeText(HB.support + '/license.txt', String(key).replace(/\s+/g, '') + '\n');
  log('Premium unlocked for ' + name + '. Thanks for supporting the macro');
}
function enforcePremium() { if (!PREM.on && S && S.mode === 'alt') S.mode = 'main'; }

// ------------------------------------------------------------------ engine state
const TAGS = ['alpha', 'bravo', 'charlie', 'delta', 'echo', 'foxtrot', 'golf', 'hotel', 'india', 'juliett', 'kilo', 'lima', 'mike',
  'november', 'oscar', 'papa', 'quebec', 'romeo', 'sierra', 'tango', 'uniform', 'victor', 'whiskey', 'xray', 'yankee', 'zulu'];
const E = {
  running: false, paused: false, listening: false, sending: false, chatTyping: false, chatSince: 0, capturing: false,
  active: 0, lastTick: 0, startedAt: 0, slots: [], presses: 0, sent: 0, received: 0, tag: 0,
  front: false, selfFront: false, rb: { found: false, front: false }, perms: {},
  want: {}, down: {}, mouseWant: false, mouseDown: false, prev: {}, posted: {}, selfUntil: 0,
  slotQueue: [], lastSlotKey: '', lastSlotAt: 0,
  tasks: [], ups: [], log: [], logVer: 0, test: '', lastTag: null, lastRead: 0, cloudCount: 1, lastMicro: 0, boostPending: false,
  lastFront: 0, lastWin: 0, lastPerm: 0, lastPush: 0, lastLogSave: 0, warned: {},
};
function nowMs() { return Date.now(); }

function log(msg) {
  const d = new Date(), p = n => String(n).padStart(2, '0');
  E.log.push('[' + p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds()) + '] ' + msg);
  if (E.log.length > 300) E.log.splice(0, E.log.length - 300);
  E.logVer++;
  if (HB_TEST) console.log(msg);
}
function warnOnce(k, msg) { if (!E.warned[k]) { E.warned[k] = true; log(msg); } }
function saveState() { try { writeText(HB.state, JSON.stringify({ tag: E.tag })); } catch (e) {} }
function cleanWord(w) { return String(w || '').toLowerCase().replace(/[^a-z0-9]/g, '').slice(0, 16); }
function squash(s) { return String(s || '').toLowerCase().replace(/[^a-z0-9]/g, ''); }

// ------------------------------------------------------------------ keyboard + mouse
const KC = {
  a: 0, s: 1, d: 2, f: 3, h: 4, g: 5, z: 6, x: 7, c: 8, v: 9, b: 11, q: 12, w: 13, e: 14, r: 15, y: 16, t: 17,
  '1': 18, '2': 19, '3': 20, '4': 21, '6': 22, '5': 23, '=': 24, '9': 25, '7': 26, '-': 27, '8': 28, '0': 29, ']': 30, o: 31, u: 32,
  '[': 33, i: 34, p: 35, enter: 36, l: 37, j: 38, "'": 39, k: 40, ';': 41, '\\': 42, ',': 43, '/': 44, n: 45, m: 46, '.': 47,
  tab: 48, space: 49, '`': 50, backspace: 51, esc: 53, shift: 56, capslock: 57, alt: 58, ctrl: 59,
  'num.': 65, 'num*': 67, 'num+': 69, 'num/': 75, numenter: 76, 'num-': 78,
  num0: 82, num1: 83, num2: 84, num3: 85, num4: 86, num5: 87, num6: 88, num7: 89, num8: 91, num9: 92,
  F1: 122, F2: 120, F3: 99, F4: 118, F5: 96, F6: 97, F7: 98, F8: 100, F9: 101, F10: 109, F11: 103, F12: 111, F13: 105, F14: 107, F15: 113,
  insert: 114, home: 115, pgup: 116, delete: 117, end: 119, pgdn: 121, left: 123, right: 124, down: 125, up: 126,
};
const MB = { mouse3: 2, mouse4: 3, mouse5: 4 };
const HID = 1;         // kCGEventSourceStateHIDSystemState
const SHIFT_FLAG = 0x20000;

function isDown(name) {
  if (MB[name] != null) return !!$.CGEventSourceButtonState(HID, MB[name]);
  const c = KC[name]; if (c == null) return false;
  return !!$.CGEventSourceKeyState(HID, c);
}
function keyEv(name, down, flags) {
  const c = KC[name]; if (c == null) return;
  E.posted[name] = nowMs();
  if (HB_TEST) { E.sink.push((down ? '+' : '-') + name + (flags ? '^' : '')); return; }
  const ev = $.CGEventCreateKeyboardEvent(null, c, !!down);
  if (flags) $.CGEventSetFlags(ev, flags);
  $.CGEventPost(0, ev);
}
// tap = press now, release after the key press length, without blocking
function tap(name) {
  if (!name || KC[name] == null) return false;
  if (E.down[name]) { keyEv(name, false); delete E.down[name]; }
  keyEv(name, true);
  E.ups.push({ name, at: nowMs() + Math.max(10, Math.min(200, +S.game.keyHold || 30)) });
  return true;
}
function flushUps(now) {
  if (!E.ups.length) return;
  E.ups = E.ups.filter(u => { if (now >= u.at) { if (!E.down[u.name]) keyEv(u.name, false); return false; } return true; });
}
function mousePos() { const p = $.CGEventGetLocation($.CGEventCreate(null)); return { x: p.x, y: p.y }; }
function mouseEv(down) {
  if (HB_TEST) { E.sink.push(down ? '+click' : '-click'); return; }
  const p = mousePos();
  $.CGEventPost(0, $.CGEventCreateMouseEvent(null, down ? 1 : 2, $.CGPointMake(p.x, p.y), 0));
}
function cursorInRoblox() {
  if (HB_TEST) return true;
  const b = E.rb.b; if (!b) return false;
  const p = mousePos();
  return p.x >= b.X && p.x < b.X + b.Width && p.y >= b.Y + 30 && p.y < b.Y + b.Height;
}
// keys the walker wants held are pressed only while the macro is live, and pressed again after a pause
function syncHeld(live) {
  for (const k in E.down) if (!live || !E.want[k]) { keyEv(k, false); delete E.down[k]; }
  if (live) for (const k in E.want) if (!E.down[k]) { keyEv(k, true); E.down[k] = true; }
  const m = live && E.mouseWant && (E.mouseDown || cursorInRoblox());
  if (m !== E.mouseDown) { mouseEv(m); E.mouseDown = m; }
}
function releaseAll() {
  E.want = {}; E.mouseWant = false;
  syncHeld(false);
  for (const u of E.ups) keyEv(u.name, false);
  E.ups = []; E.slotQueue = [];
}
// chat typing: only letters, digits and spaces are ever typed
function typeChar(ch) {
  const lower = ch.toLowerCase(), name = ch === ' ' ? 'space' : lower;
  if (KC[name] == null) return;
  const up = ch !== lower;
  if (up) keyEv('shift', true);
  keyEv(name, true, up ? SHIFT_FLAG : 0);
  if (!HB_TEST) $.NSThread.sleepForTimeInterval(0.012);
  keyEv(name, false, up ? SHIFT_FLAG : 0);
  if (up) keyEv('shift', false);
}

// ------------------------------------------------------------------ Roblox window + front app
const ROBLOX_IDS = ['com.roblox.RobloxPlayer', 'com.roblox.roblox'];
function pollFront() {
  const a = $.NSWorkspace.sharedWorkspace.frontmostApplication;
  if (a.isNil()) { E.front = false; E.selfFront = false; return; }
  const id = ObjC.unwrap(a.bundleIdentifier) || '', name = ObjC.unwrap(a.localizedName) || '';
  E.front = ROBLOX_IDS.indexOf(id) >= 0 || name === 'Roblox' || name === 'RobloxPlayer';
  E.selfFront = a.processIdentifier === $.NSProcessInfo.processInfo.processIdentifier;
}
function pollWindow() {
  let best = null;
  try {
    const info = ObjC.deepUnwrap(ObjC.castRefToObject($.CGWindowListCopyWindowInfo(1 | 16, 0))) || [];   // on screen, no desktop
    for (const w of info) {
      if ((w.kCGWindowOwnerName !== 'Roblox' && w.kCGWindowOwnerName !== 'RobloxPlayer') || w.kCGWindowLayer !== 0) continue;
      const b = w.kCGWindowBounds; if (!b || b.Height < 200 || b.Width < 300) continue;
      if (!best || b.Width * b.Height > best.b.Width * best.b.Height) best = { id: w.kCGWindowNumber, b };
    }
  } catch (e) {}
  E.rb = best ? { found: true, id: best.id, b: best.b, w: Math.round(best.b.Width), h: Math.round(best.b.Height) } : { found: false };
}
function robloxApp() {
  for (const id of ROBLOX_IDS) {
    const list = $.NSRunningApplication.runningApplicationsWithBundleIdentifier(id);
    if (list.count > 0) return list.objectAtIndex(0);
  }
  return null;
}
function focusRoblox() {
  if (HB_TEST) return true;
  const a = robloxApp(); if (!a) return false;
  a.activateWithOptions(3);
  return true;
}
function pollPerms() {
  const p = {};
  try { p.accessibility = !!$.AXIsProcessTrusted(); } catch (e) { p.accessibility = null; }
  try { p.input = typeof $.CGPreflightListenEventAccess === 'function' ? !!$.CGPreflightListenEventAccess() : null; } catch (e) { p.input = null; }
  try { p.screen = typeof $.CGPreflightScreenCaptureAccess === 'function' ? !!$.CGPreflightScreenCaptureAccess() : null; } catch (e) { p.screen = null; }
  E.perms = p;
}
function openPerm(which) {
  const pane = { accessibility: 'Privacy_Accessibility', input: 'Privacy_ListenEvent', screen: 'Privacy_ScreenCapture' }[which];
  if (!pane) return;
  try {
    if (which === 'accessibility') $.AXIsProcessTrustedWithOptions($({ AXTrustedCheckOptionPrompt: true }));
    if (which === 'input' && typeof $.CGRequestListenEventAccess === 'function') $.CGRequestListenEventAccess();
    if (which === 'screen' && typeof $.CGRequestScreenCaptureAccess === 'function') $.CGRequestScreenCaptureAccess();
  } catch (e) {}
  $.NSWorkspace.sharedWorkspace.openURL($.NSURL.URLWithString('x-apple.systempreferences:com.apple.preference.security?' + pane));
}

// ------------------------------------------------------------------ tasks (generators)
// A task yields a number (wait that many ms on its clock) or { until: fn, max: ms }.
// 'active' tasks only move while the macro is live; 'real' tasks always move.
function addTask(name, gen, clock, data) {
  const t = { name, gen, clock: clock || 'real', wake: 0, until: null, untilMax: 0, dead: false, data: data || {} };
  E.tasks.push(t); return t;
}
function findTask(name) { return E.tasks.find(t => t.name === name && !t.dead); }
function killTask(name) {
  for (const t of E.tasks) if (!t.dead && (!name || t.name === name)) { t.dead = true; try { t.gen.return(); } catch (e) {} }
}
function runTasks(now, live) {
  for (const t of E.tasks.slice()) {
    if (t.dead || (t.clock === 'active' && !live)) continue;
    const clockNow = t.clock === 'active' ? E.active : now;
    if (t.until) { if (!t.until() && now < t.untilMax) continue; t.until = null; }
    else if (clockNow < t.wake) continue;
    let r;
    try { r = t.gen.next(); } catch (e) { t.dead = true; log('Problem in ' + t.name + ': ' + e.message); if (t.name === 'walker') E.want = {}; continue; }
    if (t.dead) continue;
    if (r.done) { t.dead = true; continue; }
    const v = r.value;
    if (typeof v === 'number') t.wake = (t.clock === 'active' ? E.active : nowMs()) + v;
    else if (v && v.until) { t.until = v.until; t.untilMax = nowMs() + (v.max || 5000); }
    else t.wake = clockNow;
  }
  if (E.tasks.some(t => t.dead)) E.tasks = E.tasks.filter(t => !t.dead);
}

// ------------------------------------------------------------------ run / pause / stop
// Before a run, make sure macOS lets the macro work. If a permission is missing, macOS shows its own
// request, System Settings opens on the right list, and the window explains what to switch on.
const PERM_NAMES = { accessibility: 'Accessibility', input: 'Input Monitoring', screen: 'Screen Recording' };
function askMissingPerms() {
  pollPerms();
  const need = ['accessibility', 'input'];
  if (S.mode === 'alt') need.push('screen');
  const missing = need.filter(k => E.perms[k] === false);
  if (!missing.length) return true;
  openPerm(missing[0]);
  E.permAsk = { missing: missing.map(k => PERM_NAMES[k]), at: nowMs() };
  log('Turn on ' + missing.map(k => PERM_NAMES[k]).join(' and ') + ' for Decrade\'s Hotbar Macro in System Settings, then press Start again');
  // keys can't be pressed without Accessibility, and an alt can't see Roblox without Screen Recording
  return !(missing.indexOf('accessibility') >= 0 || missing.indexOf('screen') >= 0);
}
function startRun(why) {
  if (E.running) { if (E.paused) togglePause(); return; }
  if (S.mode === 'alt' && !PREM.on) { log('The alt account is a premium feature. Unlock it on the Alt account page'); return; }
  if (!HB_TEST && !askMissingPerms()) return;
  killTask('remote'); E.listening = false;
  E.running = true; E.paused = false; E.active = 0; E.startedAt = nowMs();
  E.slots = S.slots.map(s => ({ next: Math.max(0, +s.after || 0) * 1000 }));
  E.presses = 0; E.chatTyping = false; E.cloudCount = 1; E.boostPending = false;
  const on = S.slots.filter(s => s.on && s.key).length;
  log('Started' + (why ? ' (' + why + ')' : '') + ', ' + (S.mode === 'alt' ? 'alt account, ' + (S.alt.pattern === 'none' ? 'standing still' : S.alt.pattern + ' size ' + S.alt.size) + ', ' : '') + on + ' hotbar slot' + (on === 1 ? '' : 's') + ' on');
  if (E.perms.accessibility === false) log('Accessibility is off, so keys can\'t be pressed yet. Turn it on in Settings');
  if (S.mode === 'alt') addTask('walker', altLoop(), 'active');
  if (!E.front && S.game.robloxOnly) log('Waiting for Roblox to be in front');
}
function togglePause() {
  if (!E.running) return;
  E.paused = !E.paused;
  log(E.paused ? 'Paused' : 'Resumed');
}
function stopRun(why) {
  if (!E.running && !E.listening) return;
  const was = E.running;
  killTask(); releaseAll();
  E.running = false; E.paused = false; E.listening = false; E.sending = false; E.chatTyping = false;
  if (was) log('Stopped' + (why ? ' (' + why + ')' : '') + ' after ' + E.presses + ' presses');
  else log('Stopped waiting for the main');
  E.remoteHold = nowMs() + 1500;
}
function liveNow() {
  return E.running && !E.paused && !E.sending && !E.chatTyping && (E.front || !S.game.robloxOnly);
}

// ------------------------------------------------------------------ hotbar slots
function runSlots() {
  for (let i = 0; i < S.slots.length; i++) {
    const s = S.slots[i], st = E.slots[i];
    if (!st || !s.on || !s.key || !(+s.every >= 50)) continue;
    if (E.active >= st.next) {
      pressSlot(s.key);
      const times = Math.max(1, Math.min(20, Math.round(+s.times || 1)));
      if (times > 1) { killTask('burst' + i); addTask('burst' + i, burstTask(s.key, times - 1, Math.max(50, Math.min(USE_GAP, Math.floor(+s.every / times)))), 'active'); }
      st.next += +s.every;
      if (st.next <= E.active) st.next = E.active + +s.every;
    }
  }
}
// Bee Swarm ignores an item that is still on cooldown. Stingers have a 1 second cooldown and Star Saw needs all 3
// to count, so extra presses are 1.5 s apart, or spread over the slot's own time when that is shorter.
const USE_GAP = 1500;
const KEY_GAP = 80;    // two different slots never press in the same moment
function* burstTask(key, n, gap) { for (let k = 0; k < n; k++) { yield gap; pressSlot(key); } }
function pressSlot(key) { if (E.slotQueue.indexOf(key) < 0) E.slotQueue.push(key); }
function flushSlots(now) {
  while (E.slotQueue.length) {
    const key = E.slotQueue[0];
    if (key !== E.lastSlotKey && now - E.lastSlotAt < KEY_GAP) return;
    E.slotQueue.shift();
    if (tap(key)) { E.presses++; E.lastSlotKey = key; E.lastSlotAt = now; }
  }
}
function reconcileSlots() {
  if (!E.running) return;
  S.slots.forEach((s, i) => {
    if (!E.slots[i]) E.slots[i] = { next: E.active };
    if (s.on && E.slots[i].next > E.active + +s.every) E.slots[i].next = E.active + +s.every;
  });
}

// ------------------------------------------------------------------ hotkeys, command keys, chat typing
function watchedKeys() {
  const k = new Set([S.hotkeys.start, S.hotkeys.pause, S.hotkeys.stop, 'enter', 'esc', S.game.chatKey,
    S.commands.boost, S.commands.start, S.commands.stop]);
  k.delete(''); k.delete(undefined); k.delete(null);
  return k;
}
function pollKeys(now) {
  const edges = {};
  for (const k of watchedKeys()) {
    const d = isDown(k);
    if (d && !E.prev[k] && !(now - (E.posted[k] || 0) < 200)) edges[k] = true;
    E.prev[k] = d;
  }
  if (E.capturing || now < E.selfUntil) return;
  const hk = S.hotkeys, rbOrSelf = E.front || E.selfFront;
  if (hk.stop && edges[hk.stop] && rbOrSelf && (E.running || E.listening)) { stopRun('hotkey'); return; }
  if (hk.pause && edges[hk.pause] && rbOrSelf && E.running) { togglePause(); return; }
  if (hk.start && edges[hk.start] && E.front) { startRun('hotkey'); return; }
  if (S.mode !== 'main' || !E.running) return;
  // the hotbar waits while you type in the Roblox chat
  if (S.game.chatPause && E.front && !E.sending) {
    if (!E.chatTyping && S.game.chatKey && edges[S.game.chatKey]) { E.chatTyping = true; E.chatSince = now; releaseAll(); }
    else if (E.chatTyping && (edges.enter || edges.esc || now - E.chatSince > 60000)) { E.chatTyping = false; }
  }
  if (!E.chatTyping) E.chatSince = now;
  if (S.commands.on && E.front && !E.sending && !E.chatTyping && !E.paused) {
    for (const cmd of ['boost', 'start', 'stop']) {
      const key = S.commands[cmd];
      if (key && edges[key]) { sendCommand(cmd); break; }
    }
  }
}

// ------------------------------------------------------------------ chat (main sends, alt answers)
function* chatTask(text) {
  E.sending = true; E.selfUntil = nowMs() + 60000;
  releaseAll();
  yield 80;
  keyEv('/', true); yield 25; keyEv('/', false);
  yield 180;
  for (const ch of text) { typeChar(ch); yield 18; }
  yield 80;
  keyEv('enter', true); yield 25; keyEv('enter', false);
  yield 150;
  E.sending = false; E.selfUntil = nowMs() + 300;
}
function sendCommand(cmd) {
  if (E.sending || findTask('chat')) return;
  const word = cleanWord(S.commands.word) || 'hotbar', tag = TAGS[E.tag % 26];
  E.tag = (E.tag + 1) % 26; saveState(); E.sent++;
  log('Sent "' + word + ' ' + cmd + ' ' + tag + '" to your alts');
  addTask('chat', chatTask(word + ' ' + cmd + ' ' + tag), 'real');
}
function* sendNowTask(cmd) {
  if (!E.front) { focusRoblox(); yield { until: () => E.front, max: 2500 }; yield 400; }
  if (!E.front) { log('Couldn\'t bring Roblox to the front, nothing sent'); return; }
  sendCommand(cmd);
}

// Commands look like "hotbar boost charlie". The last word walks through the NATO alphabet, so a message that
// is still in the chat is never obeyed twice: only words 1 to 12 steps after the last one seen count.
function parseCommands(lines) {
  const word = cleanWord(S.commands.word) || 'hotbar';
  const re = new RegExp(word + ' ?(boost|start|stop) ?([a-z])[a-z]*');
  const name = squash(S.alt.mainName), out = [];
  lines.forEach((ln, i) => {
    const t = String(ln).toLowerCase().replace(/[^a-z0-9]+/g, ' ');
    const m = t.match(re); if (!m) return;
    if (name && squash(ln).indexOf(name) < 0 && !(i > 0 && squash(lines[i - 1]).indexOf(name) >= 0)) return;
    out.push({ cmd: m[1], idx: m[2].charCodeAt(0) - 97 });
  });
  return out;
}
function newCommands(lines, now) {
  const cmds = parseCommands(lines);
  const stale = now - E.lastRead > 120000;
  E.lastRead = now;
  if (E.lastTag == null || stale) { E.lastTag = cmds.length ? cmds[cmds.length - 1].idx : -1; return []; }
  const out = [];
  for (const c of cmds) {
    const d = E.lastTag < 0 ? 1 : (c.idx - E.lastTag + 26) % 26;
    if (d >= 1 && d <= 12) { out.push(c); E.lastTag = c.idx; }
  }
  return out;
}

// ------------------------------------------------------------------ screen reading
function spawn(path, args) {
  const t = $.NSTask.alloc.init;
  t.launchPath = path; t.arguments = $(args);
  t.standardOutput = $.NSFileHandle.fileHandleWithNullDevice;
  t.standardError = $.NSFileHandle.fileHandleWithNullDevice;
  t.launch;
  return t;
}
function* runTool(path, args, max) {
  const t = spawn(path, args);
  yield { until: () => !t.isRunning, max: max || 6000 };
  if (t.isRunning) { try { t.terminate; } catch (e) {} return false; }
  return t.terminationStatus === 0;
}
// window picture -> PNG (full size, for reading the chat)
function* capturePng() {
  if (!E.rb.found) return null;
  if (E.perms.screen === false) { warnOnce('screen', 'Screen Recording is off, so the alt can\'t see Roblox. Turn it on in Settings'); return null; }
  const png = HB.tmp + 'hotbar_shot.png';
  const ok = yield* runTool('/usr/sbin/screencapture', ['-x', '-o', '-l' + E.rb.id, '-t', 'png', png], 6000);
  return ok ? png : null;
}
// window picture -> small sRGB BMP that this script can read pixel by pixel
function* captureSmall() {
  const png = yield* capturePng(); if (!png) return null;
  const bmp = HB.tmp + 'hotbar_small.bmp';
  const ok = yield* runTool('/usr/bin/sips', ['-s', 'format', 'bmp', '-m', '/System/Library/ColorSync/Profiles/sRGB Profile.icc',
    '--resampleWidth', '640', png, '--out', bmp], 6000);
  return ok ? readBMP(bmp) : null;
}
function readBMP(path) {
  const s = $.NSString.stringWithContentsOfFileEncodingError(path, $.NSISOLatin1StringEncoding, null);
  if (s.isNil()) return null;
  const d = ObjC.unwrap(s);
  const u16 = o => d.charCodeAt(o) | (d.charCodeAt(o + 1) << 8);
  const u32 = o => (u16(o) | (u16(o + 2) << 16)) >>> 0;
  const i32 = o => u32(o) | 0;
  if (d.charCodeAt(0) !== 66 || d.charCodeAt(1) !== 77) return null;     // "BM"
  const off = u32(10), hdr = u32(14), w = i32(18), hRaw = i32(22), bpp = u16(28), comp = u32(30);
  if (bpp !== 24 && bpp !== 32) return null;
  let ri = 2, gi = 1, bi = 0;
  if (bpp === 32 && comp === 3 && hdr >= 52) {
    const byteOf = m => { for (let b = 0; b < 4; b++) if (m === ((0xFF << (8 * b)) >>> 0)) return b; return -1; };
    const r = byteOf(u32(54)), g = byteOf(u32(58)), b = byteOf(u32(62));
    if (r >= 0 && g >= 0 && b >= 0) { ri = r; gi = g; bi = b; }
  }
  const h = Math.abs(hRaw), px = bpp / 8, stride = Math.floor((w * bpp + 31) / 32) * 4;
  return { d, w, h, off, px, stride, ri, gi, bi, topDown: hRaw < 0 };
}
function rgb(img, x, y) {
  const row = img.topDown ? y : img.h - 1 - y, o = img.off + row * img.stride + x * img.px;
  return [img.d.charCodeAt(o + img.ri), img.d.charCodeAt(o + img.gi), img.d.charCodeAt(o + img.bi)];
}
// colours from the original macro's pictures: the sprinkler (01d8ff / 01ffff), a grown planter (1fe744) and a full bag (f70017)
const LOOKS = {
  sprinkler: (r, g, b) => r <= 70 && g >= 195 && b >= 215,
  planter: (r, g, b) => r <= 90 && g >= 195 && b <= 120 && g - r >= 110,
  bagFull: (r, g, b) => r >= 215 && g <= 45 && b <= 70,
};
function scan(img, test, y0f, y1f) {
  const y0 = Math.floor(img.h * y0f), y1 = Math.floor(img.h * y1f);
  let n = 0, sx = 0, sy = 0;
  const st = img.w >= 200 ? 2 : 1;
  for (let y = y0; y < y1; y += st) {
    const row = img.topDown ? y : img.h - 1 - y, base = img.off + row * img.stride;
    for (let x = 0, o = base; x < img.w; x += st, o += img.px * st) {
      if (test(img.d.charCodeAt(o + img.ri), img.d.charCodeAt(o + img.gi), img.d.charCodeAt(o + img.bi))) { n++; sx += x; sy += y; }
    }
  }
  return n ? { n, x: sx / n, y: sy / n, W: img.w, H: img.h } : { n: 0, W: img.w, H: img.h };
}
// where the sprinkler/planter is, using the original macro's bands (middle = between 1/2.2 and 1/1.8 of the window)
function place(f) {
  if (!f || f.n < 3) return null;
  return { up: f.y < f.H / 2.2, down: f.y > f.H / 1.8, left: f.x < f.W / 2.2, right: f.x > f.W / 1.8 };
}
function findTarget(img) { return scan(img, LOOKS[S.alt.align] || LOOKS.sprinkler, 0.1, 0.85); }
function bagFull(img) { return scan(img, LOOKS.bagFull, 0, 0.14).n >= 2; }

function ocrLines(path, roi) {
  const req = $.VNRecognizeTextRequest.alloc.init;
  req.recognitionLevel = 0;
  req.usesLanguageCorrection = false;
  if (roi) req.regionOfInterest = $.CGRectMake(roi[0], roi[1], roi[2], roi[3]);
  const h = $.VNImageRequestHandler.alloc.initWithURLOptions($.NSURL.fileURLWithPath(path), $({}));
  h.performRequestsError($([req]), null);
  const res = req.results, out = [];
  if (!res || res.isNil()) return out;
  for (let i = 0; i < res.count; i++) {
    const o = res.objectAtIndex(i), c = o.topCandidates(1);
    if (!c || c.count === 0) continue;
    const bb = o.boundingBox;
    out.push({ text: ObjC.unwrap(c.objectAtIndex(0).string), y: bb.origin.y + bb.size.height / 2, x: bb.origin.x });
  }
  out.sort((a, b) => (b.y - a.y) || (a.x - b.x));    // top to bottom
  return out.map(o => o.text);
}
// Roblox chat sits in the top-left of the window
const CHAT_ROI = [0, 0.36, 0.55, 0.64];
function* readChat() {
  const png = yield* capturePng(); if (!png) return null;
  try { return ocrLines(png, CHAT_ROI); } catch (e) { warnOnce('ocr', 'Couldn\'t read the chat: ' + e.message); return null; }
}

// ------------------------------------------------------------------ alt account
const DIRKEY = { f: 'w', l: 'a', b: 's', r: 'd' };
function* walk(ms, dir) { const k = DIRKEY[dir]; E.want[k] = true; yield Math.max(0, ms); delete E.want[k]; }

function* zigzag(size) {
  size *= 8; if (size < 80) { yield 5000; return; }
  const short = size / 6;
  for (let i = 0; i < 2; i++) { yield* walk(size, 'f'); yield* walk(short, 'r'); yield* walk(size, 'b'); yield* walk(short, 'r'); }
  for (let i = 0; i < 2; i++) { yield* walk(size, 'f'); yield* walk(short, 'l'); yield* walk(size, 'b'); yield* walk(short, 'l'); }
}
function* zigzagPP(size) {
  size *= 8; if (size < 80) { yield 5000; return; }
  const side = size / 5, ret = side * 4, sidez = side * 0.8;
  for (let i = 0; i < 2; i++) { yield* walk(sidez, 'r'); yield* walk(size, 'f'); yield* walk(side, 'r'); yield* walk(size, 'b'); }
  yield* walk(ret, 'l'); yield* walk(size, 'f');
  for (let i = 0; i < 2; i++) { yield* walk(side, 'r'); yield* walk(size, 'b'); yield* walk(side, 'r'); yield* walk(size, 'f'); }
  yield* walk(ret, 'l'); yield* walk(size, 'b');
}
function* squares(size) {
  size *= 3; if (size < 15) { yield 5000; return; }
  const x = size;
  for (let i = 0; i < 3; i++) { yield* walk(size, 'f'); yield* walk(size, 'r'); yield* walk(size, 'b'); yield* walk(size, 'l'); size += x; }
}
function* spider(size) {
  for (let i = 0; i < 15; i++) { yield* walk(150, 'f'); yield* walk(100, 'l'); }
  yield* walk(1500, 'b'); yield* walk(1000, 'r');
  for (let i = 0; i < 3; i++) yield* zigzagPP(size);
  yield* walk(400, 'f');
}
function* pattern() {
  const a = S.alt, size = Math.max(0, +a.size || 0);
  E.mouseWant = !!a.click;
  if (a.pattern === 'zigzag') yield* zigzag(size);
  else if (a.pattern === 'zigzag++') yield* zigzagPP(size);
  else if (a.pattern === 'squares') yield* squares(size);
  else if (a.pattern === 'spider') yield* spider(size);
  else yield 1000;
  E.mouseWant = false;
  yield 30;
}
// walk toward the sprinkler/planter until it is no longer on that side, at most 2 seconds
function* walkWhile(key, side) {
  const end = E.active + 2000;
  E.want[key] = true;
  while (E.active < end) {
    const img = yield* captureSmall(); if (!img) break;
    const p = place(findTarget(img));
    if (!p || !p[side]) break;
  }
  delete E.want[key];
  yield 40;
}
function* alignAndBag() {
  if (S.alt.align === 'off' && !(S.alt.micro && S.alt.microKey)) return;
  let img = yield* captureSmall(); if (!img) return;
  if (S.alt.micro && S.alt.microKey && bagFull(img) && nowMs() - E.lastMicro > 10000) {
    E.lastMicro = nowMs(); tap(S.alt.microKey); log('Bag full, used a Micro-Converter');
  }
  if (S.alt.align === 'off') return;
  let p = place(findTarget(img));
  if (!p) { warnOnce('noTarget', 'Can\'t see the ' + (S.alt.align === 'planter' ? 'planter' : 'sprinkler') + ', walking without it. Run the check on the Alt account page'); return; }
  E.warned.noTarget = false;
  if (p.up) yield* walkWhile('w', 'up'); else if (p.down) yield* walkWhile('s', 'down');
  img = yield* captureSmall(); if (!img) return;
  p = place(findTarget(img)); if (!p) return;
  if (p.left) yield* walkWhile('a', 'left'); else if (p.right) yield* walkWhile('d', 'right');
}
function* useBoost() {
  const a = S.alt;
  log('Boost from your main');
  if (a.jellybeans.on && a.jellybeans.key) { tap(a.jellybeans.key); yield 80; tap('shift'); yield 3000; tap('shift'); yield 100; }
  if (a.cloud.on && a.cloud.key) {
    if ((+a.cloud.every || 1) <= E.cloudCount) { tap(a.cloud.key); E.cloudCount = 1; log('Used a cloud vial'); } else E.cloudCount++;
  }
  if (a.gumdrops.on && a.gumdrops.key) {
    const end = E.active + Math.max(1, +a.gumdrops.seconds || 40) * 1000, t = findTask('gumdrops');
    if (t) t.data.end = end;
    else { const data = { end }; addTask('gumdrops', gumdropTask(data), 'active', data); }
  }
}
function* gumdropTask(data) {
  while (E.active < data.end && E.running) { tap(S.alt.gumdrops.key); yield 250; }
}
function* listenOnce() {
  const lines = yield* readChat(); if (!lines) return;
  for (const c of newCommands(lines, nowMs())) {
    E.received++;
    if (c.cmd === 'boost') E.boostPending = true;
    else if (c.cmd === 'stop' && S.alt.remote) { log('Your main said stop'); addTask('disarm', disarmTask(), 'real'); return; }
  }
}
function* altLoop() {
  for (;;) {
    yield* pattern();
    yield* alignAndBag();
    if (S.alt.listen) yield* listenOnce();
    if (E.boostPending) { E.boostPending = false; yield* useBoost(); }
  }
}
function* disarmTask() {
  killTask('walker'); killTask('gumdrops'); releaseAll();
  yield* chatTask('DISARMED');
  stopRun('stopped by your main');
}
function* armTask() {
  if (!E.front) { focusRoblox(); yield { until: () => E.front, max: 3000 }; }
  yield 700;
  yield* chatTask('ARMED');
  startRun('started by your main');
}
// when stopped on an alt with "Let my main start and stop this alt": read the chat every 2 seconds
function* remoteWait() {
  E.listening = true; log('Waiting for your main to send Start');
  E.lastTag = E.lastTag == null ? null : E.lastTag;
  for (;;) {
    if (E.rb.found) {
      const lines = yield* readChat();
      if (lines) for (const c of newCommands(lines, nowMs())) {
        E.received++;
        if (c.cmd === 'start') { log('Your main said start'); E.listening = false; addTask('arm', armTask(), 'real'); return; }
      }
    }
    yield 2000;
  }
}
function remoteWanted() { return PREM.on && S.mode === 'alt' && S.alt.listen && S.alt.remote && !E.running && !(nowMs() < (E.remoteHold || 0)); }

// ------------------------------------------------------------------ check what it sees
function* testTask(what) {
  const out = [];
  pollWindow(); pollPerms();
  if (!E.rb.found) { E.test = 'Roblox isn\'t open, or its window is minimised'; return; }
  out.push('Roblox window ' + E.rb.w + ' × ' + E.rb.h);
  if (E.perms.screen === false) { E.test = out.concat('Screen Recording is off. Turn it on in Settings, then quit and reopen the app').join('\n'); return; }
  E.test = out.concat('Looking').join('\n');
  if (what !== 'chat') {
    const img = yield* captureSmall();
    if (!img) { E.test = out.concat('Couldn\'t take a picture of the Roblox window').join('\n'); return; }
    const where = f => { const p = place(f); if (!p) return 'not found'; const v = p.up ? 'ahead' : p.down ? 'behind' : 'centre', h = p.left ? 'left' : p.right ? 'right' : 'centre'; return 'found, ' + (v === 'centre' && h === 'centre' ? 'right under you' : v + ' ' + h); };
    out.push('Bag full: ' + (bagFull(img) ? 'yes' : 'no'));
    out.push('Supreme Sprinkler: ' + where(scan(img, LOOKS.sprinkler, 0.1, 0.85)));
    out.push('Planter: ' + where(scan(img, LOOKS.planter, 0.1, 0.85)));
  }
  const lines = yield* readChat();
  if (!lines) out.push('Chat: couldn\'t read it');
  else {
    const last = lines.slice(-6);
    out.push('Chat, last ' + last.length + ' line' + (last.length === 1 ? '' : 's') + ':');
    last.forEach(l => out.push('  ' + l));
    const cmds = parseCommands(lines);
    out.push(cmds.length ? 'Commands seen: ' + cmds.map(c => c.cmd + ' ' + TAGS[c.idx]).join(', ') : 'No commands in the chat');
  }
  E.test = out.join('\n');
}

// ------------------------------------------------------------------ the 10 ms tick
function tick() {
  const now = nowMs();
  const dt = E.lastTick ? Math.min(250, Math.max(0, now - E.lastTick)) : 0;
  E.lastTick = now;
  flushUps(now);
  if (now - E.lastFront >= 100) { E.lastFront = now; pollFront(); }
  if (now - E.lastWin >= 1000) { E.lastWin = now; pollWindow(); }
  if (now - E.lastPerm >= 3000) { E.lastPerm = now; pollPerms(); }
  E.rb.front = E.front;
  pollKeys(now);
  const live = liveNow();
  if (live) E.active += dt;
  syncHeld(live);
  if (live) runSlots();
  if (remoteWanted()) { if (!findTask('remote') && !findTask('arm')) addTask('remote', remoteWait(), 'real'); }
  else if (findTask('remote')) { killTask('remote'); E.listening = false; }
  runTasks(now, live);
  if (live) flushSlots(now);
  if (now - E.lastPush >= 250) { E.lastPush = now; push(); }
  if (now - E.lastLogSave >= 5000) { E.lastLogSave = now; saveLog(); }
}

function statusText() {
  if (!E.running) return E.listening ? 'Waiting for the main' : 'Ready';
  if (E.paused) return 'Paused';
  if (E.sending) return 'Sending a command';
  if (E.chatTyping) return 'Waiting, chat is open';
  if (S.game.robloxOnly && !E.front) return E.rb.found ? 'Waiting for Roblox' : 'Roblox isn\'t open';
  return 'Running';
}
function stateObj(withLog) {
  const st = {
    running: E.running, paused: E.paused, listening: E.listening, status: statusText(),
    waiting: E.running && !E.paused && (E.chatTyping || (S.game.robloxOnly && !E.front)),
    uptime: E.running ? nowMs() - E.startedAt : 0, presses: E.presses, sent: E.sent, received: E.received, tag: E.tag,
    roblox: { found: E.rb.found, front: E.front, w: E.rb.w || 0, h: E.rb.h || 0 },
    slots: S.slots.map((s, i) => E.running && s.on && s.key && E.slots[i] ? { every: +s.every, next: Math.max(0, E.slots[i].next - E.active) } : null),
    test: E.test, perms: E.perms,
    permAsk: E.permAsk || null,
    premium: { on: PREM.on, name: PREM.name, msg: PREM.msg, price: PREM.price },
  };
  if (withLog) st.log = E.log.slice(-200);
  return st;
}

// ------------------------------------------------------------------ window
const UI = { win: null, web: null, ready: false, logVer: -1, timer: null, activity: null };
function jsDone(r, e) {}
function js(code) { if (UI.web) UI.web.evaluateJavaScriptCompletionHandler($(code), jsDone); }
function jsonJS(o) { return JSON.stringify(o).split(String.fromCharCode(0x2028)).join("\\u2028").split(String.fromCharCode(0x2029)).join("\\u2029"); }
function push() {
  if (!UI.web || !UI.ready) return;
  const withLog = UI.logVer !== E.logVer; UI.logVer = E.logVer;
  js('hotbarUpdate(' + jsonJS(stateObj(withLog)) + ')');
}
function saveLog() { if (E.logSaved === E.logVer) return; E.logSaved = E.logVer; try { writeText(HB.logFile, E.log.join('\n') + '\n'); } catch (e) {} }

function onMessage(m) {
  const d = m.data || {};
  switch (m.cmd) {
    case 'ready':
      UI.ready = true; UI.logVer = E.logVer;
      js('hotbarInit(' + jsonJS({ settings: S, defaults: DEF, platform: 'mac', version: HB_VERSION, state: stateObj(true) }) + ')');
      break;
    case 'save': {
      const oldMode = S.mode;
      S = merge(DEF, d); enforcePremium(); saveSettings();
      if (S.mode !== oldMode && (E.running || E.listening)) stopRun('switched account');
      reconcileSlots();
      break;
    }
    case 'start': if (!E.running) { focusRoblox(); startRun('button'); } else if (E.paused) togglePause(); break;
    case 'pause': togglePause(); break;
    case 'stop': stopRun('button'); break;
    case 'capturing': E.capturing = !!d.on; break;
    case 'sendCommand':
      if (['boost', 'start', 'stop'].indexOf(d.cmd) < 0) break;
      if (!E.rb.found && !robloxApp()) { log('Open Roblox first, then send'); break; }
      addTask('sendnow', sendNowTask(d.cmd), 'real');
      break;
    case 'test': E.test = 'Looking at Roblox'; killTask('test'); addTask('test', testTask(d.what), 'real'); break;
    case 'perm': openPerm(d.which); break;
    case 'focusRoblox': if (!focusRoblox()) log('Roblox isn\'t open'); break;
    case 'openLink': if (LINKS[d.which]) $.NSWorkspace.sharedWorkspace.openURL($.NSURL.URLWithString(LINKS[d.which])); break;
    case 'unlock': unlockPremium(d.key); push(); break;
    case 'quit': quitApp(); break;
  }
}

function makeClasses() {
  ObjC.registerSubclass({
    name: 'HotbarBridge', superclass: 'NSObject', protocols: ['WKScriptMessageHandler'],
    methods: {
      'userContentController:didReceiveScriptMessage:': {
        types: ['void', ['id', 'id']],
        implementation: function (ucc, msg) { try { onMessage(JSON.parse(ObjC.unwrap(msg.body))); } catch (e) { log('Window message problem: ' + e.message); } },
      },
    },
  });
  ObjC.registerSubclass({
    name: 'HotbarTicker', superclass: 'NSObject',
    methods: {
      'tick:': { types: ['void', ['id']], implementation: function (t) { try { tick(); } catch (e) { if (!E.tickErr || nowMs() - E.tickErr > 5000) { E.tickErr = nowMs(); log('Problem: ' + e.message); } } } },
    },
  });
  ObjC.registerSubclass({
    name: 'HotbarWindowDelegate', superclass: 'NSObject', protocols: ['NSWindowDelegate'],
    methods: { 'windowWillClose:': { types: ['void', ['id']], implementation: function (n) { quitApp(); } } },
  });
}

function openWindow() {
  const app = $.NSApplication.sharedApplication;
  app.setActivationPolicy($.NSApplicationActivationPolicyRegular);
  const conf = $.WKWebViewConfiguration.alloc.init;
  conf.userContentController.addScriptMessageHandlerName($.HotbarBridge.alloc.init, 'hotbar');
  const style = $.NSWindowStyleMaskTitled | $.NSWindowStyleMaskClosable | $.NSWindowStyleMaskMiniaturizable | $.NSWindowStyleMaskResizable;
  const win = $.NSWindow.alloc.initWithContentRectStyleMaskBackingDefer($.NSMakeRect(0, 0, 800, 640), style, $.NSBackingStoreBuffered, false);
  win.title = "Decrade's Hotbar Macro";
  win.titlebarAppearsTransparent = true;
  win.appearance = $.NSAppearance.appearanceNamed($.NSAppearanceNameDarkAqua);
  win.backgroundColor = $.NSColor.colorWithSRGBRedGreenBlueAlpha(15 / 255, 15 / 255, 16 / 255, 1);
  win.contentMinSize = $.NSMakeSize(760, 520);
  win.releasedWhenClosed = false;
  UI.delegate = $.HotbarWindowDelegate.alloc.init;
  win.delegate = UI.delegate;
  const web = $.WKWebView.alloc.initWithFrameConfiguration(win.contentView.bounds, conf);
  web.autoresizingMask = $.NSViewWidthSizable | $.NSViewHeightSizable;
  web.setValueForKey(false, 'drawsBackground');
  win.contentView.addSubview(web);
  web.loadFileURLAllowingReadAccessToURL($.NSURL.fileURLWithPath(HB.res + '/ui/index.html'), $.NSURL.fileURLWithPath(HB.res));
  win.center;
  win.setFrameAutosaveName('HotbarMain');
  win.makeKeyAndOrderFront(null);
  app.activateIgnoringOtherApps(true);
  UI.win = win; UI.web = web;
}

function startTimer() {
  // keep macOS from slowing the timer down while Roblox is in front (App Nap)
  UI.activity = $.NSProcessInfo.processInfo.beginActivityWithOptionsReason(0x00FFFFFF | 0xFF00000000, 'Pressing hotbar keys on time');
  UI.ticker = $.HotbarTicker.alloc.init;
  UI.timer = $.NSTimer.timerWithTimeIntervalTargetSelectorUserInfoRepeats(0.01, UI.ticker, 'tick:', null, true);
  $.NSRunLoop.currentRunLoop.addTimerForMode(UI.timer, $.NSRunLoopCommonModes);
}

let quitting = false;
function cleanup() {
  try { killTask(); releaseAll(); } catch (e) {}
  try { saveSettings(); saveState(); saveLog(); } catch (e) {}
}
function quitApp() {
  if (quitting) return; quitting = true;
  cleanup();
  $.NSApplication.sharedApplication.terminate(null);
}

// ------------------------------------------------------------------ applet handlers
function hotbarStart() {
  loadPremium();
  loadSettings(HB.res);
  const st = readJSON(HB.state); if (st && st.tag >= 0) E.tag = st.tag % 26;
  pollPerms(); pollFront(); pollWindow();
  log("Decrade's Hotbar Macro " + HB_VERSION + ' started');
  if (E.perms.accessibility === false) log('Turn on Accessibility in Settings so the macro can press keys');
  makeClasses();
  openWindow();
  startTimer();
}
function run(argv) {
  argv = argv || [];
  if (argv[0] === 'selftest') return selfTest(argv[1] || '.');
  if (!HB.inApp) return 'Open Decrade\'s Hotbar Macro.app, or run: osascript -l JavaScript engine.js selftest <folder>';
  try { hotbarStart(); }
  catch (e) {
    const a = Application.currentApplication(); a.includeStandardAdditions = true;
    a.displayDialog("Decrade's Hotbar Macro couldn't start:\n\n" + e.message, { withTitle: "Decrade's Hotbar Macro", buttons: ['OK'], withIcon: 'stop' });
    $.NSApplication.sharedApplication.terminate(null);
  }
}
function idle() { return 30; }
function quit() { if (!quitting) { quitting = true; cleanup(); } return true; }
function reopen() { if (UI.win) { UI.win.makeKeyAndOrderFront(null); $.NSApplication.sharedApplication.activateIgnoringOtherApps(true); } }

// ------------------------------------------------------------------ self test (no keys reach the system)
function selfTest(dir) {
  HB_TEST = true; E.sink = [];
  const out = [], ok = (name, cond, extra) => out.push((cond ? 'ok   ' : 'FAIL ') + name + (extra ? '  ' + extra : ''));
  DEF = readJSON(dir + '/defaults.json'); S = merge(DEF, null);
  ok('defaults load', !!DEF && S.slots.length === 6 && S.slots[0].key === '2' && S.game.unit === 's');
  ok('merge keeps saved, fills new', (() => { const m = merge(DEF, { slots: [{ on: true, every: '2500' }], game: { unit: 'ms' }, junk: 1 }); return m.slots[0].on === true && m.slots[0].every === 2500 && m.slots[0].key === '2' && m.game.unit === 'ms' && m.game.keyHold === 30 && !('junk' in m); })());
  const keysOk = ['a', 'z', '0', '9', 'F1', 'F15', 'num0', 'num+', 'space', 'enter', 'shift', 'up', '/', 'pgdn'].every(k => KC[k] != null);
  ok('key codes', keysOk);
  ok('junk keys refused', checkKey('') === null && checkKey('DHM1.QQ.' + 'A'.repeat(86)) === null && checkKey('hello') === null);
  ok('owner key loads', !!premiumPub());

  // fake clock + inputs
  let T = 1000000; nowMs = () => T;
  pollFront = () => { E.front = true; E.selfFront = false; }; pollWindow = () => { E.rb = { found: true, w: 1280, h: 720, b: { X: 0, Y: 0, Width: 1280, Height: 720 } }; };
  pollPerms = () => { E.perms = { accessibility: true, input: true, screen: true }; };
  let held = {}; isDown = k => !!held[k];
  push = () => {}; saveLog = () => {}; saveState = () => {}; focusRoblox = () => true;
  const step = (ms) => { for (let i = 0; i < ms / 10; i++) { T += 10; tick(); } };
  const presses = k => E.sink.filter(x => x === '+' + k).length;

  // slot with 3 presses each time
  S.mode = 'main'; S.slots.forEach(s => { s.on = false; }); S.slots[2].on = true; S.slots[2].every = 30000; S.slots[2].times = 3;
  tick(); startRun('test'); E.sink = []; step(4000);
  ok('times each use', presses('4') === 3, presses('4') + ' presses');
  step(30000); ok('times each use, next round', presses('4') === 6, presses('4') + ' presses after 34 s');
  ok('each press released', E.sink.filter(x => x === '-4').length === 6, E.sink.filter(x => x === '-4').length + ' releases');
  stopRun('test');

  // Star Saw: gumdrops every 1 s, jelly beans and 3 stingers every 30 s, for 10 minutes. A stinger pressed within
  // 1 s of the last one doesn't count, and neither does a key pressed in the same moment as another slot's key.
  {
    const was = tap, at = []; tap = k => { at.push([k, T]); return was(k); };
    S.slots[0].on = true; S.slots[0].every = 1000; S.slots[1].on = true; S.slots[1].every = 30000; S.slots[1].after = 0;
    tick(); startRun('test'); step(599000);
    let count = 2, saws = 0, used = 0, last = -1e9, minGap = 1e9, clash = 0; const after = [];
    at.forEach(([k, t], i) => {
      if (i && at[i - 1][0] !== k && t - at[i - 1][1] < 70) clash++;
      if (k !== '4') return;
      minGap = Math.min(minGap, t - last); if (t - last < 1000) return;
      last = t; used++; if (++count === 3) { count = 0; saws++; }
      if (used % 3 === 0) after.push(count);
    });
    ok('Star Saw every round, back to 2/3', used === 60 && saws === 20 && after.every(c => c === 2), used + ' stingers, ' + saws + ' saws, closest ' + minGap + ' ms');
    ok('slots never press together', clash === 0, clash + ' clashes');
    tap = was; stopRun('test'); S.slots[0].on = S.slots[1].on = false;
  }
  // a short timer still fits every press in
  S.slots[2].every = 2000; tick(); startRun('test'); E.sink = []; step(19900);
  ok('3 presses fit in a 2 s timer', presses('4') === 30, presses('4') + ' presses in 20 s');
  stopRun('test'); S.slots[2].on = false; S.slots[2].times = 1;

  // main: slot 2 every 2 s, slot 3 every 10 s starting after 3 s
  S.mode = 'main';
  S.slots[0].on = true; S.slots[0].every = 2000;
  S.slots[1].on = true; S.slots[1].every = 10000; S.slots[1].after = 3;
  tick(); startRun('test'); E.sink = [];
  step(20000);
  ok('slot 2 every 2 s for 20 s', presses('2') === 11, presses('2') + ' presses, 0 s to 20 s');
  ok('slot 3 after 3 s then every 10 s', presses('3') === 2, presses('3') + ' presses');
  step(50); ok('every press released', presses('2') === E.sink.filter(x => x === '-2').length);

  // pause stops the clock
  togglePause(); E.sink = []; step(6000);
  ok('nothing while paused', presses('2') === 0);
  togglePause(); step(2000);
  ok('carries on after resume', presses('2') === 1, presses('2') + ' presses');

  // Roblox not in front
  pollFront = () => { E.front = false; }; E.sink = []; step(5000);
  ok('nothing while Roblox is behind', presses('2') === 0);
  pollFront = () => { E.front = true; }; step(200);

  // typing in chat: '/' pauses, Enter resumes
  E.sink = []; held['/'] = true; step(30); held['/'] = false; step(4000);
  ok('waits while chat is open', presses('2') === 0 && E.chatTyping);
  held.enter = true; step(30); held.enter = false; step(2100);
  ok('carries on after Enter', presses('2') >= 1 && !E.chatTyping);

  // command key types a chat message and the hotbar waits for it
  S.commands.on = true; S.commands.word = 'hotbar'; E.tag = 2; E.sink = [];
  held.f = true; step(30); held.f = false; step(3000);
  const typed = E.sink.filter(x => x[0] === '+' && x.length === 2 || x === '+space').map(x => x === '+space' ? ' ' : x[1]).join('');
  ok('boost command typed', /\/hotbar boost charlie/.test(typed), JSON.stringify(typed));
  ok('enter pressed after message', E.sink.indexOf('+enter') > E.sink.lastIndexOf('+space'));
  ok('tag moved on', E.tag === 3);
  ok('typing a command never triggers another', E.sent === 1, 'sent ' + E.sent);
  stopRun('test');
  ok('stopped and released', !E.running && Object.keys(E.down).length === 0);

  // hotkeys
  held.F1 = true; step(30); held.F1 = false; step(30);
  ok('F1 starts', E.running);
  held.F2 = true; step(30); held.F2 = false; step(30);
  ok('F2 pauses', E.paused);
  held.F3 = true; step(30); held.F3 = false; step(30);
  ok('F3 stops', !E.running);

  // live edit shortens a long wait
  S.slots[0].every = 240000; startRun('test'); step(100); S.slots[0].every = 2000; reconcileSlots(); E.sink = []; step(2100);
  ok('shorter time applies at once', presses('2') >= 1);
  stopRun('test');

  // command reading on the alt
  S.alt.mainName = ''; E.lastTag = null; E.lastRead = 0;
  let r = newCommands(['Bob: hello', 'Main: hotbar boost alpha'], T);
  ok('first read only primes', r.length === 0 && E.lastTag === 0);
  r = newCommands(['Main: hotbar boost alpha', 'Main: hotbar boost bravo', 'Main: hotbar start charlie'], T + 1000);
  ok('new commands in order', r.length === 2 && r[0].cmd === 'boost' && r[1].cmd === 'start', JSON.stringify(r));
  r = newCommands(['Main: hotbar boost bravo', 'Main: hotbar start charlie'], T + 2000);
  ok('same messages not obeyed twice', r.length === 0);
  r = newCommands(['Main: hotbarstop delta'], T + 3000);
  ok('reads squashed text', r.length === 1 && r[0].cmd === 'stop');
  S.alt.mainName = 'MyMain'; r = newCommands(['Other: hotbar boost echo'], T + 4000);
  ok('main name filter', r.length === 0);
  r = newCommands(['[MyMain]:', 'hotbar boost echo'], T + 5000);
  ok('name on the line above', r.length === 1);
  S.alt.mainName = '';
  r = newCommands(['Main: hotbar boost zulu', 'Main: hotbar boost alpha'], T + 6000);
  ok('wraps from zulu to alpha', r.length === 0 || r.every(c => c.idx === 25 || c.idx === 0), JSON.stringify(r));
  E.lastTag = 25; r = newCommands(['Main: hotbar boost alpha'], T + 7000);
  ok('alpha after zulu counts', r.length === 1);
  r = newCommands(['Main: hotbar boost golf'], T + 7000 + 130000);
  ok('long gap primes again', r.length === 0 && E.lastTag === 6);

  // alt walking: zigzag size 30 holds w/s/a/d in order and holds the click
  PREM.on = false; S.mode = 'alt'; enforcePremium(); ok('alt needs premium', S.mode === 'main');
  S.mode = 'alt'; startRun('test'); ok('alt won\'t start without premium', !E.running);
  PREM.on = true;
  S.mode = 'alt'; S.alt.pattern = 'zigzag'; S.alt.size = 30; S.alt.align = 'off'; S.alt.micro = false; S.alt.listen = false; S.alt.click = true;
  S.slots.forEach(s => s.on = false);
  E.sink = []; startRun('test'); step(12000);
  const moves = E.sink.filter(x => /^\+[wasd]$/.test(x)).map(x => x[1]).join('');
  ok('zigzag order', moves.indexOf('wdsdwdsdwasawasa') === 0, moves.slice(0, 20));
  ok('left click held while walking', E.sink.indexOf('+click') >= 0);
  togglePause(); step(50);
  ok('pause lets go of keys', Object.keys(E.down).length === 0 && !E.mouseDown);
  togglePause(); step(50);
  stopRun('test');
  ok('stop lets go of keys', Object.keys(E.down).length === 0 && !E.mouseDown && E.sink.lastIndexOf('-click') > E.sink.lastIndexOf('+click'));

  // boost items on the alt
  S.alt.jellybeans = { on: true, key: '2' }; S.alt.cloud = { on: true, key: '3', every: 2 }; S.alt.gumdrops = { on: true, key: '1', seconds: 5 };
  startRun('test'); E.sink = [];
  addTask('b1', useBoost(), 'active'); step(10000);
  ok('jelly bean + shift twice', presses('2') === 1 && presses('shift') === 2);
  ok('cloud waits for every 2nd boost', presses('3') === 0 && E.cloudCount === 2);
  ok('gumdrops 4 a second for 5 s', presses('1') >= 18 && presses('1') <= 21, presses('1') + ' presses');
  addTask('b2', useBoost(), 'active'); step(4000);
  ok('cloud on the 2nd boost', presses('3') === 1);
  stopRun('test');

  // BMP reading with a made-up picture: sprinkler colour up-left, red bag pixels at the top
  try {
    const w = 64, h = 40, rep = $.NSBitmapImageRep.alloc.initWithBitmapDataPlanesPixelsWidePixelsHighBitsPerSampleSamplesPerPixelHasAlphaIsPlanarColorSpaceNameBytesPerRowBitsPerPixel(null, w, h, 8, 4, true, false, $('NSDeviceRGBColorSpace'), 0, 0);
    const col = (r, g, b) => $.NSColor.colorWithDeviceRedGreenBlueAlpha(r / 255, g / 255, b / 255, 1);
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) rep.setColorAtXY(col(90, 120, 60), x, y);
    for (let y = 8; y < 14; y++) for (let x = 6; x < 14; x++) rep.setColorAtXY(col(1, 216, 255), x, y);
    for (let x = 30; x < 36; x++) rep.setColorAtXY(col(247, 0, 23), x, 2);
    const data = rep.representationUsingTypeProperties($.NSBitmapImageFileTypePNG, $({}));
    const png = HB.tmp + 'hotbar_test.png', bmp = HB.tmp + 'hotbar_test.bmp';
    data.writeToFileAtomically(png, true);
    const t = spawn('/usr/bin/sips', ['-s', 'format', 'bmp', png, '--out', bmp]);
    t.waitUntilExit;
    const img = readBMP(bmp);
    ok('BMP header', img && img.w === w && img.h === h, img ? img.w + 'x' + img.h + ' ' + (img.px * 8) + 'bpp' : 'unreadable');
    const c = rgb(img, 9, 10);
    ok('BMP colours', Math.abs(c[0] - 1) < 12 && Math.abs(c[1] - 216) < 12 && Math.abs(c[2] - 255) < 12, c.join(','));
    S.alt.align = 'sprinkler';
    const p = place(findTarget(img));
    ok('sprinkler is up-left', p && p.up && p.left && !p.down && !p.right, JSON.stringify(p));
    ok('bag full seen', bagFull(img));
    const t0 = Date.now(); const big = { d: '', w: 640, h: 400, off: 0, px: 4, stride: 2560, ri: 2, gi: 1, bi: 0, topDown: true };
    big.d = '\u0000'.repeat(640 * 400 * 4); scan(big, LOOKS.sprinkler, 0, 1);
    out.push('     scan of 640x400 took ' + (Date.now() - t0) + ' ms');
  } catch (e) { ok('BMP test ran', false, e.message); }

  const fails = out.filter(l => l.indexOf('FAIL') === 0).length;
  out.push(fails ? fails + ' failed' : 'all passed');
  return out.join('\n');
}
