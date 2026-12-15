// Deterministic game simulation. No DOM: runs in the browser and in Node (bots, tests).
import {
  LORD, WEAPONS, SOLDIER, BUILD, KEEP, ENEMY, MAPS, PERKS, MUTATORS,
} from './data.js';

export const DT = 1 / 60;
const TAU = Math.PI * 2;

// ---------- small helpers ----------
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

// ---------- creation ----------
export function newRun(mapIndex, opts = {}) {
  const map = MAPS[mapIndex];
  const st = {
    v: 1, mapIndex, seed: opts.seed ?? 1, rs: (opts.seed ?? 1) * 7919 + 13,
    weapon: opts.weapon || 'sword', perks: opts.perks || [], muts: opts.muts || [],
    phase: 'day', night: 1, t: 0, nightT: 0, dawnT: 0, gold: map.startGold,
    keep: { lv: 1, hp: 0, maxHp: 0, cds: [0, 0, 0] },
    plots: [], units: [], enemies: [], shots: [], spawnQ: [], preview: null,
    lord: null, order: { mode: 'guard', chargeT: 0, chargeCd: 0 },
    nextId: 1, input: { x: 0, y: 0 },
    stats: { nightDur: [], kills: 0, lost: 0, keepMin: 1, idleNear: 0, soldierSec: 0, nightsWon: 0, goldEarned: 0, lordDeaths: 0 },
    events: [], // transient, cleared by the renderer
  };
  if (mut(st, 'poor')) st.gold = Math.round(st.gold * 0.7);
  st.keep.maxHp = keepMaxHp(st); st.keep.hp = st.keep.maxHp;
  const lhp = lordMaxHp(st);
  st.lord = { x: map.keep.x, y: map.keep.y + 6, vx: 0, vy: 0, fx: 0, fy: 1, hp: lhp, maxHp: lhp, cd: 0, dead: false, respawnT: 0, speed: 0 };
  makePlots(st, map);
  st.preview = planNight(st, 1);
  return st;
}

