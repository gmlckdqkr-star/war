// App shell: input, HUD, menus, first-run guide, saving.
import { MAPS, WEAPONS, PERKS, MUTATORS, XP_LEVEL, ENEMY, BUILD, KEEP } from './data.js';
import {
  newRun, step, command, optionsHere, mapOf, save, load, scoreOf, DT, costOf, isEndless, nightsOf, SPECIAL, mutScore, mutSum, star3Rule,
} from './sim.js';

export const VERSION = '0.9.0';
// Trial: the first three lands are free; the rest need the full game (test purchase only, no real payment here).
const FREE_MAPS = 3;
const DIFFS = {
  easy: { name: '쉬움', icon: '🌱', desc: '적 45% 적게 · 보스 체력 40% · 별은 1개까지' },
  normal: { name: '보통', icon: '⚔️', desc: '기본' },
  hard: { name: '어려움', icon: '🔥', desc: '적 45% 많이 · 보스 체력 +30% · ★★★ 변이 기준 25%p 낮음' },
};
const PRICE = '₩7,900'; // launch price for this content (about 3 h); DESIGN §7: back to ₩9,900 only once the Unity build reaches 5 h+
import { createRenderer, render, updateCamera, snapCamera, takeEvents, TILT } from './render.js';

const $ = (id) => document.getElementById(id);
const PKEY = 'gg_banner_profile_v1', RKEY = 'gg_banner_run_v1', CKEY = 'gg_banner_ckpt_v1';
// storage may be missing or throw inside sandboxed viewers: never let it break the game
let storeWarned = false;
// a copy in memory keeps resume and checkpoints working for this session even where storage is blocked
const mem = new Map();
const store = {
  get(k) { try { const v = localStorage.getItem(k); if (v !== null) return v; } catch { /* blocked */ } return mem.has(k) ? mem.get(k) : null; },
  set(k, v) {
    mem.set(k, v);
    try { localStorage.setItem(k, v); return true; } catch {
      if (!storeWarned && storageOk) { storeWarned = true; setTimeout(() => tip('⚠️ 저장 공간이 부족해 기록을 저장하지 못했어요', 3), 0); }
      return false;
    }
  },
  del(k) { mem.delete(k); try { localStorage.removeItem(k); } catch { /* blocked */ } },
};
// some embedded viewers block storage entirely: tell the player instead of losing progress silently
const storageOk = (() => { try { localStorage.setItem('gg_t', '1'); const ok = localStorage.getItem('gg_t') === '1'; localStorage.removeItem('gg_t'); return ok; } catch { return false; } })();
const EKEY = 'gg_banner_full_v1'; // purchase lives apart from progress: wiping records keeps it

// ---------- profile ----------
function defaultProfile() {
  return {
    xp: 0, maps: {}, tut: false, hints: {}, last: { map: 0, weapon: 'sword', perks: [], muts: [] },
    set: { vibe: true, shake: true, joy: 'float', left: false, fast: false, big: false, cb: false, lite: false },
    full: false, daily: {}, endless: {},
  };
}
const isObj = (v) => !!v && typeof v === 'object' && !Array.isArray(v);
function cleanProfile(raw) {
  const d = defaultProfile();
  if (!isObj(raw)) return d;
  const p = { ...d, ...raw };
  p.xp = Number.isFinite(+p.xp) && +p.xp >= 0 ? +p.xp : 0;
  p.maps = isObj(p.maps) ? p.maps : {};
  Object.keys(p.maps).forEach((k) => { const m = p.maps[k]; if (!isObj(m)) delete p.maps[k]; else { m.stars = Math.max(0, Math.min(3, m.stars | 0)); m.best = +m.best || 0; m.clears = m.clears | 0; } });
  // keep only known keys with values of the right type: nothing from storage reaches the page as markup
  const nums = (o, keyOk) => { const r = {}; if (isObj(o)) Object.keys(o).forEach((k) => { if (keyOk(k) && Number.isFinite(+o[k])) r[k] = Math.max(0, +o[k]); }); return r; };
  const mapIds = new Set(MAPS.map((m) => m.id));
  Object.keys(p.maps).forEach((k) => { if (!mapIds.has(k)) delete p.maps[k]; });
  p.hints = {}; if (isObj(raw.hints)) Object.keys(raw.hints).forEach((k) => { if (/^[a-z0-9_]{1,24}$/i.test(k)) p.hints[k] = !!raw.hints[k]; });
  p.last = isObj(p.last) ? { ...d.last, ...p.last } : d.last;
  p.last.perks = Array.isArray(p.last.perks) ? p.last.perks.filter((k) => PERKS[k]) : [];
  p.last.muts = Array.isArray(p.last.muts) ? p.last.muts.filter((k) => MUTATORS[k]) : [];
  if (!WEAPONS[p.last.weapon]) p.last.weapon = 'sword';
  if (!['easy', 'normal', 'hard'].includes(p.last.diff)) p.last.diff = 'normal';
  p.last.map = Math.max(0, Math.min(MAPS.length - 1, p.last.map | 0));
  const set = isObj(p.set) ? p.set : {};
  p.set = { ...d.set };
  Object.keys(d.set).forEach((k) => { if (k === 'joy') p.set.joy = set.joy === 'fixed' ? 'fixed' : 'float'; else if (k in set) p.set[k] = !!set[k]; });
  p.tut = !!p.tut; p.full = !!p.full;
  p.daily = nums(p.daily, (k) => /^\d{4}-\d{2}-\d{2}$/.test(k));
  p.endless = nums(p.endless, (k) => mapIds.has(k));
  return p;
}
let profile = defaultProfile();
let profileReset = false;
try { profile = cleanProfile(JSON.parse(store.get(PKEY) || '{}')); } catch { profile = defaultProfile(); profileReset = !!store.get(PKEY); }
if (store.get(EKEY) === '1') profile.full = true;
const saveProfile = () => store.set(PKEY, JSON.stringify(profile));
export function levelOf(xp) { let l = 1; while (l < XP_LEVEL.length && xp >= XP_LEVEL[l]) l++; return l; }
const perkSlots = (lv) => (lv >= 9 ? 3 : lv >= 5 ? 2 : lv >= 2 ? 1 : 0);
const mapCleared = (i) => !!(profile.maps[MAPS[i].id] && profile.maps[MAPS[i].id].stars > 0);
const mapOpen = (i) => i === 0 || mapCleared(i - 1);
const mapPaid = (i) => i < FREE_MAPS || profile.full;

// ---------- state ----------
let st = null;
let paused = true, inRun = false, speed = 1;
let R;
const app = $('app');

function vibe(ms) { if (profile.set.vibe && navigator.vibrate) try { navigator.vibrate(ms); } catch { /* not allowed */ } }

// ---------- input: floating joystick + keyboard ----------
const joy = { id: null, ox: 0, oy: 0, x: 0, y: 0, active: false };
const JR = 58; // px of full deflection
const keys = new Set();
function joyHome() {
  const r = app.getBoundingClientRect();
  const left = profile.set.left;
  if (!left) return { x: 120, y: r.height - 110 };
  const act = $('act').getBoundingClientRect();
  return { x: r.width - 120, y: Math.max(204, (act.height ? act.top : r.height - 110) - 90) }; // below the night button
}
function showJoy(x, y, kx, ky, idle) {
  const j = $('joy');
  j.classList.remove('hidden'); j.classList.toggle('idle', idle);
  j.style.left = x + 'px'; j.style.top = y + 'px';
  $('knob').style.transform = `translate(${kx}px,${ky}px)`;
}
function placeIdleJoy() {
  const h = joyHome();
  showJoy(h.x, h.y, 0, 0, true);
}
app.addEventListener('pointerdown', (e) => {
  if (!inRun || paused) return;
  if (e.target.closest('button') || e.target.closest('#screen')) return;
  if (joy.id !== null) return;
  if (profile.set.joy === 'fixed') {
    const h = joyHome();
    if (Math.hypot(e.clientX - h.x, e.clientY - h.y) > 130) return; // only touches on the stick itself
  }
  joy.id = e.pointerId; joy.active = true;
  if (profile.set.joy === 'fixed') { const h = joyHome(); joy.ox = h.x; joy.oy = h.y; } else {
    const r = app.getBoundingClientRect();
    joy.ox = Math.max(JR + 10, Math.min(r.width - JR - 10, e.clientX));
    joy.oy = Math.max(JR + 10, Math.min(r.height - JR - 10, e.clientY));
  }
  joyMove(e);
  try { app.setPointerCapture(e.pointerId); } catch { /* old browser */ }
});
function joyMove(e) {
  let dx = e.clientX - joy.ox, dy = e.clientY - joy.oy;
  const d = Math.hypot(dx, dy);
  if (d > JR) { dx = dx / d * JR; dy = dy / d * JR; }
  showJoy(joy.ox, joy.oy, dx, dy, false);
  // screen direction -> world direction (undo the tilt so "up on screen" is "up on screen")
  let m = Math.min(1, d / JR);
  const dead = 0.12;
  m = m < dead ? 0 : Math.min(1, (m - dead) / (0.75 - dead));
  if (d < 1) { joy.x = 0; joy.y = 0; return; }
  let wx = dx / d, wy = dy / d / TILT;
  const n = Math.hypot(wx, wy); wx /= n; wy /= n;
  joy.x = wx * m; joy.y = wy * m;
}
app.addEventListener('pointermove', (e) => { if (e.pointerId === joy.id) joyMove(e); });
const joyEnd = (e) => {
  if (e.pointerId !== joy.id) return;
  joy.id = null; joy.active = false; joy.x = 0; joy.y = 0;
  if (inRun) placeIdleJoy();
};
app.addEventListener('pointerup', joyEnd);
app.addEventListener('pointercancel', joyEnd);
window.addEventListener('keydown', (e) => {
  keys.add(e.code);
  if (!inRun) return;
  if (e.code === 'Escape') { paused ? resume() : pause(); }
  if (paused) return;
  if ((e.code === 'Enter' || e.code === 'Space') && e.target && e.target.closest && e.target.closest('button')) return;
  if (e.code === 'Space') { e.preventDefault(); if (st.phase === 'night') doCharge(); else { const first = document.querySelector('#cards .card:not(.no)'); if (first) first.click(); } }
  if (e.code === 'KeyF') doMode();
  if (e.code === 'Enter' && st.phase === 'day') doNight();
  if (/^Digit[1-5]$/.test(e.code)) { const c = document.querySelectorAll('#cards .card')[+e.code.slice(5) - 1]; if (c) c.click(); }
});
window.addEventListener('keyup', (e) => keys.delete(e.code));
function readInput() {
  let x = joy.x, y = joy.y;
  if (!joy.active) {
    const k = (a, b) => keys.has(a) || keys.has(b);
    x = (k('KeyD', 'ArrowRight') ? 1 : 0) - (k('KeyA', 'ArrowLeft') ? 1 : 0);
    y = (k('KeyS', 'ArrowDown') ? 1 : 0) - (k('KeyW', 'ArrowUp') ? 1 : 0);
    const n = Math.hypot(x, y); if (n > 0) { x /= n; y /= n; }
  }
  st.input.x = x; st.input.y = y;
}

