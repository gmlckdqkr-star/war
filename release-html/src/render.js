// Canvas renderer: a tilted top-down view that follows the lord.
import { BUILD, ENEMY, KEEP, SOLDIER } from './data.js';
import { mapOf, plotOpen, plotNear, atKeep, auraR, holdPreview } from './sim.js';

// Older Android WebViews (Chrome < 99) and Safari < 16 lack roundRect: fall back to a plain path.
if (typeof CanvasRenderingContext2D !== 'undefined' && !CanvasRenderingContext2D.prototype.roundRect) {
  CanvasRenderingContext2D.prototype.roundRect = function (x, y, w, h, r) {
    r = Math.max(0, Math.min(typeof r === 'number' ? r : 0, Math.abs(w) / 2, Math.abs(h) / 2));
    this.moveTo(x + r, y); this.arcTo(x + w, y, x + w, y + h, r); this.arcTo(x + w, y + h, x, y + h, r);
    this.arcTo(x, y + h, x, y, r); this.arcTo(x, y, x + w, y, r); this.closePath();
  };
}

export const TILT = 0.74;
// Squads that 🛡️ would leave on the banner: a faint blue ring under each while following at night,
// and a bright ring for a moment right after the banner goes in.
function drawHoldRings(R, st) {
  const L = st.lord, ctx = R.ctx, s = R.cam.s;
  const guard = st.order.mode === 'guard';
  if (guard && st.order.flag !== R.flagSeen) { R.flagSeen = st.order.flag; R.plantAt = R.t; R.plantHeld = st.order.held; }
  if (!guard) R.flagSeen = null;
  let held, ctr, a;
  if (st.phase === 'night' && !L.dead && !guard) {
    if (!R.hp || R.t - R.hpT > 0.25) { R.hp = holdPreview(st); R.hpT = R.t; }
    if (R.hp.atKeep || R.hp.n >= R.hp.total) return; // at the gate (or all squads near): everyone holds, nothing to tell apart
    ({ held, ctr } = R.hp); a = 0.45;
  } else if (guard && R.plantHeld && R.t - R.plantAt < 0.9) {
    held = R.plantHeld; ctr = {};
    for (const u of st.units) { if (!held[u.plot]) continue; const q = ctr[u.plot] || (ctr[u.plot] = [0, 0, 0]); q[0] += u.x; q[1] += u.y; q[2]++; }
    for (const id in ctr) { const q = ctr[id]; ctr[id] = [q[0] / q[2], q[1] / q[2], q[2]]; }
    a = 0.95 * (1 - (R.t - R.plantAt) / 0.9);
  } else return;
  ctx.strokeStyle = `rgba(110,170,255,${a})`; ctx.lineWidth = Math.max(1.5, s * 0.12);
  for (const id in held) { const c = ctr[id]; if (!c) continue; const r = Math.min(4, 0.8 + Math.sqrt(c[2]) * 0.32);
    ctx.beginPath(); ctx.ellipse(sx(R, c[0]), sy(R, c[1]), r * s, r * s * TILT, 0, 0, Math.PI * 2); ctx.stroke(); }
}

const COL = {
  inf: '#3e6fb8', arch: '#2a9bb0', cav: '#8a5a32', lord: '#e7b43a',
  goblin: '#7aa83a', orc: '#4f6b2c', orcarch: '#5d7a2e', skel: '#e6e0cf', harpy: '#8c5aa6', troll: '#6f8291', chief: '#5a6b7a', dragon: '#b8352b',
  wraith: '#4b5a8c', lich: '#3c3550',
};
const ROOF = { farm: '#c9a24a', barracks: '#a8443a', range: '#4c7d43', stable: '#8a6038', tower: '#8b8b93' };

export function createRenderer(canvas) {
  const ctx = canvas.getContext('2d', { alpha: false });
  const R = {
    canvas, ctx, w: 0, h: 0, dpr: 1, cam: { x: 0, y: 0, s: 24, zoom: 1, shake: 0 }, fx: [], t: 0, settings: { shake: true },
    groundCache: null, groundKey: '', offsetY: 0, alert: 0,
  };
  R.resize = () => {
    const w = canvas.clientWidth, h = canvas.clientHeight;
    // cap the backing store near 3.5 MP so big tablets do not fill the GPU
    const dpr = Math.max(1, Math.min(2, window.devicePixelRatio || 1, Math.sqrt(3.5e6 / Math.max(1, w * h))));
    R.w = w; R.h = h; R.dpr = dpr;
    canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr);
    R.groundKey = '';
  };
  R.resize();
  return R;
}

// world -> screen
function sx(R, x) { return (x - R.cam.x) * R.cam.s + R.w / 2; }
function sy(R, y, z = 0) { return ((y - R.cam.y) * TILT - z) * R.cam.s + R.h / 2; }
export function screenToWorld(R, px, py) {
  return { x: (px - R.w / 2) / R.cam.s + R.cam.x, y: (py - R.h / 2) / R.cam.s / TILT + R.cam.y };
}

export function snapCamera(R, st) {
  R.cam.x = st.lord.x; R.cam.y = st.lord.y; updateScale(R, st, 1);
}
function updateScale(R, st, k) {
  // about 36 x 22 m in view; a little wider at night with a big army
  const base = Math.sqrt((R.w * R.h) / (36 * 22 * TILT));
  // a following army stays in view: zoom out with its size (1 at 40 men, ~0.6 at 300, ~0.53 at 500)
  const n = st.units.length;
  const lead = st.order.mode === 'follow' && !st.lord.dead;
  const want = lead && n > 40 ? Math.max(0.5, Math.pow(40 / n, 0.25)) : st.phase === 'night' && n > 40 ? 0.86 : 1;
  R.cam.zoom += (want - R.cam.zoom) * k;
  R.cam.s = base * R.cam.zoom;
}

export function updateCamera(R, st, dt) {
  const L = st.lord, map = mapOf(st);
  R.offNow = (R.offNow || 0) + ((R.offsetY || 0) - (R.offNow || 0)) * (1 - Math.exp(-dt * 8));
  // leading an army: look a little back toward the men behind the lord
  let ax = 0, ay = 0;
  if (!L.dead && st.order.mode === 'follow' && st.units.length > 20) {
    let sx2 = 0, sy2 = 0, c = 0;
    for (let i = 0; i < st.units.length; i += 3) { const u = st.units[i]; if (Math.abs(u.x - L.x) < 30 && Math.abs(u.y - L.y) < 30) { sx2 += u.x; sy2 += u.y; c++; } }
    if (c) { ax = (sx2 / c - L.x) * 0.35; ay = (sy2 / c - L.y) * 0.35; }
  }
  R.camA = R.camA || { x: 0, y: 0 };
  R.camA.x += (ax - R.camA.x) * Math.min(1, dt * 2); R.camA.y += (ay - R.camA.y) * Math.min(1, dt * 2);
  const tx0 = L.dead ? map.keep.x : L.x + L.vx * 0.3 + R.camA.x;
  const ty0 = (L.dead ? map.keep.y : L.y + L.vy * 0.3 + R.camA.y) + R.offNow / (R.cam.s * TILT);
  const k = 1 - Math.exp(-dt * 7);
  R.cam.x += (tx0 - R.cam.x) * k; R.cam.y += (ty0 - R.cam.y) * k;
  updateScale(R, st, 1 - Math.exp(-dt * 1.5));
  // keep the map edge from drifting far into view
  const hw = R.w / 2 / R.cam.s, hh = R.h / 2 / R.cam.s / TILT;
  R.cam.x = Math.max(hw - 4, Math.min(map.w - hw + 4, R.cam.x));
  R.cam.y = Math.max(hh - 4 - 70 / (R.cam.s * TILT), Math.min(map.h - hh + 6 + R.offNow / (R.cam.s * TILT), R.cam.y));
  if (hw * 2 > map.w + 8) R.cam.x = map.w / 2;
  if (R.cam.shake > 0) R.cam.shake = Math.max(0, R.cam.shake - dt * 2.5);
}

