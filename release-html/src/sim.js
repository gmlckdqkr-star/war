// Deterministic game simulation. No DOM: runs in the browser and in Node (bots, tests).
import {
  LORD, WEAPONS, SOLDIER, BUILD, KEEP, ENEMY, MAPS, PERKS, MUTATORS, SPECIAL, STAR3, WEAK_MUT,
} from './data.js';

export const DT = 1 / 60;
const TAU = Math.PI * 2;
export const AURA = 14;
export const ARMY_CAP = 500;       // whole army; keeps late nights readable and phones fast          // "under the banner" radius around the lord, metres
const MARCH = 5.9;               // following soldiers march at least this fast (lord 6.4 = march +8 %)

// ---------- small helpers ----------
function segDist(px, py, ax, ay, bx, by) {
  const dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy || 1;
  const t = Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / l2));
  return Math.hypot(px - ax - dx * t, py - ay - dy * t);
}
function rng(s) { // mulberry32 step; returns [value, newState]
  let t = (s + 0x6d2b79f5) | 0;
  t = Math.imul(t ^ (t >>> 15), t | 1);
  t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
  return [((t ^ (t >>> 14)) >>> 0) / 4294967296, (s + 0x6d2b79f5) | 0];
}
export function rand(st) { const [v, s] = rng(st.rs); st.rs = s; return v; }
const d2 = (ax, ay, bx, by) => { const dx = ax - bx, dy = ay - by; return dx * dx + dy * dy; };
const has = (st, p) => st.perks.includes(p);
const mut = (st, m) => st.muts.includes(m);
export const auraR = (st) => AURA * (has(st, 'standard') ? 1.5 : 1) * (mut(st, 'frail') ? 0.6 : 1);

// ---------- creation ----------
const BREATH_ON_SOLDIERS = 0.6; // dragon fire reaches soldiers over 60 % of its radius (keep and buildings take all of it), like troll splash
const ARCHER_CLOSE = 0.35, ARCHER_ARROW = 1.3, GUARD_DMG = 1.35;
const HOLD_R = 9; // m: squads this close to the lord when he plants the banner stay with it
// which squads would stay if the banner were planted now (also drawn ahead of the press)
export function holdPreview(st) {
  const L = st.lord, sum = {};
  for (const u of st.units) { if (u.dead) continue; const q = sum[u.plot] || (sum[u.plot] = [0, 0, 0]); q[0] += u.x; q[1] += u.y; q[2]++; }
  const held = {}, ctr = {}; let n = 0, best = null, bd = Infinity;
  for (const id in sum) { const q = sum[id], cx = q[0] / q[2], cy = q[1] / q[2], d = Math.hypot(cx - L.x, cy - L.y); ctr[id] = [cx, cy, q[2]]; if (d < HOLD_R) { held[id] = 1; n++; } if (d < bd) { bd = d; best = id; } }
  if (!n && best !== null) { held[best] = 1; n = 1; }
  const k = mapOf(st).keep, atKeep = Math.hypot(L.x - k.x, L.y - k.y) < KEEP.radius + 4;
  return { held, ctr, n, total: Object.keys(sum).length, atKeep };
}
const CROWD = 0.67, SPLASH_R = 0.55; // squads are 1.5x bigger with 2/3 the hp each: area hits on soldiers scale down to match
export function newRun(mapIndex, opts = {}) {
  const map = MAPS[mapIndex];
  const st = {
    v: 2, mapIndex, seed: opts.seed ?? 1, rs: (opts.seed ?? 1) * 7919 + 13, mode: opts.mode || 'campaign',
    diff: DIFF[opts.diff] ? opts.diff : 'normal', weapon: opts.weapon || 'sword', perks: opts.perks || [], muts: opts.muts || [], daily: opts.daily || null,
    phase: 'day', night: 1, t: 0, nightT: 0, dawnT: 0, gold: map.startGold,
    keep: { lv: 1, hp: 0, maxHp: 0, cds: [0, 0, 0], hitT: 0 },
    plots: [], units: [], enemies: [], shots: [], spawnQ: [], preview: null, special: null,
    lord: null, order: { mode: 'follow', chargeT: 0, chargeCd: 0 }, // following is the default: the army is the lord's
    nextId: 1, input: { x: 0, y: 0 },
    stats: { nightDur: [], kills: 0, lost: 0, keepMin: 1, idleNear: 0, soldierSec: 0, engaged: 0, nightsWon: 0, goldEarned: 0, lordDeaths: 0, maxArmy: 0, vets: 0 },
    events: [], // transient, cleared by the renderer
  };
  st.keep.maxHp = keepMaxHp(st); st.keep.hp = st.keep.maxHp;
  const lhp = lordMaxHp(st);
  st.lord = { x: map.keep.x, y: map.keep.y + 6, vx: 0, vy: 0, fx: 0, fy: 1, hp: lhp, maxHp: lhp, cd: 0, dead: false, respawnT: 0, speed: 0, hitT: 0 };
  makePlots(st, map);
  st.order.flag = defaultFlag(st);
  st.preview = planNight(st, 1);
  return st;
}

// Where the army stands when told to hold: in front of the keep, facing the first road, until the lord plants it elsewhere.
export function defaultFlag(st) {
  const map = mapOf(st), k = map.keep, l = map.lanes[0].pts;
  const [ex, ey] = l[Math.max(0, l.length - 2)];
  let fx = ex - k.x, fy = ey - k.y; const n = Math.hypot(fx, fy) || 1; fx /= n; fy /= n;
  return { x: k.x + fx * (KEEP.radius + 5), y: k.y + fy * (KEEP.radius + 5), fx, fy };
}

export const isEndless = (st) => st.mode === 'endless';
export const nightsOf = (st) => (isEndless(st) ? Infinity : MAPS[st.mapIndex].nights);

function makePlots(st, map) {
  const L = map.layout || {};
  const rings = L.rings || [10.5, 16.5, 22.5];
  const nearRoad = (x, y) => map.lanes.some((l) => {
    const pts = [...l.pts, [map.keep.x, map.keep.y]];
    for (let i = 0; i + 1 < pts.length; i++) if (segDist(x, y, pts[i][0], pts[i][1], pts[i + 1][0], pts[i + 1][1]) < (L.roadW || 9)) return true;
    return false;
  });
  let id = 1;
  const ok = (x, y) => x >= 5 && y >= 5 && x <= map.w - 5 && y <= map.h - 5
    && !map.obstacles.some((o) => Math.hypot(o.x - x, o.y - y) < o.r + 2.6)
    && !st.plots.some((p) => Math.hypot(p.x - x, p.y - y) < 5.2);
  const hillAt = (x, y) => (map.hills || []).some(([hx, hy, hr]) => Math.hypot(hx - x, hy - y) < hr);
  const add = (x, y, ring, gate) => { if (ok(x, y)) st.plots.push({ id: id++, x, y, ring, b: null, hill: hillAt(x, y), gate: !!gate }); };
  // gate plots: a pair on each road, 24 m out, open from keep level 2 from the keep
  map.lanes.forEach((l) => {
    const pts = [...l.pts, [map.keep.x, map.keep.y]];
    let need = L.gateD || 24, i = pts.length - 1;
    while (i > 0) {
      const [ax, ay] = pts[i], [bx, by] = pts[i - 1];
      const seg = Math.hypot(bx - ax, by - ay);
      if (seg >= need) {
        const f = need / seg, x = ax + (bx - ax) * f, y = ay + (by - ay) * f;
        const nx = -(by - ay) / seg, ny = (bx - ax) / seg;
        add(x + nx * 4.6, y + ny * 4.6, 1, true); add(x - nx * 4.6, y - ny * 4.6, 1, true);
        break;
      }
      need -= seg; i--;
    }
  });
  // a plot on every hill top (keep level 2)
  (map.hills || []).forEach(([hx, hy]) => add(hx, hy, 1));
  const squash = [0.92, 0.8, 0.95, 0.85, 0.9, 0.82, 0.96, 0.88][st.mapIndex % 8]; // each land's ring is shaped a little differently
  rings.forEach((R, ring) => {
    const n = Math.floor((TAU * R) / 6.2);
    const off = ring * 0.37 + st.mapIndex * 0.53;
    for (let i = 0; i < n; i++) {
      const a = off + (i / n) * TAU;
      const x = map.keep.x + Math.cos(a) * R, y = map.keep.y + Math.sin(a) * R * squash;
      if (ring >= (L.roadFrom ?? 9) && !nearRoad(x, y)) continue; // outer rings: only villages along the roads
      add(x, y, Math.min(ring, 2));
    }
  });
}

export function mapOf(st) { return MAPS[st.mapIndex]; }
export function keepMaxHp(st) { return Math.round(KEEP.hp[st.keep.lv - 1] * (has(st, 'walls') ? 1.4 : 1)); }
function lordMaxHp(st) { return Math.round(LORD.hp * (has(st, 'majesty') ? 1.6 : 1) * (mut(st, 'frail') ? 0.5 : 1)); }
export function costOf(st, base) { return has(st, 'guild') ? Math.ceil(base * 0.85) : base; }
export function plotOpen(st, p) { return p.ring <= st.keep.lv - 1; }
export function squadSize(st, b) {
  const def = BUILD[b.kind];
  return def.size ? Math.round(def.size[b.lv - 1] * (has(st, 'levy') ? 1.2 : 1)) : 0;
}
function buildMaxHp(st, b) { return Math.round(BUILD[b.kind].hp[b.lv - 1] * (has(st, 'rebuild') ? 1.4 : 1)); }

// ---------- night planning ----------
export function specialOf(st, n) {
  const map = mapOf(st);
  const sp = (map.special || []).find(([k]) => k === n);
  if (sp) return sp[1];
  if (isEndless(st) && n > 3 && n % 3 === 0) return ['rush', 'elite', 'air', 'siege'][(n / 3) % 4];
  return null;
}

