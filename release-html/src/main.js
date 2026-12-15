// App shell: input, HUD, menus, first-run guide, saving.
import { MAPS, WEAPONS, PERKS, MUTATORS, XP_LEVEL, ENEMY, BUILD, KEEP } from './data.js';
import {
  newRun, step, command, optionsHere, mapOf, save, load, scoreOf, DT, costOf,
} from './sim.js';
import { createRenderer, render, updateCamera, snapCamera, takeEvents, TILT } from './render.js';

const $ = (id) => document.getElementById(id);
const PKEY = 'gg_banner_profile_v1', RKEY = 'gg_banner_run_v1', CKEY = 'gg_banner_ckpt_v1';
// storage may be missing or throw inside sandboxed viewers: never let it break the game
const store = {
  get(k) { try { return localStorage.getItem(k); } catch { return null; } },
  set(k, v) { try { localStorage.setItem(k, v); } catch { /* full or blocked */ } },
  del(k) { try { localStorage.removeItem(k); } catch { /* blocked */ } },
};

// ---------- profile ----------
function defaultProfile() {
  return {
    xp: 0, maps: {}, tut: false, hints: {}, last: { map: 0, weapon: 'sword', perks: [], muts: [] },
    set: { vibe: true, shake: true, joy: 'float', left: false, fast: false },
  };
}
let profile = defaultProfile();
try { profile = { ...defaultProfile(), ...JSON.parse(store.get(PKEY) || '{}') }; profile.set = { ...defaultProfile().set, ...profile.set }; } catch { /* fresh */ }
const saveProfile = () => store.set(PKEY, JSON.stringify(profile));
export function levelOf(xp) { let l = 1; while (l < XP_LEVEL.length && xp >= XP_LEVEL[l]) l++; return l; }
const perkSlots = (lv) => (lv >= 9 ? 3 : lv >= 5 ? 2 : lv >= 2 ? 1 : 0);
const mapOpen = (i) => i === 0 || !!(profile.maps[MAPS[i - 1].id] && profile.maps[MAPS[i - 1].id].stars > 0);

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
  return { x: left ? r.width - 120 : 120, y: r.height - 110 };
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
  if (r.ok) { vibe(18); lastOpts = null; guideCheck(); } else if (r.why) tip(r.why, 1.4);
  return r;
}
function doNight() {
  if (st.phase !== 'day') return;
  doCmd({ type: 'night' });
  speed = profile.set.fast ? 2 : 1;
  banner(`${st.night}번째 밤`, mapOf(st).boss[st.night] ? '거대한 적이 온다!' : '적이 몰려옵니다', 2.2);
  autosave(true);
}
function doMode() { if (!st) return; doCmd({ type: 'mode' }); tip(st.order.mode === 'follow' ? '🚩 병사들이 영주를 따릅니다' : '🛡️ 병사들이 제자리를 지킵니다', 1.4); }
function doCharge() { const r = doCmd({ type: 'charge' }); if (r.ok) { vibe(40); tip('📯 돌격!', 1); } }
$('nightBtn').onclick = doNight;
$('modeBtn').onclick = doMode;
$('chargeBtn').onclick = doCharge;
$('pauseBtn').onclick = () => pause();
$('speedBtn').onclick = () => { profile.set.fast = !profile.set.fast; speed = profile.set.fast && st.phase === 'night' ? 2 : 1; saveProfile(); syncHud(true); };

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
  setText('day', `${st.phase === 'night' ? '🌙' : '☀️'} ${st.night}/${map.nights}`);
  const kf = Math.max(0, st.keep.hp / st.keep.maxHp);
  const bar = $('keepbar').firstElementChild;
  const w = `${Math.round(kf * 100)}%`;
  if (bar.style.width !== w) { bar.style.width = w; bar.style.background = kf > 0.5 ? '#58c35a' : kf > 0.25 ? '#e0a33a' : '#e0483a'; }
  setText('army', `👥 ${st.units.length}`);
  const night = st.phase === 'night';
  show('nightBtn', st.phase === 'day');
  show('modeBtn', st.units.length > 0 && (night || st.phase === 'day'));
  show('chargeBtn', night && st.units.length > 0);
  show('speedBtn', night);
  $('speedBtn').classList.toggle('on', !!profile.set.fast);
  setText('modeIc', st.order.mode === 'follow' ? '🚩' : '🛡️');
  setText('modeTx', st.order.mode === 'follow' ? '따르는 중' : '지키는 중');
  $('modeBtn').classList.toggle('gold', st.order.mode === 'follow');
  const cd = st.order.chargeCd > 0 ? Math.round(st.order.chargeCd / 14 * 100) : 0;
  $('chargeBtn').style.setProperty('--p', cd + '%');
  if (st.phase === 'day') {
    const n = st.preview ? st.preview.reduce((a, p) => a + p.list.length, 0) : 0;
    setText('nightTx', `밤 시작 · 적 ${n}`);
  }
  // build panel
  const o = optionsHere(st);
  const key = o ? JSON.stringify([o.title, o.opts.map((x) => [x.key, x.ok, x.cost]), o.note, Math.floor(st.gold)]) : '';
  if (key !== lastOpts) {
    lastOpts = key;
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
        b.innerHTML = `<span class="ic">${op.icon}</span><span class="nm">${op.label}</span><span class="ds">${op.desc}</span><span class="co">🪙 ${op.refund ? '+' : ''}${op.cost}</span>`;
        if (op.refund) b.classList.add('sell');
        let armed = false;
        b.onclick = () => {
          if (!op.ok) { tip(`금화 ${op.cost - Math.floor(st.gold)}개가 더 필요해요`, 1.3); return; }
          if (op.refund && !armed) { armed = true; b.querySelector('.ds').textContent = '한 번 더 누르면 허뭅니다'; b.classList.add('armed'); return; }
          doCmd(op.cmd);
        };
        cards.appendChild(b);
      });
      highlightGuide();
    }
  }
  placeBuild();
}

