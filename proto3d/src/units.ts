import { T, S, STATS } from './defs';
import type { Castle, Ring } from './castle';
import { heightAt } from './terrain';
import { angDiff, mulberry32 } from './rng';

// Structure-of-arrays crowd simulation. Thousands of soldiers march, climb, fight, fall and die.
export const CAP = 5200;
const GRID = 3, GN = 220, GOFF = (GN * GRID) / 2;

export interface ArrowSink { fire(x: number, y: number, z: number, tx: number, ty: number, tz: number, speed: number, team: number, dmg: number, spread: number): void }
export interface Events { onKill?(i: number, killer: number): void; onFallScream?(i: number): void; onClash?(x: number, z: number): void }

export class Units {
  n = 0;
  x = new Float32Array(CAP); y = new Float32Array(CAP); z = new Float32Array(CAP);
  vx = new Float32Array(CAP); vy = new Float32Array(CAP); vz = new Float32Array(CAP);
  hd = new Float32Array(CAP); type = new Uint8Array(CAP); team = new Uint8Array(CAP);
  hp = new Float32Array(CAP); maxhp = new Float32Array(CAP); st = new Uint8Array(CAP);
  tgt = new Int32Array(CAP); cd = new Float32Array(CAP); ring = new Int8Array(CAP); ang = new Float32Array(CAP);
  gx = new Float32Array(CAP); gz = new Float32Array(CAP); gy = new Float32Array(CAP);
  phase = new Float32Array(CAP); atk = new Float32Array(CAP); pitch = new Float32Array(CAP); spin = new Float32Array(CAP);
  deadT = new Float32Array(CAP); sick = new Uint8Array(CAP); morale = new Float32Array(CAP); lad = new Int16Array(CAP);
  timer = new Float32Array(CAP); speedNow = new Float32Array(CAP); wp = new Int16Array(CAP); group = new Int16Array(CAP);
  dmgMul = new Float32Array(CAP).fill(1);
  head = new Int32Array(GN * GN); next = new Int32Array(CAP);
  rnd = mulberry32(99);
  time = 0;
  waypoints: { x: number; z: number }[][] = [];
  ladderBusy = new Map<string, number>();
  kills = [0, 0];
  cause = 'melee';
  deathsBy: Record<string, number> = {};
  reachedKeep = 0;
  arrows!: ArrowSink;
  ev: Events = {};
  rams: { x: number; z: number; hp: number; ring: number; alive: boolean; hitT: number; crew: number }[] = [];

  constructor(public castle: Castle) {}

  spawn(type: T, x: number, z: number, st: S, hd = Math.PI): number {
    let i = -1;
    if (this.n < CAP) i = this.n++;
    else {
      // recycle the oldest corpse
      let best = -1, bt = -1;
      for (let k = 0; k < this.n; k++) if ((this.st[k] === S.Dead || this.st[k] === S.Gone) && this.deadT[k] > bt) { bt = this.deadT[k]; best = k; }
      if (best < 0) return -1; i = best;
    }
    const s = STATS[type];
    this.type[i] = type; this.team[i] = s.team; this.x[i] = x; this.z[i] = z; this.y[i] = heightAt(x, z);
    this.vx[i] = this.vy[i] = this.vz[i] = 0; this.hd[i] = hd; this.hp[i] = this.maxhp[i] = s.hp; this.st[i] = st;
    this.tgt[i] = -1; this.cd[i] = this.rnd() * s.cd; this.ring[i] = -1; this.ang[i] = 0; this.phase[i] = this.rnd() * 6.28;
    this.atk[i] = 0; this.pitch[i] = 0; this.spin[i] = 0; this.deadT[i] = 0; this.sick[i] = 0; this.morale[i] = 1; this.lad[i] = -1;
    this.timer[i] = 0; this.speedNow[i] = 0; this.wp[i] = 0; this.group[i] = -1; this.gx[i] = x; this.gz[i] = z; this.gy[i] = 0; this.dmgMul[i] = 1;
    return i;
  }

  alive(i: number) { const s = this.st[i]; return s !== S.Dead && s !== S.Gone; }
  count(team: number) { let c = 0; for (let i = 0; i < this.n; i++) if (this.team[i] === team && this.alive(i) && this.st[i] !== S.Flee) c++; return c; }

  // ---------- spatial hash ----------
  private cell(x: number, z: number) {
    const cx = Math.floor((x + GOFF) / GRID), cz = Math.floor((z + GOFF) / GRID);
    if (cx < 0 || cz < 0 || cx >= GN || cz >= GN) return -1; return cz * GN + cx;
  }
  rebuild() {
    this.head.fill(-1);
    for (let i = 0; i < this.n; i++) {
      if (!this.alive(i)) continue;
      const c = this.cell(this.x[i], this.z[i]); if (c < 0) continue;
      this.next[i] = this.head[c]; this.head[c] = i;
    }
  }
  /** iterate units within radius (xz) */
  near(x: number, z: number, r: number, fn: (j: number, d2: number) => void) {
    const c0x = Math.floor((x - r + GOFF) / GRID), c1x = Math.floor((x + r + GOFF) / GRID);
    const c0z = Math.floor((z - r + GOFF) / GRID), c1z = Math.floor((z + r + GOFF) / GRID);
    const r2 = r * r;
    for (let cz = Math.max(0, c0z); cz <= Math.min(GN - 1, c1z); cz++) for (let cx = Math.max(0, c0x); cx <= Math.min(GN - 1, c1x); cx++) {
      for (let j = this.head[cz * GN + cx]; j >= 0; j = this.next[j]) {
        const dx = this.x[j] - x, dz = this.z[j] - z, d2 = dx * dx + dz * dz;
        if (d2 <= r2) fn(j, d2);
      }
    }
  }
  nearestEnemy(i: number, r: number, filter?: (j: number) => boolean) {
    let best = -1, bd = Infinity; const tm = this.team[i];
    this.near(this.x[i], this.z[i], r, (j, d2) => {
      if (this.team[j] === tm || this.st[j] === S.Ragdoll || this.st[j] === S.Flee) return;
      if (filter && !filter(j)) return;
      const dy = this.y[j] - this.y[i]; const d = d2 + dy * dy * 4;
      if (d < bd) { bd = d; best = j; }
    });
    return best;
  }