export const DIFF = { easy: 0.55, normal: 1, hard: 1.45 };
export function planNight(st, n) {
  const map = mapOf(st);
  const plan0 = { hpMul: 1 };
  const lanes = map.lanes.map((l, i) => ({ i, l })).filter((o) => o.l.from <= n);
  const special = specialOf(st, n);
  const nb = isEndless(st) && n > map.nights ? map.nights + (n - map.nights) * 1.25 : n;
  let budget = map.budget(nb) * map.hard * (mut(st, 'horde') && n >= 2 ? 1.6 : 1) * (mut(st, 'dark') ? 1.15 : 1)
    * DIFF[st.diff || 'normal'] * (1 + 0.05 * (n - 1)) // later nights of a land grow faster than the army
    * (n <= 4 && !isEndless(st) ? [0.55, 0.68, 0.8, 0.92][n - 1] : 1); // the first nights of every land let a new army form
  // endless: past a cap the horde stops growing in number and grows in toughness instead
  const cap = 330;
  if (budget > cap) { plan0.hpMul = budget / cap; budget = cap; }
  if (special === 'rush') budget *= 1.05;
  if (special === 'elite') budget *= 0.7;
  let pool = map.pool(Math.min(n, map.nights));
  if (special === 'air') pool = { harpy: 0.7, goblin: 0.3 };
  if (special === 'siege') pool = { troll: 0.45, orc: 0.4, goblin: 0.15 };
  const types = Object.keys(pool);
  const wsum0 = types.reduce((a, t) => a + pool[t], 0);
  const weights = lanes.map((o) => (o.l.from === n && n > 1 ? 0.6 : 1));
  const wsum = weights.reduce((a, b) => a + b, 0);
  let s = (st.seed * 104729 + n * 7907) | 0;
  const r = () => { const [v, ns] = rng(s); s = ns; return v; };
  const plan = lanes.map((o, k) => {
    let b = (budget * weights[k]) / wsum;
    const list = [];
    let guard = 0;
    while (b > 0.4 && guard++ < 600) {
      let x = r() * wsum0, t = types[types.length - 1];
      for (const ty of types) { x -= pool[ty]; if (x <= 0) { t = ty; break; } }
      if (ENEMY[t].cost > b + 1 && t !== 'goblin') t = 'goblin';
      list.push(t); b -= ENEMY[t].cost;
    }
    return { lane: o.i, list };
  });
  let boss = map.boss[n];
  if (isEndless(st) && n > map.nights && (n - map.nights) % 4 === 0) boss = n % 8 === 0 ? ['dragon'] : ['chief'];
  if (boss) boss.forEach((t, i) => plan[i % plan.length].list.push(t));
  if (mut(st, 'bossy') && n >= 2 && n % 2 === 0) plan[n % plan.length].list.push('troll');
  // a boss comes with an escort: 35 % more of the night's ordinary foes (none on easy: the boss alone is the test)
  if (boss && st.diff !== 'easy') plan.forEach((p) => { const base = p.list.filter((t) => !ENEMY[t].boss); const extra = Math.round(base.length * 0.35); for (let i = 0; i < extra; i++) p.list.push(base[i % base.length]); });
  const order = { goblin: 0, orc: 1, skel: 1, orcarch: 2, harpy: 2, wraith: 2, troll: 3, chief: 4, lich: 4, dragon: 4 };
  plan.forEach((p) => p.list.sort((a, b) => order[a] - order[b]));
  plan.special = special;
  plan.hpMul = plan0.hpMul;
  return plan;
}

function queueNight(st) {
  st.spawnQ = [];
  const n = st.night;
  st.special = specialOf(st, n);
  st.hordeHp = (st.preview && st.preview.hpMul) || 1;
  const pushes = st.special === 'rush' ? 1 : n <= 2 ? 2 : n <= 6 ? 3 : 4;
  st.preview.forEach((p) => {
    const per = Math.ceil(p.list.length / pushes);
    p.list.forEach((type, i) => {
      const push = Math.floor(i / per), k = i - push * per;
      const t = 3 + push * 30 + k * 0.35 + Math.floor(k / 10) * 2;
      st.spawnQ.push({ t, type, lane: p.lane, push });
    });
  });
  st.spawnQ.sort((a, b) => a.t - b.t);
  st.push = 0; st.pushCount = st.spawnQ.filter((q) => q.push === 0).length; st.reserveUsed = false;
}

// ---------- commands ----------
// Returns { ok, why }.
export function command(st, c) {
  const map = mapOf(st);
  if (c.type === 'build') {
    if (st.phase !== 'day') return { ok: false, why: '낮에만 지을 수 있어요' };
    const p = st.plots.find((q) => q.id === c.plot);
    if (!p || p.b || !plotOpen(st, p)) return { ok: false, why: '지을 수 없는 자리' };
    if (!map.kinds.includes(c.kind)) return { ok: false, why: '이 영지에선 못 지어요' };
    const def = BUILD[c.kind];
    if (def.max && st.plots.filter((q) => q.b && q.b.kind === c.kind).length >= def.max) return { ok: false, why: `${def.name}는 ${def.max}채까지` };
    const cost = costOf(st, def.cost[0]);
    if (st.gold < cost) return { ok: false, why: '금화가 모자라요' };
    st.gold -= cost;
    p.b = { kind: c.kind, lv: 1, branch: null, hp: 0, maxHp: 0, dead: false, cd: 0, spent: cost, hitT: 0 };
    p.b.maxHp = buildMaxHp(st, p.b); p.b.hp = p.b.maxHp;
    fillSquad(st, p);
    st.events.push({ e: 'build', x: p.x, y: p.y, kind: c.kind });
    return { ok: true };
  }
  if (c.type === 'upgrade') {
    if (st.phase !== 'day') return { ok: false, why: '낮에만 지을 수 있어요' };
    const p = st.plots.find((q) => q.id === c.plot);
    if (!p || !p.b || p.b.dead) return { ok: false, why: '없는 건물' };
    const def = BUILD[p.b.kind];
    if (p.b.lv >= def.cost.length) return { ok: false, why: '최고 단계' };
    if (p.b.lv >= st.keep.lv + 1) return { ok: false, why: '성을 먼저 키우세요' };
    if (p.b.lv === 1 && def.branch && !def.branch[c.branch]) return { ok: false, why: '갈래를 고르세요' };
    const cost = costOf(st, def.cost[p.b.lv]);
    if (st.gold < cost) return { ok: false, why: '금화가 모자라요' };
    st.gold -= cost;
    if (p.b.lv === 1 && def.branch) p.b.branch = c.branch;
    p.b.lv++; p.b.spent = (p.b.spent || 0) + cost;
    p.b.maxHp = buildMaxHp(st, p.b); p.b.hp = p.b.maxHp;
    st.units.forEach((u) => { if (u.plot === p.id) { u.maxHp = soldierMaxHp(st, p.b, u.vet); u.hp = u.maxHp; } });
    fillSquad(st, p);
    st.events.push({ e: 'upgrade', x: p.x, y: p.y, kind: p.b.kind });
    return { ok: true };
  }
  if (c.type === 'demolish') {
    if (st.phase !== 'day') return { ok: false, why: '낮에만' };
    const p = st.plots.find((q) => q.id === c.plot);
    if (!p || !p.b) return { ok: false };
    const back = Math.floor((p.b.spent || 0) / 2);
    st.gold += back;
    st.units = st.units.filter((u) => u.plot !== p.id);
    p.b = null;
    st.events.push({ e: 'ruin', x: p.x, y: p.y });
    return { ok: true, back };
  }
  if (c.type === 'keep') {
    if (st.phase !== 'day') return { ok: false, why: '낮에만' };
    if (st.keep.lv >= KEEP.hp.length) return { ok: false, why: '최고 단계' };
    const cost = costOf(st, KEEP.cost[st.keep.lv]);
    if (st.gold < cost) return { ok: false, why: '금화가 모자라요' };
    st.gold -= cost; st.keep.lv++;
    st.keep.maxHp = keepMaxHp(st); st.keep.hp = st.keep.maxHp;
    st.events.push({ e: 'keep', x: map.keep.x, y: map.keep.y });
    return { ok: true };
  }
  if (c.type === 'night') {
    if (st.phase !== 'day') return { ok: false };
    st.phase = 'night'; st.nightT = 0; st.lastSpawnT = 0; st.reinfN = 0; st.nightFallen = 0; queueNight(st);
    st.events.push({ e: 'night', special: st.special });
    return { ok: true };
  }
  if (c.type === 'mode') {
    st.order.mode = c.mode || (st.order.mode === 'follow' ? 'guard' : 'follow');
    if (st.order.mode === 'guard') {
      // the lord plants the banner where he stands; the army holds there
      const L = st.lord;
      st.order.held = null; // null: every squad holds the banner
      if (L.dead) st.order.flag = defaultFlag(st);
      else {
        const k = map.keep; let fx = L.x - k.x, fy = L.y - k.y; const n = Math.hypot(fx, fy);
        // planted right at the keep: the whole army takes its usual post in front of the gate
        if (n < KEEP.radius + 4) st.order.flag = defaultFlag(st);
        else {
          fx /= n; fy /= n; st.order.flag = { x: L.x, y: L.y, fx, fy };
          // out in the field: the squads standing round the lord stay on the banner, the rest ride on with him
          const h = holdPreview(st);
          if (h.n < h.total) st.order.held = h.held;
        }
      }
    } else st.order.held = null;
    st.events.push({ e: 'mode', mode: st.order.mode });
    return { ok: true };
  }
  if (c.type === 'charge') {
    const L = st.lord;
    if (st.phase !== 'night') return { ok: false, why: '돌격은 밤에' };
    if (st.order.chargeCd > 0 || L.dead) return { ok: false, why: '아직 준비 중' };
    st.order.chargeT = 6;
    st.order.chargeCd = has(st, 'horn') ? 7 : 14;
    st.order.cx = L.x + L.fx * 8; st.order.cy = L.y + L.fy * 8;
    lordSkill(st);
    st.events.push({ e: 'charge', x: L.x, y: L.y });
    return { ok: true };
  }
  return { ok: false };
}

// The charge button also fires the lord's weapon skill.
function lordSkill(st) {
  const L = st.lord, w = WEAPONS[st.weapon], sk = w.skill;
  const hitAll = (x, y, r, dmg, extra = {}) => {
    for (const e of st.enemies) {
      if (e.dead) continue;
      if (!w.air && ENEMY[e.t].fly) continue;
      const dd = Math.hypot(e.x - x, e.y - y);
      if (dd < r + ENEMY[e.t].radius) {
        hurtEnemy(st, e, dmg, { knock: extra.knock || 0, kx: (e.x - x) / (dd || 1), ky: (e.y - y) / (dd || 1) });
        if (extra.stun) e.stun = extra.stun;
      }
    }
  };
  if (st.weapon === 'sword') { hitAll(L.x, L.y, sk.r, sk.dmg, { knock: 1.5 }); st.events.push({ e: 'skill', k: 'spin', x: L.x, y: L.y, r: sk.r }); }
  if (st.weapon === 'bow') {
    const x = L.x + L.fx * sk.at, y = L.y + L.fy * sk.at;
    st.shots.push({ x0: L.x, y0: L.y, tid: 0, tk: 'pt', tx: x, ty: y, t: 0, dur: 0.5, kind: 'rain', dmg: sk.dmg, aoe: sk.r });
    st.events.push({ e: 'skill', k: 'rain', x, y, r: sk.r });
  }
  if (st.weapon === 'lance') { L.dashT = 0.32; L.dashHit = {}; st.events.push({ e: 'skill', k: 'dash', x: L.x, y: L.y }); }
  if (st.weapon === 'axe') { hitAll(L.x, L.y, sk.r, sk.dmg, { stun: sk.stun, knock: 0.5 }); st.events.push({ e: 'skill', k: 'quake', x: L.x, y: L.y, r: sk.r }); }
}

