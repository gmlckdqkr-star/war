// Bot players for balance runs. They use the same commands as the UI.
import { BUILD, ENEMY, KEEP } from './data.js';
import { command, mapOf, plotOpen, costOf, step, DT } from './sim.js';

const dist = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);

function laneEntry(st, i) {
  const pts = mapOf(st).lanes[i].pts;
  const [x, y] = pts[Math.max(0, pts.length - 2)];
  return { x, y };
}

function threatTypes(st) {
  const t = {};
  (st.preview || []).forEach((p) => p.list.forEach((x) => { t[x] = (t[x] || 0) + 1; }));
  const pool = mapOf(st).pool(st.night + 1);
  Object.keys(pool).forEach((x) => { t[x] = (t[x] || 0) + 0.5; });
  return t;
}

// Plot nearest to a point, open and empty.
function freePlotNear(st, pt) {
  let best = null, bd = Infinity;
  for (const p of st.plots) {
    if (p.b || !plotOpen(st, p)) continue;
    const d = dist(p, pt);
    if (d < bd) { bd = d; best = p; }
  }
  return best;
}
function freePlotFar(st, pts) {
  let best = null, bd = -1;
  for (const p of st.plots) {
    if (p.b || !plotOpen(st, p)) continue;
    const d = Math.min(...pts.map((q) => dist(p, q)));
    if (d > bd) { bd = d; best = p; }
  }
  return best;
}

function count(st, kind) { return st.plots.filter((p) => p.b && p.b.kind === kind).length; }

export function botDay(st, policy) {
  if (policy === 'none' || policy === 'solo') { command(st, { type: 'night' }); return; }
  const map = mapOf(st);
  const lanes = (st.preview || []).map((p) => p.lane);
  const entries = lanes.map((i) => laneEntry(st, i));
  const threats = threatTypes(st);
  let guard = 0;
  const tryBuild = (kind, pt) => {
    const p = pt === 'far' ? freePlotFar(st, entries) : freePlotNear(st, pt);
    if (!p) return false;
    return command(st, { type: 'build', plot: p.id, kind }).ok;
  };
  if (policy === 'turtle') {
    // a turtling player: a few farms, then barracks; the army holds at the keep, the lord stays home
    while (guard++ < 20) {
      if (count(st, 'farm') < Math.min(4, st.night) && tryBuild('farm', 'far')) continue;
      if (st.keep.lv < 3 && st.night >= 3 + (st.keep.lv - 1) * 3 && command(st, { type: 'keep' }).ok) continue;
      if (!tryBuild('barracks', entries[0] || map.keep)) {
        const up = st.plots.find((p) => p.b && p.b.lv < 3 && p.b.lv < st.keep.lv + 1);
        if (!up || !command(st, { type: 'upgrade', plot: up.id, branch: 'shield' }).ok) break;
      }
    }
    command(st, { type: 'mode', mode: 'guard' });
    command(st, { type: 'night' });
    return;
  }
  if (policy === 'casual') {
    // an average new player: builds what is affordable near the lane, picks branches at random, rarely grows the keep
    const kinds = ['barracks', 'farm', 'range', 'barracks', 'stable', 'farm', 'tower', 'range'];
    while (guard++ < 12) {
      let did = false;
      if (st.keep.lv < 2 && st.night >= 5 && st.gold >= costOf(st, KEEP.cost[st.keep.lv])) did = command(st, { type: 'keep' }).ok;
      const k = kinds[(st.night + guard) % kinds.length];
      if (!did) did = tryBuild(k, k === 'farm' ? 'far' : entries[guard % entries.length]);
      if (!did) {
        const up = st.plots.filter((p) => p.b && p.b.lv < 3).sort(() => 0)[guard % 3];
        if (up) { const br = BUILD[up.b.kind].branch; did = command(st, { type: 'upgrade', plot: up.id, branch: br ? Object.keys(br)[guard % 2] : undefined }).ok; }
      }
      if (!did) break;
    }
    command(st, { type: 'night' });
    return;
  }
  // 'good' / 'goodguard'
  while (guard++ < 30) {
    const nb = count(st, 'barracks'), nr = count(st, 'range'), ns = count(st, 'stable'), nf = count(st, 'farm'), nt = count(st, 'tower');
    const lastNights = st.night >= map.nights - 1;
    // lanes without a production building near them
    const uncovered = entries.filter((e) => !st.plots.some((p) => p.b && BUILD[p.b.kind].unit && dist(p, e) < 16));
    let did = false;
    const air = (threats.harpy || 0) + (threats.dragon || 0) * 8;
    const big = (threats.troll || 0) + (threats.chief || 0) * 4;
    if (nb === 0) did = tryBuild('barracks', entries[0]);
    else if (nf < Math.min(5, 1 + Math.floor(st.night * 0.7)) && !lastNights && st.gold >= costOf(st, BUILD.farm.cost[0])) did = tryBuild('farm', 'far');
    else if (st.keep.lv < 3 && st.night >= 3 + (st.keep.lv - 1) * 3 && st.gold >= costOf(st, KEEP.cost[st.keep.lv])) did = command(st, { type: 'keep' }).ok;
    else if (air > 2 && nr < Math.max(1, nb)) did = tryBuild('range', entries[0]);
    else if (uncovered.length) did = tryBuild(air > 2 && nr <= nb ? 'range' : 'barracks', uncovered[0]);
    else if (big > 0 && nt < 2) did = tryBuild('tower', entries[0]);
    if (!did) {
      // upgrade the most useful thing
      const ups = st.plots.filter((p) => p.b && p.b.lv < BUILD[p.b.kind].cost.length && p.b.lv < st.keep.lv + 1)
        .sort((a, b) => a.b.lv - b.b.lv || (a.b.kind === 'farm') - (b.b.kind === 'farm'));
      for (const p of ups) {
        let branch;
        if (p.b.kind === 'barracks') branch = big > 0 ? 'pike' : 'shield';
        if (p.b.kind === 'range') branch = (threats.skel || 0) + (threats.wraith || 0) > 0 || st.night >= 4 ? 'fire' : 'long';
        if (p.b.kind === 'stable') branch = 'lancer';
        if (p.b.kind === 'tower') branch = big > 0 ? 'ballista' : 'flame';
        if (command(st, { type: 'upgrade', plot: p.id, branch }).ok) { did = true; break; }
      }
    }
    if (!did && nb >= 2 && ns < nb - 1) did = tryBuild('stable', entries[0]);
    if (!did && nr <= nb) did = tryBuild('range', entries[entries.length - 1]);
    if (!did && st.gold > 30) did = tryBuild(nr < nb ? 'range' : 'barracks', entries[st.night % entries.length]);
    if (!did) break;
  }
  // a sensible player keeps a small army on its posts while lanes are split; leads once it is big
  const lead = policy !== 'goodguard';
  command(st, { type: 'mode', mode: lead ? 'follow' : 'guard' });
  command(st, { type: 'night' });
}