  damage(j: number, dmg: number, from: number, kx = 0, kz = 0) {
    if (!this.alive(j) || this.st[j] === S.Ragdoll && this.hp[j] <= 0) return;
    this.hp[j] -= dmg;
    if (this.hp[j] <= 0) this.kill(j, from, kx, kz);
  }

  kill(j: number, from: number, kx = 0, kz = 0) {
    this.hp[j] = 0;
    this.kills[this.team[j]]++;
    const key = this.team[j] + ':' + this.cause; this.deathsBy[key] = (this.deathsBy[key] || 0) + 1;
    this.ev.onKill?.(j, from);
    const groundY = heightAt(this.x[j], this.z[j]);
    const onHigh = this.y[j] > this.groundUnder(j) + 1.0 || this.st[j] === S.Climb || this.st[j] === S.Wall || this.st[j] === S.Slot && this.y[j] > groundY + 1;
    if (onHigh || kx || kz) {
      // fall off the wall / be thrown
      this.st[j] = S.Ragdoll; this.vy[j] = 1.5 + this.rnd() * 2;
      let ox = kx, oz = kz;
      if (!ox && !oz) { const a = Math.atan2(this.z[j], this.x[j]); const out = this.team[j] === 1 ? 1 : -0.6; ox = Math.cos(a) * 2.2 * out; oz = Math.sin(a) * 2.2 * out; }
      this.vx[j] = ox; this.vz[j] = oz; this.spin[j] = (this.rnd() - 0.5) * 9;
      if (onHigh) this.ev.onFallScream?.(j);
    } else {
      this.st[j] = S.Dead; this.deadT[j] = 0; this.pitch[j] = this.pitch[j] || 0;
    }
  }

  groundUnder(i: number) {
    // courtyard and field use the terrain; wall/tower units stand higher, handled by state
    return heightAt(this.x[i], this.z[i]);
  }

  // which ring is the unit outside of (outermost first); -1 = inside everything
  outsideRing(i: number) {
    const a = Math.atan2(this.z[i], this.x[i]), r = Math.hypot(this.x[i], this.z[i]);
    for (let k = 0; k < this.castle.rings.length; k++) {
      const ring = this.castle.rings[k];
      if (r > this.castle.radiusAt(ring, a) - 0.2) return k;
    }
    return -1;
  }

  // ---------- main step ----------
  step(dt: number) {
    this.time += dt; this.cause = 'melee';
    this.rebuild();
    const castle = this.castle;
    for (let i = 0; i < this.n; i++) {
      const s = this.st[i];
      if (s === S.Gone) continue;
      if (s === S.Dead) { this.deadT[i] += dt; if (this.deadT[i] > 70) { this.st[i] = S.Gone; continue; } this.pitch[i] += (this.pitchGoal(i) - this.pitch[i]) * Math.min(1, dt * 8); continue; }
      if (s === S.Ragdoll) { this.ragdoll(i, dt); continue; }
      if (this.sick[i] === 2 && this.hp[i] > this.maxhp[i] * 0.35) this.hp[i] -= dt * 0.25; // fever saps strength but rarely kills by itself
      this.cd[i] -= dt; this.atk[i] = Math.max(0, this.atk[i] - dt);
      const t = this.type[i];
      if (t === T.Knight) { this.knight(i, dt); continue; }
      if (s === S.Flee) { this.flee(i, dt); continue; }
      if (this.team[i] === 1) {
        if (t === T.MHA) this.horseArcher(i, dt);
        else this.enemyFoot(i, dt);
      } else this.defender(i, dt);
    }
    this.separate(dt);
    for (const r of this.rams) this.ram(r, dt);
  }

  private pitchGoal(i: number) { return (i & 1) ? -1.5 : 1.45; }

