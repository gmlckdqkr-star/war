// 손맛 그레이박스: 렌더링(캔버스 2D)과 터치 입력. 시뮬레이션은 sim.js, 시범 봇은 bots.js.
import { Battle, scoutDeploy, W, H, WT, WF, SEC_X, GATE, LAD_LEN, RULES } from './sim.js';
import { HandBot } from './bots.js';

const cv = document.getElementById('c'), ctx = cv.getContext('2d');
const qs = new URLSearchParams(location.search);
let scale = 1, ox = 0, oy = 0;
function resize() {
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  cv.width = innerWidth * dpr; cv.height = innerHeight * dpr; cv.style.width = innerWidth + 'px'; cv.style.height = innerHeight + 'px';
  scale = Math.min(cv.width / W, cv.height / H); ox = (cv.width - W * scale) / 2; oy = (cv.height - H * scale) / 2;
}
addEventListener('resize', resize); resize();

const G = { b: null, bot: null, seed: 1, mode: 'menu', shake: 0, stop: 0, pops: [], parts: [], bodies: [], fxSeen: 0, finger: null, trail: [], hold: null, aim: null, caption: '', capT: 0, firstUse: {} };
window.__game = G;

function start(mode, seed) {
  G.seed = seed ?? (Math.floor(Math.random() * 9000) + 1000);
  G.b = new Battle(G.seed, scoutDeploy(G.seed)); G.bot = mode === 'bot' ? new HandBot(G.b, 'good', G.seed) : null;
  G.mode = mode; G.pops = []; G.parts = []; G.bodies = []; G.fxSeen = 0; G.shake = 0; G.stop = 0; G.firstUse = {};
  G.caption = mode === 'idle' ? '가만히 두면…' : '사다리는 아래로 밀고, 성벽 위는 길게 눌러 기름, 땅은 탭해서 바위'; G.capT = 5;
  document.getElementById('menu').style.display = 'none'; document.getElementById('end').style.display = 'none';
}
G.start = start;
document.getElementById('play').onclick = () => start('play');
document.getElementById('demo').onclick = () => start('bot');
document.getElementById('again').onclick = () => start(G.mode === 'bot' ? 'bot' : 'play');
document.getElementById('menuBtn').onclick = () => { G.mode = 'menu'; document.getElementById('end').style.display = 'none'; document.getElementById('menu').style.display = 'flex'; };

// ---------- input ----------
const toL = e => { const r = cv.getBoundingClientRect(); const dpr = cv.width / r.width; return { x: ((e.clientX - r.left) * dpr - ox) / scale, y: ((e.clientY - r.top) * dpr - oy) / scale }; };
let P = null;
cv.addEventListener('pointerdown', e => {
  if (G.mode !== 'play' || !G.b || G.b.over) return;
  const p = toL(e); cv.setPointerCapture(e.pointerId);
  const L = G.b.ladderAt(p.x, Math.min(p.y, WT + 10), 110);
  const onLadder = L && p.y < WT + 170 && p.y > WT - 80;
  P = { id: e.pointerId, x0: p.x, y0: p.y, x: p.x, y: p.y, t0: performance.now(), kind: onLadder ? 'ladder' : (p.y < WT + 70 && p.y > WT - 90 ? 'wall' : (p.y > WF - 20 ? 'field' : 'none')), L, done: false };
  G.finger = { x: p.x, y: p.y, down: true }; G.trail = [{ x: p.x, y: p.y }];
});
cv.addEventListener('pointermove', e => {
  if (!P || e.pointerId !== P.id) return;
  const p = toL(e); P.x = p.x; P.y = p.y; G.finger = { x: p.x, y: p.y, down: true }; G.trail.push({ x: p.x, y: p.y }); if (G.trail.length > 12) G.trail.shift();
  if (P.kind === 'ladder' && !P.done && Math.hypot(p.x - P.x0, p.y - P.y0) > 30) { P.done = true; G.b.push(P.L); }
});
cv.addEventListener('pointerup', e => {
  if (!P || e.pointerId !== P.id) return;
  const dt = performance.now() - P.t0, moved = Math.hypot(P.x - P.x0, P.y - P.y0);
  if (!P.done && P.kind === 'field' && dt < 350 && moved < 30) G.b.throwRock(P.x0, P.y0);
  if (!P.done && P.kind === 'ladder' && moved < 30) G.pops.push({ x: P.L.x, y: WT - 40, txt: '아래로 쓸어내려 밀기', t: 1.2, c: '#fff' });
  P = null; G.hold = null; if (G.finger) G.finger.down = false;
});