// ---------- commands from buttons ----------
function doCmd(c) {
  const r = command(st, c);
  if (r.ok) { vibe(18); lastOpts = null; guideCheck(); } else if (r.why) say(r.why, 1.4);
  return r;
}
function doNight() {
  if (!st || st.phase !== 'day') return;
  if (G.step >= 0 && G.step < 4) { say('먼저 안내를 따라 막사를 지어 보세요', 1.5); return; }
  doCmd({ type: 'night' });
  speed = profile.set.fast ? 2 : 1;
  const sp = st.special && SPECIAL[st.special];
  banner(`${st.night}번째 밤`, sp ? `${sp.icon} ${sp.name}: ${sp.desc}` : (mapOf(st).boss || {})[st.night] ? '거대한 적이 온다!' : '적이 몰려옵니다', 2.6);
  autosave(true);
}
function doMode() { if (!st) return; doCmd({ type: 'mode' }); say(st.order.mode === 'follow' ? '🚩 모든 분대가 다시 영주를 따릅니다' : st.order.held ? `🛡️ 곁에 있던 ${Object.keys(st.order.held).length}개 분대가 깃발을 지키고, 나머지는 영주를 따릅니다` : '🛡️ 군대 전체가 깃발 아래에서 버팁니다(방패를 맞대고 더 세게)', 2.4); }
function doCharge() { const r = doCmd({ type: 'charge' }); if (r.ok) { vibe(40); say(`📯 돌격! ${WEAPONS[st.weapon].skill ? WEAPONS[st.weapon].skill.name : ''}`, 1); } }
// Many phones do not send 'click' for a second finger while the first holds the joystick:
// fire on pointerup over the same button instead, and swallow the click that may follow.
function tap(el, fn) {
  let pid = null;
  let dx0 = 0, dy0 = 0;
  el.addEventListener('pointerdown', (e) => { pid = e.pointerId; dx0 = e.clientX; dy0 = e.clientY; try { el.setPointerCapture(e.pointerId); } catch { /* old */ } });
  el.addEventListener('pointerup', (e) => {
    if (e.pointerId !== pid) return;
    pid = null;
    const r = el.getBoundingClientRect();
    if (e.clientX < r.left - 12 || e.clientX > r.right + 12 || e.clientY < r.top - 12 || e.clientY > r.bottom + 12) return;
    if (Math.hypot(e.clientX - dx0, e.clientY - dy0) > 24) return; // a thumb drag, not a tap
    el._tapAt = performance.now(); safe(fn)(e);
  });
  el.addEventListener('pointercancel', () => { pid = null; });
  el.addEventListener('click', (e) => { if (performance.now() - (el._tapAt || 0) < 600) return; safe(fn)(e); });
}
tap($('nightBtn'), () => doNight());
tap($('modeBtn'), () => doMode());
tap($('chargeBtn'), () => doCharge());
tap($('pauseBtn'), () => pause());
tap($('speedBtn'), () => { profile.set.fast = !profile.set.fast; speed = profile.set.fast && st.phase === 'night' ? 2 : 1; saveProfile(); syncHud(true); });

// ---------- HUD ----------
let lastOpts = '';
let hudCache = {};
function setText(id, t) { if (hudCache[id] !== t) { hudCache[id] = t; $(id).textContent = t; } }
function setHtml(id, t) { if (hudCache[id] !== t) { hudCache[id] = t; $(id).innerHTML = t; } }
function show(id, on) { on = !!on; const el = $(id); if (el.classList.contains('hidden') === on) el.classList.toggle('hidden', !on); }

function syncHud(force) {
  if (force) hudCache = {};
  const map = mapOf(st);
  setText('gold', `🪙 ${Math.floor(st.gold)}`);
  setText('day', `${st.phase === 'night' ? '🌙' : '☀️'} ${st.night}${isEndless(st) ? '' : '/' + map.nights}`);
  const L = st.lord;
  if (L.dead) setText('lord', `⏳ 영주 ${Math.ceil(L.respawnT || 0)}초`);
  else setText('lord', `🐎 ${Math.round(Math.max(0, L.hp) / L.maxHp * 100)}%`);
  $('lord').classList.toggle('low', !L.dead && L.hp < L.maxHp * 0.35);
  $('lord').classList.toggle('dead', !!L.dead);
  const kf = Math.max(0, st.keep.hp / st.keep.maxHp);
  const bar = $('keepbar').firstElementChild;
  const w = `${Math.round(kf * 100)}%`;
  if (bar.style.width !== w) { bar.style.width = w; bar.style.background = kf > 0.5 ? '#58c35a' : kf > 0.25 ? '#e0a33a' : '#e0483a'; }
  setText('army', `👥 ${st.units.length}`);
  const night = st.phase === 'night';
  const guideHidesNight = G.step >= 0 && G.step < 4;
  const nbOn = st.phase === 'day' && !guideHidesNight;
  show('nightBtn', nbOn);
  if (nbOn !== hud.nbOn) { hud.nbOn = nbOn; if (tipT > 0) placeTip(); }
  show('modeBtn', st.units.length > 0 && (night || st.phase === 'day') && !(G.step >= 0 && G.step < GUIDE.length - 1)); // taught after the first-run guide
  show('chargeBtn', night && st.units.length > 0);
  show('speedBtn', night);
  $('speedBtn').classList.toggle('on', !!profile.set.fast);
  // the button names what it will do; its colour shows the current order
  setText('modeIc', st.order.mode === 'follow' ? '🛡️' : '🚩');
  setText('modeTx', st.order.mode === 'follow' ? '여기 지켜라' : '따르라');
  $('modeBtn').classList.toggle('gold', st.order.mode === 'follow');
  const cdMax = (st.perks || []).includes('horn') ? 7 : 14;
  const cd = st.order.chargeCd > 0 ? Math.round(st.order.chargeCd / cdMax * 100) : 0;
  $('chargeBtn').style.setProperty('--p', cd + '%');
  if (st.phase === 'day') {
    const n = st.preview ? st.preview.reduce((a, p) => a + p.list.length, 0) : 0;
    const sp = st.preview && st.preview.special && SPECIAL[st.preview.special];
    const dark = (st.muts || []).includes('dark');
    setText('nightTx', `밤 시작 · ${sp ? sp.icon + ' ' : ''}적 ${dark ? '?' : n}`);
  }
  // build panel
  const o = optionsHere(st);
  const key = o ? JSON.stringify([o.title, o.opts.map((x) => [x.key, x.cost, x.label, x.desc]), o.note, o.kind]) : '';
  if (o && key === lastOpts) {
    // same cards: only affordability may have changed
    const els = $('cards').children;
    o.opts.forEach((op, i) => { const el = els[i]; if (el && el._op) { el._op.ok = op.ok; el._op.cmd = op.cmd; el.classList.toggle('no', !op.ok); } });
  }
  if (key !== lastOpts) {
    lastOpts = key;
    // the cards just changed under the finger: ignore taps for a moment so a double tap cannot buy the next card
    // (only when the same plot's cards changed: walking onto another plot is not a double tap)
    const pid = o && o.plot ? o.plot.id : -1;
    if ($('cards').children.length && pid === lastPlotId) cardLock = performance.now() + 450;
    lastPlotId = pid;
    const show2 = !!o && (o.opts.length || o.note || o.kind === 'locked' || o.kind === 'max');
    show('build', show2);
    if (o) {
      setText('buildTitle', o.title);
      const note = o.note || (o.kind === 'locked' ? '성 앞에 서서 성을 키우세요' : '');
      show('note', !!note); setText('note', note);
      const cards = $('cards'); cards.innerHTML = '';
      o.opts.forEach((op) => {
        const b = document.createElement('button');
        b.className = 'card' + (op.ok ? '' : ' no');
        b.dataset.key = op.key;
        b._op = op;
        b.innerHTML = `<span class="ic">${op.icon}</span><span class="nm">${op.label}</span><span class="ds">${op.desc}</span><span class="co">🪙 ${op.refund ? '+' : ''}${op.cost}</span>`;
        if (op.refund) b.classList.add('sell');
        let armed = false;
        tap(b, () => {
          if (performance.now() < cardLock) return;
          const cur = b._op;
          if (!cur.ok) { say(cur.cost > Math.floor(st.gold) ? `금화 ${cur.cost - Math.floor(st.gold)}개가 더 필요해요` : (cur.why || '지금은 할 수 없어요'), 1.3); return; }
          if (cur.refund && !armed) { armed = true; b.querySelector('.ds').textContent = '한 번 더 누르면 허뭅니다'; b.classList.add('armed'); return; }
          if (doCmd(cur.cmd).ok) cardLock = performance.now() + 450;
        });
        cards.appendChild(b);
      });
      highlightGuide();
    }
  }
  placeBuild();
  // lift the camera so the lord stays above the build cards
  const bv = !$('build').classList.contains('hidden');
  if (bv) {
    const top = $('cards').getBoundingClientRect().top;
    const gb = $('guide').classList.contains('hidden') ? 70 : $('guide').getBoundingClientRect().bottom;
    // lord drawn about 40 px above its feet: put the feet midway between the top box and the cards
    const want = (gb + 72 + top) / 2; // the banner on the lord reaches ~70 px above his feet
    R.offsetY = Math.max(0, Math.min(innerHeight * 0.3, innerHeight / 2 - want));
  } else R.offsetY = 0;
}