function soldierMaxHp(st, b, vet = 0) {
  const t = BUILD[b.kind].unit;
  let hp = SOLDIER[t].hp * (1 + 0.15 * (b.lv - 1)) * (1 + 0.1 * vet);
  if (b.branch === 'shield') hp *= 1.6;
  if (has(st, 'armor')) hp *= 1.25;
  return Math.round(hp);
}

function fillSquad(st, p, limit = Infinity) {
  const b = p.b; if (!b || !BUILD[b.kind].unit || b.dead) return 0;
  const want = squadSize(st, b);
  const have = st.units.filter((u) => u.plot === p.id).length;
  let added = 0;
  for (let i = have; i < want && added < limit && st.units.length < ARMY_CAP; i++, added++) {
    const a = rand(st) * TAU;
    const vet = has(st, 'veteran') ? 1 : 0;
    const hp = soldierMaxHp(st, b, vet);
    st.units.push({
      id: st.nextId++, t: BUILD[b.kind].unit, plot: p.id, x: p.x + Math.cos(a) * 1.5, y: p.y + Math.sin(a) * 1.5 + 1,
      vx: 0, vy: 0, hp, maxHp: hp, cd: rand(st), tgt: 0, rt: rand(st) * 0.25, fx: 0, fy: 1, hitT: 0, vet,
    });
  }
  return added;
}

// ---------- spatial hash ----------
const CELL = 4;
function buildHash(st) {
  const map = mapOf(st);
  const cw = Math.ceil(map.w / CELL) + 1, ch = Math.ceil(map.h / CELL) + 1;
  const fr = new Array(cw * ch), en = new Array(cw * ch);
  for (let i = 0; i < fr.length; i++) { fr[i] = []; en[i] = []; }
  const put = (arr, o) => {
    const cx = Math.max(0, Math.min(cw - 1, (o.x / CELL) | 0)), cy = Math.max(0, Math.min(ch - 1, (o.y / CELL) | 0));
    arr[cy * cw + cx].push(o);
  };
  for (const u of st.units) put(fr, u);
  for (const e of st.enemies) if (!e.dead) put(en, e);
  return { cw, ch, fr, en };
}
// Static obstacle lookup per map, built once: cells list obstacles that can touch (near) or
// lie ahead of (ahead) anything standing in that cell. Lists keep the map's obstacle order.
function obstacleGrid(map) {
  if (map._og) return map._og;
  const cw = Math.ceil(map.w / CELL) + 1, ch = Math.ceil(map.h / CELL) + 1;
  const near = [], ahead = [];
  for (let i = 0; i < cw * ch; i++) { near.push([]); ahead.push([]); }
  const fill = (arr, ob, reach) => {
    const x0 = Math.max(0, Math.floor((ob.x - reach) / CELL)), x1 = Math.min(cw - 1, Math.floor((ob.x + reach) / CELL));
    const y0 = Math.max(0, Math.floor((ob.y - reach) / CELL)), y1 = Math.min(ch - 1, Math.floor((ob.y + reach) / CELL));
    for (let cy = y0; cy <= y1; cy++) for (let cx = x0; cx <= x1; cx++) arr[cy * cw + cx].push(ob);
  };
  for (const ob of map.obstacles) { fill(near, ob, ob.r + 2.2 + CELL * 0.75); fill(ahead, ob, ob.r * 2 + 8 + CELL * 0.75); }
  Object.defineProperty(map, '_og', { value: { cw, ch, near, ahead }, enumerable: false });
  return map._og;
}
function ogCell(og, arr, x, y) {
  const cx = Math.max(0, Math.min(og.cw - 1, (x / CELL) | 0)), cy = Math.max(0, Math.min(og.ch - 1, (y / CELL) | 0));
  return arr[cy * og.cw + cx];
}
function query(h, arr, x, y, r, fn) {
  const x0 = Math.max(0, ((x - r) / CELL) | 0), x1 = Math.min(h.cw - 1, ((x + r) / CELL) | 0);
  const y0 = Math.max(0, ((y - r) / CELL) | 0), y1 = Math.min(h.ch - 1, ((y + r) / CELL) | 0);
  for (let cy = y0; cy <= y1; cy++) for (let cx = x0; cx <= x1; cx++) {
    const c = arr[cy * h.cw + cx];
    for (let i = 0; i < c.length; i++) fn(c[i]);
  }
}
function nearestEnemy(st, h, x, y, r, filter) {
  let best = null, bd = r * r;
  query(h, h.en, x, y, r, (e) => {
    if (e.dead || (filter && !filter(e))) return;
    const dd = d2(x, y, e.x, e.y);
    if (dd < bd) { bd = dd; best = e; }
  });
  return best;
}

// ---------- movement ----------
function steer(st, o, tx, ty, speed, dt, rad, fly) {
  const map = mapOf(st);
  const dx = tx - o.x, dy = ty - o.y;
  const dist = Math.hypot(dx, dy);
  let vx = 0, vy = 0;
  if (dist > 0.05) {
    const s = Math.min(speed, dist / dt * 0.9);
    vx = (dx / dist) * s; vy = (dy / dist) * s;
    if (!fly) {
      for (const ob of ogCell(obstacleGrid(map), obstacleGrid(map).ahead, o.x, o.y)) {
        const ox = ob.x - o.x, oy = ob.y - o.y;
        const along = (ox * dx + oy * dy) / dist;
        if (along < 0 || along > Math.min(dist, 6 + ob.r)) continue;
        const px = ox - (dx / dist) * along, py = oy - (dy / dist) * along;
        const perp = Math.hypot(px, py);
        if (perp < ob.r + rad + 0.3) {
          const side = (dx * oy - dy * ox) > 0 ? -1 : 1;
          const tx2 = -dy / dist * side, ty2 = dx / dist * side;
          const w = 1 - perp / (ob.r + rad + 0.3);
          vx = vx * (1 - w) + tx2 * speed * w; vy = vy * (1 - w) + ty2 * speed * w;
          const n = Math.hypot(vx, vy) || 1; vx = vx / n * s; vy = vy / n * s;
          break;
        }
      }
    }
  }
  const k = Math.min(1, dt * 14);
  o.vx += (vx - o.vx) * k; o.vy += (vy - o.vy) * k;
  o.x += o.vx * dt; o.y += o.vy * dt;
  const sp = Math.hypot(o.vx, o.vy);
  if (sp > 0.3) { o.fx = o.vx / sp; o.fy = o.vy / sp; }
}

function collide(st, o, rad, fly, isEnemy) {
  const map = mapOf(st);
  if (!fly) {
    const og = obstacleGrid(map);
    for (const ob of ogCell(og, og.near, o.x, o.y)) {
      const dx = o.x - ob.x, dy = o.y - ob.y, rr = ob.r + rad;
      const dd = dx * dx + dy * dy;
      if (dd < rr * rr && dd > 1e-6) { const d = Math.sqrt(dd); o.x = ob.x + dx / d * rr; o.y = ob.y + dy / d * rr; }
    }
    for (const p of (st._live || st.plots)) {
      if (!p.b || p.b.dead) continue;
      const br = BUILD[p.b.kind].radius;
      if (Math.abs(o.x - p.x) > br + rad || Math.abs(o.y - p.y) > br + rad) continue;
      const dx = o.x - p.x, dy = o.y - p.y, rr = br + rad;
      const dd = dx * dx + dy * dy;
      if (dd < rr * rr && dd > 1e-6) { const d = Math.sqrt(dd); o.x = p.x + dx / d * rr; o.y = p.y + dy / d * rr; if (isEnemy) o.bump = p.id; }
    }
    const k = map.keep, rr = KEEP.radius + rad;
    const dx = o.x - k.x, dy = o.y - k.y, dd = dx * dx + dy * dy;
    if (dd < rr * rr && dd > 1e-6) { const d = Math.sqrt(dd); o.x = k.x + dx / d * rr; o.y = k.y + dy / d * rr; }
  }
  o.x = Math.max(0.5, Math.min(map.w - 0.5, o.x));
  o.y = Math.max(0.5, Math.min(map.h - 0.5, o.y));
}

function separate(h, o, rad, arr, strength) {
  // inlined grid walk (hot path: every body, every step)
  const r = rad + 0.75, cw = h.cw; // partners up to 0.75 m; big bodies push themselves off
  const x0 = Math.max(0, ((o.x - r) / CELL) | 0), x1 = Math.min(cw - 1, ((o.x + r) / CELL) | 0);
  const y0 = Math.max(0, ((o.y - r) / CELL) | 0), y1 = Math.min(h.ch - 1, ((o.y + r) / CELL) | 0);
  for (let cy = y0; cy <= y1; cy++) for (let cx = x0; cx <= x1; cx++) {
    const c = arr[cy * cw + cx];
    for (let i = 0; i < c.length; i++) {
      const q = c[i];
      if (q === o || q.dead) continue;
      const dx = o.x - q.x, dy = o.y - q.y, dd = dx * dx + dy * dy;
      const rr = rad + (q.rad || 0.45);
      if (dd < rr * rr && dd > 1e-6) {
        const d = Math.sqrt(dd), push = (rr - d) * strength;
        o.x += dx / d * push; o.y += dy / d * push;
      } else if (dd <= 1e-6) { o.x += (o.id % 7 - 3) * 0.01; o.y += (o.id % 5 - 2) * 0.01; }
    }
  }
}