// ---------- fx from sim events ----------
function consumeFx() {
  const fx = G.b.fx;
  for (; G.fxSeen < fx.length; G.fxSeen++) {
    const f = fx[G.fxSeen];
    if (f.k === 'push') {
      G.shake = Math.max(G.shake, 4 + f.n * 3);
      if (f.n >= 3) G.stop = 0.07;
      G.pops.push({ x: f.x, y: WT - 30, txt: f.n ? `사다리 밀기! ×${f.n}` : '사다리 밀기', t: 1.3, c: f.n >= 3 ? '#ffd34d' : '#fff', big: f.n >= 3 });
      dust(f.x, WF + 20, 14);
      cap('push', f.n >= 3 ? '많이 올라왔을 때 밀수록 더 많이 떨어진다' : null);
    } else if (f.k === 'oil') {
      G.shake = Math.max(G.shake, 6); G.oilFx = (G.oilFx || []); G.oilFx.push({ x: f.x, t: 0 });
      G.pops.push({ x: f.x, y: WT - 30, txt: `끓는 기름! ×${f.n}`, t: 1.4, c: '#ffb347', big: f.n >= 4 });
      for (let i = 0; i < 30; i++) G.parts.push({ x: f.x + (Math.random() - .5) * 80, y: WF + (Math.random() - .5) * 20, vx: (Math.random() - .5) * 160, vy: -Math.random() * 220, t: .9, c: '#ffae3a', r: 3 });
      cap('oil', '기름은 사다리를 태운다. 무거운 사다리엔 기름');
    } else if (f.k === 'rock') {
      G.shake = Math.max(G.shake, f.n ? 7 : 3); dust(f.x, f.y, f.n ? 18 : 8);
      if (f.n) G.pops.push({ x: f.x, y: f.y - 30, txt: `바위! ×${f.n}`, t: 1.1, c: '#ddd' });
      cap('rock', '공성추는 움직이는 방향 앞쪽을 노려라');
    } else if (f.k === 'ram') { G.shake = Math.max(G.shake, 5); dust(f.x, WF + 10, 6); }
    else if (f.k === 'breach') { G.shake = 12; G.pops.push({ x: f.x, y: WT - 50, txt: '성벽 돌파당함!', t: 2, c: '#ff5a4d', big: true }); }
    else if (f.k === 'nope') G.pops.push({ x: f.x, y: WT - 40, txt: f.why, t: 1, c: '#ff9a8a' });
    else if (f.k === 'hit') G.pops.push({ x: f.x + 30, y: WT - 10, txt: '수비병 화살에 쓰러짐', t: 1, c: '#ff9a8a' });
    else if (f.k === 'ramstop') G.pops.push({ x: f.x, y: f.y - 40, txt: '공성추 멈춤!', t: 1.4, c: '#ffd34d', big: true });
  }
}
function cap(key, text) { if (!text || G.firstUse[key]) return; G.firstUse[key] = 1; G.caption = text; G.capT = 3.5; }
function dust(x, y, n) { for (let i = 0; i < n; i++) G.parts.push({ x, y, vx: (Math.random() - .5) * 120, vy: -Math.random() * 90, t: .6 + Math.random() * .4, c: 'rgba(190,170,140,0.8)', r: 4 }); }