// ---------- effects from sim events ----------
export function takeEvents(R, st, sfx) {
  for (const ev of st.events) {
    switch (ev.e) {
      case 'kill': {
        R.fx.push({ k: 'puff', x: ev.x, y: ev.y, t: 0, d: 0.5, c: ev.t === 'skel' ? '#ddd6c4' : '#6b4b2a' });
        if (ev.g >= 1 || Math.random() < 0.6) R.fx.push({ k: 'coin', x: ev.x, y: ev.y, t: 0, d: 0.8, g: ev.g });
        if (ENEMY[ev.t].large) R.cam.shake = Math.max(R.cam.shake, 0.5);
        break;
      }
      case 'fall': R.fx.push({ k: 'puff', x: ev.x, y: ev.y, t: 0, d: 0.5, c: '#ddd6c4' }); break;
      case 'rise': R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.5, r: 1.2, c: '#b9f' }); break;
      case 'die': R.fx.push({ k: 'puff', x: ev.x, y: ev.y, t: 0, d: 0.5, c: '#7a2a20' }); break;
      case 'swing': R.fx.push({ k: 'swing', x: ev.x, y: ev.y, r: ev.r, t: 0, d: 0.18 }); break;
      case 'thrust': R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.25, r: ev.big ? 1.8 : 1, c: '#fff' }); if (ev.big) R.cam.shake = Math.max(R.cam.shake, 0.25); break;
      case 'smash': R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.4, r: ev.r, c: '#e9d8a6' }); R.cam.shake = Math.max(R.cam.shake, 0.35); break;
      case 'burst': R.fx.push({ k: 'fire', x: ev.x, y: ev.y, t: 0, d: 0.6, r: ev.r }); break;
      case 'build': case 'upgrade': case 'keep': R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.6, r: 3.5, c: '#fff3c4' }); R.fx.push({ k: 'puff', x: ev.x, y: ev.y, t: 0, d: 0.7, c: '#c8b48a', big: 1 }); break;
      case 'ruin': R.fx.push({ k: 'puff', x: ev.x, y: ev.y, t: 0, d: 1.0, c: '#555', big: 1 }); R.cam.shake = Math.max(R.cam.shake, 0.3); break;
      case 'charge': R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.5, r: 6, c: '#ffd36b' }); R.cam.shake = Math.max(R.cam.shake, 0.3); break;
      case 'lordHit': R.lordHit = 0.25; break;
      case 'skill':
        if (ev.k === 'spin') { R.fx.push({ k: 'swing', x: ev.x, y: ev.y, r: ev.r, t: 0, d: 0.35 }); R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.45, r: ev.r, c: '#ffffff' }); }
        else if (ev.k === 'quake') { R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.6, r: ev.r, c: '#e9d8a6' }); R.fx.push({ k: 'puff', x: ev.x, y: ev.y, t: 0, d: 0.7, c: '#a8946a', big: 1 }); R.cam.shake = Math.max(R.cam.shake, 0.5); }
        else if (ev.k === 'rain') R.fx.push({ k: 'mark', x: ev.x, y: ev.y, t: 0, d: 0.55, r: ev.r });
        else if (ev.k === 'dash') R.fx.push({ k: 'ring', x: ev.x, y: ev.y, t: 0, d: 0.3, r: 2, c: '#ffd36b' });
        else if (ev.k === 'raindrop') R.fx.push({ k: 'fire', x: ev.x, y: ev.y, t: 0, d: 0.4, r: ev.r, c: 'arrow' });
        break;
      case 'keepHit': R.alert = 1; R.alertAt = { x: ev.x, y: ev.y }; break;
      case 'bhit': R.fx.push({ k: 'ring', x: ev.bx ?? ev.x, y: ev.by ?? ev.y, t: 0, d: 0.5, r: 2.6, c: '#ff5a3c' }); break;
      default: break;
    }
    if (sfx) sfx(ev);
  }
}

// ---------- ground layer (cached per map) ----------
function drawGround(R, st) {
  const map = mapOf(st), ctx = R.ctx;
  ctx.fillStyle = map.ground; ctx.fillRect(0, 0, R.w, R.h);
  // checker of soft patches for a sense of motion
  const step = 6;
  const x0 = Math.floor((R.cam.x - R.w / 2 / R.cam.s) / step) - 1, x1 = Math.ceil((R.cam.x + R.w / 2 / R.cam.s) / step) + 1;
  const y0 = Math.floor((R.cam.y - R.h / 2 / R.cam.s / TILT) / step) - 1, y1 = Math.ceil((R.cam.y + R.h / 2 / R.cam.s / TILT) / step) + 1;
  ctx.fillStyle = map.ground2;
  if (!R.lite) for (let gy = y0; gy <= y1; gy++) for (let gx = x0; gx <= x1; gx++) {
    const hsh = ((gx * 73856093) ^ (gy * 19349663)) >>> 0;
    if (hsh % 3) continue;
    const px = sx(R, gx * step + (hsh % 5)), py = sy(R, gy * step + ((hsh >> 3) % 5));
    ctx.beginPath(); ctx.ellipse(px, py, R.cam.s * 2.4, R.cam.s * 1.5 * TILT, 0, 0, Math.PI * 2); ctx.fill();
  }
  // outside the map
  ctx.fillStyle = 'rgba(20,30,20,0.55)';
  const lx = sx(R, 0), rx = sx(R, map.w), ty = sy(R, 0), by = sy(R, map.h);
  if (lx > 0) ctx.fillRect(0, 0, lx, R.h);
  if (rx < R.w) ctx.fillRect(rx, 0, R.w - rx, R.h);
  if (ty > 0) ctx.fillRect(Math.max(0, lx), 0, Math.min(R.w, rx) - Math.max(0, lx), ty);
  if (by < R.h) ctx.fillRect(Math.max(0, lx), by, Math.min(R.w, rx) - Math.max(0, lx), R.h - by);
  // hills: lighter mounds with a rim
  for (const [hx, hy, hr] of map.hills || []) {
    ctx.fillStyle = 'rgba(255,245,200,0.13)';
    ctx.beginPath(); ctx.ellipse(sx(R, hx), sy(R, hy), hr * R.cam.s, hr * R.cam.s * TILT, 0, 0, Math.PI * 2); ctx.fill();
    ctx.strokeStyle = 'rgba(80,60,30,0.35)'; ctx.lineWidth = Math.max(1.5, R.cam.s * 0.12);
    ctx.beginPath(); ctx.ellipse(sx(R, hx), sy(R, hy) + R.cam.s * 0.2, hr * R.cam.s, hr * R.cam.s * TILT, 0, 0.1, Math.PI - 0.1); ctx.stroke();
  }
  // roads
  ctx.lineCap = 'round'; ctx.lineJoin = 'round';
  for (const pass of [0, 1]) {
    ctx.strokeStyle = pass ? '#c2a878' : '#a88f63';
    ctx.lineWidth = R.cam.s * (pass ? 2.2 : 2.9);
    for (const lane of map.lanes) {
      ctx.beginPath();
      lane.pts.forEach(([x, y], i) => (i ? ctx.lineTo(sx(R, x), sy(R, y)) : ctx.moveTo(sx(R, x), sy(R, y))));
      ctx.lineTo(sx(R, map.keep.x), sy(R, map.keep.y));
      ctx.stroke();
    }
  }
  // water
  const waters = map.obstacles.filter((o) => o.k === 'water');
  ctx.fillStyle = '#4d7fa0';
  waters.forEach((o) => { ctx.beginPath(); ctx.ellipse(sx(R, o.x), sy(R, o.y), (o.r + 0.4) * R.cam.s, (o.r + 0.4) * R.cam.s * TILT, 0, 0, Math.PI * 2); ctx.fill(); });
  ctx.fillStyle = '#5b93b6';
  waters.forEach((o) => { ctx.beginPath(); ctx.ellipse(sx(R, o.x), sy(R, o.y), o.r * R.cam.s, o.r * R.cam.s * TILT, 0, 0, Math.PI * 2); ctx.fill(); });
}