// Keep the build cards clear of the joystick corner and the action buttons.
function placeBuild() {
  const el = $('build');
  if (el.classList.contains('hidden')) return;
  const W = innerWidth, act = $('act').getBoundingClientRect();
  const cw = $('cards').getBoundingClientRect().width;
  const left = profile.set.left && profile.set.joy === 'fixed' ? 16 : 210; // joystick home sits left
  const right = act.width ? act.left - 10 : W - 16;
  let key;
  if (right - left >= cw) key = `x${Math.round((left + right) / 2)}`;
  else key = `y${Math.round(innerHeight - act.top + 10)}`;
  if (el.dataset.pos === key) return;
  el.dataset.pos = key;
  if (key[0] === 'x') { el.style.left = key.slice(1) + 'px'; el.style.bottom = ''; } else { el.style.left = '50%'; el.style.bottom = key.slice(1) + 'px'; }
}

let tipT = 0;
function tip(text, secs) { const el = $('tip'); el.textContent = text; el.classList.remove('hidden'); el.style.opacity = 1; tipT = secs; }
let bannerT = 0;
function banner(h, p, secs) { setText('bannerH', h); setText('bannerP', p || ''); show('banner', true); bannerT = secs; }

// ---------- first-run guide ----------
const G = { step: -1, t: 0, hint: null };
const GUIDE = [
  { id: 'move', text: '화면을 누른 채 끌어서 영주를 움직이세요' },
  { id: 'plot', text: '반짝이는 빈 터 위에 멈추세요' },
  { id: 'barracks', text: '⚔️ 막사를 지으세요. 병사가 나옵니다', card: 'barracks' },
  { id: 'farm', text: '🌾 다른 빈 터에 농가를 지으세요. 새벽마다 금화가 들어와요', card: 'farm' },
  { id: 'night', text: '준비되면 🌙 밤 시작! 빨간 깃발 쪽에서 적이 옵니다', btn: 'nightBtn' },
  { id: 'fight', text: '영주는 가까운 적을 저절로 벱니다. 적에게 다가가세요' },
  { id: 'follow', text: '🚩 버튼: 병사들이 영주를 따라와 함께 싸웁니다', btn: 'modeBtn' },
  { id: 'free', text: '' },
];
function guideStart() { G.step = 0; G.t = 0; G.startX = st.lord.x; G.startY = st.lord.y; guideShow(); }
function guideShow() {
  const g = GUIDE[G.step];
  if (!g || !g.text) { show('guide', false); show('hand', false); return; }
  $('guide').textContent = g.text; show('guide', true);
  show('hand', g.id === 'move');
  if (g.id === 'move') { const h = joyHome(); const el = $('hand'); el.style.left = (h.x - 10) + 'px'; el.style.top = (h.y - 10) + 'px'; }
  highlightGuide();
}
function highlightGuide() {
  document.querySelectorAll('.pulse').forEach((el) => el.classList.remove('pulse'));
  const g = GUIDE[G.step];
  if (!g) return;
  if (g.card) { const c = document.querySelector(`#cards .card[data-key="${g.card}"]`); if (c) c.classList.add('pulse'); }
  if (g.btn) $(g.btn).classList.add('pulse');
}
function guideNext() { G.step++; G.t = 0; guideShow(); if (GUIDE[G.step] && GUIDE[G.step].id === 'free') { profile.tut = true; saveProfile(); } }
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
    case 'follow': if (st.order.mode === 'follow' || st.phase !== 'night') guideNext(); break;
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
};
function foeHint() {
  if (!st.preview || st.phase !== 'day') return;
  const types = new Set(); st.preview.forEach((p) => p.list.forEach((t) => types.add(t)));
  for (const t of types) {
    if (FOE_HINT[t] && !profile.hints[t]) { profile.hints[t] = 1; saveProfile(); tip(FOE_HINT[t], 7); return; }
  }
  if (st.keep.lv === 1 && st.gold >= costOf(st, KEEP.cost[1]) && !profile.hints.keep && st.night >= 3) {
    profile.hints.keep = 1; saveProfile(); tip('🏰 성 앞에 서면 성을 키울 수 있어요. 새 터가 열립니다', 6);
  }
}