  private ragdoll(i: number, dt: number) {
    this.vy[i] -= 9.81 * dt;
    this.x[i] += this.vx[i] * dt; this.y[i] += this.vy[i] * dt; this.z[i] += this.vz[i] * dt;
    this.pitch[i] += this.spin[i] * dt;
    const g = this.landY(i);
    if (this.y[i] <= g) {
      this.y[i] = g;
      const impact = -this.vy[i];
      if (impact > 9 && this.hp[i] > 0) { this.hp[i] -= (impact - 9) * 18; if (this.hp[i] <= 0) { const key = this.team[i] + ':fall'; this.deathsBy[key] = (this.deathsBy[key] || 0) + 1; this.kills[this.team[i]]++; this.ev.onKill?.(i, -1); } }
      if (this.hp[i] <= 0) { this.st[i] = S.Dead; this.deadT[i] = 0; this.pitch[i] = Math.abs(this.pitch[i]) % 6.28 > 3.14 ? -1.5 : 1.45; this.vx[i] = this.vz[i] = this.vy[i] = 0; }
      else { this.st[i] = this.team[i] === 1 ? S.Move : S.Move; this.pitch[i] = 0; this.vx[i] = this.vz[i] = 0; this.ring[i] = -1; if (this.team[i] === 0 && this.type[i] !== T.Knight) this.st[i] = S.Idle; }
    }
  }

  private landY(i: number) {
    // land on rubble-free ground, or on a wall top if falling onto one (rare); keep it simple: ground
    return heightAt(this.x[i], this.z[i]);
  }

  private moveTo(i: number, tx: number, tz: number, speed: number, dt: number, arrive = 0.4) {
    const dx = tx - this.x[i], dz = tz - this.z[i]; const d = Math.hypot(dx, dz);
    if (d < arrive) { this.speedNow[i] = 0; return true; }
    const sp = Math.min(speed, d / dt);
    const nx = dx / d, nz = dz / d;
    const ox = this.x[i], oz = this.z[i];
    this.x[i] += nx * sp * dt; this.z[i] += nz * sp * dt;
    this.collide(i, ox, oz);
    this.hd[i] = turn(this.hd[i], Math.atan2(nz, nx), dt * 6);
    this.speedNow[i] = sp; this.phase[i] += sp * dt * (STATS[this.type[i]].mounted ? 1.6 : 3.2);
    this.y[i] = heightAt(this.x[i], this.z[i]);
    return false;
  }

  /** Keep ground units out of walls, towers and the keep unless there is an opening. */
  private collide(i: number, ox: number, oz: number) {
    const c = this.castle;
    let x = this.x[i], z = this.z[i];
    const a = Math.atan2(z, x), r = Math.hypot(x, z);
    for (const ring of c.rings) {
      const rr = c.radiusAt(ring, a), half = ring.def.thick / 2 + 0.45;
      if (Math.abs(r - rr) < half && !c.isPassable(ring, a, 0.0)) {
        const pr = Math.hypot(ox, oz); const sideOut = pr > rr;
        const nr = sideOut ? rr + half : rr - half;
        x = Math.cos(a) * nr; z = Math.sin(a) * nr;
      }
      for (const [vx, vz] of ring.verts) {
        const dx = x - vx, dz = z - vz, d = Math.hypot(dx, dz), m = ring.def.towerR + 0.4;
        if (d < m && d > 1e-4) { x = vx + dx / d * m; z = vz + dz / d * m; }
      }
    }
    // keep footprint
    const kx = c.keepPos.x, kw = c.stage.keep === 'hall' ? 5 : c.stage.keep === 'great' ? 6.8 : 5.8, kd = c.stage.keep === 'hall' ? 3.5 : kw;
    if (Math.abs(x - kx) < kw && Math.abs(z) < kd) {
      const px = kw - Math.abs(x - kx), pz = kd - Math.abs(z);
      if (px < pz) x = kx + Math.sign(x - kx || 1) * kw; else z = Math.sign(z || 1) * kd;
    }
    this.x[i] = x; this.z[i] = z;
  }

  private separate(dt: number) {
    for (let i = 0; i < this.n; i++) {
      const s = this.st[i];
      if (s !== S.Move && s !== S.Wait && s !== S.Idle && s !== S.Flee && s !== S.Crew && s !== S.Ring) continue;
      const rad = STATS[this.type[i]].mounted ? 1.3 : 0.75;
      let px = 0, pz = 0;
      this.near(this.x[i], this.z[i], rad, (j, d2) => {
        if (j === i || d2 < 1e-6) return;
        const sj = this.st[j]; if (sj === S.Climb || sj === S.Wall || sj === S.Slot || sj === S.Ragdoll) return;
        if (Math.abs(this.y[j] - this.y[i]) > 1.5) return;
        const d = Math.sqrt(d2); const push = (rad - d) / rad;
        px += (this.x[i] - this.x[j]) / d * push; pz += (this.z[i] - this.z[j]) / d * push;
      });
      if (px || pz) {
        const ox = this.x[i], oz = this.z[i];
        this.x[i] += px * dt * 2.5; this.z[i] += pz * dt * 2.5; this.collide(i, ox, oz);
      }
    }
  }

