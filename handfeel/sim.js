// 손맛 그레이박스: 성벽 정면 시점의 한 전투. DOM 없는 결정적 시뮬레이션 (브라우저와 node 공용).
// 플레이어 손 동작 3개: 사다리 밀기(스와이프), 끓는 기름(성벽 위 길게 누르기), 바위 던지기(땅 탭).
// 좌표: 논리 화면 1280x720 가로. 성벽 윗면 y=WT, 성벽 밑 y=WF, 적은 화면 아래(카메라 쪽)에서 성벽으로 걸어온다.

export const W = 1280, H = 720, WT = 200, WF = 470;
export const SEC_X = [170, 405, 640, 875, 1110];
export const GATE = 2;
export const LAD_LEN = WF - WT;

export function rng(seed) {
  let a = seed >>> 0 || 1;
  return () => { a = (a + 0x6D2B79F5) >>> 0; let t = a; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

export const RULES = {
  climbSpeed: 0.13,        // ladder length per second (~7.7 s to the top)
  climbGap: 0.17,          // min spacing between climbers on one ladder
  heavy: 5,                // a ladder with this many climbers is too heavy to push
  pushCd: 2.2,             // per section, after a push
  ladderDown: 1.5,         // seconds before a pushed ladder can be raised again (the crew is right there)
  oilMax: 2, oilRefill: 16, oilFootR: 45, oilFootKill: 0.6,
  rockMax: 4, rockRefill: 5, rockFlight: 0.7, rockR: 32, rockKill: 0.65,
  routAt: 0.65,            // the attackers break and flee once they have lost this share of their men
  timeLimit: 300,          // after 5 minutes the enemy's second army arrives: the castle is lost
  gateHp: 320, ramHit: 18, ramEvery: 2.5, ramHp: 150,
  defKill: 0.08, fighterKill: 0.11,   // per second per man
  pushRisk: 0.3,           // leaning out to push under arrow fire: chance to lose the man who pushes
  breachAt: 4,             // fighters on one section at once (or any fighter with no defenders for 2.5 s)
  loseBreaches: 2,
  archerEvery: 4.0,
  strength: 1.7,
};

// One battle: ~10 ladder assaults and 2 rams over ~2.5 minutes. Sections and timings come from the seed.
export function makeWaves(seed, strength = 1) {
  const r = rng(seed * 7919 + 13);
  const flanks = [0, 1, 3, 4];
  const waves = [];
  // each battle has two main assault flanks (scouting shows them): 76% of ladders go there
  const main = [...flanks].sort(() => r() - 0.5).slice(0, 2);
  const pick = () => { const u = r(); return u < 0.38 ? main[0] : u < 0.76 ? main[1] : flanks[Math.floor(r() * 4)]; };
  let t = 4;
  for (let k = 0; k < 11; k++) {
    const sec = pick();
    const men = Math.round((6 + Math.floor(r() * 5)) * strength);
    waves.push({ t, kind: 'ladder', sec, men, x: SEC_X[sec] + (r() - 0.5) * 120 });
    // assaults come in pairs more often as the battle goes on: two crises at once
    if (k >= 3 && r() < 0.55) { let s2 = pick(); if (s2 === sec) s2 = flanks[(flanks.indexOf(sec) + 2) % 4]; waves.push({ t: t + 1 + r() * 3, kind: 'ladder', sec: s2, men: Math.round((5 + Math.floor(r() * 4)) * strength), x: SEC_X[s2] + (r() - 0.5) * 120 }); }
    t += 9 + r() * 6;
  }
  waves.push({ t: 18 + r() * 6, kind: 'ram', sec: GATE, men: 6, x: SEC_X[GATE] });
  waves.push({ t: 85 + r() * 10, kind: 'ram', sec: GATE, men: 7, x: SEC_X[GATE] });
  waves.sort((a, b) => a.t - b.t);
  return waves;
}

export class Battle {
  constructor(seed, deploy, opts = {}) {
    this.seed = seed; this.r = rng(seed); this.t = 0; this.over = false; this.win = false;
    this.waves = makeWaves(seed, opts.strength ?? RULES.strength); this.wi = 0;
    this.def = deploy.def.slice(); this.arch = deploy.arch.slice();
    this.e = []; this.ladders = []; this.rams = []; this.rocks = [];
    this.gate = RULES.gateHp; this.breached = [false, false, false, false, false]; this.alone = [0, 0, 0, 0, 0];
    this.pushCd = [0, 0, 0, 0, 0]; this.archT = [0, 0, 0, 0, 0];
    this.oil = RULES.oilMax; this.oilT = 0; this.rocksLeft = RULES.rockMax; this.rockT = 0;
    this.fx = [];   // events for the renderer: {k, x, y, n, t}
    this.st = { kills: { archer: 0, wall: 0, push: 0, oil: 0, rock: 0 }, pushes: 0, combos: [], oils: 0, rocksThrown: 0, rockHits: 0, actions: 0, crisisT: [0, 0, 0], defLost: 0, wasted: 0 };
  }

  // ---- queries ----
  climbers(L) { return this.e.filter(m => m.st === 'climb' && m.lad === L); }
  fighters(s) { return this.e.filter(m => m.st === 'top' && m.sec === s).length; }
  ladderAt(x, y, rad = 90) { let best = null, bd = rad; for (const L of this.ladders) { if (L.st !== 'up') continue; const d = Math.hypot(L.x - x, WT - y); if (d < bd) { bd = d; best = L; } } return best; }
  secAt(x) { let b = 0; for (let s = 1; s < 5; s++) if (Math.abs(SEC_X[s] - x) < Math.abs(SEC_X[b] - x)) b = s; return b; }
  crises() {   // things that need a hand right now
    const c = [];
    for (const L of this.ladders) if (L.st === 'up') { const cl = this.climbers(L); if (cl.length) c.push({ k: 'ladder', L, top: cl.reduce((a, m) => Math.max(a, m.h), 0), n: cl.length }); }
    for (const R of this.rams) if (R.hp > 0 && R.y <= WF + 120 && this.gate > 0) c.push({ k: 'ram', R });
    return c;
  }

  // ---- player actions (all return true if they did something) ----
  push(L) {
    if (!L || L.st !== 'up' || this.over) return false;
    const s = L.sec;
    if (this.pushCd[s] > 0 || this.def[s] < 1) { this.fx.push({ k: 'nope', x: L.x, y: WT, t: this.t, why: this.def[s] < 1 ? '수비병 없음' : '숨 고르는 중' }); return false; }
    const cl = this.climbers(L);
    if (cl.length >= RULES.heavy) { this.fx.push({ k: 'nope', x: L.x, y: WT, t: this.t, why: '너무 무겁다! 기름을!' }); this.st.actions++; return false; }
    this.st.actions++; this.st.pushes++; this.pushCd[s] = RULES.pushCd;
    if (this.r() < RULES.pushRisk) { this.def[s]--; this.st.defLost++; this.st.pushLost = (this.st.pushLost || 0) + 1; this.fx.push({ k: 'hit', x: L.x, y: WT, t: this.t }); }
    L.st = 'falling'; L.tt = 0; L.downT = RULES.ladderDown; L.dir = L.x < 640 ? -1 : 1;
    let killed = 0;
    for (const m of cl) {
      const die = m.h > 0.3 && this.r() < 0.45 + m.h * 0.6;
      m.st = 'fall'; m.vx = L.dir * (40 + this.r() * 80) * (0.5 + m.h); m.vy = -60 - this.r() * 60; m.rot = 0; m.vr = (this.r() - 0.5) * 12; m.die = die;
      m.fy = WF + 10 + this.r() * 40; m.y = WF - m.h * LAD_LEN; m.x = L.x;
      if (die) killed++;
    }
    this.st.kills.push += killed; this.st.combos.push(killed);
    this.fx.push({ k: 'push', x: L.x, y: WT, n: killed, t: this.t });
    return true;
  }

  pourOil(x) {
    if (this.over) return false;
    const s = this.secAt(x);
    if (this.oil < 1) { this.fx.push({ k: 'nope', x, y: WT, t: this.t, why: '기름 없음' }); return false; }
    this.oil--; this.st.oils++; this.st.actions++;
    let killed = 0;
    for (const L of this.ladders) if (L.st === 'up' && Math.abs(L.x - x) < 80) {
      for (const m of this.climbers(L)) { m.st = 'fall'; m.die = true; m.vx = (this.r() - 0.5) * 50; m.vy = -20; m.rot = 0; m.vr = (this.r() - 0.5) * 8; m.fy = WF + 10 + this.r() * 30; m.y = WF - m.h * LAD_LEN; m.x = L.x; killed++; }
      L.st = 'burnt'; L.tt = 0; L.downT = 8;   // a new ladder comes up from the rear after 8 s
    }
    for (const m of this.e) if ((m.st === 'foot' || m.st === 'walk' || m.st === 'crew') && m.y < WF + 50 && Math.abs(m.x - x) < RULES.oilFootR && this.r() < RULES.oilFootKill) { this.kill(m); killed++; }
    for (const R of this.rams) if (R.hp > 0 && Math.abs(R.x - x) < 90 && R.y < WF + 60) { R.hp -= 70; }
    this.st.kills.oil += killed;
    this.fx.push({ k: 'oil', x: SEC_X[s] + (x - SEC_X[s]), y: WT, n: killed, t: this.t });
    return true;
  }

  throwRock(x, y) {
    if (this.over || this.rocksLeft < 1 || y < WF - 10) return false;
    this.rocksLeft--; this.st.rocksThrown++; this.st.actions++;
    this.rocks.push({ x0: x, y0: WT, x, y, t: 0 });
    return true;
  }

  kill(m) { m.st = 'dead'; m.deadT = this.t; }
  totalMen() { if (this._tm == null) this._tm = this.waves.reduce((a, w) => a + w.men, 0); return this._tm; }
  routProgress() { return this.e.filter(m => m.st === 'dead').length / (RULES.routAt * this.totalMen()); }

  // ---- simulation ----
  step(dt) {
    if (this.over) return;
    const R = RULES; this.t += dt;
    for (let s = 0; s < 5; s++) this.pushCd[s] = Math.max(0, this.pushCd[s] - dt);
    if (this.oil < R.oilMax && (this.oilT += dt) >= R.oilRefill) { this.oil++; this.oilT = 0; }
    if (this.rocksLeft < R.rockMax && (this.rockT += dt) >= R.rockRefill) { this.rocksLeft++; this.rockT = 0; }

    // spawns
    while (this.wi < this.waves.length && this.waves[this.wi].t <= this.t) {
      const w = this.waves[this.wi++];
      if (w.kind === 'ladder') {
        const L = { sec: w.sec, x: w.x, st: 'carried', y: H + 40, tt: 0, downT: 0 };
        this.ladders.push(L);
        for (let i = 0; i < w.men; i++) this.e.push({ st: 'walk', x: w.x + (this.r() - 0.5) * 90, y: H + 30 + i * 18 + this.r() * 20, sec: w.sec, lad: L, h: 0, sp: 34 + this.r() * 10 });
      } else {
        const Rm = { x: w.x, y: H + 60, hp: R.ramHp, hitT: 0 };
        this.rams.push(Rm);
        for (let i = 0; i < w.men; i++) this.e.push({ st: 'crew', x: w.x + (i % 2 ? 24 : -24), y: Rm.y + (i >> 1) * 16, ram: Rm, sec: GATE, sp: 0 });
      }
    }

    // ladders: carried with the group, raised at the foot, re-raised after a push
    for (const L of this.ladders) {
      if (L.st === 'carried') {
        const crew = this.e.filter(m => m.lad === L && (m.st === 'walk' || m.st === 'foot'));
        if (crew.length === 0) { L.st = 'lost'; continue; }
        L.y = Math.min(...crew.map(m => m.y));
        if (crew.some(m => m.st === 'foot')) { L.st = 'raising'; L.tt = 0; }
      } else if (L.st === 'raising') { if ((L.tt += dt) > 1.2) { L.st = 'up'; L.tt = 0; } }
      else if (L.st === 'burnt') { if ((L.downT -= dt) <= 0 && this.e.filter(m => m.lad === L && m.st === 'foot').length >= 2) { L.st = 'raising'; L.tt = 0; L.fresh = true; } }
      else if (L.st === 'falling') { if ((L.tt += dt) > 0.7) { L.st = 'down'; L.tt = 0; } }
      else if (L.st === 'down') {
        L.downT -= dt;
        const foot = this.e.filter(m => m.lad === L && m.st === 'foot');
        if (L.downT <= 0) { if (foot.length >= 2) { L.st = 'raising'; L.tt = 0; } else if (!this.e.some(m => m.lad === L && (m.st === 'walk' || m.st === 'foot' || m.st === 'fall'))) L.st = 'lost'; }
      }
    }

    // men
    for (const m of this.e) {
      if (m.st === 'walk') {
        m.y -= m.sp * dt;
        if (m.lad) m.x += (m.lad.x + (m.x > m.lad.x ? 14 : -14) - m.x) * Math.min(1, dt * 0.8);
        if (m.y <= WF + 6) { m.y = WF + 6 + this.r() * 4; m.st = 'foot'; }
      } else if (m.st === 'foot') {
        const L = m.lad;
        if (L && L.st === 'up') {
          const cl = this.climbers(L); const low = cl.reduce((a, c) => Math.min(a, c.h), 1);
          if (cl.length === 0 || low > R.climbGap) { m.st = 'climb'; m.h = 0; m.x = L.x; }
        }
      } else if (m.st === 'climb') {
        const ahead = this.climbers(m.lad).filter(c => c !== m && c.h > m.h).reduce((a, c) => Math.min(a, c.h), 9);
        m.h = Math.max(m.h, Math.min(m.h + R.climbSpeed * dt, ahead < 9 ? ahead - R.climbGap : 9));
        m.y = WF - m.h * LAD_LEN; m.x = m.lad.x;
        if (m.h >= 1) { m.st = 'top'; m.x = m.lad.x + (this.r() - 0.5) * 50; m.y = WT - 8; m.sec = m.lad.sec; }
      } else if (m.st === 'fall') {
        m.vy += 900 * dt; m.x += m.vx * dt; m.y += m.vy * dt; m.rot += m.vr * dt;
        if (m.y >= m.fy && m.vy > 0) { if (m.die) this.kill(m); else { m.st = 'foot'; m.y = m.fy; m.stun = 2; } m.y = m.fy; }
      } else if (m.st === 'crew') {
        const Rm = m.ram; if (Rm.hp <= 0) { m.st = 'foot'; m.lad = null; continue; }
      }
    }

    // rams: crew carries it; slower with fewer crew; at the gate it hits
    for (const Rm of this.rams) {
      if (Rm.hp <= 0) continue;
      const crew = this.e.filter(m => m.st === 'crew' && m.ram === Rm);
      if (crew.length === 0) { Rm.hp = 0; this.fx.push({ k: 'ramstop', x: Rm.x, y: Rm.y, t: this.t }); continue; }
      const sp = 9 + crew.length * 2.2;
      if (Rm.y > WF + 22) { Rm.y -= sp * dt; } else if ((Rm.hitT += dt) >= RULES.ramEvery * (6 / Math.max(3, crew.length))) { Rm.hitT = 0; this.gate -= RULES.ramHit; this.fx.push({ k: 'ram', x: Rm.x, y: WF, t: this.t }); }
      crew.forEach((m, i) => { m.x = Rm.x + (i % 2 ? 26 : -26); m.y = Rm.y + 8 + (i >> 1) * 15; });
    }

    // rocks in flight
    for (const k of this.rocks) {
      k.t += dt;
      if (k.t >= R.rockFlight && !k.done) {
        k.done = true; let hit = 0;
        for (const m of this.e) if ((m.st === 'walk' || m.st === 'foot' || m.st === 'crew') && Math.hypot(m.x - k.x, (m.y - k.y) * 1.4) < R.rockR && this.r() < R.rockKill) { this.kill(m); hit++; }
        for (const Rm of this.rams) if (Rm.hp > 0 && Math.hypot(Rm.x - k.x, Rm.y - k.y) < 50) { Rm.hp -= 45; hit++; }
        this.st.kills.rock += hit; if (hit) this.st.rockHits++; else this.st.wasted++;
        this.fx.push({ k: 'rock', x: k.x, y: k.y, n: hit, t: this.t });
      }
    }
    this.rocks = this.rocks.filter(k => k.t < R.rockFlight + 0.05);

    // archers (the deployment layer): shoot men on the field near their section
    for (let s = 0; s < 5; s++) {
      if (this.arch[s] <= 0) continue;
      if ((this.archT[s] += dt) < R.archerEvery / this.arch[s]) continue;
      this.archT[s] = 0;
      let tg = null, bd = 1e9;
      for (const m of this.e) { if (!(m.st === 'walk' || m.st === 'crew' || (m.st === 'climb' && m.h < 0.5))) continue; if (m.y < WF + 40) continue; /* dead ground at the wall foot: only oil and rocks reach it */ const dx = Math.abs(m.x - SEC_X[s]); if (dx > 300) continue; const d = dx + (m.y - WF); if (d < bd) { bd = d; tg = m; } }
      if (tg && this.r() < (tg.st === 'walk' ? 0.33 : 0.45)) { if (tg.st === 'climb') { tg.st = 'fall'; tg.die = true; tg.vx = 0; tg.vy = 0; tg.rot = 0; tg.vr = 3; tg.fy = WF + 15; } else this.kill(tg); this.st.kills.archer++; }
    }

    // fights on the wall walk; breaches
    for (let s = 0; s < 5; s++) {
      const f = this.e.filter(m => m.st === 'top' && m.sec === s);
      if (f.length === 0) { this.alone[s] = 0; continue; }
      for (const m of f) if (this.def[s] > 0 && this.r() < R.defKill * this.def[s] / f.length * dt * 1.0) { this.kill(m); this.st.kills.wall++; }
      for (let i = 0; i < f.length; i++) if (this.def[s] > 0 && this.r() < R.fighterKill * dt) { this.def[s]--; this.st.defLost++; }
      const alive = f.filter(m => m.st === 'top').length;
      if (this.def[s] <= 0 && alive > 0) this.alone[s] += dt; else this.alone[s] = 0;
      if (!this.breached[s] && (alive >= R.breachAt || this.alone[s] > 2.5)) { this.breached[s] = true; this.fx.push({ k: 'breach', x: SEC_X[s], y: WT, t: this.t }); }
    }

    // tension bookkeeping: how often 0 / 1 / 2+ crises are open at once
    const c = this.crises().length; this.st.crisisT[Math.min(2, c)] += dt;

    // end
    const breaches = this.breached.filter(Boolean).length;
    if (this.gate <= 0 || breaches >= R.loseBreaches) { this.over = true; this.win = false; this.fx.push({ k: 'lose', t: this.t }); return; }
    const dead = this.e.filter(m => m.st === "dead").length, total = this.totalMen();
    if (this.wi >= this.waves.length && dead >= R.routAt * total) {
      this.over = true; this.win = true; this.fx.push({ k: 'win', t: this.t });
      for (const m of this.e) if (m.st !== 'dead') { m.st = 'walk'; m.sp = -60; m.lad = null; }
      return;
    }
    if (this.t > R.timeLimit) { this.over = true; this.win = false; this.fx.push({ k: 'lose', t: this.t, why: 'time' }); return; }
    // men who are back at the foot with no ladder left drift away
    for (const m of this.e) if (m.st === 'foot' && (!m.lad || m.lad.st === 'lost')) { m.st = 'walk'; m.lad = null; m.sp = -25; }
    for (const m of this.e) if (m.st === 'walk' && m.sp < 0 && m.y > H + 40) this.kill(m), m.fled = true;
  }
}

// Deployment from the scouting report (what a player sets before the battle).
export function scoutDeploy(seed, total = { def: 16, arch: 10 }) {
  const waves = makeWaves(seed); const load = [0, 0, 0, 0, 0];
  for (const w of waves) load[w.sec] += w.kind === 'ram' ? 6 : w.men;
  const def = [0, 0, 0, 0, 0], arch = [0, 0, 0, 0, 0]; const sum = load.reduce((a, b) => a + b, 0);
  for (let s = 0; s < 5; s++) def[s] = Math.floor(total.def * load[s] / sum);
  let left = total.def - def.reduce((a, b) => a + b, 0); while (left-- > 0) def[load.indexOf(Math.max(...load))]++;
  for (let s = 0; s < 5; s++) if (load[s] > 0 && def[s] < 2) { const d = def.indexOf(Math.max(...def)); def[d]--; def[s]++; }
  for (let s = 0; s < 5; s++) arch[s] = Math.floor(total.arch * load[s] / sum);
  let la = total.arch - arch.reduce((a, b) => a + b, 0); for (let s = 0; la > 0; s = (s + 1) % 5) if (load[s] > 0) { arch[s]++; la--; }
  return { def, arch };
}

export function evenDeploy() {   // 16 spearmen and 10 archers spread evenly
  const def = [3, 3, 4, 3, 3], arch = [2, 2, 2, 2, 2];
  return { def, arch };
}