// ---------- run lifecycle ----------
function startRun(mi, opts) {
  st = newRun(mi, { ...opts, seed: (Date.now() % 100000) + 1 });
  beginRun();
  checkpoint();
  if (mi === 0 && !profile.tut) guideStart(); else { G.step = -1; show('guide', false); }
  banner(MAPS[mi].name, MAPS[mi].sub, 2.4);
}
function beginRun() {
  inRun = true; paused = false; speed = 1;
  R.fx = [];
  snapCamera(R, st);
  ['hud', 'act'].forEach((id) => show(id, true));
  closeScreen();
  placeIdleJoy();
  syncHud(true);
  foeHint();
}
function checkpoint() { store.set(CKEY, save(st)); }
let saveT = 0;
function autosave(force) {
  if (!st || !inRun) return;
  if (!force && saveT > 0) return;
  saveT = 5;
  store.set(RKEY, save(st));
}
function clearRun() { store.del(RKEY); store.del(CKEY); }

function pause() {
  if (!inRun || paused) return;
  paused = true; autosave(true);
  joy.id = null; joy.x = joy.y = 0;
  pauseScreen();
}
function resume() { if (!inRun) return; paused = false; closeScreen(); placeIdleJoy(); syncHud(true); }
document.addEventListener('visibilitychange', () => { if (document.hidden) pause(); });
window.addEventListener('pagehide', () => autosave(true));
window.addEventListener('blur', () => pause());