  /** melee: returns true if engaged */
  private melee(i: number, dt: number, searchR: number, filter?: (j: number) => boolean) {
    const st = STATS[this.type[i]];
    let tg = this.tgt[i];
    if (tg < 0 || !this.alive(tg) || this.team[tg] === this.team[i] || this.st[tg] === S.Ragdoll || dist2(this, i, tg) > searchR * searchR) {
      tg = this.nearestEnemy(i, searchR, filter); this.tgt[i] = tg;
    }
    if (tg < 0) return false;
    const dx = this.x[tg] - this.x[i], dz = this.z[tg] - this.z[i], d = Math.hypot(dx, dz);
    if (Math.abs(this.y[tg] - this.y[i]) > 2.2) return false;
    if (d > st.range) {
      if (this.st[i] === S.Wall && this.ring[i] >= 0) {
        // on the wall walk: close in along the wall, never through it
        const ring = this.castle.rings[this.ring[i]]; const a = Math.atan2(this.z[i], this.x[i]); const ta = Math.atan2(this.z[tg], this.x[tg]);
        const na = a + Math.sign(angDiff(ta, a)) * Math.min(Math.abs(angDiff(ta, a)), st.speed * dt / ring.def.R);
        const r = this.castle.radiusAt(ring, na) - this.walkInset(ring); this.x[i] = Math.cos(na) * r; this.z[i] = Math.sin(na) * r;
        this.phase[i] += st.speed * dt * 3.2; this.speedNow[i] = st.speed; this.hd[i] = Math.atan2(dz, dx);
        if (Math.abs(angDiff(ta, a)) * ring.def.R < st.range) { this.x[i] = this.x[tg] - dx / d * st.range * 0.9; this.z[i] = this.z[tg] - dz / d * st.range * 0.9; }
        return true;
      }
      this.moveTo(i, this.x[tg], this.z[tg], st.speed * (this.sick[i] ? 0.6 : 1), dt, st.range * 0.9);
      return true;
    }
    this.hd[i] = turn(this.hd[i], Math.atan2(dz, dx), dt * 8); this.speedNow[i] = 0;
    if (this.cd[i] <= 0) {
      this.cd[i] = st.cd * (0.8 + this.rnd() * 0.4); this.atk[i] = 0.45;
      const hitChance = this.team[i] === 1 ? 0.55 : 0.68;
      if (this.rnd() < hitChance) {
        this.damage(tg, st.dmg * this.dmgMul[i] * (0.7 + this.rnd() * 0.6) * (this.st[tg] === S.Slot && this.team[tg] === 0 ? 0.8 : 1), i);
        this.ev.onClash?.(this.x[i], this.z[i]);
      }
    }
    return true;
  }

  // ---------- enemy infantry & lancers ----------
  private enemyFoot(i: number, dt: number) {
    const c = this.castle; const t = this.type[i]; const st = STATS[t];
    const s = this.st[i];
    if (s === S.Crew) return; // driven by the ram
    if (s === S.Climb) { this.climb(i, dt); return; }
    if (s === S.Wall) { this.onWall(i, dt); return; }
    if (this.morale[i] < 0) { this.st[i] = S.Flee; return; }
    if (s === S.Wait) { // formed up outside bow range until the wave is released
      if (this.time >= this.timer[i]) this.st[i] = S.Move;
      else { this.moveTo(i, this.gx[i], this.gz[i], st.speed * 0.6, dt, 0.6); }
      return;
    }
    // melee anything close
    if (this.melee(i, dt, t === T.MLancer ? 9 : 5, (j) => this.st[j] !== S.Slot || Math.abs(this.y[j] - this.y[i]) < 2)) return;
    const k = this.outsideRing(i);
    if (k < 0) {
      // inside: storm the keep
      const kw = c.stage.keep === 'hall' ? 5.2 : c.stage.keep === 'great' ? 7 : 6;
      const kx = c.keepPos.x + kw + 0.6 + (i % 3) * 0.7, kz = (i % 9 - 4) * 0.9;
      if (this.moveTo(i, kx, kz, st.speed, dt, 1.2)) {
        // batter the keep door
        this.hd[i] = Math.PI; this.speedNow[i] = 0;
        if (this.cd[i] <= 0) { this.cd[i] = st.cd; this.atk[i] = 0.45; c.keepHp -= t === T.MLancer ? 3 : 2; this.ev.onClash?.(kx - 0.5, kz); }
      }
      return;
    }
    const ring = c.rings[k];
    const a = Math.atan2(this.z[i], this.x[i]);
    // nearest opening on this ring
    let best = -1, bd = Infinity;
    ring.openings.forEach((o, oi) => { const d = Math.abs(angDiff(a, o.angle)); if (d < bd) { bd = d; best = oi; } });
    if (this.lad[i] >= 0 && this.ring[i] !== k) this.lad[i] = -1;
    if (best >= 0 && (t === T.MLancer || bd < 1.6 || this.lad[i] < 0)) {
      const o = ring.openings[best];
      const rr = c.radiusAt(ring, o.angle);
      const off = (((i * 37) % 11) / 10 - 0.5) * o.half * 0.9;
      const r = Math.hypot(this.x[i], this.z[i]);
      const target = Math.abs(angDiff(a, o.angle)) < o.half * 0.8 && r < rr + 6 ? rr - ring.def.thick - 4 : rr + 4;
      this.moveTo(i, Math.cos(o.angle + off) * target, Math.sin(o.angle + off) * target, st.speed, dt, 0.6);
      return;
    }
    if (t === T.MLancer) { // horsemen wait for a breach just out of crossbow range
      const wr = c.radiusAt(ring, a) + 55; const wa = (i % 13 - 6) * 0.05;
      this.moveTo(i, Math.cos(wa) * wr, Math.sin(wa) * wr, st.speed * 0.5, dt, 2);
      return;
    }
    // ladder
    if (!ring.ladders.length) return;
    if (this.lad[i] < 0) {
      // nearest few ladders by angle, spread by index
      const order = ring.ladders.map((l, li) => [Math.abs(angDiff(a, l.angle)), li]).sort((p, q) => p[0] - q[0]);
      this.lad[i] = order[(i % Math.min(3, order.length))][1]; this.ring[i] = k;
    }
    const L = ring.ladders[this.lad[i]];
    const dl = Math.hypot(L.x - this.x[i], L.z - this.z[i]);
    if (dl > 2.2) { this.moveTo(i, L.x + L.nx * 1.5, L.z + L.nz * 1.5, st.speed, dt, 1.0); return; }
    // at the ladder: plant it, then climb one by one
    L.placed = true;
    const key = k + ':' + this.lad[i];
    const free = this.ladderBusy.get(key) ?? 0;
    if (L.down > 0) { this.speedNow[i] = 0; return; }
    if (L.tilt < 0.05 && L.hp <= 0) L.hp = 4;
    if (this.time >= free) {
      this.ladderBusy.set(key, this.time + 1.5);
      this.st[i] = S.Climb; this.ring[i] = k; this.ang[i] = L.angle; this.timer[i] = 0;
      this.x[i] = L.x; this.z[i] = L.z; this.gy[i] = heightAt(L.x, L.z);
      this.hd[i] = Math.atan2(-L.nz, -L.nx);
    } else this.speedNow[i] = 0;
  }