let cardLock = 0, lastPlotId = -2;
// Keep the build cards clear of the joystick corner and the action buttons.
function placeBuild() {
  const el = $('build');
  if (el.classList.contains('hidden')) return;
  const W = innerWidth, act = $('act').getBoundingClientRect();
  const n = $('cards').children.length;
  let left = profile.set.left && profile.set.joy === 'fixed' ? 16 : 192; // idle joystick sits bottom-left
  const right = act.width ? act.left - 10 : W - 16;
  // widest card size that fits in one row between the two thumbs
  let cw = 78;
  const big = profile.set.big ? 10 : 0; // large text adds 10 px to each card
  const need = (w) => n * (w + big) + (n - 1) * 8 + ($('cards').querySelector('.sell') ? 10 : 0);
  while (cw > 64 && need(cw) > right - left) cw -= 2;
  // still too wide (large text, small phone): wrap into two rows between the thumbs, never over the joystick corner
  const avail = right - left, wrap = need(cw) > avail;
  const key = `x${Math.round((left + right) / 2)}:${cw}:${wrap ? Math.round(avail) : 0}`;
  const keyB = key + (big ? "b" : "");
  if (el.dataset.pos === keyB) return;
  el.dataset.pos = keyB;
  el.style.setProperty('--cw', cw + 'px');
  const cards = $('cards');
  // too many cards for the gap between the thumbs: one row that scrolls sideways (the cut card shows there is more)
  cards.style.overflowX = wrap ? 'auto' : '';
  cards.style.maxWidth = wrap ? avail + 'px' : '';
  cards.classList.toggle('scroll', wrap);
  el.style.left = Math.round((left + right) / 2) + 'px'; el.style.bottom = '';
}

let tipT = 0; const hud = { nbOn: null };
// One tip line: a lesson (5 s or more) is never overwritten; anything said meanwhile waits its turn.
let tipLesson = false; const tipQ = [];
function tip(text, secs) {
  const el = $('tip');
  if (tipT > 0 && tipLesson && el.textContent !== text) {
    if (!tipQ.some((q) => q[0] === text)) { tipQ.push([text, secs]); if (tipQ.length > 4) tipQ.splice(tipQ.findIndex((q) => q[1] < 5), 1); }
    return;
  }
  tipLesson = secs >= 5;
  el.textContent = text; el.classList.remove('hidden'); el.style.opacity = 1; tipT = secs;
  placeTip();
}
// Feedback on the player's own press: said at once (under a lesson if one is up), never queued behind it,
// and a newer press simply replaces the older answer, so the line never describes a state that is gone.
let tip2T = 0;
// a run ends or starts: no lesson, queue or answer carries over to the next screen
function clearTips() { tipT = 0; tip2T = 0; tipLesson = false; tipQ.length = 0; show('tip', false); show('tip2', false); }
function say(text, secs) {
  if (tipT > 0 && tipLesson && $('tip').textContent !== text) {
    const t2 = $('tip2'); t2.textContent = text; t2.classList.remove('hidden'); tip2T = secs; placeTip(); return;
  }
  tip(text, secs);
}
// the tip sits under the guide box when the guide is showing, else at the top centre
function placeTip() {
  const el = $('tip'), g = $('guide');
  const low = !g.classList.contains('hidden');
  el.classList.toggle('low', low); el.style.maxWidth = '';
  if (low) { const r = g.getBoundingClientRect(); el.style.top = (r.bottom + 8) + 'px'; el.style.left = r.left + 'px'; el.style.transform = 'none'; }
  else { el.style.top = ''; el.style.left = ''; el.style.transform = ''; }
  // never under the night button: slide the line left (and let it wrap less) when it would reach it
  const nb = $('nightBtn');
  if (!nb.classList.contains('hidden') && !el.classList.contains('hidden')) {
    const n = nb.getBoundingClientRect(), r = el.getBoundingClientRect(), lim = n.left - 8;
    if (r.right > lim && r.top < n.bottom + 4) {
      const L0 = low ? r.left : 24;
      el.style.transform = 'none'; el.style.maxWidth = Math.max(180, lim - L0) + 'px'; el.style.left = L0 + 'px';
      el.style.left = Math.max(L0, lim - el.getBoundingClientRect().width) + 'px';
    }
  }
  const t2 = $('tip2');
  if (!t2.classList.contains('hidden')) { const r = el.getBoundingClientRect(); t2.style.top = (r.bottom + 6) + 'px'; t2.style.left = r.left + 'px'; }
}
// 이/가 after a word, by its last syllable
const josa = (w, a, b) => { const c = w.charCodeAt(w.length - 1); return w + (c >= 0xac00 && c <= 0xd7a3 && (c - 0xac00) % 28 ? a : b); };
let bannerT = 0;
function banner(h, p, secs) { setText('bannerH', h); setText('bannerP', p || ''); show('banner', true); bannerT = secs; show('guide', false); }

// ---------- first-run guide ----------
const G = { step: -1, t: 0, hint: null };
const GUIDE = [
  { id: 'move', text: '화면을 누른 채 끌어서 영주를 움직이세요' },
  { id: 'plot', text: '반짝이는 빈 터 위에 멈추세요' },
  { id: 'barracks', text: '⚔️ 막사를 지으세요. 병사가 나옵니다', card: 'barracks' },
  { id: 'farm', text: '🌾 다른 빈 터에 농가를 지으세요. 새벽마다 금화가 들어와요', card: 'farm' },
  { id: 'night', text: '준비되면 🌙 밤 시작! 빨간 깃발 쪽에서 적이 옵니다', btn: 'nightBtn' },
  { id: 'fight', text: '🚩 병사들이 영주를 따릅니다. 적에게 이끌고 가세요(영주는 저절로 벱니다)' },
  { id: 'follow', text: '📯 적 가까이에서 돌격! 병사 전원이 영주와 함께 달려듭니다', btn: 'chargeBtn' },
  { id: 'free', text: '' },
];
function guideStart() {
  if (st.night > 1 || st.plots.some((p) => p.b)) { G.step = -1; show('guide', false); profile.tut = true; saveProfile(); return; } // resumed past the first steps
  G.step = 0; G.t = 0; G.startX = st.lord.x; G.startY = st.lord.y; guideShow(); }
function guideShow() {
  const g = GUIDE[G.step];
  if (!g || !g.text) { show('guide', false); show('hand', false); return; }
  if (bannerT > 0) { show('guide', false); return; } // shown when the banner fades
  $('guide').textContent = g.text; show('guide', true);
  show('hand', g.id === 'move');
  if (g.id === 'move') { const h = joyHome(); const el = $('hand'); el.style.left = (h.x - 10) + 'px'; el.style.top = (h.y - 10) + 'px'; }
  highlightGuide();
  if (tipT > 0) placeTip(); // a tip already up moves under the new guide box
}
function highlightGuide() {
  document.querySelectorAll('.pulse').forEach((el) => el.classList.remove('pulse'));
  const g = GUIDE[G.step];
  if (!g) return;
  if (g.card) { const c = document.querySelector(`#cards .card[data-key="${g.card}"]`); if (c) c.classList.add('pulse'); }
  if (g.btn) $(g.btn).classList.add('pulse');
}
// once the first night has begun the basics are learnt: a defeat or a resume never replays the guide from the start
function guideNext() { G.step++; G.t = 0; guideShow(); if (GUIDE[G.step] && (GUIDE[G.step].id === 'fight' || GUIDE[G.step].id === 'free') && !profile.tut) { profile.tut = true; saveProfile(); } }
function guideCheck() {
  if (G.step < 0 || G.step >= GUIDE.length) return;
  const g = GUIDE[G.step];
  const has = (k) => st.plots.some((p) => p.b && p.b.kind === k);
  const o = optionsHere(st);
  G.hint = null;
  switch (g.id) {
    case 'move': if (Math.hypot(st.lord.x - G.startX, st.lord.y - G.startY) > 2.5) guideNext(); break;
    case 'plot': {
      if (o && o.kind === 'empty') { guideNext(); break; }
      const p = guidePlot(false); if (p) G.hint = { x: p.x, y: p.y, z: 1 };
      break;
    }
    case 'barracks': if (has('barracks')) guideNext(); else if (!o || o.kind !== 'empty') { const p = guidePlot(false); if (p) G.hint = { x: p.x, y: p.y, z: 1 }; } break;
    case 'farm':
      if (has('farm') || st.gold < costOf(st, BUILD.farm.cost[0])) guideNext();
      else if (!o || o.kind !== 'empty') { const p = guidePlot(true); if (p) G.hint = { x: p.x, y: p.y, z: 1 }; }
      break;
    case 'night': if (st.phase === 'night') guideNext(); break;
    case 'fight': if (G.t > 7) guideNext(); break;
    case 'follow': if (st.order.chargeT > 0 || st.phase !== 'night' || st.units.length === 0 || G.t > 20) guideNext(); break;
    default: break;
  }
}
function guidePlot(far) {
  const map = mapOf(st);
  const lane = map.lanes[0].pts; const [ex, ey] = lane[lane.length - 2];
  let best = null, bd = far ? -1 : Infinity;
  for (const p of st.plots) {
    if (p.b || p.ring > 0) continue;
    const d = Math.hypot(p.x - ex, p.y - ey);
    if (far ? d > bd : d < bd) { bd = d; best = p; }
  }
  return best;
}