// Night: lead the army to the foe nearest the keep.
export function botNight(st, policy) {
  st.input.x = 0; st.input.y = 0;
  if (policy === 'casual') {
    // walks to the nearest foe near the keep, never charges, leaves the army on guard
    const L = st.lord; if (L.dead) return;
    const k = mapOf(st).keep;
    const e = st.enemies.filter((q) => !q.dead).sort((a, b) => Math.hypot(a.x - k.x, a.y - k.y) - Math.hypot(b.x - k.x, b.y - k.y))[0];
    if (e && Math.hypot(e.x - k.x, e.y - k.y) < 20) { const dx = e.x - L.x, dy = e.y - L.y, d = Math.hypot(dx, dy); if (d > 2) { st.input.x = dx / d; st.input.y = dy / d; } }
    return;
  }
  if (policy !== 'good' && policy !== 'goodguard' && policy !== 'solo') return;
  const L = st.lord; if (L.dead) return;
  const k = mapOf(st).keep;
  let best = null, bd = Infinity;
  for (const e of st.enemies) {
    if (e.dead) continue;
    const d = Math.hypot(e.x - k.x, e.y - k.y) + (ENEMY[e.t].fly ? -4 : 0);
    if (d < bd) { bd = d; best = e; }
  }
  if (!best) return;
  const dx = best.x - L.x, dy = best.y - L.y, d = Math.hypot(dx, dy);
  if (d > 3) { st.input.x = dx / d; st.input.y = dy / d; }
  if (st.order.mode === 'guard' && bd > 14) { const F = st.order.flag, fx = F.x - L.x, fy = F.y - L.y, fd = Math.hypot(fx, fy); st.input.x = fd > 2 ? fx / fd : 0; st.input.y = fd > 2 ? fy / fd : 0; }
  // a player steers round a snag: if the lord has not moved for a second, slide sideways for a moment
  const bs = st._bot || (st._bot = { x: L.x, y: L.y, t: st.t, side: 0 });
  if (st.t - bs.t > 1) {
    if (d > 3 && Math.hypot(L.x - bs.x, L.y - bs.y) < 1 && !st.enemies.some((e) => !e.dead && Math.hypot(e.x - L.x, e.y - L.y) < 7)) {
      // wedged against water or rocks: back off to one side for a moment (alternate sides), as a player would
      bs.side = st.t + 1.5; bs.flip = -(bs.flip || 1);
    }
    bs.x = L.x; bs.y = L.y; bs.t = st.t;
  }
  if (bs.side > st.t) { const ix = st.input.x, iy = st.input.y, f = bs.flip; st.input.x = -ix * 0.5 - f * iy * 0.87; st.input.y = -iy * 0.5 + f * ix * 0.87; }
  if (d < 9 && st.order.chargeCd <= 0 && policy !== 'goodguard') command(st, { type: 'charge' });
  if (L.hp < L.maxHp * 0.3) { st.input.x = (k.x - L.x) / 10; st.input.y = (k.y - L.y) / 10; }
}

export function playRun(st, policy, maxT = 3600) {
  let lastNight = 0;
  while (st.phase !== 'won' && st.phase !== 'lost' && st.t < maxT) {
    if (st.phase === 'day') { botDay(st, policy); lastNight = st.night; }
    if (st.phase === 'night') botNight(st, policy);
    step(st, DT);
    st.events.length = 0;
    // formation spread sample: 90th percentile follower distance from the lord
    // only while marching (no foe within 20 m of the lord), so fighting spread does not count
    if (st.phase === 'night' && st.order.mode === 'follow' && !st.lord.dead && st.units.length >= 30 && ((st.t * 60) | 0) % 120 === 0
      && !st.enemies.some((e) => !e.dead && Math.hypot(e.x - st.lord.x, e.y - st.lord.y) < 20)) {
      const ds = st.units.map((u) => Math.hypot(u.x - st.lord.x, u.y - st.lord.y)).sort((a, b) => a - b);
      (st.stats.spread ||= []).push(ds[Math.floor(ds.length * 0.9)]);
    }
  }
  return { won: st.phase === 'won', night: lastNight, st };
}