function endRun(won) {
  inRun = false; paused = true;
  const map = mapOf(st);
  const mi = st.mapIndex;
  const mscore = st.muts.reduce((a, k) => a + MUTATORS[k].score, 0);
  const score = scoreOf(st);
  let stars = 0;
  if (won) { stars = 1; if (st.stats.keepMin >= 0.5) stars = 2; if (stars === 2 && st.muts.length >= 2) stars = 3; }
  const xp = Math.round((st.stats.nightsWon * (10 + mi * 4) + st.stats.kills * 0.2 + (won ? 50 * (mi + 1) : 0)) * (1 + mscore));
  const lv0 = levelOf(profile.xp);
  profile.xp += xp;
  const lv1 = levelOf(profile.xp);
  const rec = profile.maps[map.id] || { stars: 0, best: 0, clears: 0 };
  rec.stars = Math.max(rec.stars, stars); rec.best = Math.max(rec.best, score); if (won) rec.clears = (rec.clears || 0) + 1;
  profile.maps[map.id] = rec;
  saveProfile();
  if (won) clearRun(); else store.del(RKEY);
  ['hud', 'act', 'build', 'joy', 'guide', 'tip', 'hand'].forEach((id) => show(id, false));
  resultScreen({ won, score, stars, xp, lv0, lv1, map, mi });
}

// ---------- screens ----------
function openScreen(html) { const s = $('screen'); s.innerHTML = html; s.classList.remove('hidden'); show('joy', false); show('build', false); }
function closeScreen() { $('screen').classList.add('hidden'); $('screen').innerHTML = ''; }
const btn = (id, label, cls = '') => `<button class="btn ${cls}" id="${id}">${label}</button>`;
function on(id, fn) { const el = $(id); if (el) el.onclick = fn; }

function titleScreen() {
  inRun = false; paused = true;
  ['hud', 'act', 'build', 'joy', 'guide', 'hand', 'banner'].forEach((id) => show(id, false));
  const runJson = store.get(RKEY);
  let cont = null;
  if (runJson) { try { cont = load(runJson); } catch { cont = null; } }
  const lv = levelOf(profile.xp);
  openScreen(`<div class="panel title">
    <h1>성주의 깃발</h1>
    <p>낮에는 성을 키우고, 밤에는 내 군대를 이끌고 싸운다</p>
    <div class="row">
      ${cont ? btn('bCont', `이어하기 · ${MAPS[cont.mapIndex].name} ${cont.night}밤`, 'pri') : ''}
      ${btn('bPlay', profile.tut ? '영지 고르기' : '시작하기', cont ? '' : 'pri')}
      ${btn('bSet', '설정')}
    </div>
    <p style="margin-top:16px;font-size:13px">성주 ${lv}레벨 · 별 ${Object.values(profile.maps).reduce((a, m) => a + (m.stars || 0), 0)}/${MAPS.length * 3}</p>
  </div>`);
  on('bCont', () => { goFull(); st = cont; beginRun(); if (st.mapIndex === 0 && !profile.tut) guideStart(); });
  on('bPlay', () => {
    goFull();
    if (!profile.tut) { startRun(0, { weapon: 'sword', perks: [], muts: [] }); return; }
    mapScreen();
  });
  on('bSet', () => settingsScreen(titleScreen));
}

function goFull() {
  const el = document.documentElement;
  if (!document.fullscreenElement && el.requestFullscreen && matchMedia('(pointer:coarse)').matches) {
    el.requestFullscreen({ navigationUI: 'hide' }).then(() => {
      if (screen.orientation && screen.orientation.lock) screen.orientation.lock('landscape').catch(() => {});
    }).catch(() => {});
  }
}