// ---------- damage ----------
function hurtEnemy(st, e, dmg, src) {
  if (e.dead) return;
  const def = ENEMY[e.t];
  let d = dmg;
  if (src.arrow && def.arrowResist && !(src.fire && def.revive)) d *= def.arrowResist; // fire beats undead armour only
  if (!src.arrow && !src.fire && def.meleeResist) d *= def.meleeResist;
  if (src.fire && def.revive) d *= 1.8;
  if (def.large && src.large) d *= src.large;
  e.hp -= d; e.hitT = 0.12;
  if (src.fire) e.burnt = true;
  if (src.knock && !def.large) { e.x += src.kx * src.knock; e.y += src.ky * src.knock; }
  if (e.hp <= 0) {
    if (def.revive && !e.revived && !e.burnt) {
      e.dead = true; e.reviveT = 4;
      st.events.push({ e: 'fall', x: e.x, y: e.y, t: e.t });
      return;
    }
    e.dead = true; e.gone = true;
    st.stats.kills++;
    const g = def.gold * 0.18 * (has(st, 'loot') ? 2 : 1); // most gold comes from what you built, not from kills
    st.gold += g; st.stats.goldEarned += g;
    st.events.push({ e: 'kill', x: e.x, y: e.y, t: e.t, g });
  }
}
function hurtFriend(st, u, dmg, src) {
  // shot from afar: turn on the shooter (and keep at it a moment) instead of standing in the arrows
  if (src.by && !u.tgt) { u.tgt = src.by; u.rt = 1.5; }
  let d = dmg;
  if (src.arrow && u.shield) d *= 0.25;
  if (src.arrow && u.t === 'arch') d *= ARCHER_ARROW; // no armour: archer duels favour shields in front
  if (u.aura) d *= 0.7;
  if (u.guard) d *= has(st, 'bulwark') ? 0.55 : 0.75; // a held line: shields locked
  u.hp -= d; u.hitT = 0.12;
  if (src.knock) { u.x += src.kx * src.knock; u.y += src.ky * src.knock; }
  if (u.hp <= 0) { u.dead = true; st.nightFallen = (st.nightFallen || 0) + 1; st.stats.fallen = (st.stats.fallen || 0) + 1; st.events.push({ e: 'die', x: u.x, y: u.y, t: u.t }); }
}
function hurtLord(st, dmg) {
  const L = st.lord; if (L.dead || L.dashT > 0) return;
  L.hp -= dmg; L.hitT = 0.15; L.regenWait = 3;
  st.events.push({ e: 'lordHit' });
  if (L.hp <= 0) {
    st.stats.lordDeaths++;
    const base = mut(st, 'frail') ? 20 : LORD.respawn;
    L.dead = true; L.hp = 0;
    // the army holds where its lord fell until he rides back, instead of walking off to an old banner
    { const n = Math.hypot(L.fx || 0, L.fy || 0) || 1; const at = { x: L.x, y: L.y, fx: (L.fx || 0) / n, fy: (L.fy || 1) / n }; if (st.order.mode === 'follow') st.order.flag = at; else st.order.fall = at; }
    L.respawnT = has(st, 'rally') ? 3 : Math.min(30, base + 5 * (st.stats.lordDeaths - 1));
    L.respawnMax = L.respawnT;
    st.events.push({ e: 'lordDown', x: L.x, y: L.y, t: L.respawnT });
  }
}
function hurtBuilding(st, p, dmg) {
  if (!p.b || p.b.dead) return;
  p.b.hp -= dmg; p.b.hitT = 0.15;
  if (st.t - (p.b.alertT ?? -9) > 4) { p.b.alertT = st.t; st.events.push({ e: 'bhit', x: p.x, y: p.y, kind: p.b.kind }); }
  if (p.b.hp <= 0) {
    p.b.dead = true; p.b.hp = 0; st.stats.lost++;
    st.events.push({ e: 'ruin', x: p.x, y: p.y, kind: p.b.kind });
  }
}
function hurtKeep(st, dmg, ax, ay) {
  st.keep.hp -= dmg; st.keep.hitT = 0.15;
  if (st.t - (st.keep.alertT ?? -9) > 3) { st.keep.alertT = st.t; st.events.push({ e: 'keepHit', x: ax, y: ay, f: st.keep.hp / st.keep.maxHp }); }
  st.stats.keepMin = Math.min(st.stats.keepMin, Math.max(0, st.keep.hp) / st.keep.maxHp);
  if (st.keep.hp <= 0 && st.phase === 'night') {
    st.keep.hp = 0; st.phase = 'lost';
    st.events.push({ e: 'lost' });
  }
}

function fire(st, from, x0, y0, tgt, kind, dmg, extra) {
  const dist = Math.hypot(tgt.x - x0, tgt.y - y0);
  const speed = kind === 'bolt' ? 34 : kind === 'breath' ? 22 : 26;
  st.shots.push({ x0, y0, tid: tgt.id, tk: from, tx: tgt.x, ty: tgt.y, t: 0, dur: Math.max(0.08, dist / speed), kind, dmg, ...extra });
}

// ---------- main step ----------
export function step(st, dt = DT) {
  if (st.phase === 'won' || st.phase === 'lost') return;
  st.t += dt;
  if (!Number.isFinite(st.input.x) || !Number.isFinite(st.input.y)) { st.input.x = 0; st.input.y = 0; }
  // never let a bad number spread: put a broken lord back at the keep, drop broken bodies
  if (!Number.isFinite(st.lord.x) || !Number.isFinite(st.lord.y)) { const k = mapOf(st).keep; st.lord.x = k.x; st.lord.y = k.y + 4; st.lord.vx = st.lord.vy = 0; }
  if (st.units.some((u) => !Number.isFinite(u.x + u.y))) st.units = st.units.filter((u) => Number.isFinite(u.x + u.y));
  if (st.enemies.some((e) => !Number.isFinite(e.x + e.y))) st.enemies = st.enemies.filter((e) => Number.isFinite(e.x + e.y));
  const h = buildHash(st);
  st._h = h;
  st._live = st.plots.filter((p) => p.b && !p.b.dead);
  h.eById = new Map(); for (const e of st.enemies) h.eById.set(e.id, e);
  h.uById = new Map(); for (const u of st.units) h.uById.set(u.id, u);
  if (st.keep.hitT > 0) st.keep.hitT -= dt;
  for (const p of st.plots) if (p.b && p.b.hitT > 0) p.b.hitT -= dt;

  stepLord(st, h, dt);
  stepSoldiers(st, h, dt);
  if (st.phase === 'night') {
    st.nightT += dt;
    advancePush(st);
    while (st.spawnQ.length && st.spawnQ[0].t <= st.nightT) { const q = st.spawnQ.shift(); spawn(st, q); if (!q.reinf) st.lastSpawnT = st.nightT; }
    reinforce(st);
    stepEnemies(st, h, dt);
    stepTowers(st, h, dt);
    stepShots(st, dt);
    if (st.order.chargeT > 0) st.order.chargeT -= dt;
    if (st.order.chargeCd > 0) st.order.chargeCd -= dt;
    st.enemies = st.enemies.filter((e) => !e.gone);
    st.units = st.units.filter((u) => !u.dead);
    if (st.units.length > st.stats.maxArmy) st.stats.maxArmy = st.units.length;
    if (st.phase === 'night' && !st.spawnQ.length && !st.enemies.length) endNight(st);
  } else if (st.phase === 'dawn') {
    st.dawnT -= dt;
    stepShots(st, dt);
    if (st.dawnT <= 0) startDay(st);
  } else {
    st.units = st.units.filter((u) => !u.dead);
    if (st.order.chargeCd > 0) st.order.chargeCd -= dt;
  }
}

// A night that drags on draws more of the horde: after the last push, every 20 s a band of
// reinforcements arrives on the road with the most enemies still alive. Leading the army ends nights;
// waiting behind a banner does not.
export const REINF = { after: 40, every: 20, frac: 0.08, max: 4 };
function reinforce(st) {
  if (st.spawnQ.length || !st.enemies.length) return;
  const since = st.nightT - (st.lastSpawnT || 0) - REINF.after;
  const due = since < 0 ? 0 : 1 + Math.floor(since / REINF.every);
  st.reinfN = st.reinfN || 0;
  if (due <= st.reinfN || st.reinfN >= (st.diff === 'easy' ? 2 : REINF.max)) return;
  st.reinfN++;
  const total = (st.preview || []).reduce((a, p) => a + p.list.length, 0);
  const n = Math.max(2, Math.round(total * REINF.frac * (DIFF[st.diff || 'normal'])));
  const per = {}; st.enemies.forEach((e) => { if (!e.dead) per[e.lane] = (per[e.lane] || 0) + 1; });
  const top = Object.keys(per).sort((x, y) => per[y] - per[x])[0];
  const lane = top !== undefined ? +top : ((st.preview && st.preview[0] && st.preview[0].lane) || 0);
  const pool = mapOf(st).pool(Math.min(st.night, mapOf(st).nights));
  const types = Object.keys(pool).filter((t) => !ENEMY[t].boss && ENEMY[t].cost < 5);
  for (let i = 0; i < n; i++) {
    const t = types.length ? types[Math.floor(rand(st) * types.length)] : 'goblin';
    st.spawnQ.push({ t: st.nightT + 0.5 + i * 0.35, type: t, lane, push: st.push, reinf: true });
  }
  st.events.push({ e: 'reinf', n, lane });
}

// When a push is nearly beaten, bring the next one forward (no dead time).
function advancePush(st) {
  if (!st.spawnQ.length) return;
  const next = st.spawnQ[0];
  if (next.push <= st.push) return;
  const alive = st.enemies.length;
  if (alive <= Math.max(2, st.pushCount * 0.2)) {
    const shift = next.t - (st.nightT + 4);
    if (shift > 0) st.spawnQ.forEach((q) => { q.t -= shift; });
  }
  if (next.t <= st.nightT + 0.01) {
    st.push = next.push;
    st.pushCount = st.spawnQ.filter((q) => q.push === next.push).length;
    if (has(st, 'reserve') && !st.reserveUsed && st.push >= 1) {
      st.reserveUsed = true;
      let n = 0; st.plots.forEach((p) => { n += fillSquad(st, p); });
      if (n) st.events.push({ e: 'reserve', n });
    }
    st.events.push({ e: 'push', n: next.push });
  }
}