  private climb(i: number, dt: number) {
    const ring = this.castle.rings[this.ring[i]];
    const Ld = this.lad[i] >= 0 ? ring.ladders[this.lad[i]] : null;
    if (Ld && Ld.down > 0) { this.st[i] = S.Ragdoll; this.vx[i] = Ld.nx * 3; this.vz[i] = Ld.nz * 3; this.vy[i] = 1; this.spin[i] = 3; return; }
    const top = this.castle.walkHeight(ring, this.ang[i]);
    if (top < 1) { this.st[i] = S.Ragdoll; this.vx[i] = this.vz[i] = 0; this.vy[i] = 0; return; } // ladder lost its wall
    this.timer[i] += dt;
    const h = ring.def.mat === 'wood' ? ring.def.walkY + 0.2 : top;
    this.y[i] = this.gy[i] + Math.min(1, this.timer[i] / (h * 0.42)) * (h - this.gy[i]);
    this.phase[i] += dt * 5;
    if (this.timer[i] >= h * 0.42) {
      this.st[i] = S.Wall;
      const r = this.castle.radiusAt(ring, this.ang[i]) - this.walkInset(ring);
      this.x[i] = Math.cos(this.ang[i]) * r; this.z[i] = Math.sin(this.ang[i]) * r; this.y[i] = h;
      this.timer[i] = 0;
    }
  }

  walkInset(ring: Ring) { return ring.def.mat === 'wood' ? 1.05 : ring.def.thick * 0.22; }

  private onWall(i: number, dt: number) {
    const c = this.castle; const ring = c.rings[this.ring[i]]; const st = STATS[this.type[i]];
    const h = c.walkHeight(ring, this.ang[i]);
    if (ring.def.mat === 'stone' && h < this.y[i] - 0.6 || h < 0) { this.st[i] = S.Ragdoll; this.vy[i] = 0; this.vx[i] = this.vz[i] = 0; return; }
    if (this.melee(i, dt, 7, (j) => Math.abs(this.y[j] - this.y[i]) < 1.5)) { this.snapWall(i, ring); return; }
    // walk along the wall towards defenders, or jump down inside after a while
    this.timer[i] += dt;
    let tgA = this.ang[i] + ((i & 1) ? 0.05 : -0.05);
    const near = this.nearestEnemy(i, 25, (j) => this.st[j] === S.Slot && this.ring[j] === this.ring[i]);
    if (near >= 0) tgA = Math.atan2(this.z[near], this.x[near]);
    if (near < 0 && this.timer[i] > 2.5) {
      // drop into the bailey
      const r = c.radiusAt(ring, this.ang[i]) - ring.def.thick - 1.2;
      this.st[i] = S.Ragdoll; this.vx[i] = -Math.cos(this.ang[i]) * 2.5; this.vz[i] = -Math.sin(this.ang[i]) * 2.5; this.vy[i] = 1; this.spin[i] = 0; void r;
      return;
    }
    const step = Math.sign(angDiff(tgA, this.ang[i])) * Math.min(Math.abs(angDiff(tgA, this.ang[i])), st.speed * dt / ring.def.R);
    this.ang[i] += step; this.phase[i] += st.speed * dt * 3.2; this.speedNow[i] = st.speed;
    this.hd[i] = this.ang[i] + (step > 0 ? Math.PI / 2 : -Math.PI / 2);
    this.snapWall(i, ring);
  }

  private snapWall(i: number, ring: Ring) {
    const a = Math.atan2(this.z[i], this.x[i]); this.ang[i] = a;
    const r = this.castle.radiusAt(ring, a) - this.walkInset(ring);
    this.x[i] = Math.cos(a) * r; this.z[i] = Math.sin(a) * r;
    const h = this.castle.walkHeight(ring, a);
    if (h > 0) this.y[i] = ring.def.mat === 'wood' ? ring.def.walkY : h;
  }