// ---------- update ----------
let last = performance.now(), acc = 0;
G.update = function (dt) {
  if (!G.b || G.mode === 'menu') return;
  if (G.stop > 0) { G.stop -= dt; return; }
  if (!G.b.over) {
    if (G.bot) { const a = G.bot.tick(dt); if (a) { G.finger = { x: a.x, y: a.y, down: true, act: a.a }; G.trail = a.a === 'push' ? [{ x: a.x, y: WT - 30 }, { x: a.x + 10, y: WT + 60 }] : []; G.fingerT = 0.25; } else if (G.bot.aim) { const t = G.bot.aim; G.finger = G.finger || { x: 640, y: 400 }; G.finger.x += (t.x - G.finger.x) * Math.min(1, dt * 14); G.finger.y += (t.y - G.finger.y) * Math.min(1, dt * 14); G.finger.down = (G.fingerT -= dt) > 0; } }
    if (P && P.kind === 'wall' && !P.done) { const held = (performance.now() - P.t0) / 1000; G.hold = { x: P.x0, f: Math.min(1, held / 0.3) }; if (held >= 0.3) { P.done = true; G.b.pourOil(P.x0); G.hold = null; } }
    G.b.step(dt);
    consumeFx();
    if (G.b.over) endScreen();
  }
  G.shake *= Math.pow(0.02, dt);
  for (const p of G.parts) { p.vy += 500 * dt; p.x += p.vx * dt; p.y += p.vy * dt; p.t -= dt; }
  G.parts = G.parts.filter(p => p.t > 0);
  for (const p of G.pops) { p.t -= dt; p.y -= 30 * dt; }
  G.pops = G.pops.filter(p => p.t > 0);
  if (G.oilFx) { for (const o of G.oilFx) o.t += dt; G.oilFx = G.oilFx.filter(o => o.t < 0.9); }
  G.capT -= dt;
};

function endScreen() {
  const b = G.b, st = b.st, k = st.kills;
  const hand = k.push + k.oil + k.rock, all = Object.values(k).reduce((a, c) => a + c, 0);
  const best = st.combos.length ? Math.max(...st.combos) : 0;
  document.getElementById('endTitle').textContent = b.win ? '성을 지켰다' : (b.gate <= 0 ? '성문이 부서졌다' : b.t > RULES.timeLimit ? '버티지 못했다 (적 증원 도착)' : '성벽이 뚫렸다');
  document.getElementById('endStats').innerHTML =
    `${Math.floor(b.t / 60)}:${String(Math.floor(b.t % 60)).padStart(2, '0')} · 적 쓰러뜨림 ${all} (내 손으로 ${hand})<br>사다리 밀기 ${st.pushes}회 · 한 번에 최다 ${best}명 · 기름 ${st.oils} · 바위 ${st.rocksThrown} (명중 ${st.rockHits})<br>수비병 손실 ${st.defLost}명`;
  setTimeout(() => { if (G.b === b) document.getElementById('end').style.display = 'flex'; }, 1200);
}

