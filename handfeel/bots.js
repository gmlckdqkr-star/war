// Reference players with human limits: one finger, 0.35 s to notice a new ladder, travel time between targets,
// aim error on rocks. 'good' waits until climbers are high, 'hasty' pushes at once, 'late' waits too long.
import { WT, WF, RULES, rng } from './sim.js';

export class HandBot {
  constructor(b, style = 'good', seed = 1) {
    this.b = b; this.style = style; this.r = rng(seed * 31 + 7); this.busy = 0;
    this.fx = 640; this.fy = WT + 40; this.seen = new Map(); this.last = null;
  }
  gauss() { const u = 1 - this.r(), v = this.r(); return Math.sqrt(-2 * Math.log(u)) * Math.cos(2 * Math.PI * v); }

  // returns the action it took (for the renderer's finger), or null
  tick(dt) {
    const b = this.b; if (b.over) return null;
    this.busy -= dt; if (this.busy > 0) return null;
    if (this.pend) {   // the finger is still travelling to the target
      if (b.t < this.pend.at) return null;
      const o = this.pend; this.pend = null; let ok = false;
      if (o.a === 'push') ok = b.push(o.L); else if (o.a === 'oil') ok = b.pourOil(o.x); else ok = b.throwRock(o.x, o.y);
      this.busy = 0.2 + (o.a === 'oil' ? 0.35 : 0);   // oil is a long press
      this.last = { a: o.a, x: o.tx, y: o.ty, t: b.t, ok }; return this.last;
    }
    const S = this.style, opts = [];
    for (const L of b.ladders) {
      if (L.st !== 'up') { this.seen.delete(L); continue; }
      if (!this.seen.has(L)) this.seen.set(L, b.t);
      if (b.t - this.seen.get(L) < 0.35) continue;
      const cl = b.climbers(L); if (cl.length === 0) continue;
      const top = cl.reduce((a, m) => Math.max(a, m.h), 0), n = cl.length;
      const canPush = b.pushCd[L.sec] <= 0 && b.def[L.sec] >= 1;
      if (S === 'hasty') { if (canPush && n < RULES.heavy) opts.push({ p: 1 + top, a: 'push', L }); if (b.oil > 0 && (n >= 1)) opts.push({ p: 0.8, a: 'oil', x: L.x }); continue; }
      if (S === 'late') { if (canPush && n < RULES.heavy && top >= 0.97) opts.push({ p: 2, a: 'push', L }); if (b.oil > 0 && n >= RULES.heavy) opts.push({ p: 1.5, a: 'oil', x: L.x }); continue; }
      // good: oil a ladder that is too heavy (or about to be), push a loaded one when the climbers are high
      if (b.oil > 0 && (n >= RULES.heavy || (n >= RULES.heavy - 1 && top > 0.55 && !canPush))) opts.push({ p: 2 + top, a: 'oil', x: L.x });
      else if (canPush && n < RULES.heavy && ((top >= 0.7 && n >= 2) || top >= 0.86 || (n >= RULES.heavy - 1 && top > 0.45))) opts.push({ p: 1 + top + n * 0.1, a: 'push', L });
    }
    for (const R of b.rams) {
      if (R.hp <= 0 || b.rocksLeft < 1) continue;
      const crew = b.e.filter(m => m.st === 'crew' && m.ram === R).length; if (!crew) continue;
      const moving = R.y > WF + 22, sp = 9 + crew * 2.2;
      const lead = S === 'hasty' ? 0 : (moving ? sp * RULES.rockFlight : 0);
      if (R.y < WF + 260) opts.push({ p: R.y <= WF + 30 ? 1.6 : 0.7, a: 'rock', x: R.x + this.gauss() * 16, y: Math.max(WF + 8, R.y - lead) + this.gauss() * 14 });
      if (S === 'good' && b.oil >= 2 && R.y <= WF + 30 && b.gate < 200) opts.push({ p: 1.9, a: 'oil', x: R.x });
    }
    if (b.rocksLeft >= (S === 'hasty' ? 1 : 4)) {   // a cluster at the wall foot
      for (const m of b.e) {
        if (m.st !== 'foot') continue;
        const near = b.e.filter(o => o.st === 'foot' && Math.abs(o.x - m.x) < 40).length;
        if (near >= (S === 'hasty' ? 2 : 4)) { opts.push({ p: 0.4, a: 'rock', x: m.x + this.gauss() * 16, y: m.y + this.gauss() * 10 }); break; }
      }
    }
    if (!opts.length) return null;
    opts.sort((a, c) => c.p - a.p); const o = opts[0];
    const tx = o.L ? o.L.x : o.x, ty = o.a === 'rock' ? o.y : WT;
    const travel = Math.hypot(tx - this.fx, ty - this.fy) / 1600;
    this.fx = tx; this.fy = ty; o.tx = tx; o.ty = ty; o.at = b.t + 0.15 + travel; this.pend = o;
    this.aim = { a: o.a, x: tx, y: ty, t: b.t };
    return null;
  }
}