// Hints about new foes, shown once each.
const FOE_HINT = {
  orcarch: '🏹 오크 궁수는 멀리서 쏩니다. 기병이나 영주로 덮치세요',
  skel: '💀 해골은 화살에 강하고 한 번 다시 일어납니다. 사격장 불화살로 태우세요',
  harpy: '🦅 하피는 날아서 옵니다. 궁수·망루·영주만 맞힐 수 있어요',
  troll: '🧌 트롤은 건물을 부숩니다. 창병·노포·창기병이 잘 듣습니다',
  chief: '👑 트롤 족장이 옵니다! 창병과 노포를 준비하세요',
  dragon: '🐉 드래곤이 깨어났습니다! 궁수를 모으고 망루를 세우세요',
  wraith: '👻 망령 기사는 칼을 흘려 내고 다시 일어납니다. 기병 돌격과 불화살로 막으세요',
  lich: '☠️ 해골 왕이 옵니다! 해골을 불러내니 빨리 쓰러뜨리세요',
};
function foeHint() {
  if (!st.preview || st.phase !== 'day') return;
  const types = new Set(); st.preview.forEach((p) => p.list.forEach((t) => types.add(t)));
  for (const t of types) {
    if (FOE_HINT[t] && !profile.hints[t]) { profile.hints[t] = 1; saveProfile(); tip(FOE_HINT[t], 7); return; }
  }
  if (st.units.length >= 20 && !profile.hints.charge && st.night >= 2) {
    profile.hints.charge = 1; saveProfile(); tip('📯 밤에 돌격을 누르면 따르는 병사가 함께 덮치고 영주 무기 기술이 터집니다', 6); return;
  }
  if (st.night >= 3 && !profile.hints.guard && st.units.length >= 20) {
    profile.hints.guard = 1; saveProfile(); tip('🛡️ 여기 지켜라: 깃발을 꽂으면 곁의 분대(밤에 파란 고리)가 남아 길을 지키고, 나머지는 계속 따릅니다. 성 앞에서 누르면 군대 전체가 버팁니다', 7); return;
  }
  if (st.keep.lv === 1 && st.gold >= costOf(st, KEEP.cost[1]) && !profile.hints.keep && st.night >= 3) {
    profile.hints.keep = 1; saveProfile(); tip('🏰 성 앞에 서면 성을 키울 수 있어요. 새 터가 열립니다', 6);
  }
}

// ---------- run lifecycle ----------
function startRun(mi, opts) {
  st = newRun(mi, { seed: (Date.now() % 100000) + 1, ...opts });
  beginRun();
  checkpoint();
  if (mi === 0 && !profile.tut) guideStart(); else { G.step = -1; show('guide', false); }
  banner(MAPS[mi].name, MAPS[mi].sub, 2.4);
}
let endTimer = 0;
function beginRun() {
  clearTips();
  clearTimeout(endTimer); endTimer = 0; pendingEnd = null;
  inRun = true; paused = false; speed = 1; prevPhase = st.phase; runT0 = performance.now();
  keys.clear();
  try { if (!history.state || !history.state.run) history.pushState({ run: 1 }, ''); } catch { /* sandboxed */ }
  R.fx = [];
  snapCamera(R, st);
  ['hud', 'act'].forEach((id) => show(id, true));
  closeScreen();
  placeIdleJoy();
  syncHud(true);
  foeHint();
}
// up to three checkpoints, one per day start, newest first
function checkpoints() { try { const a = JSON.parse(store.get(CKEY) || '[]'); return Array.isArray(a) ? a.filter((x) => typeof x === 'string') : []; } catch { return []; } }
function checkpoint() { const a = checkpoints(); a.unshift(save(st)); store.set(CKEY, JSON.stringify(a.slice(0, 3))); }
function loadCheckpoint(i) {
  const a = checkpoints();
  for (let k = Math.min(i, a.length - 1); k >= 0; k--) {
    try { const r = load(a[k]); store.set(CKEY, JSON.stringify(a.slice(k))); return r; } catch { /* broken, try newer */ }
  }
  return null;
}
let saveT = 0;
function autosave(force) {
  if (!st || !inRun) return;
  if (!force && saveT > 0) return;
  saveT = 5;
  store.set(RKEY, save(st));
}
function clearRun() { store.del(RKEY); store.del(CKEY); }

let pendingEnd = null;
function pause() {
  if (!inRun || paused || crashed) return;
  // the run just ended: show its result now instead of a pause screen that could skip it
  if (pendingEnd && (st.phase === 'won' || st.phase === 'lost')) { clearTimeout(endTimer); const r = pendingEnd; pendingEnd = null; endRun(r); return; }
  paused = true; autosave(true);
  joy.id = null; joy.x = joy.y = 0;
  pauseScreen();
}
function resume() { if (!inRun) return; paused = false; closeScreen(); placeIdleJoy(); syncHud(true); }
document.addEventListener('visibilitychange', () => { if (document.hidden) pause(); });
window.addEventListener('pagehide', () => autosave(true));
window.addEventListener('blur', () => { keys.clear(); pause(); });
// Android back button / browser back: pause instead of leaving the game
// Back button: pause a running game, step back through menus, never leave the page by accident.
let screenBack = null;
const rearm = () => { try { history.pushState({ g: 1 }, ''); } catch { /* sandboxed */ } };
let exitArmed = -1e9;
window.addEventListener('popstate', () => {
  if (!crashed && !inRun && !screenBack) {
    // title screen: the second back within 2.5 s leaves the game
    if (performance.now() - exitArmed < 2500) { try { history.back(); } catch { /* sandboxed */ } return; }
    exitArmed = performance.now(); rearm(); tip('뒤로 가기를 한 번 더 누르면 나가요', 2.5); return;
  }
  rearm();
  if (crashed) return;
  if (inRun && !paused) pause();
  else if (inRun && paused) resume();
  else if (screenBack) screenBack();
});
rearm();
// Chrome skips history entries added before any user input: add one again on the first touch, so back is caught from then on
addEventListener('pointerdown', () => rearm(), { once: true, capture: true });
// turning the phone upright pauses the game behind the rotate notice
const portrait = matchMedia('(orientation:portrait) and (pointer:coarse)');
const onPortrait = () => { if (portrait.matches) pause(); };
if (portrait.addEventListener) portrait.addEventListener('change', onPortrait); else if (portrait.addListener) portrait.addListener(onPortrait);

// Called the moment a run ends, so closing the app during the end animation loses nothing.
function recordRun(won) {
  const map = mapOf(st);
  const mi = st.mapIndex;
  if (st.daily) { profile.daily[st.daily] = Math.max(profile.daily[st.daily] || 0, scoreOf(st)); }
  if (isEndless(st)) { profile.endless[map.id] = Math.max(profile.endless[map.id] || 0, st.night - 1); }
  const mscore = mutSum(st);
  const score = scoreOf(st);
  let stars = 0;
  if (won && !isEndless(st)) {
    stars = 1;
    if (st.stats.keepMin >= 0.5 && st.diff !== 'easy') stars = 2; // easy caps at one star
    const rule = star3Rule(mi, st.diff);
    if (st.diff !== 'easy' && mscore >= rule.need - 1e-9 && st.stats.keepMin >= rule.keep) stars = 3; // real extra difficulty on this land, and held well
  }
  const xp = Math.round((st.stats.nightsWon * (10 + mi * 4) + st.stats.kills * 0.2 + (won ? 50 * (mi + 1) : 0)) * (1 + mscore));
  const lv0 = levelOf(profile.xp);
  profile.xp += xp;
  const lv1 = levelOf(profile.xp);
  if (!isEndless(st) && !st.daily) {
    const rec = profile.maps[map.id] || { stars: 0, best: 0, clears: 0 };
    rec.stars = Math.max(rec.stars, stars); rec.best = Math.max(rec.best, score); if (won) rec.clears = (rec.clears || 0) + 1;
    profile.maps[map.id] = rec;
  }
  saveProfile();
  if (won) clearRun(); else store.del(RKEY);
  return { won, score, stars, xp, lv0, lv1, map, mi };
}
function endRun(r) {
  inRun = false; paused = true; clearTips();
  ['hud', 'act', 'build', 'joy', 'guide', 'tip', 'tip2', 'hand', 'nightBtn'].forEach((id) => show(id, false)); tip2T = 0;
  resultScreen(r);
}

// ---------- screens ----------
function openScreen(html) { const s = $('screen'); s.innerHTML = html; s.classList.remove('hidden'); show('joy', false); show('build', false); show('nightBtn', false); hudCache = {}; }
function closeScreen() { $('screen').classList.add('hidden'); $('screen').innerHTML = ''; }
const btn = (id, label, cls = '') => `<button class="btn ${cls}" id="${id}">${label}</button>`;
function on(id, fn) { const el = $(id); if (el) el.onclick = safe(fn); }