let sel = { map: 0 };
function mapScreen() {
  const lv = levelOf(profile.xp);
  sel.map = Math.min(profile.last.map || 0, MAPS.length - 1);
  if (!mapOpen(sel.map)) sel.map = 0;
  const next = XP_LEVEL[lv] ?? XP_LEVEL[XP_LEVEL.length - 1];
  const prev = XP_LEVEL[lv - 1];
  const f = lv >= XP_LEVEL.length ? 1 : (profile.xp - prev) / (next - prev);
  openScreen(`<div class="panel">
    <h2>영지 고르기</h2>
    <p class="sub">성주 ${lv}레벨</p><div class="xp"><i style="width:${Math.round(f * 100)}%"></i></div>
    <div class="maps">${MAPS.map((m, i) => {
      const rec = profile.maps[m.id];
      const open = mapOpen(i);
      return `<button class="map ${open ? '' : 'lock'} ${i === sel.map ? 'sel' : ''}" data-i="${i}">
        <b>${open ? '' : '🔒 '}${m.name}</b><span>${m.sub}</span><span>${m.nights}밤</span>
        <span class="st">${'★'.repeat(rec ? rec.stars : 0)}${'☆'.repeat(3 - (rec ? rec.stars : 0))}</span></button>`;
    }).join('')}</div>
    <div class="row act" style="margin-top:14px">${btn('bBack', '뒤로')}${btn('bNext', '준비하기', 'pri')}</div>
  </div>`);
  document.querySelectorAll('.map').forEach((el) => {
    el.onclick = () => {
      const i = +el.dataset.i;
      if (!mapOpen(i)) { tip('앞 영지를 지켜내면 열립니다', 1.5); return; }
      sel.map = i; document.querySelectorAll('.map').forEach((q) => q.classList.toggle('sel', q === el));
    };
  });
  on('bBack', titleScreen);
  on('bNext', () => loadoutScreen());
}