function endNight(st) {
  st.stats.nightsWon++;
  st.stats.nightDur.push(Math.round(st.nightT));
  if (!isEndless(st) && st.night >= mapOf(st).nights) {
    st.phase = 'won';
    st.events.push({ e: 'won' });
    return;
  }
  st.phase = 'dawn'; st.dawnT = 2.2; st.shots = [];
  let promoted = 0;
  st.units.forEach((u) => { if (u.vet < 3) { u.vet++; promoted++; } });
  st.stats.vets += promoted;
  const poor = mut(st, 'poor') && st.night >= 1 ? 0.6 : 1;
  let inc = KEEP.income[st.keep.lv - 1];
  const parts = [{ what: '성', g: inc }];
  let farmG = 0;
  st.plots.forEach((p) => {
    if (p.b && p.b.kind === 'farm' && !p.b.dead) farmG += BUILD.farm.income[p.b.lv - 1] + (has(st, 'harvest') ? 1 : 0);
  });
  if (farmG) parts.push({ what: '농가', g: farmG });
  inc = Math.round((inc + farmG) * poor);
  st.gold += inc; st.stats.goldEarned += inc;
  st.dawnInfo = { night: st.night, inc, parts, kills: st.stats.kills, promoted, army: st.units.length, fallen: st.nightFallen || 0 };
  st.events.push({ e: 'dawn', inc });
}

function startDay(st) {
  st.phase = 'day'; st.night++;
  st.order.chargeT = 0; st.order.chargeCd = 0; // the chosen order carries over to the next night
  st.keep.hp = st.keep.maxHp = keepMaxHp(st);
  st.plots.forEach((p) => {
    if (!p.b) return;
    if (p.b.dead && mut(st, 'ruin')) { p.b = null; return; }
    p.b.dead = false; p.b.hp = p.b.maxHp;
  });
  const pm = {}; st.plots.forEach((p) => { pm[p.id] = p; });
  st.units = st.units.filter((u) => pm[u.plot] && pm[u.plot].b);
  st.units.forEach((u) => { u.maxHp = soldierMaxHp(st, pm[u.plot].b, u.vet); u.hp = u.maxHp; u.tgt = 0; });
  const greedy = mut(st, 'greedy');
  st.plots.forEach((p) => {
    if (!p.b || !BUILD[p.b.kind].unit) return;
    const missing = squadSize(st, p.b) - st.units.filter((u) => u.plot === p.id).length;
    fillSquad(st, p, greedy ? Math.ceil(missing / 2) : Infinity);
  });
  const L = st.lord;
  if (L.dead) { L.dead = false; const k = mapOf(st).keep; L.x = k.x; L.y = k.y + 6; }
  L.hp = L.maxHp;
  st.enemies = []; st.shots = [];
  st.preview = planNight(st, st.night);
  st.events.push({ e: 'day' });
}

function spawn(st, q) {
  const map = mapOf(st);
  const lane = map.lanes[q.lane];
  const def = ENEMY[q.type];
  const [sx, sy] = lane.pts[0];
  let hpMul = mut(st, 'tough') ? 1.8 : 1;
  if (st.special === 'elite') hpMul *= 1.6;
  if (mut(st, 'bossy') && def.large) hpMul *= 2;
  if (def.boss) hpMul *= { easy: def.fly ? 0.3 : 0.4, normal: 1, hard: 1.3 }[st.diff || 'normal']; // easy dragon 30 %
  if (isEndless(st) && st.night > map.nights) hpMul *= 1 + (st.night - map.nights) * 0.04;
  if (!def.boss) hpMul *= st.hordeHp || 1; // bosses have their own fixed strength (DESIGN §9)
  const hp = def.hp * hpMul;
  st.enemies.push({
    id: st.nextId++, t: q.type, x: sx + (rand(st) - 0.5) * 3, y: sy + (rand(st) - 0.5) * 3, vx: 0, vy: 0, fx: 0, fy: 1,
    hp, maxHp: hp, cd: 0.5 + rand(st), lane: q.lane, wp: 1, tgt: 0, tk: '', rt: rand(st) * 0.3, rad: def.radius, hitT: 0,
    elite: st.special === 'elite',
  });
  if (def.boss) st.events.push({ e: 'boss', t: q.type });
}

// ---------- the lord ----------
function stepLord(st, h, dt) {
  const L = st.lord, map = mapOf(st);
  if (L.hitT > 0) L.hitT -= dt;
  if (L.dead) {
    L.respawnT -= dt;
    if (L.respawnT <= 0) {
      L.dead = false; L.hp = L.maxHp; L.x = map.keep.x; L.y = map.keep.y + 6; L.vx = L.vy = 0;
      st.events.push({ e: 'lordUp' });
    }
    return;
  }
  let ix = st.input.x, iy = st.input.y;
  const m = Math.hypot(ix, iy);
  if (m > 1) { ix /= m; iy /= m; }
  if (L.dashT > 0) {
    // lance charge: a straight burst that runs through the foe
    L.dashT -= dt;
    L.vx = L.fx * 28; L.vy = L.fy * 28;
    L.x += L.vx * dt; L.y += L.vy * dt;
    query(h, h.en, L.x, L.y, 2.5, (e) => {
      if (e.dead || L.dashHit[e.id] || ENEMY[e.t].fly) return;
      if (d2(L.x, L.y, e.x, e.y) < (1.6 + ENEMY[e.t].radius) ** 2) { L.dashHit[e.id] = 1; hurtEnemy(st, e, WEAPONS.lance.skill.dmg, { knock: 2, kx: L.fx, ky: L.fy }); }
    });
    collide(st, L, LORD.radius, false, false);
    if (L.dashT <= 0) { L.vx *= 0.2; L.vy *= 0.2; }
    return;
  }
  const tvx = ix * LORD.speed, tvy = iy * LORD.speed;
  const k = Math.min(1, dt * 28);
  L.vx += (tvx - L.vx) * k; L.vy += (tvy - L.vy) * k;
  if (m < 0.05 && Math.hypot(L.vx, L.vy) < 0.25) { L.vx = 0; L.vy = 0; }
  L.x += L.vx * dt; L.y += L.vy * dt;
  L.speed = Math.hypot(L.vx, L.vy);
  if (m > 0.1) { const n = Math.hypot(ix, iy); L.fx = ix / n; L.fy = iy / n; }
  collide(st, L, LORD.radius, false, false);
  if (L.regenWait > 0) L.regenWait -= dt;
  else if (L.hp < L.maxHp) L.hp = Math.min(L.maxHp, L.hp + LORD.regen * (st.phase === 'night' ? 1 : 6) * dt);
  L.cd -= dt;
  if (L.atk > 0) L.atk -= dt;
  if (st.phase !== 'night' || L.cd > 0) return;
  const w = WEAPONS[st.weapon];
  const filter = w.air ? null : (e) => !ENEMY[e.t].fly;
  const tgt = nearestEnemy(st, h, L.x, L.y, w.range + 0.8, filter);
  if (!tgt) return;
  L.cd = w.cd;
  L.atk = 0.18; L.ax = tgt.x; L.ay = tgt.y;
  if (w.ranged) {
    fire(st, 'e', L.x, L.y, tgt, 'arrow', w.dmg, { lord: true });
  } else if (w.arc) {
    const near = [];
    query(h, h.en, L.x, L.y, w.range + 1.5, (e) => {
      if (e.dead || (!w.air && ENEMY[e.t].fly)) return;
      const dd = d2(L.x, L.y, e.x, e.y);
      if (dd <= (w.range + ENEMY[e.t].radius) ** 2) near.push([dd, e]);
    });
    near.sort((a, b) => a[0] - b[0]);
    near.slice(0, w.arc).forEach(([, e]) => {
      const dd = Math.hypot(e.x - L.x, e.y - L.y) || 1;
      hurtEnemy(st, e, w.dmg, { knock: 0.5, kx: (e.x - L.x) / dd, ky: (e.y - L.y) / dd });
    });
    st.events.push({ e: 'swing', x: L.x, y: L.y, r: w.range });
  } else {
    const mult = L.speed > 4 ? w.charge : 1;
    const dd = Math.hypot(tgt.x - L.x, tgt.y - L.y) || 1;
    hurtEnemy(st, tgt, w.dmg * mult, { knock: 1.2, kx: (tgt.x - L.x) / dd, ky: (tgt.y - L.y) / dd });
    st.events.push({ e: 'thrust', x: tgt.x, y: tgt.y, big: mult > 1 });
  }
}

// ---------- soldiers ----------
// Guard: a block in front of each building. Follow: a wide battle line with the lord at its front centre.
function squadLayout(st) {
  const L = st.lord;
  const follow = st.order.mode === 'follow' && !L.dead;
  const held = st.order.mode === 'guard' ? st.order.held : null;
  const out = {};
  if (!st.order.flag) st.order.flag = defaultFlag(st);
  const F = st.order.flag;
  if (!st._ff) st._ff = { x: 0, y: 1 };
  if (L.speed > 1) {
    st._ff.x += (L.fx - st._ff.x) * 0.05; st._ff.y += (L.fy - st._ff.y) * 0.05;
    const n = Math.hypot(st._ff.x, st._ff.y) || 1; st._ff.x /= n; st._ff.y /= n;
  }
  const counts = {};
  for (const u of st.units) counts[u.plot] = (counts[u.plot] || 0) + 1;
  const withLord = { inf: [], arch: [], cav: [] }, onFlag = { inf: [], arch: [], cav: [] };
  st.plots.forEach((p) => {
    if (!p.b || !BUILD[p.b.kind].unit) return;
    const n = counts[p.id] || 0;
    if (!n) return;
    const sp = BUILD[p.b.kind].unit === 'cav' ? 1.4 : 1.05;
    const rides = follow || (held && !held[p.id]);
    (rides ? withLord : onFlag)[BUILD[p.b.kind].unit].push({ p, n, sp });
  });
  // riders form on the lord (or hold where he fell); holders form on the banner
  const fall = !L.dead ? null : (st.order.mode === 'follow' ? F : (st.order.fall || F));
  if (fall) lineUp(withLord, fall.x, fall.y, fall.fx, fall.fy, -2.5, out);
  else lineUp(withLord, L.x, L.y, st._ff.x, st._ff.y, 1.2, out);
  lineUp(onFlag, F.x, F.y, F.fx, F.fy, -2.5, out); // holding: the front rank stands on the banner
  return out;
}
function lineUp(groups, ax, ay, fx, fy, back, out) {
  const rx = -fy, ry = fx;
  const infN = groups.inf.reduce((a, q) => a + q.n, 0);
  const line = (list) => {
    if (!list.length) return;
    const total = list.reduce((a, g) => a + g.n, 0);
    const cols = Math.max(6, Math.ceil(Math.sqrt(total * 2.2)));
    const rows = Math.ceil(total / cols);
    const sp = list[0].sp;
    let c0 = 0;
    list.forEach((g) => {
      const w = g.n / total * cols;
      const centre = c0 + w / 2 - cols / 2;
      c0 += w;
      const gcols = Math.max(2, Math.round(w));
      const depth = back + Math.ceil(g.n / gcols) * sp / 2;
      out[g.p.id] = { cx: ax + rx * centre * sp - fx * depth, cy: ay + ry * centre * sp - fy * depth, fx, fy, n: g.n, sp, cols: gcols };
    });
    back += rows * sp + 0.8;
  };
  line(groups.inf);
  line(groups.arch);
  groups.cav.forEach((g, i) => {
    const s = i % 2 === 0 ? 1 : -1, k = Math.floor(i / 2);
    const cols = Math.max(2, Math.ceil(Math.sqrt(g.n)));
    const lat = 3 + cols * g.sp * 0.5 + k * (cols * g.sp + 1.2) + Math.sqrt(infN) * 1.05;
    out[g.p.id] = { cx: ax + rx * lat * s - fx * 1.5, cy: ay + ry * lat * s - fy * 1.5, fx, fy, n: g.n, sp: g.sp, cols };
  });
}