  // ---------- horse archers ----------
  private horseArcher(i: number, dt: number) {
    const st = STATS[T.MHA]; const c = this.castle;
    if (this.morale[i] < 0) { this.st[i] = S.Flee; return; }
    if (this.st[i] === S.Wait) { if (this.time >= this.timer[i]) this.st[i] = S.Move; else { this.moveTo(i, this.gx[i], this.gz[i], st.speed * 0.4, dt, 1); return; } }
    const R0 = c.rings[0].def.R + 40 + (i % 9) * 1.6;
    const a = Math.atan2(this.z[i], this.x[i]); const r = Math.hypot(this.x[i], this.z[i]);
    // ride in, then circle (the classic caracole) while shooting at the walls
    const dir = (i % 2) ? 1 : -1;
    let ta = a + dir * 0.12;
    // stay on the eastern half
    if (Math.cos(ta) < -0.2) ta = a - dir * 0.12;
    const tr = r > R0 + 8 ? R0 : R0;
    this.moveTo(i, Math.cos(ta) * tr, Math.sin(ta) * tr, r > R0 + 12 ? st.speed : st.speed * 0.45, dt, 0.5);
    if (this.cd[i] <= 0 && r < R0 + 25) {
      const tg = this.nearestEnemy(i, st.range, (j) => this.y[j] > 1 || this.st[j] === S.Idle || this.st[j] === S.Move);
      if (tg >= 0) {
        this.cd[i] = st.cd * (0.8 + this.rnd() * 0.5); this.atk[i] = 0.5;
        this.arrows.fire(this.x[i], this.y[i] + 2.4, this.z[i], this.x[tg], this.y[tg] + 1.2, this.z[tg], 48, 1, st.dmg, 0.05);
      } else this.cd[i] = 0.5;
    }
  }

  private flee(i: number, dt: number) {
    const st = STATS[this.type[i]];
    const a = Math.atan2(this.z[i], this.x[i]);
    const tx = this.team[i] === 1 ? 260 : this.castle.keepPos.x, tz = this.team[i] === 1 ? Math.sin(a) * 150 : 0;
    if (this.st[i] === S.Flee && this.team[i] === 1 && this.x[i] > 230) { this.st[i] = S.Gone; this.deadT[i] = 999; return; }
    if (this.st[i] === S.Climb || this.st[i] === S.Wall) { this.st[i] = S.Ragdoll; return; }
    this.moveTo(i, tx, tz, st.speed * 1.2, dt, 1);
  }