// ---------- render ----------
function man(x, y, s, c, rot = 0) {
  ctx.save(); ctx.translate(x, y); ctx.rotate(rot); ctx.fillStyle = c;
  ctx.fillRect(-4 * s, -14 * s, 8 * s, 12 * s); ctx.beginPath(); ctx.arc(0, -18 * s, 4.5 * s, 0, 7); ctx.fill();
  ctx.fillRect(-4 * s, -2 * s, 3 * s, 7 * s); ctx.fillRect(1 * s, -2 * s, 3 * s, 7 * s); ctx.restore();
}
G.render = function () {
  ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillStyle = '#111'; ctx.fillRect(0, 0, cv.width, cv.height);
  const sx = (Math.random() - .5) * G.shake, sy = (Math.random() - .5) * G.shake;
  ctx.setTransform(scale, 0, 0, scale, ox + sx * scale, oy + sy * scale);
  // sky, distant hills, field
  let g = ctx.createLinearGradient(0, 0, 0, WT); g.addColorStop(0, '#5d7286'); g.addColorStop(1, '#9fb0b8'); ctx.fillStyle = g; ctx.fillRect(0, 0, W, WT + 10);
  g = ctx.createLinearGradient(0, WF, 0, H); g.addColorStop(0, '#5f5a42'); g.addColorStop(1, '#3e3b2c'); ctx.fillStyle = g; ctx.fillRect(0, WF, W, H - WF);
  // wall face with blocks, crenellations, gate
  ctx.fillStyle = '#8a8378'; ctx.fillRect(40, WT, W - 80, WF - WT);
  ctx.strokeStyle = 'rgba(0,0,0,0.18)'; ctx.lineWidth = 1;
  for (let y = WT; y < WF; y += 22) { ctx.beginPath(); ctx.moveTo(40, y); ctx.lineTo(W - 40, y); ctx.stroke(); for (let x = 40 + ((y / 22) % 2) * 24; x < W - 40; x += 48) { ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(x, y + 22); ctx.stroke(); } }
  ctx.fillStyle = '#7a7368'; for (let x = 40; x < W - 40; x += 36) ctx.fillRect(x, WT - 22, 22, 22);
  for (let s = 0; s < 5; s++) if (G.b && G.b.breached[s]) { ctx.fillStyle = 'rgba(200,40,30,0.35)'; ctx.fillRect(SEC_X[s] - 110, WT - 22, 220, WF - WT + 22); }
  const gx = SEC_X[GATE]; ctx.fillStyle = '#3b2a1c'; ctx.beginPath(); ctx.moveTo(gx - 70, WF); ctx.lineTo(gx - 70, WF - 150); ctx.arc(gx, WF - 150, 70, Math.PI, 0); ctx.lineTo(gx + 70, WF); ctx.fill();
  if (G.b) { const f = Math.max(0, G.b.gate) / RULES.gateHp; ctx.fillStyle = `rgb(${120 + (1 - f) * 120},${70 * f},30)`; ctx.fillRect(gx - 60, WF - 140, 120, 140 * f); }
  if (!G.b) return;
  const b = G.b;
  // defenders on the wall walk (helmets) and archers
  for (let s = 0; s < 5; s++) {
    for (let i = 0; i < b.def[s]; i++) man(SEC_X[s] - 60 + i * 16, WT - 4, 0.9, '#2f4d7a');
    for (let i = 0; i < b.arch[s]; i++) man(SEC_X[s] + 40 + i * 13, WT - 4, 0.8, '#3d6b3a');
    if (b.pushCd[s] > 0) { ctx.fillStyle = 'rgba(255,255,255,0.5)'; ctx.fillRect(SEC_X[s] - 60, WT - 40, 60 * (1 - b.pushCd[s] / RULES.pushCd), 4); }
  }
  // ladders
  for (const L of b.ladders) {
    if (L.st === 'lost') continue;
    let top = WT, foot = WF + 8, ang = 0, alpha = 1;
    if (L.st === 'carried') { ctx.save(); ctx.translate(L.x, L.y + 10); ctx.fillStyle = '#6b4a2b'; ctx.fillRect(-60, -4, 120, 8); ctx.restore(); continue; }
    if (L.st === 'raising') ang = (1 - Math.min(1, L.tt / 1.2)) * 1.2 * (L.x < 640 ? -1 : 1);
    if (L.st === 'falling') ang = Math.min(1, L.tt / 0.7) ** 2 * 1.4 * L.dir;
    if (L.st === 'down') { ang = 1.45 * (L.dir || 1); alpha = 0.7; }
    if (L.st === 'burnt') { ang = 0; alpha = 0.6; }
    const cl = L.st === 'up' ? b.climbers(L) : []; const hi = cl.reduce((a, m) => Math.max(a, m.h), 0);
    const heavy = cl.length >= RULES.heavy;
    ctx.save(); ctx.globalAlpha = alpha; ctx.translate(L.x, foot); ctx.rotate(ang);
    ctx.strokeStyle = L.st === 'burnt' ? '#2a1a10' : heavy ? '#c0392b' : hi > 0.7 ? '#e08a2c' : '#8b5a2b'; ctx.lineWidth = 5;
    const len = foot - top;
    ctx.beginPath(); ctx.moveTo(-12, 0); ctx.lineTo(-12, -len); ctx.moveTo(12, 0); ctx.lineTo(12, -len); ctx.stroke();
    ctx.lineWidth = 3; for (let y = 16; y < len; y += 22) { ctx.beginPath(); ctx.moveTo(-12, -y); ctx.lineTo(12, -y); ctx.stroke(); }
    if (L.st === 'burnt') { ctx.fillStyle = 'rgba(255,140,40,0.5)'; for (let i = 0; i < 5; i++) ctx.fillRect(-14 + Math.random() * 20, -Math.random() * len, 6, 10); }
    ctx.restore();
    if (L.st === 'up' && heavy) { ctx.fillStyle = '#ff5a4d'; ctx.font = 'bold 18px sans-serif'; ctx.textAlign = 'center'; ctx.fillText('무거움', L.x, WT - 36); }
  }
  // men: dead lumps, walkers, climbers, fighters, fallers
  for (const m of b.e) {
    if (m.st === 'dead') { if (!m.fled && b.t - m.deadT < 25) { ctx.fillStyle = 'rgba(60,30,25,0.6)'; ctx.fillRect(m.x - 7, m.y - 3, 14, 5); } continue; }
    const depth = 0.8 + (m.y - WF) / (H - WF) * 0.6;
    if (m.st === 'climb') man(m.x + (m.h * 37 % 2 > 1 ? 2 : -2), m.y, 0.95, m.h > 0.7 ? '#b33' : '#7a3030');
    else if (m.st === 'top') man(m.x, WT - 4, 0.95, '#c0392b');
    else if (m.st === 'fall') man(m.x, m.y, 1, '#7a3030', m.rot);
    else man(m.x, m.y, Math.max(0.8, depth), m.st === 'crew' ? '#6a4a35' : '#7a3030');
  }
  // rams
  for (const R of b.rams) {
    if (R.hp <= 0 && !R.dead) R.dead = b.t;
    const a = R.hp > 0 ? 1 : Math.max(0, 1 - (b.t - R.dead) / 3); if (a <= 0) continue;
    ctx.globalAlpha = a; ctx.fillStyle = '#5a3d22'; ctx.fillRect(R.x - 34, R.y - 26, 68, 34); ctx.fillStyle = '#3a2814'; ctx.beginPath(); ctx.moveTo(R.x - 40, R.y - 26); ctx.lineTo(R.x, R.y - 50); ctx.lineTo(R.x + 40, R.y - 26); ctx.fill();
    ctx.fillStyle = '#222'; ctx.fillRect(R.x - 30, R.y - 62, 60 * Math.max(0, R.hp) / RULES.ramHp, 5); ctx.globalAlpha = 1;
  }
  // rocks in flight (from the wall top, growing as they come toward the camera)
  for (const k of b.rocks) {
    const f = Math.min(1, k.t / RULES.rockFlight); const x = k.x0 + (k.x - k.x0) * f, y = k.y0 + (k.y - k.y0) * f - Math.sin(f * Math.PI) * 60;
    ctx.fillStyle = 'rgba(0,0,0,0.25)'; ctx.beginPath(); ctx.ellipse(k.x, k.y + 4, 14 * f, 5 * f, 0, 0, 7); ctx.fill();
    ctx.fillStyle = '#777'; ctx.beginPath(); ctx.arc(x, y, 7 + 7 * f, 0, 7); ctx.fill();
  }
  // oil pours
  if (G.oilFx) for (const o of G.oilFx) { const f = Math.min(1, o.t / 0.4); ctx.fillStyle = `rgba(255,170,50,${0.8 - o.t * 0.8})`; ctx.fillRect(o.x - 18, WT, 36, (WF - WT) * f); ctx.beginPath(); ctx.ellipse(o.x, WF + 15, 60 * f, 14 * f, 0, 0, 7); ctx.fill(); }
  for (const p of G.parts) { ctx.fillStyle = p.c; ctx.globalAlpha = Math.min(1, p.t * 2); ctx.fillRect(p.x - p.r / 2, p.y - p.r / 2, p.r, p.r); } ctx.globalAlpha = 1;
  // popups
  ctx.textAlign = 'center';
  for (const p of G.pops) { ctx.globalAlpha = Math.min(1, p.t * 2); ctx.font = `bold ${p.big ? 34 : 22}px sans-serif`; ctx.lineWidth = 5; ctx.strokeStyle = 'rgba(0,0,0,0.7)'; ctx.strokeText(p.txt, p.x, p.y); ctx.fillStyle = p.c; ctx.fillText(p.txt, p.x, p.y); }
  ctx.globalAlpha = 1;
  // hold ring for oil, finger
  if (G.hold) { ctx.strokeStyle = '#ffb347'; ctx.lineWidth = 6; ctx.beginPath(); ctx.arc(G.hold.x, WT, 34, -Math.PI / 2, -Math.PI / 2 + G.hold.f * 6.283); ctx.stroke(); }
  if (G.finger && (G.mode === 'bot' || qs.has('finger'))) {
    if (G.trail.length > 1) { ctx.strokeStyle = 'rgba(255,255,255,0.6)'; ctx.lineWidth = 10; ctx.lineCap = 'round'; ctx.beginPath(); ctx.moveTo(G.trail[0].x, G.trail[0].y); for (const t of G.trail) ctx.lineTo(t.x, t.y); ctx.stroke(); }
    ctx.fillStyle = G.finger.down ? 'rgba(255,255,255,0.85)' : 'rgba(255,255,255,0.45)'; ctx.beginPath(); ctx.arc(G.finger.x, G.finger.y, G.finger.down ? 20 : 16, 0, 7); ctx.fill();
  }
  // HUD
  ctx.setTransform(scale, 0, 0, scale, ox, oy); ctx.textAlign = 'left'; ctx.font = 'bold 20px sans-serif';
  const bar = (x, y, w, f, c, label) => { ctx.fillStyle = 'rgba(0,0,0,0.5)'; ctx.fillRect(x, y, w, 18); ctx.fillStyle = c; ctx.fillRect(x, y, w * Math.max(0, Math.min(1, f)), 18); ctx.fillStyle = '#fff'; ctx.fillText(label, x + 6, y + 16); };
  bar(20, 16, 220, b.gate / RULES.gateHp, '#a0522d', '성문');
  bar(W / 2 - 180, 16, 360, b.routProgress(), '#c9a227', '적의 사기 꺾기');
  ctx.fillStyle = '#fff'; ctx.textAlign = 'right';
  const left = Math.max(0, RULES.timeLimit - b.t);
  ctx.fillText(`적 증원까지 ${Math.floor(left / 60)}:${String(Math.floor(left % 60)).padStart(2, '0')}`, W - 20, 32);
  ctx.textAlign = 'left';
  ctx.fillText(`기름 ${'●'.repeat(b.oil)}${'○'.repeat(RULES.oilMax - b.oil)}   바위 ${b.rocksLeft}   돌파 ${b.breached.filter(Boolean).length}/${RULES.loseBreaches}`, 20, H - 18);
  if (G.capT > 0 && G.caption) { ctx.globalAlpha = Math.min(1, G.capT); ctx.fillStyle = 'rgba(0,0,0,0.6)'; ctx.fillRect(W / 2 - 360, 48, 720, 40); ctx.fillStyle = '#fff'; ctx.textAlign = 'center'; ctx.font = 'bold 22px sans-serif'; ctx.fillText(G.caption, W / 2, 76); ctx.globalAlpha = 1; }
  if (G.mode === 'bot') { ctx.textAlign = 'right'; ctx.fillStyle = 'rgba(255,255,255,0.8)'; ctx.font = '18px sans-serif'; ctx.fillText('봇 시범 (사람 반응속도 제한)', W - 20, H - 18); }
};

function loop(now) {
  const dt = Math.min(0.05, (now - last) / 1000); last = now;
  if (!qs.has('capture')) { acc += dt; while (acc >= 1 / 60) { G.update(1 / 60); acc -= 1 / 60; } G.render(); }
  requestAnimationFrame(loop);
}
requestAnimationFrame(loop);
window.__ready = true;
if (qs.has('auto')) start(qs.get('auto'), +(qs.get('seed') || 7));