function slotPos(lay, u) {
  const cols = lay.cols || Math.max(3, Math.ceil(Math.sqrt(lay.n * 2)));
  const r = Math.floor(u.slotIdx / cols), c = u.slotIdx % cols;
  const rows = Math.ceil(lay.n / cols);
  const lat = (c - (Math.min(cols, lay.n - r * cols) - 1) / 2) * lay.sp;
  const fwd = ((rows - 1) / 2 - r) * lay.sp;
  const rx = -lay.fy, ry = lay.fx;
  return [lay.cx + rx * lat + lay.fx * fwd, lay.cy + ry * lat + lay.fy * fwd];
}

function stepSoldiers(st, h, dt) {
  const lay = squadLayout(st);
  const night = st.phase === 'night';
  { const F = st.order.flag; st.order.flagHill = (mapOf(st).hills || []).some(([hx, hy, hr]) => Math.hypot(hx - F.x, hy - F.y) < hr); }
  const L = st.lord;
  const follow0 = st.order.mode === 'follow' && !L.dead;
  const held = st.order.mode === 'guard' && !L.dead ? st.order.held : null;
  const charging0 = night && st.order.chargeT > 0 && !L.dead;
  const ar = auraR(st), ar2 = ar * ar;
  const idx = {};
  const pmap = {};
  st.plots.forEach((p) => { pmap[p.id] = p; });
  let engaged = 0, alive = 0;
  // big armies think at half rate (alternate halves each step); everyone still moves every step
  const lod = st.units.length > 160, fr = (st.t * 60) | 0;
  for (const u of st.units) {
    if (u.dead) continue;
    alive++;
    u.slotIdx = idx[u.plot] = (idx[u.plot] ?? -1) + 1;
    if (lod && ((u.id + fr) & 1)) {
      u.x += u.vx * dt; u.y += u.vy * dt;
      u.cd -= dt; u.rt -= dt; if (u.hitT > 0) u.hitT -= dt; if (u.atk > 0) u.atk -= dt;
      if (night && u.tgt) engaged++;
      continue;
    }
    const l = lay[u.plot];
    const p = pmap[u.plot];
    const b = p && p.b;
    u.shield = !!(b && b.branch === 'shield');
    const follow = follow0 || !!(held && !held[u.plot]); // this squad rides with the lord
    const charging = charging0 && follow;
    u.guard = !follow && d2(u.x, u.y, st.order.flag.x, st.order.flag.y) < 196; // standing under the planted banner
    // under the banner: following the lord, or holding the planted banner with the lord standing there
    u.aura = !L.dead && d2(u.x, u.y, L.x, L.y) < ar2 && (follow || d2(L.x, L.y, st.order.flag.x, st.order.flag.y) < ar2);
    const def = SOLDIER[u.t];
    const harch = !!(b && b.branch === 'horsearch');
    const ranged = def.ranged || harch;
    const hillR = !follow && st.order.flagHill ? 3 : 0;
    const range = ranged ? (harch ? 8 : def.range + (b && b.branch === 'long' ? 5 : 0)) + (has(st, 'marks') ? 2 : 0) + hillR : def.range;
    let speed = def.speed * (has(st, 'boots') ? 1.12 : 1) * (u.t === 'cav' && has(st, 'knights') ? 1.2 : 1);
    if (follow) speed = Math.max(speed, MARCH);
    const [sx, sy] = l ? slotPos(l, u) : [u.x, u.y];
    if (u.hitT > 0) u.hitT -= dt;
    u.cd -= dt;
    u.rt -= dt;
    let tgt = u.tgt ? h.eById.get(u.tgt) : null;
    if (tgt && tgt.dead) tgt = null;
    if (u.rt <= 0 && night) {
      u.rt = 0.25;
      let cx, cy, r;
      if (charging && !ranged) { cx = st.order.cx; cy = st.order.cy; r = 22; st.order.cx = L.x + st._ff.x * 6; st.order.cy = L.y + st._ff.y * 6; }
      else if (follow) { cx = L.x; cy = L.y; r = ranged ? Math.max(range, ar) : ar + 2; }
      else { cx = st.order.flag.x; cy = st.order.flag.y; r = ranged ? range + 3 : 12; }
      const found = nearestEnemy(st, h, cx, cy, r, (e) => ranged || !ENEMY[e.t].fly);
      const near = ranged ? nearestEnemy(st, h, u.x, u.y, range, null) : null;
      tgt = near || found;
      u.tgt = tgt ? tgt.id : 0;
    }
    if (tgt && night) {
      engaged++;
      const dd = Math.hypot(tgt.x - u.x, tgt.y - u.y);
      const reach = range + ENEMY[tgt.t].radius;
      if (dd > reach) {
        steer(st, u, tgt.x, tgt.y, speed * (charging ? 1.4 : 1), dt, def.radius, false);
      } else {
        u.vx *= 0.5; u.vy *= 0.5;
        u.fx = (tgt.x - u.x) / (dd || 1); u.fy = (tgt.y - u.y) / (dd || 1);
        if (u.cd <= 0) {
          u.cd = def.cd * (0.9 + rand(st) * 0.2);
          u.atk = 0.15;
          let dmg = (harch ? [8, 10, 13][b.lv - 1] * 0.5 : def.dmg) * (1 + 0.2 * ((b && b.lv) - 1)) * (1 + 0.1 * u.vet);
          if (u.aura) dmg *= 1.5 + (has(st, 'warlord') ? 0.25 : 0);
          else if (u.guard) dmg *= GUARD_DMG; // holding under the banner: a set line hits hard
          else if (night && !follow && !L.dead && d2(u.x, u.y, L.x, L.y) > ar2) dmg *= 0.8; // no lord near: lower spirits
          if (charging) dmg *= 1.5;
          if (ranged) {
            // a foe in their face: archers fumble (bows need a melee screen in front)
            if (nearestEnemy(st, h, u.x, u.y, 2.6, (e) => !ENEMY[e.t].ranged)) dmg *= ARCHER_CLOSE;
            fire(st, 'e', u.x, u.y, tgt, 'arrow', dmg, { fire: !!(b && b.branch === 'fire') });
          } else {
            let large = 1;
            if (b && b.branch === 'pike') large = 3;
            if (b && b.branch === 'lancer') large = 2;
            const sp = Math.hypot(u.vx, u.vy);
            if (u.t === 'cav' && (charging || sp > 3)) dmg += SOLDIER.cav.chargeBonus * (b && b.branch === 'lancer' ? 2 : 1) * (has(st, 'knights') ? 1.5 : 1);
            hurtEnemy(st, tgt, dmg, { large, knock: u.t === 'cav' || charging ? 0.8 : 0.15, kx: u.fx, ky: u.fy });
          }
        }
      }
    } else {
      const dd = Math.hypot(sx - u.x, sy - u.y);
      if (dd > 0.3) steer(st, u, sx, sy, speed * (dd > 6 ? 1.35 : 1), dt, def.radius, false);
      else { u.vx *= 0.6; u.vy *= 0.6; if (l) { u.fx = l.fx; u.fy = l.fy; } }
      // idle-near-a-foe statistic, sampled on 1 frame in 8 per soldier
      if (night && dd <= 0.3 && ((u.id + (st.t * 60 | 0)) & 7) === 0) {
        const foe = nearestEnemy(st, h, u.x, u.y, 6, (e) => ranged || !ENEMY[e.t].fly);
        if (foe) st.stats.idleNear += dt * 8;
      }
    }
    u.rad = def.radius;
    separate(h, u, def.radius, h.fr, 0.35);
    separate(h, u, def.radius, h.en, 0.25);
    collide(st, u, def.radius, false, false);
    if (u.atk > 0) u.atk -= dt;
    if (!night && u.hp < u.maxHp) u.hp = Math.min(u.maxHp, u.hp + 20 * dt);
  }
  if (night && st.enemies.length) { st.stats.soldierSec += alive * dt; st.stats.engaged += engaged * dt; }
}