function titleScreen() {
  inRun = false; paused = true; clearTips();
  clearTimeout(endTimer); endTimer = 0;
  ['hud', 'act', 'build', 'joy', 'guide', 'hand', 'banner', 'tip', 'tip2'].forEach((id) => show(id, false)); tip2T = 0;
  const runJson = store.get(RKEY);
  let cont = null;
  if (runJson) { try { cont = load(runJson); } catch { cont = null; store.del(RKEY); } }
  // no live save but a morning checkpoint (after a crash): offer that morning
  if (!cont) { const ck = checkpoints(); if (ck.length) { try { cont = load(ck[0]); cont.fromCk = true; } catch { cont = null; } } }
  screenBack = null;
  const lv = levelOf(profile.xp);
  const contLabel = cont ? `이어하기 · ${MAPS[cont.mapIndex].name} ${cont.night}${cont.fromCk ? '번째 낮부터' : '밤'}${cont.mode === 'endless' ? ' (끝없는 밤)' : ''}` : '';
  openScreen(`<div class="panel title">
    <h1>영주의 깃발</h1>
    <p>낮에는 성을 키우고, 밤에는 내가 키운 군대를 이끌고 싸운다</p>
    <div class="row">
      ${cont ? btn('bCont', contLabel, 'pri') : ''}
      ${btn('bPlay', profile.tut ? '영지 고르기' : '시작하기', cont ? '' : 'pri')}
      ${btn('bSet', '설정')}${btn('bInfo', '정보')}
    </div>
    <p class="meta">영주 ${lv}레벨 · 별 ${Object.values(profile.maps).reduce((a, m) => a + (m.stars || 0), 0)}/${MAPS.length * 3}${profile.full ? ' · 정식판' : ' · 체험판'}</p>
    ${storageOk ? '' : '<p class="warn">⚠️ 이 화면에서는 기록을 기기에 저장할 수 없어요. 켜 둔 동안은 이어하기가 되지만, 껐다 켜면 처음부터 시작합니다.</p>'}
    ${profileReset ? '<p class="warn">⚠️ 저장된 기록이 손상되어 새로 시작합니다.</p>' : ''}
  </div>`);
  on('bCont', () => { goFull(); st = cont; beginRun(); if (st.mapIndex === 0 && !profile.tut) guideStart(); else { G.step = -1; show('guide', false); } });
  let sure = false;
  on('bPlay', () => {
    goFull();
    if (!profile.tut) {
      if (cont && !sure) { sure = true; $('bPlay').textContent = '진행 중인 판이 지워져요. 한 번 더 누르기'; return; }
      clearRun(); startRun(0, { weapon: 'sword', perks: [], muts: [] }); return;
    }
    mapScreen();
  });
  on('bSet', () => settingsScreen(titleScreen));
  on('bInfo', () => infoScreen(titleScreen));
}

function infoScreen(back) {
  openScreen(`<div class="panel">
    <h2>정보</h2>
    <div class="stat"><span>판</span><span>${VERSION}</span>
      <span>저장</span><span>${storageOk ? '기록은 이 기기의 브라우저에만 저장됩니다. 서버로 보내는 정보는 없습니다.' : '이 화면에서는 저장이 막혀 있어 기록이 남지 않습니다.'}</span>
      <span>광고·추적</span><span>없음</span>
      <span>만든 곳</span><span>GG전쟁게임</span>
      <span>문의</span><span>스토어 판매 페이지에 적힌 개발자 연락처</span>
      <span>그림·소리</span><span>도형으로 그렸고 소리는 아직 없습니다</span></div>
    <h3>조작</h3>
    <p class="sub">화면 아무 곳이나 누르고 끌면 영주가 움직입니다 · 빈 터에 멈추면 지을 것이 나옵니다 · 성 앞에 서면 성을 키웁니다<br>
    밤: 🚩 따르라 / 🛡️ 지켜라 · 📯 돌격(무기 기술) · 키보드: 방향키로 이동, 스페이스 돌격, 엔터 밤 시작</p>
    <div class="row act">${btn('bBack', '돌아가기', 'pri')}${btn('bPriv', '개인정보 처리방침')}</div>
  </div>`);
  screenBack = back;
  on('bBack', back);
  on('bPriv', () => privacyScreen(() => infoScreen(back)));
}

function privacyScreen(back) {
  openScreen(`<div class="panel">
    <h2>개인정보 처리방침</h2>
    <p class="sub">「영주의 깃발」은 이름, 연락처, 위치, 기기 식별자 같은 개인정보를 모으지 않습니다. 광고와 분석 도구도 쓰지 않습니다.</p>
    <p class="sub">게임 진행 기록(레벨·별·설정·진행 중인 판)은 이 기기의 브라우저 저장소에만 남고 어디로도 보내지지 않습니다. 설정의 「기록 지우기」나 브라우저 데이터 삭제로 언제든 지울 수 있습니다.</p>
    <p class="sub">정식판 구매 여부도 이 기기에만 기록됩니다. 실제 출시판에서는 스토어(구글 플레이·앱스토어)의 구매 기록으로 복원합니다.</p>
    <p class="sub">처리자: GG전쟁게임 · 문의: 스토어 판매 페이지에 적힌 개발자 연락처 · 시행일: 2026년 12월 16일. 바뀌면 이 화면과 스토어 페이지에 알립니다.</p>
    <div class="row act">${btn('bBack', '돌아가기', 'pri')}</div>
  </div>`);
  screenBack = back;
  on('bBack', back);
}

// Test-only purchase: there is no payment in this build. It only flips a flag so the trial boundary can be tried.
function purchaseScreen(back) {
  screenBack = back;
  openScreen(`<div class="panel">
    <h2>정식판</h2>
    <p class="sub">체험판에서는 앞의 영지 ${FREE_MAPS}곳과 오늘의 도전을 할 수 있습니다. 정식판은 <b>${PRICE}</b> 한 번으로 영지 ${MAPS.length}곳(${MAPS.reduce((a, m) => a + m.nights, 0)}밤) 모두와 끝없는 밤이 열립니다. 지금까지의 레벨·별은 그대로 이어집니다. 광고와 추가 결제는 없습니다.</p>
    <div class="wave">${MAPS.slice(FREE_MAPS).map((m) => `<div>🛒 ${m.name} · ${m.sub}</div>`).join('')}</div>
    <p class="sub" style="font-size:14px">환불(청약철회)은 구매한 스토어(구글 플레이·앱 스토어)의 환불 정책과 절차로 요청할 수 있습니다.</p>
    <div class="testpay">⚠ 시험용 화면입니다. 실제 결제는 일어나지 않습니다.</div>
    <div class="row act">${btn('bBuy', '정식판 열기 (시험)', 'pri')}${btn('bRestore', '구매 복원 (시험)')}${btn('bBack', '돌아가기')}</div>
  </div>`);
  const unlock = (msg) => { profile.full = true; store.set(EKEY, '1'); saveProfile(); tip(msg, 2); back(); };
  on('bBuy', () => unlock('정식판이 열렸습니다 (시험)'));
  on('bRestore', () => unlock('구매를 복원했습니다 (시험)'));
  on('bBack', back);
}

function goFull() {
  const el = document.documentElement;
  if (!document.fullscreenElement && el.requestFullscreen && matchMedia('(pointer:coarse)').matches) {
    el.requestFullscreen({ navigationUI: 'hide' }).then(() => {
      if (screen.orientation && screen.orientation.lock) screen.orientation.lock('landscape').catch(() => {});
    }).catch(() => {});
  }
}

// Starting a new run over a saved one asks for a second tap first.
function needSure(id) {
  const el = $(id);
  if (!store.get(RKEY) || el.dataset.sure) return false;
  el.dataset.sure = '1'; el.textContent = '진행 중인 판이 지워져요. 한 번 더 누르기';
  return true;
}
// Today's challenge: same land, weapon and twists for everyone on the same date.
function dailyOf(date = new Date()) {
  const key = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
  let h = 2166136261; for (const c of key) { h ^= c.charCodeAt(0); h = Math.imul(h, 16777619) >>> 0; }
  const r = (n) => { h = Math.imul(h ^ (h >>> 15), 2246822519) >>> 0; return h % n; };
  const pick = r(MAPS.length);
  const map = profile.full ? pick : pick % FREE_MAPS; // trial players get one of the free lands
  const weapons = Object.keys(WEAPONS);
  const muts = Object.keys(MUTATORS).filter((k) => k !== 'dark' && k !== 'greedy');
  const m1 = muts[r(muts.length)]; let m2 = muts[r(muts.length)]; if (m2 === m1) m2 = muts[(muts.indexOf(m1) + 1) % muts.length];
  return { key, map, weapon: weapons[r(weapons.length)], muts: [m1], seed: (h % 99991) + 1 };
}