  // ---------- defenders ----------
  private defender(i: number, dt: number) {
    const t = this.type[i]; const st = STATS[t]; const c = this.castle;
    const s = this.st[i];
    if (s === S.Idle && this.lad[i] === 0) return; // reinforcement walking to its post (Game.reinforceMove)
    if (s === S.Slot) {
      // holding a place on the wall or a tower
      if (this.ring[i] >= 0) {
        const ring = c.rings[this.ring[i]]; const h = c.walkHeight(ring, this.ang[i]);
        if (h < 0 || ring.def.mat === 'stone' && h < this.y[i] - 0.6) { this.st[i] = S.Ragdoll; this.vy[i] = 0; this.vx[i] = this.vz[i] = 0; return; }
      }
      if (st.ranged) {
        // melee climbers that reach us
        const close = this.nearestEnemy(i, 1.6, (j) => Math.abs(this.y[j] - this.y[i]) < 1.5);
        if (close >= 0) { this.tgt[i] = close; this.melee(i, dt, 1.6); this.x[i] = this.gx[i]; this.z[i] = this.gz[i]; return; }
        if (this.cd[i] <= 0) {
          const tg = this.pickShot(i, st.range);
          if (tg >= 0) {
            this.cd[i] = st.cd * (0.8 + this.rnd() * 0.4) * (this.sick[i] ? 1.7 : 1); this.atk[i] = 0.6;
            this.hd[i] = Math.atan2(this.z[tg] - this.z[i], this.x[tg] - this.x[i]);
            this.arrows.fire(this.x[i], this.y[i] + 1.4, this.z[i], this.x[tg], this.y[tg] + (STATS[this.type[tg]].mounted ? 1.7 : 1.0), this.z[tg], 62, 0, st.dmg * this.dmgMul[i], 0.025);
          } else this.cd[i] = 0.4;
        }
        if (this.atk[i] <= 0) this.hd[i] = turn(this.hd[i], Math.atan2(this.gz[i], this.gx[i]), dt * 2);
        return;
      }
      // wall spearmen: strike climbers and anyone on the wall nearby
      const tg = this.nearestEnemy(i, 6, (j) => (this.st[j] === S.Wall || this.st[j] === S.Climb && this.y[j] > this.y[i] - 2.5) && this.ring[j] === this.ring[i]);
      if (tg >= 0) {
        const d = Math.hypot(this.x[tg] - this.x[i], this.z[tg] - this.z[i]);
        if (d > st.range + 0.6 && this.ring[i] >= 0) {
          // shuffle along the wall walk
          const ring = c.rings[this.ring[i]]; const ta = Math.atan2(this.z[tg], this.x[tg]); const a = Math.atan2(this.z[i], this.x[i]);
          const na = a + Math.sign(angDiff(ta, a)) * Math.min(Math.abs(angDiff(ta, a)), st.speed * dt / ring.def.R);
          const r = c.radiusAt(ring, na) - this.walkInset(ring); this.x[i] = Math.cos(na) * r; this.z[i] = Math.sin(na) * r; this.ang[i] = na;
          this.phase[i] += st.speed * dt * 3; this.speedNow[i] = st.speed;
        } else {
          this.speedNow[i] = 0; this.hd[i] = turn(this.hd[i], Math.atan2(this.z[tg] - this.z[i], this.x[tg] - this.x[i]), dt * 8);
          if (this.cd[i] <= 0) {
            this.cd[i] = st.cd; this.atk[i] = 0.45;
            if (this.rnd() < 0.7) {
              const a = Math.atan2(this.z[tg], this.x[tg]);
              if (this.st[tg] === S.Climb && this.rnd() < 0.5) { this.damage(tg, 999, i, Math.cos(a) * 3, Math.sin(a) * 3); }
              else this.damage(tg, st.dmg * this.dmgMul[i], i);
            }
          }
        }
      } else {
        // push away a ladder within reach
        if (this.ring[i] >= 0) for (const L of c.rings[this.ring[i]].ladders) {
          if (!L.placed || L.down > 0) continue;
          const lx = L.x - L.nx * 1.2, lz = L.z - L.nz * 1.2;
          if (Math.hypot(lx - this.x[i], lz - this.z[i]) < 3.5) { L.hp -= dt * (t === T.DSpear ? 1 : 0.5); this.atk[i] = 0.3; if (L.hp <= 0) { L.down = 9; L.hp = 0; } }
        }
      }
      if (tg < 0) {
        // drift back to post
        const dx = this.gx[i] - this.x[i], dz = this.gz[i] - this.z[i];
        if (dx * dx + dz * dz > 0.04 && this.ring[i] >= 0) {
          const ring = c.rings[this.ring[i]]; const ta = Math.atan2(this.gz[i], this.gx[i]); const a = Math.atan2(this.z[i], this.x[i]);
          const na = a + Math.sign(angDiff(ta, a)) * Math.min(Math.abs(angDiff(ta, a)), st.speed * dt / ring.def.R);
          const r = c.radiusAt(ring, na) - this.walkInset(ring); this.x[i] = Math.cos(na) * r; this.z[i] = Math.sin(na) * r;
          this.phase[i] += st.speed * dt * 3; this.speedNow[i] = st.speed;
        } else { this.speedNow[i] = 0; this.hd[i] = turn(this.hd[i], Math.atan2(this.gz[i], this.gx[i]), dt * 2); }
      }
      if (this.ring[i] >= 0) { const ring = c.rings[this.ring[i]]; const h = c.walkHeight(ring, Math.atan2(this.z[i], this.x[i])); if (h > 0) this.y[i] = ring.def.mat === 'wood' ? ring.def.walkY : h; }
      return;
    }
    // ground defenders (reserve, sword, commander): respond to breaches and intruders
    if (this.melee(i, dt, t === T.Cmdr ? 10 : 24, (j) => Math.abs(this.y[j] - this.y[i]) < 2 && this.st[j] !== S.Climb)) return;
    let gx = this.gx[i], gz = this.gz[i];
    // nearest opening on the innermost ring that the unit is inside of
    let bestD = Infinity;
    for (let k = c.rings.length - 1; k >= 0; k--) {
      const ring = c.rings[k];
      const r = Math.hypot(this.x[i], this.z[i]), a = Math.atan2(this.z[i], this.x[i]);
      if (r > c.radiusAt(ring, a)) continue;
      for (const o of ring.openings) {
        const rr = c.radiusAt(ring, o.angle) - ring.def.thick / 2 - 2.5 - (i % 5) * 0.8;
        const spread = (((i * 53) % 9) / 8 - 0.5) * o.half * 1.6;
        const ox = Math.cos(o.angle + spread) * rr, oz = Math.sin(o.angle + spread) * rr;
        const d = Math.hypot(ox - this.x[i], oz - this.z[i]);
        if (d < bestD) { bestD = d; gx = ox; gz = oz; }
      }
      break;
    }
    this.moveTo(i, gx, gz, st.speed * (this.sick[i] ? 0.6 : 1), dt, 0.5);
    if (this.speedNow[i] === 0) this.hd[i] = turn(this.hd[i], 0, dt * 2);
  }

  private pickShot(i: number, range: number) {
    // prefer: climbers and men on the wall, then ram crews, then the nearest
    let best = -1, score = -Infinity;
    this.near(this.x[i], this.z[i], range, (j, d2) => {
      if (this.team[j] !== 1 || this.st[j] === S.Ragdoll || this.st[j] === S.Flee) return;
      let sc = -Math.sqrt(d2);
      const s = this.st[j];
      if (s === S.Climb) sc += 40; else if (s === S.Wall) sc += 25; else if (s === S.Crew) sc += 20; else if (s === S.Wait) sc -= 30;
      sc += this.rnd() * 18;
      if (sc > score) { score = sc; best = j; }
    });
    return best;
  }