// ---------- enemies ----------
function stepEnemies(st, h, dt) {
  const map = mapOf(st), L = st.lord, k = map.keep;
  const speedMul = mut(st, 'swift') ? 1.3 : 1;
  const spawned = [];
  const elod = st.enemies.length > 120, efr = (st.t * 60) | 0;
  for (const e of st.enemies) {
    const def = ENEMY[e.t];
    if (e.dead) {
      if (e.reviveT !== undefined && !e.gone) {
        e.reviveT -= dt;
        if (e.reviveT <= 0) { e.dead = false; e.revived = true; e.hp = e.maxHp * 0.5; delete e.reviveT; st.events.push({ e: 'rise', x: e.x, y: e.y }); }
      }
      continue;
    }
    if (e.hitT > 0) e.hitT -= dt;
    if (e.stun > 0) { e.stun -= dt; e.vx = 0; e.vy = 0; continue; }
    e.cd -= dt;
    e.rt -= dt;
    if (def.summon) {
      e.sumT = (e.sumT ?? def.summon) - dt;
      if (e.sumT <= 0) {
        e.sumT = def.summon;
        if (st.enemies.filter((q) => q.t === 'skel' && !q.dead).length < 40) {
          for (let i = 0; i < 4; i++) spawned.push({ x: e.x + Math.cos(i * 1.6) * 2.5, y: e.y + Math.sin(i * 1.6) * 2.5, lane: e.lane, wp: e.wp });
          st.events.push({ e: 'rise', x: e.x, y: e.y });
        }
      }
    }
    if (e.rt <= 0) {
      e.rt = 0.3;
      e.tgt = 0; e.tk = '';
      // a shooter that has stood off out of reach for a while gives up and marches on the keep (no stalemates)
      const aggro = e.march > 0 || (def.boss && st.diff !== 'easy') ? 1.5 : def.ranged ? def.range : def.fly ? 7 : def.large ? 3.5 : 4.5;
      let best = null, bd = aggro * aggro, bk = '';
      if (!L.dead) { const dd = d2(e.x, e.y, L.x, L.y); if (dd < bd) { bd = dd; best = L; bk = 'l'; } }
      query(h, h.fr, e.x, e.y, aggro, (u) => {
        if (u.dead) return;
        let dd = d2(e.x, e.y, u.x, u.y);
        if (u.t === 'arch' && !def.ranged) dd *= 0.5; // melee foes go for the soft archers if no one stands in front
        if (dd < bd) { bd = dd; best = u; bk = 'u'; }
      });
      if (def.large || def.fly || e.bump) {
        const br = def.fly ? 10 : def.large ? 7 : 0;
        for (const p of st.plots) {
          if (!p.b || p.b.dead) continue;
          const dd = d2(e.x, e.y, p.x, p.y);
          if ((e.bump === p.id && dd < (BUILD[p.b.kind].radius + def.radius + 1.2) ** 2) || dd < br * br) {
            if (!best || (bk !== 'b' && (def.large || def.fly) && dd < bd * 4)) { best = p; bk = 'b'; bd = dd; }
          }
        }
      }
      e.bump = 0;
      if (best) { e.tgt = best.id ?? -1; e.tk = bk; e._t = best; } else e._t = null;
    }
    let t = e._t;
    if (t && (t.dead || (e.tk === 'b' && (!t.b || t.b.dead)) || (e.tk === 'l' && L.dead))) { t = e._t = null; e.tk = ''; }
    const sp = def.speed * speedMul * (e.slow > 0 ? 0.6 : 1);
    if (e.slow > 0) e.slow -= dt;
    let tx, ty, reach;
    if (t) {
      tx = t.x; ty = t.y;
      reach = def.range + (e.tk === 'b' ? BUILD[t.b.kind].radius : e.tk === 'l' ? LORD.radius : 0.45);
    } else {
      const lane = map.lanes[e.lane];
      if (e.wp < lane.pts.length && !def.fly) {
        const [wx, wy] = lane.pts[e.wp];
        if (d2(e.x, e.y, wx, wy) < 9) e.wp++;
        tx = wx; ty = wy;
      } else { tx = k.x; ty = k.y; }
      reach = KEEP.radius + def.range + 0.2;
      if (e.wp < lane.pts.length && !def.fly) reach = 0;
    }
    const dd = Math.hypot(tx - e.x, ty - e.y);
    const atKeep = !t && (def.fly || e.wp >= map.lanes[e.lane].pts.length) && dd <= KEEP.radius + def.range + 0.4;
    if (e.march > 0) e.march -= dt;
    if (def.ranged && t && e.tk !== 'b') {
      if (e.hitT > 0) e.standoff = 0; else e.standoff = (e.standoff || 0) + dt;
      if (e.standoff > 6) { e.standoff = 0; e.march = 8; e.rt = 0; }
    }
    if ((t && dd <= reach) || atKeep) {
      e.vx *= 0.5; e.vy *= 0.5;
      e.fx = (tx - e.x) / (dd || 1); e.fy = (ty - e.y) / (dd || 1);
      if (e.cd <= 0) {
        e.cd = def.cd; e.atk = 0.2;
        if (def.breath) {
          fire(st, 'pt', e.x, e.y, { x: tx, y: ty, id: 0 }, 'breath', def.dmg, { aoe: 3.6, uaoe: 3.6 * BREATH_ON_SOLDIERS });
        } else if (def.ranged) {
          if (atKeep) hurtKeep(st, def.dmg, e.x, e.y);
          else fire(st, e.tk, e.x, e.y, t, 'earrow', def.dmg, { by: e.id });
        } else {
          if (atKeep) hurtKeep(st, def.dmg, e.x, e.y);
          else if (e.tk === 'b') hurtBuilding(st, t, def.dmg * (def.fly ? 2 : 1));
          else if (e.tk === 'l') hurtLord(st, def.dmg);
          else hurtFriend(st, t, def.dmg * (def.large ? CROWD : 1), {}); // a troll's blow: scaled like its splash
          if (def.splash) {
            const sr = def.splash * SPLASH_R; // a club sweeps a few men, not a whole company
            query(h, h.fr, tx, ty, sr, (u) => {
              if (u === t || u.dead) return;
              const q = Math.hypot(u.x - tx, u.y - ty);
              if (q < sr) hurtFriend(st, u, def.dmg * 0.5 * CROWD, { knock: 1.2, kx: (u.x - tx) / (q || 1), ky: (u.y - ty) / (q || 1) });
            });
            st.events.push({ e: 'smash', x: tx, y: ty, r: sr });
          }
        }
      }
    } else {
      steer(st, e, tx, ty, sp, dt, def.radius, def.fly || e.ghost > 0);
      e.pt = (e.pt || 0) + dt;
      if (e.pt > 4) {
        if (Math.hypot(e.x - (e.px ?? 0), e.y - (e.py ?? 0)) < 1.5) e.ghost = 2.5;
        e.pt = 0; e.px = e.x; e.py = e.y;
      }
    }
    if (e.ghost > 0) e.ghost -= dt;
    // big hordes push apart at half rate (alternate halves each step)
    if (!def.fly && !(elod && ((e.id + efr) & 1))) {
      separate(h, e, def.radius, h.en, def.large ? 0.1 : 0.3);
      separate(h, e, def.radius, h.fr, def.large ? 0.05 : 0.2);
    }
    collide(st, e, def.radius, def.fly || e.ghost > 0, true);
    if (e.atk > 0) e.atk -= dt;
  }
  for (const s of spawned) {
    const hp = ENEMY.skel.hp;
    st.enemies.push({ id: st.nextId++, t: 'skel', x: s.x, y: s.y, vx: 0, vy: 0, fx: 0, fy: 1, hp, maxHp: hp, cd: 1, lane: s.lane, wp: s.wp, tgt: 0, tk: '', rt: 0, rad: ENEMY.skel.radius, hitT: 0 });
  }
}

// ---------- keep and towers ----------
function stepTowers(st, h, dt) {
  const map = mapOf(st), k = map.keep;
  const ka = KEEP.arrows[st.keep.lv - 1];
  const extra = has(st, 'marks') ? 2 : 0;
  for (let i = 0; i < ka.n; i++) {
    st.keep.cds[i] -= dt;
    if (st.keep.cds[i] > 0) continue;
    const t = nearestEnemy(st, h, k.x, k.y, ka.range + extra, null);
    if (!t) continue;
    st.keep.cds[i] = ka.cd;
    fire(st, 'e', k.x + (i - 1) * 1.5, k.y - 1, t, 'arrow', ka.dmg, {});
  }
  for (const p of st.plots) {
    const b = p.b;
    if (!b || b.dead || b.kind !== 'tower') continue;
    const def = BUILD.tower;
    b.cd -= dt;
    if (b.cd > 0) continue;
    const range = def.range + extra + (p.hill ? 3 : 0) + (b.branch === 'ballista' ? 3 : 0) - (b.branch === 'flame' ? 2 : 0);
    let t;
    if (b.branch === 'ballista') {
      t = nearestEnemy(st, h, p.x, p.y, range, (e) => ENEMY[e.t].large) || nearestEnemy(st, h, p.x, p.y, range, null);
    } else t = nearestEnemy(st, h, p.x, p.y, range, null);
    if (!t) continue;
    const dmg = def.dmg[b.lv - 1];
    if (b.branch === 'ballista') { b.cd = 1.7; fire(st, 'e', p.x, p.y - 1.5, t, 'bolt', dmg * 2.5, { large: 4 }); }
    else if (b.branch === 'flame') {
      b.cd = 1.1;
      fire(st, 'pt', p.x, p.y - 1.5, { x: t.x, y: t.y, id: 0 }, 'flame', dmg * 0.9, { aoe: 3.4 });
    } else { b.cd = def.cd; fire(st, 'e', p.x, p.y - 1.5, t, 'arrow', dmg, {}); }
  }
}

function stepShots(st, dt) {
  const L = st.lord;
  const keep = [];
  const h = st._h;
  for (const s of st.shots) {
    s.t += dt;
    let tgt = null;
    if (s.tk === 'e') { tgt = h.eById.get(s.tid); if (tgt && tgt.dead) tgt = null; }
    else if (s.tk === 'u') { tgt = h.uById.get(s.tid); if (tgt && tgt.dead) tgt = null; }
    else if (s.tk === 'l') tgt = L.dead ? null : L;
    else if (s.tk === 'b') tgt = st.plots.find((p) => p.id === s.tid);
    if (tgt) { s.tx = tgt.x; s.ty = tgt.y; }
    if (s.t < s.dur) { keep.push(s); continue; }
    if (s.tk === 'pt') {
      if (s.kind === 'flame' || s.kind === 'rain') {
        st.enemies.forEach((e) => {
          if (!e.dead && Math.hypot(e.x - s.tx, e.y - s.ty) < s.aoe + ENEMY[e.t].radius) hurtEnemy(st, e, s.dmg, { fire: s.kind === 'flame' });
        });
      } else {
        st.units.forEach((u) => { if (!u.dead && Math.hypot(u.x - s.tx, u.y - s.ty) < (s.uaoe || s.aoe)) hurtFriend(st, u, s.dmg * CROWD, {}); });
        if (!L.dead && Math.hypot(L.x - s.tx, L.y - s.ty) < s.aoe) hurtLord(st, s.dmg);
        st.plots.forEach((p) => { if (p.b && !p.b.dead && Math.hypot(p.x - s.tx, p.y - s.ty) < s.aoe + 1.5) hurtBuilding(st, p, s.dmg * 2); });
        const k = mapOf(st).keep;
        if (Math.hypot(k.x - s.tx, k.y - s.ty) < s.aoe + KEEP.radius) hurtKeep(st, s.dmg * 2, s.x0, s.y0);
      }
      st.events.push({ e: 'burst', x: s.tx, y: s.ty, r: s.aoe, kind: s.kind });
      continue;
    }
    if (!tgt) continue;
    if (s.tk === 'e') hurtEnemy(st, tgt, s.dmg, { arrow: s.kind === 'arrow', fire: s.fire, large: s.large });
    else if (s.tk === 'u') hurtFriend(st, tgt, s.dmg, { arrow: true, by: s.by });
    else if (s.tk === 'l') hurtLord(st, s.dmg);
    else if (s.tk === 'b') hurtBuilding(st, tgt, s.dmg);
  }
  st.shots = keep;
}