function makePlots(st, map) {
  const rings = [10.5, 16.5, 22.5];
  let id = 1;
  rings.forEach((R, ring) => {
    const n = Math.floor((TAU * R) / 6.2);
    const off = ring * 0.37;
    for (let i = 0; i < n; i++) {
      const a = off + (i / n) * TAU;
      const x = map.keep.x + Math.cos(a) * R, y = map.keep.y + Math.sin(a) * R * 0.92;
      if (x < 5 || y < 5 || x > map.w - 5 || y > map.h - 5) continue;
      if (map.obstacles.some((o) => Math.hypot(o.x - x, o.y - y) < o.r + 2.6)) continue;
      st.plots.push({ id: id++, x, y, ring, b: null });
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
export function planNight(st, n) {
  const map = mapOf(st);
  const lanes = map.lanes.map((l, i) => ({ i, l })).filter((o) => o.l.from <= n);
  let budget = map.budget(n) * map.hard * (mut(st, 'horde') ? 1.3 : 1);
  const pool = map.pool(n);
  const types = Object.keys(pool);
  // newest lane gets a lighter share on the night it opens
  const weights = lanes.map((o) => (o.l.from === n && n > 1 ? 0.6 : 1));
  const wsum = weights.reduce((a, b) => a + b, 0);
  let s = (st.seed * 104729 + n * 7907) | 0;
  const r = () => { const [v, ns] = rng(s); s = ns; return v; };
  const plan = lanes.map((o, k) => {
    let b = (budget * weights[k]) / wsum;
    const list = [];
    let guard = 0;
    while (b > 0.5 && guard++ < 400) {
      let x = r(), t = types[types.length - 1];
      for (const ty of types) { x -= pool[ty]; if (x <= 0) { t = ty; break; } }
      if (ENEMY[t].cost > b + 1 && t !== 'goblin') t = 'goblin';
      list.push(t); b -= ENEMY[t].cost;
    }
    return { lane: o.i, list };
  });
  const boss = map.boss[n];
  if (boss) boss.forEach((t) => plan[0].list.push(t));
  // order: weak first, strong later
  const order = { goblin: 0, orc: 1, skel: 1, orcarch: 2, harpy: 2, troll: 3, chief: 4, dragon: 4 };
  plan.forEach((p) => p.list.sort((a, b) => order[a] - order[b]));
  return plan;
}

function queueNight(st) {
  st.spawnQ = [];
  const n = st.night;
  const pushes = n <= 2 ? 2 : n <= 6 ? 3 : 4;
  st.preview.forEach((p) => {
    // the night comes in pushes ~28 s apart; men 0.4 s apart, a short gap every 8
    const per = Math.ceil(p.list.length / pushes);
    p.list.forEach((type, i) => {
      const push = Math.floor(i / per), k = i - push * per;
      const t = 3 + push * 30 + k * 0.4 + Math.floor(k / 8) * 3;
      st.spawnQ.push({ t, type, lane: p.lane });
    });
  });
  st.spawnQ.sort((a, b) => a.t - b.t);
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
    const cost = costOf(st, BUILD[c.kind].cost[0]);
    if (st.gold < cost) return { ok: false, why: '금화가 모자라요' };
    st.gold -= cost;
    p.b = { kind: c.kind, lv: 1, branch: null, hp: 0, maxHp: 0, dead: false, cd: 0, spent: cost };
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
    // existing men take the new kit
    st.units.forEach((u) => { if (u.plot === p.id) { u.maxHp = soldierMaxHp(st, p.b); u.hp = u.maxHp; } });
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
    st.phase = 'night'; st.nightT = 0; queueNight(st);
    st.events.push({ e: 'night' });
    return { ok: true };
  }
  if (c.type === 'mode') {
    st.order.mode = c.mode || (st.order.mode === 'follow' ? 'guard' : 'follow');
    st.events.push({ e: 'mode', mode: st.order.mode });
    return { ok: true };
  }
  if (c.type === 'charge') {
    if (st.order.chargeCd > 0 || st.lord.dead) return { ok: false, why: '아직 준비 중' };
    if (st.order.mode !== 'follow') st.order.mode = 'follow';
    st.order.chargeT = 6;
    st.order.chargeCd = has(st, 'horn') ? 7 : 14;
    st.order.cx = st.lord.x + st.lord.fx * 8; st.order.cy = st.lord.y + st.lord.fy * 8;
    st.events.push({ e: 'charge', x: st.lord.x, y: st.lord.y });
    return { ok: true };
  }
  return { ok: false };
}

function soldierType(b) {
  const t = BUILD[b.kind].unit;
  if (t === 'cav' && b.branch === 'horsearch') return 'harch';
  return t;
}
function soldierMaxHp(st, b) {
  const t = BUILD[b.kind].unit;
  let hp = SOLDIER[t].hp * (1 + 0.15 * (b.lv - 1));
  if (b.branch === 'shield') hp *= 1.6;
  if (has(st, 'armor')) hp *= 1.25;
  return Math.round(hp);
}

function fillSquad(st, p) {
  const b = p.b; if (!b || !BUILD[b.kind].unit || b.dead) return;
  const want = squadSize(st, b);
  const have = st.units.filter((u) => u.plot === p.id).length;
  for (let i = have; i < want; i++) {
    const a = rand(st) * TAU;
    const hp = soldierMaxHp(st, b);
    st.units.push({
      id: st.nextId++, t: BUILD[b.kind].unit, plot: p.id, x: p.x + Math.cos(a) * 1.5, y: p.y + Math.sin(a) * 1.5 + 1,
      vx: 0, vy: 0, hp, maxHp: hp, cd: rand(st), tgt: 0, rt: rand(st) * 0.25, slot: i, fx: 0, fy: 1, idle: 0, hitT: 0,
    });
  }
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
  let dx = tx - o.x, dy = ty - o.y;
  const dist = Math.hypot(dx, dy);
  let vx = 0, vy = 0;
  if (dist > 0.05) {
    const s = Math.min(speed, dist / dt * 0.9);
    vx = (dx / dist) * s; vy = (dy / dist) * s;
    if (!fly) {
      // slide around the first obstacle in the way
      for (const ob of map.obstacles) {
        const ox = ob.x - o.x, oy = ob.y - o.y;
        const along = (ox * dx + oy * dy) / dist;
        if (along < 0 || along > Math.min(dist, 6 + ob.r)) continue;
        const px = ox - (dx / dist) * along, py = oy - (dy / dist) * along;
        const perp = Math.hypot(px, py);
        if (perp < ob.r + rad + 0.3) {
          // turn away from the obstacle centre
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
  // quick acceleration for a responsive feel
  const k = Math.min(1, dt * 14);
  o.vx += (vx - o.vx) * k; o.vy += (vy - o.vy) * k;
  o.x += o.vx * dt; o.y += o.vy * dt;
  const sp = Math.hypot(o.vx, o.vy);
  if (sp > 0.3) { o.fx = o.vx / sp; o.fy = o.vy / sp; }
}

function collide(st, o, rad, fly, isEnemy) {
  const map = mapOf(st);
  if (!fly) {
    for (const ob of map.obstacles) {
      const dx = o.x - ob.x, dy = o.y - ob.y, rr = ob.r + rad;
      const dd = dx * dx + dy * dy;
      if (dd < rr * rr && dd > 1e-6) { const d = Math.sqrt(dd); o.x = ob.x + dx / d * rr; o.y = ob.y + dy / d * rr; }
    }
    for (const p of st.plots) {
      if (!p.b || p.b.dead) continue;
      const br = BUILD[p.b.kind].radius;
      const dx = o.x - p.x, dy = o.y - p.y, rr = br + rad;
      const dd = dx * dx + dy * dy;
      if (dd < rr * rr && dd > 1e-6) { const d = Math.sqrt(dd); o.x = p.x + dx / d * rr; o.y = p.y + dy / d * rr; if (isEnemy) o.bump = p.id; }
    }
    {
      const k = map.keep, rr = KEEP.radius + rad;
      const dx = o.x - k.x, dy = o.y - k.y, dd = dx * dx + dy * dy;
      if (dd < rr * rr && dd > 1e-6) { const d = Math.sqrt(dd); o.x = k.x + dx / d * rr; o.y = k.y + dy / d * rr; }
    }
  }
  o.x = Math.max(0.5, Math.min(map.w - 0.5, o.x));
  o.y = Math.max(0.5, Math.min(map.h - 0.5, o.y));
}

function separate(h, o, rad, arr, strength) {
  query(h, arr, o.x, o.y, 1.6, (q) => {
    if (q === o || q.dead) return;
    const dx = o.x - q.x, dy = o.y - q.y, dd = dx * dx + dy * dy;
    const rr = rad + (q.rad || 0.45);
    if (dd < rr * rr && dd > 1e-6) {
      const d = Math.sqrt(dd), push = (rr - d) * strength;
      o.x += dx / d * push; o.y += dy / d * push;
    } else if (dd <= 1e-6) { o.x += (o.id % 7 - 3) * 0.01; o.y += (o.id % 5 - 2) * 0.01; }
  });
}

// ---------- damage ----------
function hurtEnemy(st, e, dmg, src) {
  if (e.dead) return;
  const def = ENEMY[e.t];
  let d = dmg;
  if (src.arrow && def.arrowResist && !src.fire) d *= def.arrowResist;
  if (src.fire && e.t === 'skel') d *= 1.4;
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
    const g = def.gold * 0.3 * (has(st, 'loot') ? 1.5 : 1);
    st.gold += g; st.stats.goldEarned += g;
    st.events.push({ e: 'kill', x: e.x, y: e.y, t: e.t, g });
  }
}
function hurtFriend(st, u, dmg, src) {
  let d = dmg;
  if (src.arrow && u.shield) d *= 0.25;
  u.hp -= d; u.hitT = 0.12;
  if (src.knock) { u.x += src.kx * src.knock; u.y += src.ky * src.knock; }
  if (u.hp <= 0) { u.dead = true; st.events.push({ e: 'die', x: u.x, y: u.y, t: u.t }); }
}
function hurtLord(st, dmg) {
  const L = st.lord; if (L.dead) return;
  L.hp -= dmg; L.hitT = 0.15; L.regenWait = 3;
  st.events.push({ e: 'lordHit' });
  if (L.hp <= 0) {
    L.dead = true; L.respawnT = has(st, 'rally') ? 3 : LORD.respawn; L.hp = 0; st.stats.lordDeaths++;
    st.events.push({ e: 'lordDown', x: L.x, y: L.y });
  }
}
function hurtBuilding(st, p, dmg) {
  if (!p.b || p.b.dead) return;
  p.b.hp -= dmg; p.b.hitT = 0.15;
  if (p.b.hp <= 0) {
    p.b.dead = true; p.b.hp = 0; st.stats.lost++;
    st.events.push({ e: 'ruin', x: p.x, y: p.y });
  }
}
function hurtKeep(st, dmg) {
  st.keep.hp -= dmg; st.keep.hitT = 0.15;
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
  const map = mapOf(st);
  const h = buildHash(st);
  st._h = h;
  h.eById = new Map(); for (const e of st.enemies) h.eById.set(e.id, e);
  h.uById = new Map(); for (const u of st.units) h.uById.set(u.id, u);

  stepLord(st, h, dt);
  stepSoldiers(st, h, dt);
  if (st.phase === 'night') {
    st.nightT += dt;
    while (st.spawnQ.length && st.spawnQ[0].t <= st.nightT) spawn(st, st.spawnQ.shift());
    stepEnemies(st, h, dt);
    stepTowers(st, h, dt);
    stepShots(st, dt);
    if (st.order.chargeT > 0) st.order.chargeT -= dt;
    if (st.order.chargeCd > 0) st.order.chargeCd -= dt;
    // the night ends when nothing is left
    st.enemies = st.enemies.filter((e) => !e.gone);
    st.units = st.units.filter((u) => !u.dead);
    if (st.phase === 'night' && !st.spawnQ.length && !st.enemies.length) endNight(st);
  } else if (st.phase === 'dawn') {
    st.dawnT -= dt;
    stepShots(st, dt);
    if (st.dawnT <= 0) startDay(st);
  } else {
    st.units = st.units.filter((u) => !u.dead);
    if (st.order.chargeCd > 0) st.order.chargeCd -= dt;
  }
  void map;
}

function endNight(st) {
  st.stats.nightsWon++;
  st.stats.nightDur.push(Math.round(st.nightT));
  const map = mapOf(st);
  if (st.night >= map.nights) {
    st.phase = 'won';
    st.events.push({ e: 'won' });
    return;
  }
  st.phase = 'dawn'; st.dawnT = 2.2; st.shots = [];
  // income
  const poor = mut(st, 'poor') ? 0.7 : 1;
  let inc = KEEP.income[st.keep.lv - 1];
  const parts = [{ what: '성', g: inc }];
  let farmG = 0;
  st.plots.forEach((p) => {
    if (p.b && p.b.kind === 'farm' && !p.b.dead) farmG += BUILD.farm.income[p.b.lv - 1] + (has(st, 'harvest') ? 1 : 0);
  });
  if (farmG) parts.push({ what: '농가', g: farmG });
  inc = Math.round((inc + farmG) * poor);
  st.gold += inc; st.stats.goldEarned += inc;
  st.dawnInfo = { night: st.night, inc, parts, kills: st.stats.kills };
  st.events.push({ e: 'dawn', inc });
}

function startDay(st) {
  st.phase = 'day'; st.night++;
  st.order.mode = 'guard'; st.order.chargeT = 0; st.order.chargeCd = 0;
  st.keep.hp = st.keep.maxHp = keepMaxHp(st);
  st.plots.forEach((p) => {
    if (!p.b) return;
    if (p.b.dead && mut(st, 'ruin')) { p.b = null; return; }
    p.b.dead = false; p.b.hp = p.b.maxHp;
  });
  // the fallen are replaced, the wounded healed
  st.units.forEach((u) => { u.hp = u.maxHp; u.tgt = 0; });
  st.plots.forEach((p) => fillSquad(st, p));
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
  const hpMul = mut(st, 'tough') ? 1.35 : 1;
  const hp = def.hp * hpMul;
  st.enemies.push({
    id: st.nextId++, t: q.type, x: sx + (rand(st) - 0.5) * 3, y: sy + (rand(st) - 0.5) * 3, vx: 0, vy: 0, fx: 0, fy: 1,
    hp, maxHp: hp, cd: 0.5 + rand(st), lane: q.lane, wp: 1, tgt: 0, tk: '', rt: rand(st) * 0.3, rad: def.radius, hitT: 0,
  });
  if (def.boss) st.events.push({ e: 'boss', t: q.type });
}

// ---------- the lord ----------
function lordCap(st) {
  if (st.order.mode !== 'follow') return LORD.speed;
  let min = Infinity;
  for (const u of st.units) { const s = SOLDIER[u.t].speed; if (s < min) min = s; }
  if (min === Infinity) return LORD.speed;
  return Math.min(LORD.speed, min * (has(st, 'boots') ? 1.12 : 1) * 1.1);
}

function stepLord(st, h, dt) {
  const L = st.lord, map = mapOf(st);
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
  const cap = lordCap(st);
  const tvx = ix * cap, tvy = iy * cap;
  // near-instant response: 90 % of the change in about 0.08 s
  const k = Math.min(1, dt * 28);
  L.vx += (tvx - L.vx) * k; L.vy += (tvy - L.vy) * k;
  if (m < 0.05 && Math.hypot(L.vx, L.vy) < 0.25) { L.vx = 0; L.vy = 0; }
  L.x += L.vx * dt; L.y += L.vy * dt;
  L.speed = Math.hypot(L.vx, L.vy);
  if (m > 0.1) { const n = Math.hypot(ix, iy); L.fx = ix / n; L.fy = iy / n; }
  collide(st, L, LORD.radius, false, false);
  // regen
  if (L.regenWait > 0) L.regenWait -= dt;
  else if (L.hp < L.maxHp) L.hp = Math.min(L.maxHp, L.hp + LORD.regen * (st.phase === 'night' ? 1 : 6) * dt);
  if (L.hitT > 0) L.hitT -= dt;
  // attack
  L.cd -= dt;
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
    query(h, h.en, L.x, L.y, w.range + 1.5, (e) => {
      if (e.dead) return;
      if (d2(L.x, L.y, e.x, e.y) <= (w.range + ENEMY[e.t].radius) ** 2) {
        const dd = Math.hypot(e.x - L.x, e.y - L.y) || 1;
        hurtEnemy(st, e, w.dmg, { knock: 0.5, kx: (e.x - L.x) / dd, ky: (e.y - L.y) / dd });
      }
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
// Formation slot for a soldier: around its building (guard) or behind the lord (follow).
function squadLayout(st) {
  // which squads follow, and the block each one takes
  const L = st.lord, map = mapOf(st);
  const follow = st.order.mode === 'follow';
  const out = {};
  const ax = L.dead ? map.keep.x : L.x, ay = L.dead ? map.keep.y + 6 : L.y;
  // smoothed facing for the formation, so it does not whip around
  if (!st._ff) st._ff = { x: 0, y: 1 };
  if (L.speed > 1) {
    st._ff.x += (L.fx - st._ff.x) * 0.04; st._ff.y += (L.fy - st._ff.y) * 0.04;
    const n = Math.hypot(st._ff.x, st._ff.y) || 1; st._ff.x /= n; st._ff.y /= n;
  }
  const fx = st._ff.x, fy = st._ff.y, rx = -fy, ry = fx; // forward and right
  const groups = { inf: [], arch: [], cav: [] };
  const counts = {};
  for (const u of st.units) counts[u.plot] = (counts[u.plot] || 0) + 1;
  st.plots.forEach((p) => {
    if (!p.b || !BUILD[p.b.kind].unit) return;
    const n = counts[p.id] || 0;
    if (!n) return;
    if (!follow) {
      // block in front of the building, facing away from the keep
      let ox = p.x - map.keep.x, oy = p.y - map.keep.y; const on = Math.hypot(ox, oy) || 1; ox /= on; oy /= on;
      out[p.id] = { cx: p.x + ox * 3.6, cy: p.y + oy * 3.6, fx: ox, fy: oy, n, sp: BUILD[p.b.kind].unit === 'cav' ? 1.5 : 1.15 };
    } else groups[BUILD[p.b.kind].unit].push({ p, n });
  });
  if (follow) {
    // infantry ahead-and-around the lord, archers behind, horse on the flanks
    let back = 2.2;
    const place = (list, dist0, side) => {
      let offset = dist0;
      list.forEach(({ p, n }, i) => {
        const cols = Math.max(3, Math.ceil(Math.sqrt(n * 2)));
        const rows = Math.ceil(n / cols);
        const sp = BUILD[p.b.kind].unit === 'cav' ? 1.5 : 1.15;
        let cx, cy;
        if (side) {
          const s = i % 2 === 0 ? 1 : -1, k = Math.floor(i / 2);
          const lat = 3 + cols * sp * 0.5 + k * (cols * sp + 1);
          cx = ax + rx * lat * s - fx * 1; cy = ay + ry * lat * s - fy * 1;
        } else {
          cx = ax - fx * (offset + rows * sp * 0.5); cy = ay - fy * (offset + rows * sp * 0.5);
          offset += rows * sp + 0.8;
        }
        out[p.id] = { cx, cy, fx, fy, n, sp, cols };
      });
      return offset;
    };
    back = place(groups.inf, 1.6, false);
    place(groups.arch, back + 0.5, false);
    place(groups.cav, 0, true);
  }
  return out;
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
  const follow = st.order.mode === 'follow';
  const charging = night && st.order.chargeT > 0 && follow;
  const idx = {};
  const pmap = {};
  st.plots.forEach((p) => { pmap[p.id] = p; });
  for (const u of st.units) {
    if (u.dead) continue;
    u.slotIdx = idx[u.plot] = (idx[u.plot] ?? -1) + 1;
    const l = lay[u.plot];
    const p = pmap[u.plot];
    const b = p && p.b;
    u.shield = !!(b && b.branch === 'shield');
    let def = SOLDIER[u.t];
    const ranged = def.ranged || (b && b.branch === 'horsearch');
    const range = ranged ? (u.t === 'cav' ? 8 : def.range + (b && b.branch === 'long' ? 5 : 0) + (has(st, 'marks') ? 2 : 0)) : def.range;
    const speed = def.speed * (has(st, 'boots') ? 1.12 : 1);
    const [sx, sy] = l ? slotPos(l, u) : [u.x, u.y];
    if (u.hitT > 0) u.hitT -= dt;
    u.cd -= dt;
    // pick a foe now and then
    u.rt -= dt;
    let tgt = u.tgt ? h.eById.get(u.tgt) : null;
    if (tgt && tgt.dead) tgt = null;
    if (u.rt <= 0 && night) {
      u.rt = 0.25;
      const leash = charging && u.t !== 'arch' ? 26 : follow ? (ranged ? range + 2 : 9) : (ranged ? range + 2 : 13);
      const cx = charging && u.t !== 'arch' ? st.order.cx : sx, cy = charging && u.t !== 'arch' ? st.order.cy : sy;
      if (charging && u.t !== 'arch') { st.order.cx = st.lord.x + st._ff.x * 6; st.order.cy = st.lord.y + st._ff.y * 6; }
      const canAir = ranged;
      const found = nearestEnemy(st, h, cx, cy, leash, (e) => canAir || !ENEMY[e.t].fly);
      // ranged men shoot whatever is in reach from where they stand
      const near = ranged ? nearestEnemy(st, h, u.x, u.y, range, null) : null;
      tgt = near || found;
      u.tgt = tgt ? tgt.id : 0;
    }
    if (tgt && night) {
      const dd = Math.hypot(tgt.x - u.x, tgt.y - u.y);
      const reach = range + ENEMY[tgt.t].radius;
      if (dd > reach) {
        steer(st, u, tgt.x, tgt.y, speed * (charging ? 1.15 : 1), dt, def.radius, false);
      } else {
        u.vx *= 0.5; u.vy *= 0.5;
        u.fx = (tgt.x - u.x) / (dd || 1); u.fy = (tgt.y - u.y) / (dd || 1);
        if (u.cd <= 0) {
          u.cd = def.cd * (0.9 + rand(st) * 0.2);
          u.atk = 0.15;
          let dmg = def.dmg * (1 + 0.2 * ((b && b.lv) - 1));
          if (ranged) {
            const fireA = b && b.branch === 'fire';
            fire(st, 'e', u.x, u.y, tgt, 'arrow', ranged && u.t === 'cav' ? 8 : dmg, { fire: fireA });
          } else {
            let large = 1;
            if (b && b.branch === 'pike') large = 3;
            if (b && b.branch === 'lancer') large = 2;
            const sp = Math.hypot(u.vx, u.vy);
            if (u.t === 'cav' && (charging || sp > 3)) dmg += SOLDIER.cav.chargeBonus * (b && b.branch === 'lancer' ? 2 : 1);
            hurtEnemy(st, tgt, dmg, { large, knock: u.t === 'cav' ? 0.6 : 0.15, kx: u.fx, ky: u.fy });
          }
        }
      }
      u.idle = 0;
    } else {
      const dd = Math.hypot(sx - u.x, sy - u.y);
      if (dd > 0.3) steer(st, u, sx, sy, speed * (dd > 6 ? 1.15 : 1), dt, def.radius, false);
      else { u.vx *= 0.6; u.vy *= 0.6; if (l) { u.fx = l.fx; u.fy = l.fy; } }
      // metric: standing idle with a foe close by
      if (night) {
        const foe = nearestEnemy(st, h, u.x, u.y, 6, (e) => ranged || !ENEMY[e.t].fly);
        if (foe && dd <= 0.3) st.stats.idleNear += dt;
      }
    }
    if (night) st.stats.soldierSec += dt;
    u.rad = def.radius;
    separate(h, u, def.radius, h.fr, 0.35);
    separate(h, u, def.radius, h.en, 0.25);
    collide(st, u, def.radius, false, false);
    if (u.atk > 0) u.atk -= dt;
    // day: heal
    if (!night && u.hp < u.maxHp) u.hp = Math.min(u.maxHp, u.hp + 20 * dt);
  }
}

// ---------- enemies ----------
function stepEnemies(st, h, dt) {
  const map = mapOf(st), L = st.lord, k = map.keep;
  const speedMul = mut(st, 'swift') ? 1.15 : 1;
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
    e.cd -= dt;
    e.rt -= dt;
    // choose what to fight
    if (e.rt <= 0) {
      e.rt = 0.3;
      e.tgt = 0; e.tk = '';
      const aggro = def.ranged ? def.range : def.fly ? 7 : def.large ? 3.5 : 4.5;
      let best = null, bd = aggro * aggro, bk = '';
      if (!L.dead) { const dd = d2(e.x, e.y, L.x, L.y); if (dd < bd) { bd = dd; best = L; bk = 'l'; } }
      query(h, h.fr, e.x, e.y, aggro, (u) => {
        if (u.dead) return;
        const dd = d2(e.x, e.y, u.x, u.y);
        if (dd < bd) { bd = dd; best = u; bk = 'u'; }
      });
      // trolls and harpies go for buildings first
      if (def.large || def.fly || e.bump) {
        const br = def.fly ? 10 : def.large ? 7 : 0;
        for (const p of st.plots) {
          if (!p.b || p.b.dead) continue;
          const dd = d2(e.x, e.y, p.x, p.y);
          if ((e.bump === p.id && dd < (BUILD[p.b.kind].radius + def.radius + 1.2) ** 2) || dd < br * br) {
            if (!best || bk !== 'b' && (def.large || def.fly) && dd < bd * 4) { best = p; bk = 'b'; bd = dd; }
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
      tx = e.tk === 'b' ? t.x : t.x; ty = t.y;
      reach = def.range + (e.tk === 'b' ? BUILD[t.b.kind].radius : e.tk === 'l' ? LORD.radius : 0.45);
    } else {
      // walk the lane, then go for the keep
      const lane = map.lanes[e.lane];
      if (e.wp < lane.pts.length && !def.fly) {
        const [wx, wy] = lane.pts[e.wp];
        if (d2(e.x, e.y, wx, wy) < 9) e.wp++;
        tx = wx; ty = wy; reach = 0;
      } else { tx = k.x; ty = k.y; }
      reach = KEEP.radius + def.range + 0.2;
      if (e.wp < lane.pts.length && !def.fly) reach = 0;
    }
    const dd = Math.hypot(tx - e.x, ty - e.y);
    const atKeep = !t && (def.fly || e.wp >= map.lanes[e.lane].pts.length) && dd <= KEEP.radius + def.range + 0.4;
    if ((t && dd <= reach) || atKeep) {
      e.vx *= 0.5; e.vy *= 0.5;
      e.fx = (tx - e.x) / (dd || 1); e.fy = (ty - e.y) / (dd || 1);
      if (e.cd <= 0) {
        e.cd = def.cd; e.atk = 0.2;
        if (def.breath) {
          // fire on everything around the mark
          const mx = tx, my = ty;
          fire(st, 'pt', e.x, e.y, { x: mx, y: my, id: 0 }, 'breath', def.dmg, { aoe: 3.6 });
        } else if (def.ranged) {
          if (atKeep) hurtKeep(st, def.dmg);
          else fire(st, e.tk, e.x, e.y, t, 'earrow', def.dmg, {});
        } else {
          if (atKeep) hurtKeep(st, def.dmg);
          else if (e.tk === 'b') hurtBuilding(st, t, def.dmg * (def.fly ? 2 : 1));
          else if (e.tk === 'l') hurtLord(st, def.dmg);
          else hurtFriend(st, t, def.dmg, {});
          if (def.splash) {
            query(h, h.fr, tx, ty, def.splash, (u) => {
              if (u === t || u.dead) return;
              const q = Math.hypot(u.x - tx, u.y - ty);
              if (q < def.splash) hurtFriend(st, u, def.dmg * 0.5, { knock: 1.2, kx: (u.x - tx) / (q || 1), ky: (u.y - ty) / (q || 1) });
            });
            st.events.push({ e: 'smash', x: tx, y: ty, r: def.splash });
          }
        }
      }
    } else {
      steer(st, e, tx, ty, sp, dt, def.radius, def.fly || e.ghost > 0);
      // unstick: no progress for 4 s -> slip through obstacles for a moment
      e.pt = (e.pt || 0) + dt;
      if (e.pt > 4) {
        if (Math.hypot(e.x - (e.px ?? 0), e.y - (e.py ?? 0)) < 1.5) e.ghost = 2.5;
        e.pt = 0; e.px = e.x; e.py = e.y;
      }
    }
    if (e.ghost > 0) e.ghost -= dt;
    if (!def.fly) {
      separate(h, e, def.radius, h.en, def.large ? 0.1 : 0.3);
      separate(h, e, def.radius, h.fr, def.large ? 0.05 : 0.2);
    }
    collide(st, e, def.radius, def.fly || e.ghost > 0, true);
    if (e.atk > 0) e.atk -= dt;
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
    const range = def.range + extra + (b.branch === 'ballista' ? 3 : 0) - (b.branch === 'flame' ? 5 : 0);
    let t;
    if (b.branch === 'ballista') {
      t = nearestEnemy(st, h, p.x, p.y, range, (e) => ENEMY[e.t].large) || nearestEnemy(st, h, p.x, p.y, range, null);
    } else t = nearestEnemy(st, h, p.x, p.y, range, null);
    if (!t) continue;
    const dmg = def.dmg[b.lv - 1];
    if (b.branch === 'ballista') { b.cd = 2.4; fire(st, 'e', p.x, p.y - 1.5, t, 'bolt', dmg * 4, { large: 2.5 }); }
    else if (b.branch === 'flame') {
      b.cd = 1.4;
      fire(st, 'pt', p.x, p.y - 1.5, { x: t.x, y: t.y, id: 0 }, 'flame', dmg * 1.2, { aoe: 2.6, fireE: true });
    } else { b.cd = def.cd; fire(st, 'e', p.x, p.y - 1.5, t, 'arrow', dmg, {}); }
  }
}

function stepShots(st, dt) {
  const L = st.lord;
  const keep = [];
  for (const s of st.shots) {
    s.t += dt;
    let tgt = null;
    if (s.tk === 'e') { tgt = st._h.eById.get(s.tid); if (tgt && tgt.dead) tgt = null; }
    else if (s.tk === 'u') { tgt = st._h.uById.get(s.tid); if (tgt && tgt.dead) tgt = null; }
    else if (s.tk === 'l') tgt = L.dead ? null : L;
    else if (s.tk === 'b') tgt = st.plots.find((p) => p.id === s.tid);
    if (tgt) { s.tx = tgt.x; s.ty = tgt.y; }
    if (s.t < s.dur) { keep.push(s); continue; }
    // land
    if (s.tk === 'pt') {
      const enemiesSide = s.kind === 'flame';
      if (enemiesSide) {
        st.enemies.forEach((e) => { if (!e.dead && Math.hypot(e.x - s.tx, e.y - s.ty) < s.aoe + ENEMY[e.t].radius) hurtEnemy(st, e, s.dmg, { fire: true }); });
      } else {
        // dragon fire: soldiers, lord, buildings
        st.units.forEach((u) => { if (!u.dead && Math.hypot(u.x - s.tx, u.y - s.ty) < s.aoe) hurtFriend(st, u, s.dmg, {}); });
        if (!L.dead && Math.hypot(L.x - s.tx, L.y - s.ty) < s.aoe) hurtLord(st, s.dmg);
        st.plots.forEach((p) => { if (p.b && !p.b.dead && Math.hypot(p.x - s.tx, p.y - s.ty) < s.aoe + 1.5) hurtBuilding(st, p, s.dmg * 2); });
        const k = mapOf(st).keep;
        if (Math.hypot(k.x - s.tx, k.y - s.ty) < s.aoe + KEEP.radius) hurtKeep(st, s.dmg * 2);
      }
      st.events.push({ e: 'burst', x: s.tx, y: s.ty, r: s.aoe, kind: s.kind });
      continue;
    }
    if (!tgt) continue;
    if (s.tk === 'e') hurtEnemy(st, tgt, s.dmg, { arrow: s.kind === 'arrow', fire: s.fire, large: s.large });
    else if (s.tk === 'u') hurtFriend(st, tgt, s.dmg, { arrow: true });
    else if (s.tk === 'l') hurtLord(st, s.dmg);
    else if (s.tk === 'b') hurtBuilding(st, tgt, s.dmg);
  }
  st.shots = keep;
}

// ---------- queries for the UI and bots ----------
export function plotNear(st, x, y, r = 2.6) {
  let best = null, bd = r * r;
  for (const p of st.plots) { const dd = d2(x, y, p.x, p.y); if (dd < bd) { bd = dd; best = p; } }
  return best;
}
export function atKeep(st) { const k = mapOf(st).keep; return Math.hypot(st.lord.x - k.x, st.lord.y - k.y) < KEEP.radius + 2.2; }
export function armySize(st) { return st.units.length; }

// Options available where the lord stands. Each: { key, label, icon, desc, cost, cmd, ok, why }
export function optionsHere(st) {
  if (st.phase !== 'day' || st.lord.dead) return null;
  const map = mapOf(st);
  if (atKeep(st)) {
    if (st.keep.lv >= KEEP.hp.length) return { kind: 'keep', title: `성 ${st.keep.lv}단계 (최고)`, opts: [] };
    const cost = costOf(st, KEEP.cost[st.keep.lv]);
    return {
      kind: 'keep', title: `성 ${st.keep.lv}단계`,
      opts: [{ key: 'keep', icon: '🏰', label: '성 키우기', desc: '성 체력·화살 증가, 새 터가 열림', cost, cmd: { type: 'keep' }, ok: st.gold >= cost }],
    };
  }
  const p = plotNear(st, st.lord.x, st.lord.y);
  if (!p) return null;
  if (!plotOpen(st, p)) return { kind: 'locked', plot: p, title: `성 ${p.ring + 1}단계에 열리는 터`, opts: [] };
  if (!p.b) {
    return {
      kind: 'empty', plot: p, title: '빈 터',
      opts: map.kinds.map((k) => {
        const def = BUILD[k], cost = costOf(st, def.cost[0]);
        return { key: k, icon: def.icon, label: def.name, desc: def.desc, cost, cmd: { type: 'build', plot: p.id, kind: k }, ok: st.gold >= cost };
      }),
    };
  }
  const b = p.b, def = BUILD[b.kind];
  const title = `${def.name} ${b.lv}단계${b.branch ? ' · ' + def.branch[b.branch].name : ''}${def.size ? ` · ${st.units.filter((u) => u.plot === p.id).length}명` : ''}`;
  const sell = { key: 'sell', icon: '🪓', label: '허물기', desc: '금화 절반을 돌려받음', cost: Math.floor((b.spent || 0) / 2), refund: true, cmd: { type: 'demolish', plot: p.id }, ok: true };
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
  const nextDesc = def.size ? `인원 ${squadSize(st, b)}→${squadSize(st, { ...b, lv: b.lv + 1 })}` : def.income ? `수입 ${def.income[b.lv - 1]}→${def.income[b.lv]}` : '공격력·체력 증가';
  return {
    kind: 'up', plot: p, title,
    opts: [{ key: 'up', icon: '⬆️', label: `${b.lv + 1}단계`, desc: nextDesc, cost, cmd: { type: 'upgrade', plot: p.id }, ok: st.gold >= cost }, sell],
  };
}

export function save(st) {
  const { _h, _ff, events, ...rest } = st;
  const enemies = rest.enemies.map(({ _t, ...e }) => e);
  return JSON.stringify({ ...rest, enemies, _ff, events: [] });
}
export function load(json) {
  const st = JSON.parse(json);
  st.events = [];
  // re-link enemy targets
  st.enemies.forEach((e) => { e._t = null; e.rt = 0; });
  return st;
}

export function scoreOf(st) {
  const m = st.muts.reduce((a, k) => a + MUTATORS[k].score, 0);
  return Math.round((st.stats.nightsWon * 100 + st.stats.kills * 2) * (1 + m) * (0.5 + 0.5 * st.stats.keepMin));
}
export { PERKS, MUTATORS };