// ---------- shapes ----------
function shadow(R, x, y, r) {
  const ctx = R.ctx;
  ctx.fillStyle = 'rgba(0,0,0,0.22)';
  ctx.beginPath(); ctx.ellipse(sx(R, x), sy(R, y), r * R.cam.s, r * R.cam.s * TILT * 0.8, 0, 0, Math.PI * 2); ctx.fill();
}

function drawPerson(R, o, col, size, opts = {}) {
  const ctx = R.ctx, s = R.cam.s;
  const bob = Math.hypot(o.vx || 0, o.vy || 0) > 0.5 ? Math.abs(Math.sin((R.t * 9) + o.id)) * 0.08 : 0;
  const z = (opts.z || 0) + bob;
  const x = sx(R, o.x), y = sy(R, o.y, z);
  const bw = size * 0.9 * s, bh = size * 1.25 * s;
  if (!R.lite) shadow(R, o.x, o.y, size * 0.55);
  // body
  ctx.fillStyle = o.hitT > 0 ? '#fff' : col;
  ctx.beginPath();
  ctx.roundRect(x - bw / 2, y - bh, bw, bh * 0.82, bw * 0.35);
  ctx.fill();
  // head
  ctx.fillStyle = o.hitT > 0 ? '#fff' : (opts.head || '#e8c39e');
  ctx.beginPath(); ctx.arc(x, y - bh - bw * 0.05, bw * 0.36, 0, Math.PI * 2); ctx.fill();
  if (R.lite && !opts.full) return;
  if (opts.gear) {
    ctx.fillStyle = '#9aa3ad'; ctx.beginPath(); ctx.arc(x, y - bh - bw * 0.1, bw * 0.38, Math.PI, 0); ctx.fill();
    if (opts.gear > 2) { ctx.fillStyle = '#c0392b'; ctx.fillRect(x - bw * 0.06, y - bh - bw * 0.62, bw * 0.12, bw * 0.3); }
  }
  // weapon
  const fx = o.fx || 0, fy = o.fy || 1;
  const atk = o.atk > 0 ? 1 : 0;
  if (opts.weapon === 'bow') {
    ctx.strokeStyle = '#5a3b1c'; ctx.lineWidth = Math.max(1, s * 0.08);
    ctx.beginPath(); ctx.arc(x + fx * bw * 0.6, y - bh * 0.6 + fy * bw * 0.2, bw * 0.45, Math.atan2(fy, fx) - 1.2, Math.atan2(fy, fx) + 1.2); ctx.stroke();
  } else if (opts.weapon) {
    ctx.strokeStyle = opts.weapon === 'spear' ? '#d9d4c8' : '#cfd3d8'; ctx.lineWidth = Math.max(1.2, s * 0.1);
    const len = (opts.weapon === 'spear' ? 1.5 : 0.9) * s * (1 + atk * 0.4);
    ctx.beginPath(); ctx.moveTo(x + fx * bw * 0.4, y - bh * 0.55); ctx.lineTo(x + fx * (bw * 0.4 + len), y - bh * 0.55 + fy * len * TILT); ctx.stroke();
  }
  if (opts.shield) {
    ctx.fillStyle = '#c9c2a5';
    ctx.beginPath(); ctx.ellipse(x + fx * bw * 0.5, y - bh * 0.5 + fy * bw * 0.25, bw * 0.32, bw * 0.42, 0, 0, Math.PI * 2); ctx.fill();
  }
}

function drawHorse(R, o, col, riderCol, z0 = 0) {
  const ctx = R.ctx, s = R.cam.s;
  const x = sx(R, o.x), y = sy(R, o.y, z0);
  const fx = o.fx || 0, fy = o.fy || 1;
  const run = Math.hypot(o.vx || 0, o.vy || 0) > 1 ? Math.sin(R.t * 14 + o.id) * 0.1 : 0;
  if (!R.lite) shadow(R, o.x, o.y, 0.85);
  ctx.save(); ctx.translate(x, y - (0.55 + run) * s);
  const ang = Math.atan2(fy * TILT, fx);
  ctx.rotate(Math.abs(fx) > 0.25 ? ang * 0.15 : 0);
  ctx.fillStyle = o.hitT > 0 ? '#fff' : col;
  ctx.beginPath(); ctx.ellipse(0, 0, 0.75 * s * (Math.abs(fx) * 0.6 + 0.45), 0.36 * s, 0, 0, Math.PI * 2); ctx.fill();
  // head
  ctx.beginPath(); ctx.ellipse(fx * 0.7 * s, -0.25 * s + fy * 0.1 * s, 0.2 * s, 0.17 * s, 0, 0, Math.PI * 2); ctx.fill();
  ctx.restore();
  // rider
  ctx.fillStyle = o.hitT > 0 ? '#fff' : riderCol;
  ctx.beginPath(); ctx.roundRect(x - 0.22 * s, y - 1.45 * s - run * s, 0.44 * s, 0.6 * s, 0.15 * s); ctx.fill();
  ctx.fillStyle = '#e8c39e';
  ctx.beginPath(); ctx.arc(x, y - 1.58 * s - run * s, 0.17 * s, 0, Math.PI * 2); ctx.fill();
  ctx.strokeStyle = '#d9d4c8'; ctx.lineWidth = Math.max(1.2, s * 0.08);
  ctx.beginPath(); ctx.moveTo(x, y - 1.2 * s); ctx.lineTo(x + fx * 1.4 * s, y - 1.2 * s + fy * 1.0 * s * TILT - 0.3 * s); ctx.stroke();
}