function loadoutScreen() {
  const lv = levelOf(profile.xp);
  const L = profile.last;
  L.map = sel.map;
  if (!WEAPONS[L.weapon] || WEAPONS[L.weapon].unlock > lv) L.weapon = 'sword';
  L.perks = (L.perks || []).filter((p) => PERKS[p] && PERKS[p].unlock <= lv).slice(0, perkSlots(lv));
  L.muts = (L.muts || []).filter((m) => MUTATORS[m] && MUTATORS[m].unlock <= lv);
  const slots = perkSlots(lv);
  const chip = (group, k, d, onn, locked) => `<button class="chip ${onn ? 'on' : ''} ${locked ? 'lock' : ''}" data-g="${group}" data-k="${k}">
     <span class="ic">${locked ? '🔒' : d.icon}</span><span class="tx"><b>${d.name}</b><span>${locked ? `${d.unlock}레벨에 열림` : d.desc}</span></span></button>`;
  const render2 = () => {
    openScreen(`<div class="panel">
      <h2>${MAPS[sel.map].name}</h2><p class="sub">${MAPS[sel.map].sub} · ${MAPS[sel.map].nights}밤</p>
      <h3>영주 무기</h3><div class="chips">${Object.entries(WEAPONS).map(([k, d]) => chip('w', k, d, L.weapon === k, d.unlock > lv)).join('')}</div>
      <h3>특성 (${L.perks.length}/${slots})${slots === 0 ? ' · 2레벨부터' : ''}</h3><div class="chips">${Object.entries(PERKS).map(([k, d]) => chip('p', k, d, L.perks.includes(k), d.unlock > lv)).join('')}</div>
      <h3>변이 (켜면 어려워지고 점수·경험치 증가)</h3><div class="chips">${Object.entries(MUTATORS).map(([k, d]) => chip('m', k, { ...d, desc: `${d.desc} · +${Math.round(d.score * 100)}%` }, L.muts.includes(k), d.unlock > lv)).join('')}</div>
      <div class="row act" style="margin-top:14px">${btn('bBack', '뒤로')}${btn('bGo', '출정', 'pri')}</div>
    </div>`);
    document.querySelectorAll('.chip').forEach((el) => {
      el.onclick = () => {
        if (el.classList.contains('lock')) return;
        const g = el.dataset.g, k = el.dataset.k;
        if (g === 'w') L.weapon = k;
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
    on('bGo', () => { saveProfile(); clearRun(); startRun(sel.map, { weapon: L.weapon, perks: [...L.perks], muts: [...L.muts] }); });
  };
  render2();
}

function waveHtml() {
  if (!st.preview) return '';
  const map = mapOf(st);
  return `<div class="wave">${st.preview.map((p) => {
    const c = {}; p.list.forEach((t) => { c[t] = (c[t] || 0) + 1; });
    return `<div><b>${map.lanes[p.lane].name}</b> ${Object.entries(c).map(([t, n]) => `${ENEMY[t].icon}${ENEMY[t].name} ${n}`).join(' · ')}</div>`;
  }).join('')}</div>`;
}

function pauseScreen() {
  const map = mapOf(st);
  openScreen(`<div class="panel">
    <h2>일시정지</h2><p class="sub">${map.name} · ${st.night}/${map.nights}밤 · ${st.phase === 'night' ? '밤' : '낮'}</p>
    <h3>${st.phase === 'night' ? '오늘 밤 적' : '다가오는 밤의 적'}</h3>${waveHtml()}
    <h3>조작</h3><p class="sub" style="margin:0">화면을 누르고 끌면 이동 · 빈 터에 멈추면 건설 · 🚩 따르라/지켜라 · 📯 돌격</p>
    <div class="row act" style="margin-top:14px">${btn('bRes', '계속하기', 'pri')}${btn('bRetry', '이 밤 다시')}${btn('bSet', '설정')}${btn('bQuit', '나가기')}</div>
  </div>`);
  on('bRes', resume);
  on('bRetry', () => {
    const ck = store.get(CKEY);
    if (!ck) return;
    st = load(ck); beginRun(); tip('낮부터 다시 시작합니다', 1.5);
  });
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
    <div class="row act" style="margin-top:14px">${btn('bBack', '돌아가기', 'pri')}${btn('bReset', '기록 지우기')}</div>
  </div>`);
  document.querySelectorAll('.toggle .btn').forEach((el) => {
    el.onclick = () => {
      const v = el.dataset.v; s[el.dataset.k] = v === 'true' ? true : v === 'false' ? false : v;
      saveProfile(); R.settings.shake = s.shake; settingsScreen(back);
    };
  });
  on('bBack', back);
  let sure = false;
  on('bReset', () => {
    if (!sure) { sure = true; $('bReset').textContent = '한 번 더 누르면 지워요'; return; }
    store.del(PKEY); clearRun(); profile = defaultProfile(); titleScreen();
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
  const nextMap = r.won && r.mi + 1 < MAPS.length ? MAPS[r.mi + 1] : null;
  openScreen(`<div class="panel">
    <h2>${r.won ? '🏆 영지를 지켜냈습니다' : '🔥 성이 무너졌습니다'}</h2>
    <p class="sub">${r.map.name} · ${r.won ? `${r.map.nights}밤 모두 버팀` : `${st.night}번째 밤`}</p>
    ${r.won ? `<div style="font-size:34px;color:#ffd34d;letter-spacing:4px">${'★'.repeat(r.stars)}${'☆'.repeat(3 - r.stars)}</div>
      <p class="sub">★ 지켜냄 · ★★ 성 체력 절반 이상 유지 · ★★★ 변이 2개 이상 켜고 ★★</p>` : ''}
    <div class="stat"><span>처치</span><span>${st.stats.kills}</span><span>최대 병력</span><span>${st.units.length}</span>
      <span>무너진 건물</span><span>${st.stats.lost}</span><span>점수</span><span>${r.score}</span>
      <span>경험치</span><span>+${r.xp}${r.lv1 > r.lv0 ? ` · 성주 ${r.lv1}레벨!` : ''}</span></div>
    ${unlocks.length ? `<h3>새로 열림</h3><div class="wave">${unlocks.map((u) => `<div>${u}</div>`).join('')}</div>` : ''}
    ${nextMap ? `<p class="sub" style="margin-top:10px">새 영지 열림: <b>${nextMap.name}</b></p>` : ''}
    <div class="row act" style="margin-top:14px">
      ${!r.won ? btn('bRetry', '이 밤 다시', 'pri') : ''}
      ${btn('bMaps', nextMap ? '다음 영지로' : '영지 고르기', r.won ? 'pri' : '')}
    </div>
  </div>`);
  on('bRetry', () => {
    const ck = store.get(CKEY);
    if (!ck) { mapScreen(); return; }
    st = load(ck); beginRun(); tip('낮부터 다시 시작합니다', 1.5);
  });
  on('bMaps', () => { if (nextMap) profile.last.map = r.mi + 1; saveProfile(); mapScreen(); });
}

// ---------- loop ----------
let acc = 0, last = performance.now(), prevPhase = '';
let fpsN = 0, fpsT = 0;
window.__perf = { fps: 0, frames: [] };
function frame(now) {
  const dt = Math.min(0.1, (now - last) / 1000); last = now;
  fpsN++; fpsT += dt; if (fpsT >= 1) { window.__perf.fps = fpsN / fpsT; fpsN = 0; fpsT = 0; }
  if (st) {
    if (inRun && !paused) {
      readInput();
      acc += dt * (st.phase === 'night' ? speed : 1);
      let n = 0;
      while (acc >= DT && n < 8) {
        step(st, DT); acc -= DT; n++;
        if (st.phase === 'won' || st.phase === 'lost') break;
      }
      if (n >= 8) acc = 0;
      saveT -= dt; autosave(false);
      if (st.phase !== prevPhase) onPhase(prevPhase, st.phase);
      prevPhase = st.phase;
      G.t += dt; guideCheck();
    }
    takeEvents(R, st, onEvent); st.events.length = 0;
    updateCamera(R, st, dt);
    render(R, st, dt, { hint: G.hint });
    if (inRun && !paused) syncHud(false);
  } else {
    R.ctx.setTransform(R.dpr, 0, 0, R.dpr, 0, 0); R.ctx.fillStyle = '#1d2330'; R.ctx.fillRect(0, 0, R.w, R.h);
  }
  if (tipT > 0) { tipT -= dt; if (tipT <= 0) show('tip', false); }
  if (bannerT > 0) { bannerT -= dt; if (bannerT <= 0) show('banner', false); }
  requestAnimationFrame(frame);
}
function onPhase(from, to) {
  if (to === 'dawn') {
    const d = st.dawnInfo;
    banner('새벽', `${d.night}번째 밤을 버텼습니다 · 🪙 +${d.inc}`, 2.4);
    vibe(30);
  }
  if (to === 'day' && from === 'dawn') {
    speed = 1; checkpoint(); autosave(true); foeHint(); syncHud(true);
    const map = mapOf(st);
    if (st.night === map.nights) tip('마지막 밤입니다!', 3);
  }
  if (to === 'won') setTimeout(() => endRun(true), 1200);
  if (to === 'lost') setTimeout(() => endRun(false), 1200);
}
let hitBuzz = 0;
function onEvent(ev) {
  if (ev.e === 'lordHit' && performance.now() - hitBuzz > 300) { hitBuzz = performance.now(); vibe(12); }
  if (ev.e === 'lordDown') { tip('영주가 쓰러졌습니다. 성에서 다시 일어납니다', 3); vibe(80); }
  if (ev.e === 'boss') { banner(ENEMY[ev.t].icon + ' ' + ENEMY[ev.t].name, '거대한 적이 나타났다!', 2.5); vibe(60); }
  if (ev.e === 'ruin') vibe(25);
  if (ev.e === 'keep') tip('🏰 성이 커졌습니다! 새 터가 열렸어요', 2.5);
}

// ---------- boot ----------
R = createRenderer($('cv'));
R.settings.shake = profile.set.shake;
window.addEventListener('resize', () => { R.resize(); if (inRun) placeIdleJoy(); });
titleScreen();
requestAnimationFrame(frame);
// test hooks
window.__game = { get st() { return st; }, get profile() { return profile; }, command: (c) => command(st, c), step: (n = 1) => { for (let i = 0; i < n; i++) step(st, DT); } };