let sel = { map: 0, mode: 'campaign' };
function mapScreen() {
  const lv = levelOf(profile.xp);
  sel.map = Math.min(profile.last.map || 0, MAPS.length - 1);
  if (!mapOpen(sel.map)) sel.map = 0;
  sel.mode = 'campaign';
  const next = XP_LEVEL[lv] ?? XP_LEVEL[XP_LEVEL.length - 1];
  const prev = XP_LEVEL[lv - 1];
  const f = lv >= XP_LEVEL.length ? 1 : (profile.xp - prev) / (next - prev);
  const endlessOpen = mapCleared(2);
  screenBack = titleScreen;
  const d = dailyOf();
  openScreen(`<div class="panel">
    <h2>영지 고르기</h2>
    <p class="sub">영주 ${lv}레벨${lv < XP_LEVEL.length ? ` · 다음 레벨까지 ${next - profile.xp}` : ''}</p><div class="xp"><i style="width:${Math.round(f * 100)}%"></i></div>
    <div class="row modes" style="margin:4px 0 10px">
      <button class="chip mode on" data-m="campaign"><span class="ic">🏰</span><span class="tx"><b>영지 지키기</b><span>정해진 밤을 모두 버티면 승리</span></span></button>
      <button class="chip mode ${endlessOpen ? '' : 'lock'}" data-m="endless"><span class="ic">♾️</span><span class="tx"><b>${endlessOpen && !profile.full ? '🛒 ' : ''}끝없는 밤</b><span>${endlessOpen ? '쓰러질 때까지 점점 강해지는 밤' : '세 번째 영지를 지키면 열림'}</span></span></button>
      <button class="chip mode ${endlessOpen ? '' : 'lock'}" data-m="daily"><span class="ic">📅</span><span class="tx"><b>오늘의 도전</b><span>${endlessOpen ? `${MAPS[d.map].name} · ${WEAPONS[d.weapon].name} · ${d.muts.map((k) => MUTATORS[k].icon + MUTATORS[k].name).join(', ')}${profile.daily[d.key] ? ` · 최고 ${profile.daily[d.key]}` : ''}` : '세 번째 영지를 지키면 열림'}</span></span></button>
    </div>
    <div class="mapsWrap"><div class="maps" id="mapList">${MAPS.map((m, i) => {
      const rec = profile.maps[m.id];
      const open = mapOpen(i), paid = mapPaid(i);
      return `<button class="map ${open && paid ? '' : 'lock'} ${i === sel.map ? 'sel' : ''}" data-i="${i}">
        <b>${!paid ? '🛒 ' : open ? '' : '🔒 '}${m.name}</b><span>${m.sub}</span><span>${m.nights}밤${profile.endless[m.id] ? ` · 끝없는 밤 최고 ${profile.endless[m.id]}` : ''}</span>
        <span class="st">${'★'.repeat(rec ? rec.stars : 0)}${'☆'.repeat(3 - (rec ? rec.stars : 0))}</span></button>`;
    }).join('')}</div><div class="more" id="mapMore">▼ 영지 더 보기</div></div>
    <div class="row act" style="margin-top:14px">${btn('bBack', '뒤로')}${btn('bNext', '준비하기', 'pri')}</div>
  </div>`);
  // scroll cue when not every land fits on a short screen
  const scr = $('screen'), more = $('mapMore');
  const cue = () => { const last = $('mapList').lastElementChild.getBoundingClientRect(); more.classList.toggle('hidden', last.bottom <= innerHeight - 4); };
  scr.onscroll = cue; requestAnimationFrame(cue);
  more.onclick = () => $('mapList').lastElementChild.scrollIntoView({ behavior: 'smooth', block: 'end' });
  document.querySelectorAll('.map').forEach((el) => {
    el.onclick = () => {
      const i = +el.dataset.i;
      if (sel.mode === 'daily') { sel.mode = 'campaign'; document.querySelectorAll('.chip.mode').forEach((q) => q.classList.toggle('on', q.dataset.m === 'campaign')); document.querySelectorAll('.map').forEach((q) => q.classList.remove('dim')); }
      if (!mapPaid(i)) { purchaseScreen(mapScreen); return; }
      if (!mapOpen(i)) { tip('앞 영지를 지켜내면 열립니다', 1.5); return; }
      sel.map = i; document.querySelectorAll('.map').forEach((q) => q.classList.toggle('sel', q === el));
    };
  });
  document.querySelectorAll('.chip.mode').forEach((el) => {
    el.onclick = () => {
      if (el.classList.contains('lock')) { tip('세 번째 영지 「' + MAPS[2].name + '」을 지키면 열립니다', 1.6); return; }
      if (!profile.full && el.dataset.m === 'endless') { purchaseScreen(mapScreen); return; }
      sel.mode = el.dataset.m; document.querySelectorAll('.chip.mode').forEach((q) => q.classList.toggle('on', q === el));
      $('bNext').textContent = sel.mode === 'daily' ? '바로 출정' : '준비하기';
      // the daily picks its own land: show that one, dim the rest
      document.querySelectorAll('.map').forEach((q) => {
        q.classList.toggle('sel', sel.mode === 'daily' ? +q.dataset.i === d.map : +q.dataset.i === sel.map);
        q.classList.toggle('dim', sel.mode === 'daily' && +q.dataset.i !== d.map);
      });
    };
  });
  on('bBack', titleScreen);
  on('bNext', () => {
    if (sel.mode === 'daily') { if (needSure('bNext')) return; clearRun(); startRun(d.map, { weapon: d.weapon, perks: [], muts: d.muts, seed: d.seed, daily: d.key }); return; }
    loadoutScreen();
  });
}

function loadoutScreen() {
  const lv = levelOf(profile.xp);
  const L = profile.last;
  L.map = sel.map;
  if (!WEAPONS[L.weapon] || WEAPONS[L.weapon].unlock > lv) L.weapon = 'sword';
  L.perks = (L.perks || []).filter((p) => PERKS[p] && PERKS[p].unlock <= lv).slice(0, perkSlots(lv));
  L.muts = (L.muts || []).filter((m) => MUTATORS[m] && MUTATORS[m].unlock <= lv);
  if (!DIFFS[L.diff]) L.diff = 'normal';
  screenBack = mapScreen;
  const slots = perkSlots(lv);
  const chip = (group, k, d, onn, locked) => `<button class="chip ${onn ? 'on' : ''} ${locked ? 'lock' : ''}" data-g="${group}" data-k="${k}">
     <span class="ic">${locked ? '🔒' : d.icon}</span><span class="tx"><b>${d.name}</b><span>${locked ? `${d.unlock}레벨에 열림` : d.desc}</span></span></button>`;
  // the ★★★ rule of this land, and how far the chosen mutators are from it
  const s3Text = () => { const r = star3Rule(sel.map, L.diff), m = L.muts.reduce((a, k) => a + mutScore(sel.map, k), 0);
    return sel.mode === 'endless' ? '끝없는 밤은 별 대신 버틴 밤 수를 기록합니다' : L.diff === 'easy' ? '🌱 쉬움은 별 1개까지' : `★★★ 조건: 변이 +${Math.round(r.need * 100)}% 이상 켜고 성 체력이 판 내내 ${Math.round(r.keep * 100)}% 아래로 안 내려감 · 지금 +${Math.round(m * 100)}%${m >= r.need - 1e-9 ? ' ✔' : ''}`; };
  const render2 = () => {
    openScreen(`<div class="panel">
      <h2>${MAPS[sel.map].name}${sel.mode === 'endless' ? ' · 끝없는 밤' : ''}</h2><p class="sub">${MAPS[sel.map].sub} · ${sel.mode === 'endless' ? '쓰러질 때까지' : MAPS[sel.map].nights + '밤'}</p>
      <h3>난이도</h3><div class="chips">${Object.entries(DIFFS).map(([k, d]) => `<button class="chip ${L.diff === k ? 'on' : ''}" data-g="d" data-k="${k}"><span class="ic">${d.icon}</span><span class="tx"><b>${d.name}</b><span>${d.desc}</span></span></button>`).join('')}</div>
      <h3>영주 무기</h3><div class="chips">${Object.entries(WEAPONS).map(([k, d]) => chip('w', k, d, L.weapon === k, d.unlock > lv)).join('')}</div>
      <h3>특성 (${L.perks.length}/${slots})${slots === 0 ? ' · 2레벨부터' : ''}</h3><div class="chips">${Object.entries(PERKS).map(([k, d]) => chip('p', k, d, L.perks.includes(k), d.unlock > lv)).join('')}</div>
      <h3>변이 (켜면 어려워지고 점수·경험치 증가)</h3><p class="sub" id="s3rule">${s3Text()}</p><div class="chips">${Object.entries(MUTATORS).map(([k, d]) => { const v = mutScore(sel.map, k); return chip('m', k, { ...d, desc: `${d.desc} · +${Math.round(v * 100)}%${v < d.score ? ' (이 영지엔 약함)' : ''}` }, L.muts.includes(k), d.unlock > lv); }).join('')}</div>
      <div class="row act" style="margin-top:14px">${btn('bBack', '뒤로')}${btn('bGo', '출정', 'pri')}</div>
    </div>`);
    document.querySelectorAll('.chip').forEach((el) => {
      el.onclick = () => {
        if (el.classList.contains('lock')) return;
        const g = el.dataset.g, k = el.dataset.k;
        if (g === 'w') L.weapon = k;
        if (g === 'd') L.diff = k;
        if (g === 'p') {
          if (L.perks.includes(k)) L.perks = L.perks.filter((x) => x !== k);
          else if (L.perks.length < slots) L.perks.push(k);
          else if (slots) { L.perks.shift(); L.perks.push(k); }
        }
        if (g === 'm') L.muts = L.muts.includes(k) ? L.muts.filter((x) => x !== k) : [...L.muts, k];
        saveProfile(); const y = $('screen').firstElementChild.scrollTop; render2(); $('screen').firstElementChild.scrollTop = y;
      };
    });
    on('bBack', mapScreen);
    on('bGo', () => {
      if (needSure('bGo')) return; saveProfile(); clearRun(); startRun(sel.map, { diff: L.diff || 'normal', weapon: L.weapon, perks: [...L.perks], muts: [...L.muts], mode: sel.mode === 'endless' ? 'endless' : 'campaign' }); });
  };
  render2();
}

function waveHtml() {
  if (!st.preview) return '';
  const map = mapOf(st);
  if ((st.muts || []).includes('dark')) return '<div class="wave">🌑 그믐밤: 어떤 적이 어느 길로 올지 보이지 않습니다</div>';
  return `<div class="wave">${st.preview.map((p) => {
    const c = {}; p.list.forEach((t) => { c[t] = (c[t] || 0) + 1; });
    return `<div><b>${map.lanes[p.lane].name}</b> ${Object.entries(c).map(([t, n]) => `${ENEMY[t].icon}${ENEMY[t].name} ${n}<small> (→${ENEMY[t].vs})</small>`).join(' · ')}</div>`;
  }).join('')}${st.preview.hpMul > 1.05 ? `<div>💪 오늘 밤 적은 단단합니다: 체력 ×${st.preview.hpMul.toFixed(1)}</div>` : ''}</div>`;
}