function drawEnemy(R, e) {
  const ctx = R.ctx, s = R.cam.s, def = ENEMY[e.t];
  if (!e.dead && !def.fly) {
    // foe marker: a red base ring, dashed when colour-blind help is on
    ctx.strokeStyle = 'rgba(230,50,40,0.9)'; ctx.lineWidth = Math.max(1.5, s * (R.settings.cb ? 0.14 : 0.08));
    if (R.settings.cb) ctx.setLineDash([s * 0.25, s * 0.18]);
    ctx.beginPath(); ctx.ellipse(sx(R, e.x), sy(R, e.y), def.radius * 1.25 * s, def.radius * 1.25 * s * TILT, 0, 0, Math.PI * 2); ctx.stroke();
    ctx.setLineDash([]);
  }
  if (e.dead) {
    // a fallen skeleton waiting to rise
    ctx.fillStyle = 'rgba(230,224,207,0.7)';
    ctx.beginPath(); ctx.ellipse(sx(R, e.x), sy(R, e.y), 0.5 * s, 0.25 * s, 0.3, 0, Math.PI * 2); ctx.fill();
    return;
  }
  if (def.fly) {
    const z = e.t === 'dragon' ? 4 : 2.4;
    shadow(R, e.x, e.y, def.radius * 0.9);
    const x = sx(R, e.x), y = sy(R, e.y, z);
    const flap = Math.sin(R.t * (e.t === 'dragon' ? 5 : 12) + e.id);
    const wr = def.radius * s * (e.t === 'dragon' ? 2.2 : 1.8);
    ctx.fillStyle = e.hitT > 0 ? '#fff' : (e.t === 'dragon' ? '#8f2a22' : '#6f4785');
    for (const side of [-1, 1]) {
      ctx.beginPath(); ctx.moveTo(x, y);
      ctx.quadraticCurveTo(x + side * wr * 0.6, y - wr * (0.5 + flap * 0.4), x + side * wr, y + wr * 0.1 - flap * wr * 0.3);
      ctx.quadraticCurveTo(x + side * wr * 0.5, y + wr * 0.15, x, y + wr * 0.1); ctx.fill();
    }
    ctx.fillStyle = e.hitT > 0 ? '#fff' : COL[e.t];
    ctx.beginPath(); ctx.ellipse(x, y, def.radius * s * 0.8, def.radius * s * 0.6, 0, 0, Math.PI * 2); ctx.fill();
    ctx.beginPath(); ctx.arc(x + (e.fx || 0) * def.radius * s * 0.8, y - def.radius * s * 0.4, def.radius * s * 0.4, 0, Math.PI * 2); ctx.fill();
    if (e.t === 'dragon' && e.atk > 0) { ctx.fillStyle = 'rgba(255,150,40,0.8)'; ctx.beginPath(); ctx.arc(x + (e.fx || 0) * 2 * s, y, s * 0.8, 0, Math.PI * 2); ctx.fill(); }
  } else {
    const size = def.radius * 2.1;
    const opts = { head: e.t === 'skel' || e.t === 'lich' ? '#efe9d8' : COL[e.t], weapon: def.ranged ? 'bow' : 'sword' };
    if (def.large) opts.weapon = 'spear';
    drawPerson(R, e, COL[e.t], size, opts);
    // eyes
    ctx.fillStyle = e.t === 'skel' ? '#222' : '#ff4b2b';
    const x = sx(R, e.x), y = sy(R, e.y, 0.08) - size * 1.25 * s - size * 0.9 * s * 0.05;
    ctx.fillRect(x - size * 0.13 * s, y - 1, Math.max(1.5, s * 0.08), Math.max(1.5, s * 0.08));
    ctx.fillRect(x + size * 0.06 * s, y - 1, Math.max(1.5, s * 0.08), Math.max(1.5, s * 0.08));
    if (e.t === 'chief' || e.t === 'lich') { ctx.fillStyle = '#ffd24a'; ctx.fillRect(x - size * 0.2 * s, y - size * 0.45 * s, size * 0.4 * s, size * 0.15 * s); }
  }
  if (e.stun > 0) {
    ctx.fillStyle = '#ffe680'; ctx.font = `${Math.max(10, Math.round(s * 0.6))}px sans-serif`; ctx.textAlign = 'center';
    ctx.fillText('✦', sx(R, e.x) + Math.sin(R.t * 8) * s * 0.4, sy(R, e.y, def.radius * 3.2));
  }
  if (e.elite) { ctx.strokeStyle = '#ffd34d'; ctx.lineWidth = 2; ctx.beginPath(); ctx.arc(sx(R, e.x), sy(R, e.y, def.radius * 2.2), def.radius * s * 0.9, Math.PI * 1.1, Math.PI * 1.9); ctx.stroke(); }
  if (e.hp < e.maxHp) bar(R, e.x, e.y, (def.fly ? (e.t === 'dragon' ? 4 : 2.4) : 0) + def.radius * 2.9, def.boss ? 3 : def.large ? 1.6 : 0.9, e.hp / e.maxHp, '#e0483a');
}

function bar(R, x, y, z, w, f, col) {
  const ctx = R.ctx, s = R.cam.s;
  const px = sx(R, x) - w * s / 2, py = sy(R, y, z);
  const hgt = Math.max(3, s * 0.14);
  ctx.fillStyle = 'rgba(0,0,0,0.55)'; ctx.fillRect(px - 1, py - 1, w * s + 2, hgt + 2);
  ctx.fillStyle = col; ctx.fillRect(px, py, w * s * Math.max(0, f), hgt);
}

function drawBox(R, x, y, w, d, hgt, wall, roof, roofH = 0) {
  // a box w x d metres on the ground, hgt metres tall, with an optional pointed roof
  const ctx = R.ctx, s = R.cam.s;
  const l = sx(R, x - w / 2), r = sx(R, x + w / 2);
  const front = sy(R, y + d / 2), back = sy(R, y - d / 2);
  const H = hgt * s;
  ctx.fillStyle = wall; ctx.fillRect(l, front - H, r - l, H);
  ctx.fillStyle = shade(wall, -0.18); ctx.fillRect(l, front - H, r - l, Math.max(1, s * 0.12));
  // top
  if (roofH > 0) {
    ctx.fillStyle = roof;
    ctx.beginPath();
    ctx.moveTo(l - s * 0.2, front - H); ctx.lineTo(r + s * 0.2, front - H);
    ctx.lineTo(r + s * 0.2 - (r - l) * 0.1, back - H - roofH * s * 0.3);
    ctx.lineTo((l + r) / 2, back - H - roofH * s);
    ctx.lineTo(l - s * 0.2 + (r - l) * 0.1, back - H - roofH * s * 0.3);
    ctx.closePath(); ctx.fill();
    ctx.fillStyle = shade(roof, 0.12);
    ctx.beginPath(); ctx.moveTo((l + r) / 2, back - H - roofH * s); ctx.lineTo(r + s * 0.2, front - H); ctx.lineTo((l + r) / 2 + (r - l) * 0.05, front - H); ctx.closePath(); ctx.fill();
  } else {
    ctx.fillStyle = roof; ctx.fillRect(l, back - H, r - l, front - back);
  }
}
function shade(hex, k) {
  const n = parseInt(hex.slice(1), 16);
  let r = (n >> 16) & 255, g = (n >> 8) & 255, b = n & 255;
  const f = (c) => Math.max(0, Math.min(255, Math.round(k > 0 ? c + (255 - c) * k : c * (1 + k))));
  r = f(r); g = f(g); b = f(b);
  return `rgb(${r},${g},${b})`;
}