  // ---------- knights (horn of relief) ----------
  private knight(i: number, dt: number) {
    const st = STATS[T.Knight];
    const path = this.waypoints[this.group[i]];
    if (!path) return;
    const w = path[Math.min(this.wp[i], path.length - 1)];
    const off = this.gx[i], offz = this.gz[i]; // formation offset (lateral, depth)
    const prev = path[Math.max(0, Math.min(this.wp[i], path.length - 1) - 1)];
    const dirx = w.x - prev.x, dirz = w.z - prev.z, dl = Math.hypot(dirx, dirz) || 1;
    const px = -dirz / dl, pz = dirx / dl;
    const tx = w.x + px * off - dirx / dl * offz, tz = w.z + pz * off - dirz / dl * offz;
    const charging = this.wp[i] >= 1 && this.wp[i] < path.length - 1;
    this.timer[i] += dt;
    if (this.moveTo(i, tx, tz, st.speed * (charging ? 1 : 0.55), dt, 3) || this.timer[i] > 14) {
      this.wp[i]++; this.timer[i] = 0;
      if (this.wp[i] >= path.length) { this.st[i] = S.Gone; this.deadT[i] = 999; return; }
    }
    if (!charging) return;
    // ride people down: anyone in front gets thrown
    const hx = Math.cos(this.hd[i]), hz = Math.sin(this.hd[i]);
    this.near(this.x[i] + hx * 1.2, this.z[i] + hz * 1.2, 1.9, (j) => {
      if (this.team[j] !== 1 || !this.alive(j) || this.st[j] === S.Ragdoll || this.y[j] > this.y[i] + 1.5) return;
      const side = (this.x[j] - this.x[i]) * px + (this.z[j] - this.z[i]) * pz;
      const sx = hx * 7 + px * Math.sign(side) * 3, sz = hz * 7 + pz * Math.sign(side) * 3;
      if (STATS[this.type[j]].mounted && this.rnd() < 0.5) { this.damage(j, st.dmg * 0.6, i); return; }
      this.hp[j] -= st.dmg * (0.7 + this.rnd() * 0.6);
      this.st[j] = S.Ragdoll; this.vx[j] = sx * (0.6 + this.rnd() * 0.6); this.vz[j] = sz * (0.6 + this.rnd() * 0.6); this.vy[j] = 3 + this.rnd() * 4; this.spin[j] = (this.rnd() - 0.5) * 14;
      if (this.hp[j] <= 0) { this.kills[1]++; this.ev.onKill?.(j, i); }
      this.ev.onClash?.(this.x[j], this.z[j]);
    });
    // terror spreads ahead of the charge
    this.near(this.x[i] + hx * 12, this.z[i] + hz * 12, 14, (j) => { if (this.team[j] === 1 && this.type[j] === T.MInf) this.morale[j] -= dt * 0.35; });
  }

  private ram(r: Units['rams'][number], dt: number) {
    if (!r.alive) return;
    const c = this.castle; const ring = c.rings[r.ring];
    // crew
    let crew = 0;
    for (let i = 0; i < this.n; i++) if (this.st[i] === S.Crew && this.group[i] === 1000 + this.rams.indexOf(r)) crew++;
    r.crew = crew;
    if (crew === 0 || ring.gateOpen) { r.alive = crew > 0 && !ring.gateOpen ? true : false; this.releaseCrew(r); return; }
    const g = ring.gateCol; const tx = g.x + g.nx * (ring.def.thick / 2 + 3.2), tz = g.z + g.nz * (ring.def.thick / 2 + 3.2);
    const dx = tx - r.x, dz = tz - r.z, d = Math.hypot(dx, dz);
    const speed = 1.2 * Math.min(1, crew / 4);
    if (d > 0.3) { r.x += dx / d * Math.min(d, speed * dt); r.z += dz / d * Math.min(d, speed * dt); }
    else { r.hitT += dt; if (r.hitT > 2.4) { r.hitT = 0; c.damageGate(ring, 20 + crew * 6); this.ev.onClash?.(g.x, g.z); } }
    // place crew around it
    let k = 0; const idx = this.rams.indexOf(r);
    const yaw = Math.atan2(g.z - r.z, g.x - r.x) ; const fx = Math.cos(yaw), fz = Math.sin(yaw);
    for (let i = 0; i < this.n; i++) if (this.st[i] === S.Crew && this.group[i] === 1000 + idx) {
      const side = (k % 2 ? 1 : -1) * 1.15, along = (Math.floor(k / 2) - 1.5) * 1.3;
      this.x[i] = r.x + fx * along - fz * side; this.z[i] = r.z + fz * along + fx * side; this.y[i] = heightAt(this.x[i], this.z[i]);
      this.hd[i] = yaw; this.phase[i] += (d > 0.3 ? speed : 0.3 * Math.sin(r.hitT * 3)) * dt * 3.2; this.speedNow[i] = d > 0.3 ? speed : 0;
      k++;
    }
  }
  private releaseCrew(r: Units['rams'][number]) {
    const idx = this.rams.indexOf(r);
    for (let i = 0; i < this.n; i++) if (this.st[i] === S.Crew && this.group[i] === 1000 + idx) { this.st[i] = S.Move; this.group[i] = -1; }
  }
}

function turn(a: number, b: number, k: number) { const d = angDiff(b, a); return a + Math.max(-k, Math.min(k, d)); }
function dist2(u: Units, i: number, j: number) { const dx = u.x[i] - u.x[j], dz = u.z[i] - u.z[j]; return dx * dx + dz * dz; }