function pauseScreen() {
  const map = mapOf(st);
  const cks = checkpoints().length;
  openScreen(`<div class="panel">
    <h2>일시정지</h2><p class="sub">${map.name} · ${st.night}${isEndless(st) ? '' : '/' + map.nights}밤 · ${st.phase === 'night' ? '밤' : '낮'} · ${WEAPONS[st.weapon].icon} ${WEAPONS[st.weapon].name}${st.perks.length ? ' · ' + st.perks.map((k) => PERKS[k].icon).join('') : ''}${st.muts.length ? ' · ' + st.muts.map((k) => MUTATORS[k].icon).join('') : ''}</p>
    <h3>${st.phase === 'night' ? '오늘 밤 적' : '다가오는 밤의 적'}</h3>${waveHtml()}
    <h3>조작</h3><p class="sub" style="margin:0">화면을 누르고 끌면 이동 · 빈 터에 멈추면 건설 · 🚩 따르라 / 🛡️ 지켜라 · 📯 돌격(${WEAPONS[st.weapon].skill ? WEAPONS[st.weapon].skill.name : ''})</p>
    <div class="row act" style="margin-top:14px">${btn('bRes', '계속하기', 'pri')}${cks ? btn('bRetry', '이 낮부터 다시') : ''}${cks > 1 ? btn('bRetry2', '하루 전으로') : ''}${G.step >= 0 && G.step < GUIDE.length - 1 ? btn('bSkip', '안내 끄기') : ''}${btn('bSet', '설정')}${btn('bQuit', '나가기')}</div>
  </div>`);
  on('bRes', resume);
  on('bSkip', () => { G.step = -1; G.hint = null; show('guide', false); show('hand', false); profile.tut = true; saveProfile(); resume(); });
  const retry = (id, i, label) => {
    let sure = false;
    on(id, () => {
      if (!sure) { sure = true; $(id).textContent = '한 번 더 누르면 되돌립니다'; return; }
      const ck = loadCheckpoint(i);
      if (!ck) { tip('되돌릴 기록이 없어요', 1.5); return; }
      st = ck; G.step = -1; show('guide', false); beginRun(); tip(label, 1.6);
    });
  };
  retry('bRetry', 0, '이 낮부터 다시 시작합니다');
  retry('bRetry2', 1, '하루 전 낮부터 다시 시작합니다');
  on('bSet', () => settingsScreen(pauseScreen));
  on('bQuit', () => { autosave(true); inRun = false; titleScreen(); });
}

function settingsScreen(back) {
  const s = profile.set;
  const row = (k, label, a, b) => `<div class="toggle"><span>${label}</span><button class="btn ${s[k] === a[0] ? 'pri' : ''}" data-k="${k}" data-v="${a[0]}">${a[1]}</button><button class="btn ${s[k] === b[0] ? 'pri' : ''}" data-k="${k}" data-v="${b[0]}">${b[1]}</button></div>`;
  openScreen(`<div class="panel">
    <h2>설정</h2>
    ${row('joy', '조이스틱', ['float', '누른 곳에'], ['fixed', '고정'])}
    ${row('left', '조이스틱 위치(고정일 때)', [false, '왼쪽'], [true, '오른쪽'])}
    ${row('vibe', '진동', [true, '켬'], [false, '끔'])}
    ${row('shake', '화면 흔들림', [true, '켬'], [false, '끔'])}
    ${row('fast', '밤 2배속', [false, '끔'], [true, '켬'])}
    ${row('big', '글자 크기', [false, '보통'], [true, '크게'])}
    ${row('cb', '적 표시 강조(색약)', [false, '끔'], [true, '켬'])}
    ${row('lite', '간단한 그리기', [false, '자동'], [true, '항상'])}
    <div class="row act setfoot">${btn('bBack', '돌아가기', 'pri')}${btn('bReset', '기록 지우기', 'danger')}</div>
  </div>`);
  screenBack = back;
  document.querySelectorAll('.toggle .btn').forEach((el) => {
    el.onclick = () => {
      const v = el.dataset.v; s[el.dataset.k] = v === 'true' ? true : v === 'false' ? false : v;
      saveProfile(); applySettings(); settingsScreen(back);
    };
  });
  on('bBack', back);
  let sure = false;
  on('bReset', () => {
    if (!sure) { sure = true; $('bReset').textContent = '레벨·별이 모두 지워져요. 한 번 더 누르기'; return; }
    store.del(PKEY); clearRun(); profile = defaultProfile(); profile.full = store.get(EKEY) === '1'; applySettings(); titleScreen();
  });
}

function resultScreen(r) {
  const unlocks = [];
  for (let l = r.lv0 + 1; l <= r.lv1; l++) {
    Object.values(WEAPONS).forEach((d) => { if (d.unlock === l) unlocks.push(`${d.icon} 무기 ${d.name}`); });
    Object.values(PERKS).forEach((d) => { if (d.unlock === l) unlocks.push(`${d.icon} 특성 ${d.name}`); });
    Object.values(MUTATORS).forEach((d) => { if (d.unlock === l) unlocks.push(`${d.icon} 변이 ${d.name}`); });
    if (perkSlots(l) > perkSlots(l - 1)) unlocks.push('📜 특성 칸 +1');
  }
  const nextMap = r.won && !isEndless(st) && !st.daily && r.mi + 1 < MAPS.length && mapPaid(r.mi + 1) ? MAPS[r.mi + 1] : null;
  const trialEnd = r.won && !profile.full && r.mi + 1 === FREE_MAPS;
  openScreen(`<div class="panel">
    <h2>${r.won ? '🏆 영지를 지켜냈습니다' : isEndless(st) ? '🌙 끝없는 밤이 끝났습니다' : '🔥 성이 무너졌습니다'}</h2>
    ${trialEnd ? `<div class="testpay" style="background:#3c3216;border-color:#ffd34d">체험판의 마지막 영지를 지켜냈습니다! 정식판(${PRICE})에서 영지 ${MAPS.length - FREE_MAPS}곳·끝없는 밤이 이어지고, 지금의 레벨·별은 그대로 남습니다.</div>` : ''}
    <p class="sub">${r.map.name} · ${isEndless(st) ? `끝없는 밤 ${st.night - 1}밤 버팀${profile.endless[r.map.id] === st.night - 1 ? ' · 최고 기록!' : ''}` : r.won ? `${r.map.nights}밤 모두 버팀` : `${st.night}번째 밤`}${st.daily ? ' · 오늘의 도전' : ''}</p>
    ${r.won ? `<div style="font-size:34px;color:#ffd34d;letter-spacing:4px">${'★'.repeat(r.stars)}${'☆'.repeat(3 - r.stars)}</div>
      <p class="sub">${st.diff === 'easy' ? '🌱 쉬움에서는 별이 1개까지입니다. 보통으로 지키면 ★★ 이상을 받을 수 있어요.' : (() => { const q = star3Rule(r.mi, st.diff); return `★ 지켜냄 · ★★ 성 체력 판 내내 절반 이상 · ★★★ 이 영지에서 변이 +${Math.round(q.need * 100)}% 이상 켜고 성 체력을 판 내내 ${Math.round(q.keep * 100)}% 이상 지킴 (이번 판 +${Math.round(mutSum(st) * 100)}%)`; })()}</p>` : ''}
    <div class="stat"><span>처치</span><span>${st.stats.kills}</span><span>최대 병력</span><span>${st.stats.maxArmy || st.units.length}</span><span>끝까지 함께한 병사</span><span>${st.units.length}</span><span>전사한 병사</span><span>${st.stats.fallen || 0}</span>
      <span>무너진 건물</span><span>${st.stats.lost}</span><span>점수</span><span>${r.score}</span>
      <span>고참 승급</span><span>${st.stats.vets || 0}</span>
      <span>경험치</span><span>+${r.xp}${r.lv1 > r.lv0 ? ` · 영주 ${r.lv1}레벨!` : ''}</span></div>
    ${!r.won && !isEndless(st) ? `<p class="sub">${defeatTip()}</p>` : ''}
    ${unlocks.length ? `<h3>새로 열림</h3><div class="wave">${unlocks.map((u) => `<div>${u}</div>`).join('')}</div>` : ''}
    ${nextMap ? `<p class="sub" style="margin-top:10px">새 영지 열림: <b>${nextMap.name}</b></p>` : ''}

    <div class="row act" style="margin-top:14px">
      ${!r.won && !isEndless(st) && checkpoints().length ? btn('bRetry', '이 낮부터 다시', 'pri') : ''}
      ${trialEnd ? btn('bBuy', '정식판 보기', 'pri') : ''}
      ${btn('bMaps', nextMap ? '다음 영지로' : '영지 고르기', r.won && !trialEnd ? 'pri' : '')}
    </div>
  </div>`);
  on('bRetry', () => {
    const ck = loadCheckpoint(0);
    if (!ck) { mapScreen(); return; }
    st = ck; G.step = -1; beginRun(); tip('낮부터 다시 시작합니다', 1.5);
  });
  on('bMaps', () => { if (nextMap) profile.last.map = r.mi + 1; saveProfile(); mapScreen(); });
  on('bBuy', () => purchaseScreen(mapScreen));
  screenBack = mapScreen;
}