function drawBuilding(R, st, p) {
  const ctx = R.ctx, s = R.cam.s, b = p.b, def = BUILD[b.kind];
  const sc = 1 + (b.lv - 1) * 0.15;
  if (b.dead) {
    ctx.fillStyle = '#4a4540';
    for (let i = 0; i < 5; i++) {
      ctx.beginPath(); ctx.ellipse(sx(R, p.x + Math.cos(i * 2.1) * 0.9), sy(R, p.y + Math.sin(i * 2.1) * 0.7), 0.6 * s, 0.35 * s, i, 0, Math.PI * 2); ctx.fill();
    }
    return;
  }
  shadow(R, p.x + 0.4, p.y + 0.3, def.radius * 1.1);
  const hit = b.hitT > 0;
  if (b.kind === 'farm') {
    // fields
    ctx.fillStyle = '#d8bf62';
    for (const [ox, oy] of [[-1.6, 1.4], [1.6, 1.4], [-1.6, -1.2], [1.6, -1.2]].slice(0, 1 + b.lv)) {
      ctx.fillRect(sx(R, p.x + ox - 0.9), sy(R, p.y + oy - 0.6), 1.8 * s, 1.2 * s * TILT);
    }
    drawBox(R, p.x, p.y, 2.0 * sc, 1.6, 1.0 * sc, hit ? '#fff' : '#d9c7a3', ROOF.farm, 1.0 * sc);
  } else if (b.kind === 'tower') {
    drawBox(R, p.x, p.y, 1.8, 1.8, 3.4 + b.lv * 0.5, hit ? '#fff' : '#a5a39b', '#8b8b93', 0);
    const top = sy(R, p.y + 0.9) - (3.4 + b.lv * 0.5) * s;
    ctx.fillStyle = '#6e6d73';
    for (let i = 0; i < 3; i++) ctx.fillRect(sx(R, p.x - 0.9) + i * 0.7 * s, top - 0.4 * s, 0.4 * s, 0.4 * s);
    for (let i = 0; i < Math.min(3, b.lv + 1) && !R.lite; i++) { // the tower's archers
      const ax = sx(R, p.x - 0.55) + i * 0.55 * s;
      ctx.fillStyle = COL.arch; ctx.fillRect(ax - 0.17 * s, top - 0.95 * s, 0.34 * s, 0.45 * s);
      ctx.fillStyle = '#e8c39e'; ctx.beginPath(); ctx.arc(ax, top - 1.08 * s, 0.16 * s, 0, Math.PI * 2); ctx.fill();
    }
    if (b.branch === 'flame') { ctx.fillStyle = '#ff8a2a'; ctx.beginPath(); ctx.arc(sx(R, p.x), top - 0.6 * s, 0.35 * s, 0, Math.PI * 2); ctx.fill(); }
  } else {
    const w = { barracks: 3.0, range: 2.6, stable: 3.4 }[b.kind] * sc;
    drawBox(R, p.x, p.y, w, 2.0, 1.4 * sc, hit ? '#fff' : '#cdb896', ROOF[b.kind], 1.3 * sc);
    if (b.kind === 'range') {
      ctx.fillStyle = '#f2efe6'; ctx.beginPath(); ctx.arc(sx(R, p.x + w / 2 + 0.6), sy(R, p.y + 0.6, 0.9), 0.45 * s, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = '#c0392b'; ctx.beginPath(); ctx.arc(sx(R, p.x + w / 2 + 0.6), sy(R, p.y + 0.6, 0.9), 0.2 * s, 0, Math.PI * 2); ctx.fill();
    }
    // banner with the level
    const fx = sx(R, p.x - w / 2 + 0.2), fy = sy(R, p.y + 1) - 1.4 * sc * s;
    ctx.strokeStyle = '#3a2a1a'; ctx.lineWidth = Math.max(1, s * 0.06);
    ctx.beginPath(); ctx.moveTo(fx, fy); ctx.lineTo(fx, fy - 1.6 * s); ctx.stroke();
    ctx.fillStyle = '#2f5fae'; ctx.fillRect(fx, fy - 1.6 * s, 0.7 * s, 0.45 * s);
  }
  // level pips
  for (let i = 0; i < b.lv; i++) {
    ctx.fillStyle = '#ffd34d';
    ctx.beginPath(); ctx.arc(sx(R, p.x) + (i - (b.lv - 1) / 2) * 0.42 * s, sy(R, p.y + 1.3) + 0.25 * s, Math.max(2, 0.14 * s), 0, Math.PI * 2); ctx.fill();
  }
  if (b.hp < b.maxHp) bar(R, p.x, p.y, 3.6, 2, b.hp / b.maxHp, '#e0a33a');
}

function drawKeep(R, st) {
  const ctx = R.ctx, s = R.cam.s, k = mapOf(st).keep, lv = st.keep.lv;
  const wallR = KEEP.radius;
  // wall ring (back half first, then keep, then front half)
  const ring = (front) => {
    const n = 28;
    for (let i = 0; i < n; i++) {
      const a = (i / n) * Math.PI * 2;
      const y = Math.sin(a);
      if ((y > 0) !== front) continue;
      const wx = k.x + Math.cos(a) * wallR, wy = k.y + y * wallR;
      const hgt = 0.9 + lv * 0.35;
      ctx.fillStyle = st.keep.hitT > 0 ? '#fff' : (lv >= 2 ? '#a9a59a' : '#8a6a44');
      ctx.fillRect(sx(R, wx) - 0.55 * s, sy(R, wy) - hgt * s, 1.1 * s, hgt * s);
      ctx.fillStyle = lv >= 2 ? '#c4c0b4' : '#a3825a';
      ctx.fillRect(sx(R, wx) - 0.55 * s, sy(R, wy) - hgt * s - 0.25 * s, 1.1 * s, 0.3 * s);
    }
  };
  shadow(R, k.x + 0.5, k.y + 0.5, wallR + 0.6);
  ctx.fillStyle = '#9b8c6c';
  ctx.beginPath(); ctx.ellipse(sx(R, k.x), sy(R, k.y), wallR * s, wallR * s * TILT, 0, 0, Math.PI * 2); ctx.fill();
  ring(false);
  const H = 3.2 + lv * 0.8;
  drawBox(R, k.x, k.y, 3.2, 3.0, H, st.keep.hitT > 0 ? '#fff' : '#b8b2a4', '#9d978a', 0);
  // turrets
  const top = sy(R, k.y + 1.5) - H * s;
  ctx.fillStyle = '#8e887b';
  for (let i = 0; i < 4; i++) ctx.fillRect(sx(R, k.x - 1.6) + i * 0.9 * s, top - 0.45 * s, 0.5 * s, 0.45 * s);
  // flag
  ctx.strokeStyle = '#3a2a1a'; ctx.lineWidth = Math.max(1, s * 0.08);
  ctx.beginPath(); ctx.moveTo(sx(R, k.x), top); ctx.lineTo(sx(R, k.x), top - 2.2 * s); ctx.stroke();
  const wave = Math.sin(R.t * 4) * 0.15 * s;
  ctx.fillStyle = '#2f5fae';
  ctx.beginPath(); ctx.moveTo(sx(R, k.x), top - 2.2 * s); ctx.lineTo(sx(R, k.x) + 1.3 * s, top - 1.95 * s + wave); ctx.lineTo(sx(R, k.x), top - 1.6 * s); ctx.fill();
  ring(true);
}

function drawTree(R, o) {
  const ctx = R.ctx, s = R.cam.s;
  shadow(R, o.x + 0.3, o.y + 0.2, o.r * 0.9);
  ctx.fillStyle = '#5a3e25'; ctx.fillRect(sx(R, o.x) - 0.15 * s, sy(R, o.y) - 1.2 * s, 0.3 * s, 1.2 * s);
  ctx.fillStyle = '#2f5a2c';
  ctx.beginPath(); ctx.ellipse(sx(R, o.x), sy(R, o.y) - (1.2 + o.r * 0.6) * s, o.r * s, o.r * s * 0.9, 0, 0, Math.PI * 2); ctx.fill();
  ctx.fillStyle = '#3d6e37';
  ctx.beginPath(); ctx.ellipse(sx(R, o.x) - o.r * 0.25 * s, sy(R, o.y) - (1.35 + o.r * 0.7) * s, o.r * 0.6 * s, o.r * 0.5 * s, 0, 0, Math.PI * 2); ctx.fill();
}
function drawRock(R, o) {
  const ctx = R.ctx, s = R.cam.s;
  shadow(R, o.x + 0.3, o.y + 0.2, o.r);
  ctx.fillStyle = '#7d7b74';
  ctx.beginPath(); ctx.ellipse(sx(R, o.x), sy(R, o.y) - o.r * 0.4 * s, o.r * s, o.r * 0.75 * s, 0, 0, Math.PI * 2); ctx.fill();
  ctx.fillStyle = '#9a978e';
  ctx.beginPath(); ctx.ellipse(sx(R, o.x) - o.r * 0.25 * s, sy(R, o.y) - o.r * 0.65 * s, o.r * 0.55 * s, o.r * 0.4 * s, 0, 0, Math.PI * 2); ctx.fill();
}

function drawPlot(R, st, p, near) {
  const ctx = R.ctx, s = R.cam.s;
  const open = plotOpen(st, p);
  const x = sx(R, p.x), y = sy(R, p.y), hw = 1.9 * s, hh = 1.9 * s * TILT;
  ctx.save();
  ctx.setLineDash([s * 0.45, s * 0.3]);
  ctx.lineWidth = Math.max(1.5, s * (near ? 0.16 : 0.1));
  ctx.strokeStyle = !open ? 'rgba(255,255,255,0.18)' : near ? '#fff3b0' : 'rgba(255,248,220,0.6)';
  ctx.fillStyle = near ? 'rgba(255,240,170,0.22)' : open ? 'rgba(255,248,220,0.08)' : 'rgba(0,0,0,0.06)';
  ctx.beginPath(); ctx.roundRect(x - hw, y - hh, hw * 2, hh * 2, s * 0.4); ctx.fill(); ctx.stroke();
  ctx.restore();
  if (!open) {
    ctx.fillStyle = 'rgba(255,255,255,0.35)'; ctx.font = `${Math.round(s * 0.9)}px sans-serif`; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.fillText('🔒', x, y);
  } else if (!near) {
    ctx.fillStyle = 'rgba(255,248,220,0.7)'; ctx.font = `bold ${Math.round(s * 1.1)}px sans-serif`; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.fillText(p.hill ? '⛰' : p.gate ? '⚑' : '+', x, y);
  }
}

function drawLord(R, st, ghost) {
  const L = st.lord, ctx = R.ctx, s = R.cam.s;
  if (L.dead) return;
  if (ghost) { drawHorse(R, { ...L, id: 0, vx: 0, vy: 0 }, '#f1ece0', COL.lord); return; }
  // ring under the lord
  ctx.strokeStyle = 'rgba(255,215,80,0.85)'; ctx.lineWidth = Math.max(2, s * 0.1);
  ctx.beginPath(); ctx.ellipse(sx(R, L.x), sy(R, L.y), 1.1 * s, 1.1 * s * TILT, 0, 0, Math.PI * 2); ctx.stroke();
  drawHorse(R, { ...L, id: 0 }, '#f1ece0', R.lordHit > 0 ? '#fff' : COL.lord);
  // banner
  const x = sx(R, L.x) - (L.fx || 0) * 0.3 * s, top = sy(R, L.y) - 3.2 * s;
  ctx.strokeStyle = '#3a2a1a'; ctx.lineWidth = Math.max(1.5, s * 0.09);
  ctx.beginPath(); ctx.moveTo(x, sy(R, L.y) - 1.1 * s); ctx.lineTo(x, top); ctx.stroke();
  const wave = Math.sin(R.t * 6) * 0.15 * s;
  ctx.fillStyle = st.order.mode === 'follow' ? '#e7b43a' : '#2f5fae';
  ctx.beginPath(); ctx.moveTo(x, top); ctx.lineTo(x + 1.2 * s, top + 0.25 * s + wave); ctx.lineTo(x, top + 0.7 * s); ctx.fill();
  if (L.hp < L.maxHp) bar(R, L.x, L.y, 3.5, 1.6, L.hp / L.maxHp, '#58c35a');
}

function drawSoldier(R, st, u, b) {
  if (u.t === 'cav') {
    drawHorse(R, u, '#6a4a2c', b && b.branch === 'lancer' ? '#2c4f8a' : COL.inf);
  } else {
    const opts = u.t === 'arch' ? { weapon: 'bow', head: '#e8c39e' } : { weapon: b && b.branch === 'pike' ? 'spear' : 'sword', shield: b && b.branch === 'shield' };
    const lv = b ? b.lv : 1;
    opts.gear = lv >= 3 ? 3 : lv >= 2 || (st.perks || []).includes('armor') ? 2 : 0;
    drawPerson(R, u, b && b.branch === 'fire' && u.t === 'arch' ? '#8a4b2a' : COL[u.t], 0.85, opts);
  }
  if (u.vet > 0 && R.cam.s > 14) {
    const ctx = R.ctx, s = R.cam.s, x = sx(R, u.x), y = sy(R, u.y, u.t === 'cav' ? 1.95 : 1.35);
    ctx.strokeStyle = '#ffd34d'; ctx.lineWidth = Math.max(1, s * 0.06);
    for (let i = 0; i < u.vet; i++) { ctx.beginPath(); ctx.moveTo(x - s * 0.18, y - i * s * 0.13); ctx.lineTo(x, y - s * 0.1 - i * s * 0.13); ctx.lineTo(x + s * 0.18, y - i * s * 0.13); ctx.stroke(); }
  }
  if (u.hp < u.maxHp) bar(R, u.x, u.y, u.t === 'cav' ? 2.0 : 1.4, 0.8, u.hp / u.maxHp, '#58c35a');
}

function drawShot(R, s) {
  const ctx = R.ctx, sc = R.cam.s;
  const f = Math.min(1, s.t / s.dur);
  const x = s.x0 + (s.tx - s.x0) * f, y = s.y0 + (s.ty - s.y0) * f;
  const arc = s.kind === 'bolt' ? 0.5 : 2.0;
  const z = 1.2 + Math.sin(f * Math.PI) * arc * Math.min(1, s.dur * 2);
  if (s.kind === 'rain') {
    ctx.strokeStyle = '#f4ecd8'; ctx.lineWidth = Math.max(1, sc * 0.06);
    for (let i = 0; i < 9; i++) {
      const ox = Math.cos(i * 2.4) * (s.aoe || 4) * 0.7 * (i / 9 + 0.2), oy = Math.sin(i * 2.4) * (s.aoe || 4) * 0.7 * (i / 9 + 0.2);
      const px = sx(R, s.tx + ox), py = sy(R, s.ty + oy, (1 - f) * 7);
      ctx.beginPath(); ctx.moveTo(px, py - sc * 0.7); ctx.lineTo(px, py); ctx.stroke();
    }
    return;
  }
  if (s.kind === 'breath' || s.kind === 'flame') {
    ctx.fillStyle = s.kind === 'breath' ? 'rgba(255,120,30,0.85)' : 'rgba(255,170,60,0.85)';
    ctx.beginPath(); ctx.arc(sx(R, x), sy(R, y, z + 1), sc * (0.4 + f * 0.5), 0, Math.PI * 2); ctx.fill();
    return;
  }
  const dx = s.tx - s.x0, dy = (s.ty - s.y0) * TILT, n = Math.hypot(dx, dy) || 1;
  const len = (s.kind === 'bolt' ? 1.3 : 0.75) * sc;
  ctx.strokeStyle = s.fire ? '#ff9a3c' : s.kind === 'earrow' ? '#3a2a1a' : '#f4ecd8';
  ctx.lineWidth = Math.max(1, sc * (s.kind === 'bolt' ? 0.14 : 0.07));
  const px = sx(R, x), py = sy(R, y, z);
  ctx.beginPath(); ctx.moveTo(px - dx / n * len, py - dy / n * len); ctx.lineTo(px, py); ctx.stroke();
}

function drawFx(R, dt) {
  const ctx = R.ctx, s = R.cam.s;
  const keep = [];
  for (const f of R.fx) {
    f.t += dt;
    if (f.t > f.d) continue;
    keep.push(f);
    const k = f.t / f.d;
    if (f.k === 'puff') {
      ctx.fillStyle = f.c; ctx.globalAlpha = 0.6 * (1 - k);
      const r = (f.big ? 2.2 : 0.7) * (0.5 + k) * s;
      ctx.beginPath(); ctx.ellipse(sx(R, f.x), sy(R, f.y, 0.4 + k), r, r * 0.7, 0, 0, Math.PI * 2); ctx.fill();
      ctx.globalAlpha = 1;
    } else if (f.k === 'ring') {
      ctx.strokeStyle = f.c; ctx.globalAlpha = 1 - k; ctx.lineWidth = Math.max(1.5, s * 0.15);
      ctx.beginPath(); ctx.ellipse(sx(R, f.x), sy(R, f.y), f.r * (0.3 + k) * s, f.r * (0.3 + k) * s * TILT, 0, 0, Math.PI * 2); ctx.stroke();
      ctx.globalAlpha = 1;
    } else if (f.k === 'swing') {
      ctx.strokeStyle = 'rgba(255,255,255,0.85)'; ctx.globalAlpha = 1 - k; ctx.lineWidth = Math.max(2, s * 0.2);
      ctx.beginPath(); ctx.ellipse(sx(R, f.x), sy(R, f.y, 0.8), f.r * s, f.r * s * TILT, 0, k * 6, k * 6 + 2.4); ctx.stroke();
      ctx.globalAlpha = 1;
    } else if (f.k === 'fire') {
      ctx.fillStyle = `rgba(255,${120 + Math.round(k * 80)},40,${0.55 * (1 - k)})`;
      ctx.beginPath(); ctx.ellipse(sx(R, f.x), sy(R, f.y), f.r * s, f.r * s * TILT, 0, 0, Math.PI * 2); ctx.fill();
    } else if (f.k === 'mark') {
      ctx.strokeStyle = 'rgba(255,230,150,' + (0.9 * (1 - k)) + ')'; ctx.lineWidth = Math.max(1.5, s * 0.1); ctx.setLineDash([s * 0.4, s * 0.25]);
      ctx.beginPath(); ctx.ellipse(sx(R, f.x), sy(R, f.y), f.r * s, f.r * s * TILT, 0, 0, Math.PI * 2); ctx.stroke(); ctx.setLineDash([]);
    } else if (f.k === 'coin') {
      ctx.globalAlpha = 1 - k * k;
      ctx.fillStyle = '#ffd34d'; ctx.font = `bold ${Math.max(11, Math.round(s * 0.7))}px sans-serif`; ctx.textAlign = 'center';
      ctx.fillText(`+${f.g >= 1 ? Math.round(f.g) : '½'}`, sx(R, f.x), sy(R, f.y, 1.8 + k * 1.5));
      ctx.globalAlpha = 1;
    }
  }
  R.fx = keep.length > 400 ? keep.slice(-400) : keep;
}

// The keep off screen: a small castle marker at the edge pointing home.
function drawKeepMarker(R, st) {
  const k = mapOf(st).keep, ctx = R.ctx, pad = 40;
  let px = sx(R, k.x), py = sy(R, k.y);
  if (px > -20 && px < R.w + 20 && py > 40 && py < R.h + 20) return;
  const cx = R.w / 2, cy = R.h / 2, vx = px - cx, vy = py - cy;
  const f = Math.min((R.w / 2 - pad) / Math.abs(vx || 1e-6), (R.h / 2 - pad - 24) / Math.abs(vy || 1e-6));
  px = cx + vx * f; py = cy + vy * f;
  ctx.save(); ctx.translate(px, py); ctx.rotate(Math.atan2(vy, vx));
  ctx.fillStyle = 'rgba(231,180,58,0.95)'; ctx.beginPath(); ctx.moveTo(26, 0); ctx.lineTo(12, -9); ctx.lineTo(12, 9); ctx.fill();
  ctx.restore();
  ctx.fillStyle = 'rgba(20,16,10,0.75)'; ctx.beginPath(); ctx.arc(px, py, 14, 0, Math.PI * 2); ctx.fill();
  ctx.font = '16px sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillText('🏰', px, py + 1);
}

// Arrows at the screen edge and banners at lane mouths: where tonight's foes will come from.
function drawLanePreview(R, st) {
  const map = mapOf(st), ctx = R.ctx, s = R.cam.s;
  if (!st.preview) return;
  st.preview.forEach((p) => {
    const lane = map.lanes[p.lane];
    const counts = {};
    p.list.forEach((t) => { counts[t] = (counts[t] || 0) + 1; });
    const [x0, y0] = lane.pts[0], [x1, y1] = lane.pts[1];
    const dx = x1 - x0, dy = y1 - y0, n = Math.hypot(dx, dy);
    const mx = x0 + dx / n * 6, my = y0 + dy / n * 6;
    let px = sx(R, mx), py = sy(R, my);
    const pad = 46;
    const onScreen = px > pad && px < R.w - pad && py > pad && py < R.h - pad;
    const dark = (st.muts || []).includes('dark');
    const label = dark ? '❓ ?' : Object.entries(counts).map(([t, c]) => `${ENEMY[t].icon}${c}`).join(' ');
    if (!onScreen) {
      // clamp toward the screen edge along the line from the screen centre
      const cx = R.w / 2, cy = R.h / 2;
      const vx = px - cx, vy = py - cy;
      const f = Math.min((R.w / 2 - pad) / Math.abs(vx || 1e-6), (R.h / 2 - pad - 10) / Math.abs(vy || 1e-6));
      px = cx + vx * f; py = cy + vy * f;
      const ang = Math.atan2(vy, vx);
      ctx.save(); ctx.translate(px, py); ctx.rotate(ang);
      ctx.fillStyle = 'rgba(200,40,30,0.9)';
      ctx.beginPath(); ctx.moveTo(22, 0); ctx.lineTo(4, -12); ctx.lineTo(4, 12); ctx.fill();
      ctx.restore();
    } else {
      ctx.fillStyle = 'rgba(200,40,30,0.85)';
      ctx.beginPath(); ctx.moveTo(px, py - 2.2 * s); ctx.lineTo(px, py); ctx.lineWidth = 2; ctx.strokeStyle = '#3a2a1a'; ctx.stroke();
      ctx.fillRect(px, py - 2.2 * s, 1.2 * s, 0.8 * s);
    }
    ctx.font = 'bold 13px sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    const tw = ctx.measureText(label).width + 14;
    const ly = py + (onScreen ? 14 : py < R.h / 2 ? 26 : -26);
    const lx = Math.max(tw / 2 + 4, Math.min(R.w - tw / 2 - 4, px));
    ctx.fillStyle = 'rgba(30,10,10,0.72)';
    ctx.beginPath(); ctx.roundRect(lx - tw / 2, ly - 12, tw, 24, 8); ctx.fill();
    ctx.fillStyle = '#fff'; ctx.fillText(label, lx, ly + 1);
  });
}

// Night: red arrows at the screen edge toward foes out of view.
function drawThreatArrows(R, st) {
  const ctx = R.ctx;
  const groups = [];
  for (const e of st.enemies) {
    if (e.dead) continue;
    const px = sx(R, e.x), py = sy(R, e.y);
    if (px > 0 && px < R.w && py > 0 && py < R.h) continue;
    const ang = Math.atan2(py - R.h / 2, px - R.w / 2);
    const g = groups.find((q) => Math.abs(q.a - ang) < 0.35);
    if (g) g.n++; else groups.push({ a: ang, n: 1, boss: ENEMY[e.t].boss });
  }
  for (const g of groups) {
    const pad = 30;
    const vx = Math.cos(g.a), vy = Math.sin(g.a);
    const f = Math.min((R.w / 2 - pad) / Math.abs(vx || 1e-6), (R.h / 2 - pad) / Math.abs(vy || 1e-6));
    const px = R.w / 2 + vx * f, py = Math.max(78, R.h / 2 + vy * f); // stay below the top bar
    ctx.save(); ctx.translate(px, py); ctx.rotate(g.a);
    ctx.fillStyle = g.boss ? 'rgba(255,60,30,0.95)' : 'rgba(220,50,40,0.8)';
    const sz = Math.min(26, 12 + g.n);
    ctx.beginPath(); ctx.moveTo(sz, 0); ctx.lineTo(-4, -sz * 0.6); ctx.lineTo(-4, sz * 0.6); ctx.fill();
    ctx.restore();
    const lx = px - vx * 24, ly = py - vy * 20;
    ctx.fillStyle = 'rgba(30,10,10,0.8)'; ctx.beginPath(); ctx.roundRect(lx - 14, ly - 10, 28, 20, 8); ctx.fill();
    ctx.fillStyle = '#fff'; ctx.font = 'bold 14px sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
    ctx.fillText(String(g.n), lx, ly + 1);
  }
}

// ---------- frame ----------
export function render(R, st, dt, ui = {}) {
  R.t += dt;
  if (R.lordHit > 0) R.lordHit -= dt;
  const ctx = R.ctx;
  ctx.setTransform(R.dpr, 0, 0, R.dpr, 0, 0);
  const shake = R.settings.shake && R.cam.shake > 0 ? R.cam.shake * 6 : 0;
  if (shake) ctx.translate((Math.random() - 0.5) * shake, (Math.random() - 0.5) * shake);
  drawGround(R, st);
  const map = mapOf(st);
  const L = st.lord;
  // plots on the ground (day, or empty ones at night faintly)
  const near = st.phase === 'day' && !L.dead && Math.hypot(L.vx, L.vy) < 1.5 ? plotNear(st, L.x, L.y) : null;
  const viewR = (Math.max(R.w, R.h) / R.cam.s) * 0.75 + 4;
  const inView = (x, y) => Math.abs(x - R.cam.x) < viewR && Math.abs(y - R.cam.y) < viewR;
  if (st.phase === 'day') for (const p of st.plots) if (!p.b && inView(p.x, p.y)) drawPlot(R, st, p, p === near);
  if (st.phase === 'day' && atKeep(st)) {
    ctx.strokeStyle = '#fff3b0'; ctx.lineWidth = 3; ctx.setLineDash([8, 6]);
    ctx.beginPath(); ctx.ellipse(sx(R, map.keep.x), sy(R, map.keep.y), (KEEP.radius + 1) * R.cam.s, (KEEP.radius + 1) * R.cam.s * TILT, 0, 0, Math.PI * 2); ctx.stroke();
    ctx.setLineDash([]);
  }
  // collect drawables, sort by y
  const items = [];
  for (const o of map.obstacles) if (o.k !== 'water' && inView(o.x, o.y)) items.push({ y: o.y, f: o.k === 'tree' ? drawTree : drawRock, o });
  const bmap = {};
  for (const p of st.plots) { bmap[p.id] = p.b; if (p.b && inView(p.x, p.y)) items.push({ y: p.y, f: (R2, o) => drawBuilding(R2, st, o), o: p }); }
  items.push({ y: map.keep.y, f: () => drawKeep(R, st) });
  for (const u of st.units) if (inView(u.x, u.y)) items.push({ y: u.y, f: (R2, o) => drawSoldier(R2, st, o, bmap[o.plot]), o: u });
  for (const e of st.enemies) if (inView(e.x, e.y)) items.push({ y: e.y + (ENEMY[e.t].fly ? 3 : 0), f: drawEnemy, o: e });
  if (!L.dead) items.push({ y: L.y, f: () => drawLord(R, st) });
  // the banner the lord planted: the army holds here
  if (st.order.mode === 'guard' && st.order.flag && st.units.length) {
    const F = st.order.flag, s = R.cam.s, x = sx(R, F.x), y = sy(R, F.y);
    if (st.phase === 'night') {
      ctx.strokeStyle = 'rgba(90,150,255,0.3)'; ctx.lineWidth = Math.max(1.5, s * 0.1); ctx.setLineDash([s * 0.6, s * 0.5]);
      const ar = auraR(st); ctx.beginPath(); ctx.ellipse(x, y, ar * s, ar * s * TILT, 0, 0, Math.PI * 2); ctx.stroke(); ctx.setLineDash([]); // same radius as the banner's effect
    }
    items.push({ y: F.y, f: () => {
      ctx.strokeStyle = '#3a2a1a'; ctx.lineWidth = Math.max(2, s * 0.12);
      ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(x, y - 3.6 * s); ctx.stroke();
      const w = Math.sin(R.t * 5) * 0.15 * s;
      ctx.fillStyle = '#2f5fae'; ctx.strokeStyle = '#f3e6c4'; ctx.lineWidth = Math.max(1, s * 0.06);
      ctx.beginPath(); ctx.moveTo(x, y - 3.6 * s); ctx.lineTo(x + 1.5 * s, y - 3.3 * s + w); ctx.lineTo(x, y - 2.7 * s); ctx.closePath(); ctx.fill(); ctx.stroke();
    } });
  }
  if (st.phase === 'night' && !L.dead && st.order.mode === 'follow') {
    const ar = auraR(st);
    ctx.strokeStyle = 'rgba(255,215,80,0.28)'; ctx.lineWidth = Math.max(1.5, R.cam.s * 0.1); ctx.setLineDash([R.cam.s * 0.6, R.cam.s * 0.5]);
    ctx.beginPath(); ctx.ellipse(sx(R, L.x), sy(R, L.y), ar * R.cam.s, ar * R.cam.s * TILT, 0, 0, Math.PI * 2); ctx.stroke(); ctx.setLineDash([]);
  }
  drawHoldRings(R, st);
  items.sort((a, b) => a.y - b.y);
  for (const it of items) it.f(R, it.o);
  // the lord is never lost behind trees or houses: a faint copy on top
  if (!L.dead) { ctx.globalAlpha = 0.4; drawLord(R, st, true); ctx.globalAlpha = 1; }
  for (const s of st.shots) drawShot(R, s);
  drawFx(R, dt);
  // night tint with light around the lord
  if (st.phase === 'night' || st.phase === 'dawn') {
    const a = st.phase === 'dawn' ? Math.max(0, st.dawnT / 2.2) * 0.42 : 0.42;
    const g = ctx.createRadialGradient(R.w / 2, R.h / 2, Math.min(R.w, R.h) * 0.25, R.w / 2, R.h / 2, Math.max(R.w, R.h) * 0.7);
    g.addColorStop(0, `rgba(15,25,60,${a * 0.45})`); g.addColorStop(1, `rgba(10,15,45,${a})`);
    ctx.fillStyle = g; ctx.fillRect(-10, -10, R.w + 20, R.h + 20);
  }
  if (R.alert > 0) {
    R.alert = Math.max(0, R.alert - dt * 0.8);
    ctx.strokeStyle = `rgba(230,40,30,${0.55 * R.alert})`; ctx.lineWidth = 14;
    ctx.strokeRect(0, 0, R.w, R.h);
  }
  if (st.phase === 'day') drawLanePreview(R, st);
  drawKeepMarker(R, st);
  if (st.phase === 'night') drawThreatArrows(R, st);
  if (ui.hint) drawHint(R, ui.hint);
}

// A bouncing arrow over a world point, used by the first-run guide.
function drawHint(R, h) {
  const ctx = R.ctx;
  const px = sx(R, h.x), py = sy(R, h.y, h.z || 2.5) - Math.abs(Math.sin(R.t * 4)) * 10;
  const pad = 40;
  if (px < pad || px > R.w - pad || py < pad || py > R.h - pad) {
    const ang = Math.atan2(py - R.h / 2, px - R.w / 2);
    const vx = Math.cos(ang), vy = Math.sin(ang);
    const f = Math.min((R.w / 2 - pad) / Math.abs(vx || 1e-6), (R.h / 2 - pad) / Math.abs(vy || 1e-6));
    ctx.save(); ctx.translate(R.w / 2 + vx * f, R.h / 2 + vy * f); ctx.rotate(ang);
    ctx.fillStyle = '#ffd34d'; ctx.strokeStyle = '#3a2a1a'; ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(24, 0); ctx.lineTo(0, -14); ctx.lineTo(0, -6); ctx.lineTo(-16, -6); ctx.lineTo(-16, 6); ctx.lineTo(0, 6); ctx.lineTo(0, 14); ctx.closePath(); ctx.fill(); ctx.stroke();
    ctx.restore();
    return;
  }
  ctx.fillStyle = '#ffd34d'; ctx.strokeStyle = '#3a2a1a'; ctx.lineWidth = 2;
  ctx.beginPath(); ctx.moveTo(px, py); ctx.lineTo(px - 14, py - 20); ctx.lineTo(px - 6, py - 20); ctx.lineTo(px - 6, py - 38); ctx.lineTo(px + 6, py - 38); ctx.lineTo(px + 6, py - 20); ctx.lineTo(px + 14, py - 20); ctx.closePath(); ctx.fill(); ctx.stroke();
}

export { SOLDIER };