// ---------- queries for the UI and bots ----------
// A built plot is reached at its wall: the lord is pushed out to (building radius + his own), so the reach grows with the building.
export function plotNear(st, x, y, r = 2.6) {
  let best = null, bs = Infinity;
  for (const p of st.plots) {
    const reach = p.b ? Math.max(r, BUILD[p.b.kind].radius + LORD.radius + 1.0) : r;
    const d = Math.hypot(x - p.x, y - p.y);
    if (d < reach && d - reach < bs) { bs = d - reach; best = p; }
  }
  return best;
}
export function atKeep(st) { const k = mapOf(st).keep; return Math.hypot(st.lord.x - k.x, st.lord.y - k.y) < KEEP.radius + 2.2; }
export function armySize(st) { return st.units.length; }

// Options available where the lord stands. Each: { key, label, icon, desc, cost, cmd, ok }
export function optionsHere(st) {
  if (st.phase !== 'day' || st.lord.dead) return null;
  const map = mapOf(st);
  if (atKeep(st)) {
    if (st.keep.lv >= KEEP.hp.length) return { kind: 'keep', title: `성 ${st.keep.lv}단계 (최고)`, opts: [] };
    const cost = costOf(st, KEEP.cost[st.keep.lv]);
    return {
      kind: 'keep', title: `성 ${st.keep.lv}단계`,
      opts: [{ key: 'keep', icon: '🏰', label: '성 키우기', desc: '튼튼해지고 바깥 터가 열림', cost, cmd: { type: 'keep' }, ok: st.gold >= cost }],
    };
  }
  const p = plotNear(st, st.lord.x, st.lord.y);
  if (!p) return null;
  const tag = `${p.hill ? ' · 언덕(사거리 +3m)' : ''}${p.gate ? ' · 길목' : ''}`;
  if (!plotOpen(st, p)) return { kind: 'locked', plot: p, title: `성 ${p.ring + 1}단계에 열리는 터${tag}`, opts: [] };
  if (!p.b) {
    return {
      kind: 'empty', plot: p, title: `빈 터${tag}`,
      opts: map.kinds.map((k) => {
        const def = BUILD[k], cost = costOf(st, def.cost[0]);
        const full = def.max && st.plots.filter((q) => q.b && q.b.kind === k).length >= def.max;
        const capped = def.unit && st.units.length >= ARMY_CAP;
        return { key: k, icon: def.icon, label: def.name, desc: full ? `${def.max}채까지` : capped ? `군대 가득(${ARMY_CAP}명): 빈자리가 나면 병사가 와요` : def.desc, cost, cmd: { type: 'build', plot: p.id, kind: k }, ok: st.gold >= cost && !full, full };
      }),
    };
  }
  const b = p.b, def = BUILD[b.kind];
  const men = st.units.filter((u) => u.plot === p.id);
  const vets = men.filter((u) => u.vet >= 2).length;
  const title = `${def.name} ${b.lv}단계${b.branch ? ' · ' + def.branch[b.branch].name : ''}${def.size ? ` · ${men.length}명${vets ? ` (고참 ${vets})` : ''}` : ''}${tag}`;
  const sell = { key: 'sell', icon: '🪓', label: '허물기', desc: '금화 절반 돌려받음', cost: Math.floor((b.spent || 0) / 2), refund: true, cmd: { type: 'demolish', plot: p.id }, ok: true };
  if (b.dead) return { kind: 'ruin', plot: p, title: title + ' (무너짐)', opts: [], note: '새벽에 다시 섭니다' };
  if (b.lv >= def.cost.length) return { kind: 'max', plot: p, title: title + ' (최고)', opts: [sell] };
  const cost = costOf(st, def.cost[b.lv]);
  if (b.lv >= st.keep.lv + 1) return { kind: 'needkeep', plot: p, title, opts: [sell], note: '성을 키우면 더 올릴 수 있어요' };
  if (b.lv === 1 && def.branch) {
    return {
      kind: 'branch', plot: p, title,
      opts: [...Object.entries(def.branch).map(([k, br]) => ({ key: k, icon: br.icon, label: br.name, desc: br.desc, cost, cmd: { type: 'upgrade', plot: p.id, branch: k }, ok: st.gold >= cost })), sell],
    };
  }
  const nextDesc = def.size ? (st.units.length >= ARMY_CAP ? `더 세게 · 군대 가득(${ARMY_CAP}명)이라 인원은 그대로` : `인원 ${squadSize(st, b)}→${squadSize(st, { ...b, lv: b.lv + 1 })} · 더 세게`) : def.income ? `수입 ${def.income[b.lv - 1]}→${def.income[b.lv]}` : '공격력·체력 증가';
  return {
    kind: 'up', plot: p, title,
    opts: [{ key: 'up', icon: '⬆️', label: `${b.lv + 1}단계`, desc: nextDesc, cost, cmd: { type: 'upgrade', plot: p.id }, ok: st.gold >= cost }, sell],
  };
}

export function save(st) {
  const { _h, _ff, _live, events, ...rest } = st;
  const enemies = rest.enemies.map(({ _t, ...e }) => e);
  return JSON.stringify({ ...rest, enemies, _ff, events: [] });
}
// Throws on anything that is not a usable save.
export function load(json) {
  const st = JSON.parse(json);
  const ok = st && typeof st === 'object' && st.v === 2 && Number.isInteger(st.mapIndex) && MAPS[st.mapIndex]
    && Array.isArray(st.plots) && Array.isArray(st.units) && Array.isArray(st.enemies) && Array.isArray(st.spawnQ)
    && st.lord && st.keep && st.order && st.stats && st.input !== undefined && ['day', 'night', 'dawn'].includes(st.phase);
  if (!ok) throw new Error('bad save');
  // every inner value the game reads must be usable, or the save is refused rather than crashing later
  const own = (o, k) => typeof k === 'string' && Object.prototype.hasOwnProperty.call(o, k) && o[k];
  const fin = (...v) => v.every((x) => typeof x === 'number' && Number.isFinite(x));
  const nLanes = MAPS[st.mapIndex].lanes.length;
  const good = fin(st.gold, st.t, st.nightT || 0, st.seed, st.rs) && Number.isInteger(st.night) && st.night >= 1
    && own(WEAPONS, st.weapon) && Array.isArray(st.perks) && st.perks.every((k) => own(PERKS, k)) && Array.isArray(st.muts) && st.muts.every((k) => own(MUTATORS, k))
    && [1, 2, 3].includes(st.keep.lv) && fin(st.keep.hp, st.keep.maxHp) && Array.isArray(st.keep.cds)
    && fin(st.lord.x, st.lord.y, st.lord.hp, st.lord.maxHp) && ['follow', 'guard'].includes(st.order.mode)
    && (st.order.held == null || (typeof st.order.held === 'object' && !Array.isArray(st.order.held) && Object.values(st.order.held).every((v) => v === 1)))
    && (!st.order.fall || fin(st.order.fall.x, st.order.fall.y, st.order.fall.fx, st.order.fall.fy))
    && (!st.order.flag || fin(st.order.flag.x, st.order.flag.y, st.order.flag.fx, st.order.flag.fy))
    && st.plots.every((p) => p && Number.isInteger(p.id) && fin(p.x, p.y) && Number.isInteger(p.ring)
      && (p.b === null || (p.b && own(BUILD, p.b.kind) && [1, 2, 3].includes(p.b.lv) && fin(p.b.hp, p.b.maxHp)
        && (!p.b.branch || (own(BUILD, p.b.kind).branch && own(BUILD, p.b.kind).branch[p.b.branch])))))
    && st.units.length <= ARMY_CAP + 60 && st.enemies.length <= 2000 && st.units.every((u) => u && own(SOLDIER, u.t) && fin(u.x, u.y, u.hp, u.maxHp, u.id) && st.plots.some((p) => p.id === u.plot))
    && st.enemies.every((e) => e && own(ENEMY, e.t) && fin(e.x, e.y, e.hp, e.maxHp, e.id) && Number.isInteger(e.lane) && e.lane >= 0 && e.lane < nLanes)
    && st.spawnQ.every((q) => q && own(ENEMY, q.type) && fin(q.t) && Number.isInteger(q.lane) && q.lane >= 0 && q.lane < nLanes)
    && (!st.preview || (Array.isArray(st.preview) && st.preview.every((p) => p && Array.isArray(p.list) && p.list.every((t) => own(ENEMY, t)))));
  if (!good) throw new Error('bad save values');
  st.events = [];
  st.shots = Array.isArray(st.shots) ? st.shots : [];
  st.input = { x: 0, y: 0 };
  st.enemies.forEach((e) => { e._t = null; e.rt = 0; });
  return st;
}

// what one mutator counts for on this land (★★★, score, XP)
export function mutScore(mi, k) {
  const d = MUTATORS[k]; if (!d) return 0;
  const s3 = STAR3[MAPS[mi] && MAPS[mi].id];
  return s3 && s3.weak.includes(k) ? Math.round(d.score * WEAK_MUT * 100) / 100 : d.score;
}
export function mutSum(st) { return Math.round((st.muts || []).reduce((a, k) => a + mutScore(st.mapIndex, k), 0) * 100) / 100; }
// ★★★ rule of a land: mutators worth `need` (hard: 0.25 less, at least 0.25) and the keep above `keep` all night
export function star3Rule(mi, diff) {
  const s3 = STAR3[MAPS[mi].id] || { need: 0.55, keep: 0.7 };
  return { need: diff === 'hard' ? Math.max(0.25, Math.round((s3.need - 0.25) * 100) / 100) : s3.need, keep: s3.keep };
}
export function scoreOf(st) {
  const m = mutSum(st);
  return Math.round((st.stats.nightsWon * 100 + st.stats.kills * 2) * (1 + m) * (0.5 + 0.5 * st.stats.keepMin));
}
export { PERKS, MUTATORS, SPECIAL };