// One concrete hint after a loss, from what went wrong.
function defeatTip() {
  const kinds = {}; st.plots.forEach((p) => { if (p.b) kinds[p.b.kind] = (kinds[p.b.kind] || 0) + 1; });
  if (!kinds.farm) return '💡 농가가 없으면 금화가 모자랍니다. 첫 낮에 농가를 하나 지어 보세요.';
  if (st.order.mode === 'guard') return '💡 깃발 아래에 남은 분대만으로는 다른 길을 막지 못합니다. 영주와 함께 나가는 분대를 남겨 두거나 🚩 따르라로 다시 모아 보세요.';
  if (st.units.length + st.stats.lost < 20 && st.night >= 3) return '💡 병사가 적습니다. 막사·사격장을 더 짓고 올려 보세요.';
  if (st.keep.lv === 1 && st.night >= 4) return '💡 성 앞에 서서 성을 키우면 새 터가 열리고 수입이 늘어요.';
  if (st.stats.lordDeaths >= 3) return '💡 영주가 자주 쓰러졌습니다. 🚩 따르라로 병사를 곁에 두고 싸워 보세요.';
  if (st.diff !== 'easy' && (profile.maps[mapOf(st).id] || {}).clears === undefined && st.night >= 3) return '💡 이 영지가 버겁다면 준비 화면에서 🌱 쉬움으로 골라 보세요. 적이 45% 적고 보스 체력이 40%입니다.';
  return '💡 일시정지 화면에 다음 밤 적과 맞서기 좋은 병사(→)가 적혀 있어요. 그 병사의 건물을 올려 보세요.';
}
function applySettings() {
  R.settings.shake = profile.set.shake; R.settings.cb = profile.set.cb;
  R.lite = !!profile.set.lite; slowSecs = 0;
  document.documentElement.classList.toggle('bigtext', !!profile.set.big);
}

// ---------- loop ----------
let acc = 0, last = performance.now(), prevPhase = '';
let fpsN = 0, fpsT = 0;
window.__perf = { fps: 0, frames: [], sim: 0, draw: 0 };
let crashed = false, slowSecs = 0, runT0 = 0;
function frame(now) {
  requestAnimationFrame(frame);
  if (crashed) return;
  try { tick(now); } catch (err) { crash(err); }
}
// errors in the game's own loop and buttons end the run safely on the last morning checkpoint.
// Errors from anything else on the page (in-app browsers, translators) are only logged: they must not erase a run.
function safe(fn) { return (...a) => { try { return fn(...a); } catch (err) { if (inRun) crash(err); else console.error(err); } }; }
window.addEventListener('error', (e) => { console.error('page error (ignored)', e.message); });
function crash(err) {
  {
    if (crashed) return;
    crashed = true; inRun = false; paused = true;
    store.del(RKEY); // the live state may be what broke; the morning checkpoints stay
    // broke again within a minute of starting: the newest checkpoint itself may be bad, drop it
    if (performance.now() - runT0 < 60000) { const a = checkpoints(); a.shift(); store.set(CKEY, JSON.stringify(a)); }
    console.error(err);
    openScreen(`<div class="panel"><h2>문제가 생겼어요</h2><p class="sub">이번 낮이 시작될 때의 기록은 남아 있습니다. 다시 불러오면 그 낮부터 이어서 할 수 있어요.</p>
      <div class="row act">${btn('bReload', '다시 불러오기', 'pri')}</div></div>`);
    on('bReload', () => location.reload());
  }
}
function tick(now) {
  const dt = Math.min(0.1, Math.max(0, (now - last) / 1000)); last = now;
  fpsN++; fpsT += dt;
  if (fpsT >= 1) {
    window.__perf.fps = fpsN / fpsT; fpsN = 0; fpsT = 0;
    // slow phone: after 3 slow seconds in a battle, draw more simply (sticky for this session)
    if (inRun && !paused && window.__perf.fps < 45) slowSecs++; else slowSecs = 0;
    if (slowSecs >= 3 && !R.lite) { R.lite = true; }
  }
  if (st) {
    if (inRun && !paused) {
      readInput();
      acc += dt * (st.phase === 'night' ? speed : 1);
      let n = 0;
      const ts = performance.now();
      // catch up to real time, but spend at most ~40 % of the frame on the simulation (max 6 steps)
      const budget = Math.max(12, dt * 1000 * 0.4);
      while (acc >= DT && n < 6) {
        step(st, DT); acc -= DT; n++;
        if (st.phase === 'won' || st.phase === 'lost') break;
        if (n >= 2 && performance.now() - ts > budget) break;
      }
      if (acc > DT * 2) acc = DT; // what could not be simulated is dropped: an overloaded phone slows down instead of spiralling
      if (n) window.__perf.sim = window.__perf.sim * 0.9 + (performance.now() - ts) / n * 0.1;
      saveT -= dt; autosave(false);
      if (st.phase !== prevPhase) onPhase(prevPhase, st.phase);
      prevPhase = st.phase;
      G.t += dt; guideCheck();
    }
    takeEvents(R, st, onEvent); st.events.length = 0;
    updateCamera(R, st, dt);
    const tr = performance.now();
    render(R, st, dt, { hint: G.hint });
    window.__perf.draw = window.__perf.draw * 0.9 + (performance.now() - tr) * 0.1;
    if (inRun && !paused) syncHud(false);
  } else {
    R.ctx.setTransform(R.dpr, 0, 0, R.dpr, 0, 0); R.ctx.fillStyle = '#1d2330'; R.ctx.fillRect(0, 0, R.w, R.h);
  }
  if (tipT > 0 && !(tipLesson && inRun && paused)) { tipT -= dt; if (tipT <= 0) { show('tip', false); tipLesson = false;
    if (tip2T > 0) { const t2 = $('tip2'); show('tip2', false); tip(t2.textContent, tip2T); tip2T = 0; }
    else if (tipQ.length) { const [t, d] = tipQ.shift(); tip(t, d); } } }
  if (tip2T > 0 && !(inRun && paused)) { tip2T -= dt; if (tip2T <= 0) show('tip2', false); }
  if (bannerT > 0) { bannerT -= dt; if (bannerT <= 0) { show('banner', false); if (G.step >= 0) guideShow(); } }
}
function onPhase(from, to) {
  if (to === 'dawn') {
    const d = st.dawnInfo;
    banner('새벽', `${d.night}번째 밤을 버텼습니다 · 👥 ${d.army}명이 살아 돌아왔습니다${d.fallen ? ` (${d.fallen}명 전사)` : ''} · 🪙 +${d.inc}`, 2.8);
    vibe(30);
  }
  if (to === 'day' && from === 'dawn') {
    speed = 1; checkpoint(); autosave(true); foeHint(); syncHud(true);
    const map = mapOf(st);
    if (!isEndless(st) && st.night === map.nights) tip('마지막 밤입니다!', 3);
    if (st.dawnInfo && st.dawnInfo.promoted) tip(`🎖️ 병사 ${st.dawnInfo.promoted}명이 고참으로 올랐습니다`, 2.2);
  }
  const run = st;
  if (to === 'won' || to === 'lost') {
    const r = recordRun(to === 'won');
    pendingEnd = r;
    endTimer = setTimeout(() => { if (st === run && inRun) { pendingEnd = null; endRun(r); } }, 1200);
  }
}
let hitBuzz = 0;
function onEvent(ev) {
  if (ev.e === 'lordHit' && performance.now() - hitBuzz > 300) { hitBuzz = performance.now(); vibe(12); }
  if (ev.e === 'lordDown') { tip('영주가 쓰러졌습니다. 성에서 다시 일어납니다', 3); vibe(80); }
  if (ev.e === 'boss') { banner(ENEMY[ev.t].icon + ' ' + ENEMY[ev.t].name, '거대한 적이 나타났다!', 2.5); vibe(60); }
  if (ev.e === 'ruin') vibe(25);
  if (ev.e === 'keep') tip('🏰 성이 커졌습니다! 새 터가 열렸어요', 2.5);
  if (ev.e === 'keepHit') { const now = performance.now(); if (now - (onEvent.kt ?? -1e9) > 6000) { onEvent.kt = now; tip(`🏰 성이 공격받고 있어요! (${Math.round(ev.f * 100)}%)`, 2); vibe(50); } }
  if (ev.e === 'bhit') { const now = performance.now(); if (now - (onEvent.bt ?? -1e9) > 8000 && now - (onEvent.kt ?? -1e9) > 3000) { onEvent.bt = now; const d = BUILD[ev.kind]; tip(`${d ? d.icon + ' ' + josa(d.name, '이', '가') : '건물이'} 공격받아요`, 1.6); } }
  if (ev.e === 'push') tip('⚠️ 다음 무리가 몰려옵니다', 1.6);
  if (ev.e === 'reinf') tip(`⏳ 밤이 길어져 적 증원 ${ev.n}명이 옵니다. 🚩 군대를 이끌고 끝내세요`, 2.4);
  if (ev.e === 'reserve') tip(`🔁 예비대 ${ev.n}명이 합류했습니다`, 1.6);
  if (ev.e === 'lordUp') tip('🐎 영주가 다시 일어났습니다', 1.4);
}

// ---------- boot ----------
R = createRenderer($('cv'));
applySettings();
window.addEventListener('resize', () => { R.resize(); if (inRun) placeIdleJoy(); });
titleScreen();
requestAnimationFrame(frame);
// test hooks
if (navigator.webdriver) window.__game = { get st() { return st; }, get map() { return mapOf(st); }, get profile() { return profile; }, command: (c) => command(st, c), tip: (t, d) => tip(t, d), endGuide: () => { G.step = -1; show('guide', false); show('hand', false); }, doMode: () => doMode(), step: (n = 1) => { for (let i = 0; i < n; i++) step(st, DT); } };
