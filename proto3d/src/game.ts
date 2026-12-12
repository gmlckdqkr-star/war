import * as THREE from 'three';
import RAPIER from '@dimforge/rapier3d-compat';
import { makeTextures } from './textures';
import { buildTerrain, buildTrees, buildSky, heightAt } from './terrain';
import { Castle, STAGES } from './castle';
import { Units } from './units';
import { UnitRender } from './unitRender';
import { Arrows, Siege } from './projectiles';
import { FX } from './fx';
import { CamCtl } from './camera';
import { Post } from './post';
import { Audio } from './audio';
import { T, S, STATS, WAVES } from './defs';
import { mulberry32 } from './rng';

export type Phase = 'intro' | 'battle' | 'rest' | 'event' | 'end';
export interface Opts { stage: number; scale: number; quality: number; capture: boolean }

interface Slot { ring: number; a: number; x: number; z: number; y: number; tower: boolean; owner: number; ladderNear: boolean }

export class Game {
  renderer: THREE.WebGLRenderer; scene = new THREE.Scene(); cam: THREE.PerspectiveCamera; camCtl: CamCtl; post: Post;
  world: RAPIER.World; castle: Castle; units: Units; ur: UnitRender; arrows: Arrows; siege: Siege; fx: FX; audio = new Audio();
  sun: THREE.DirectionalLight; clock = new THREE.Clock();
  phase: Phase = 'intro'; wave = -1; waveT = 0; spawnedAll = false;
  horn = 0; hornUses = 0; skillCd = 0; tilt = 0.75;
  slots: Slot[] = [];
  rnd = mulberry32(2024);
  log: string[] = [];
  listeners: { (ev: string, data?: unknown): void }[] = [];
  stats = { enemyKilled: 0, defLost: 0, startDef: 0, enemyTotal: 0, plague: '' as string };
  fps = 60; private fpsAcc = 0; private fpsN = 0; private adapted = false; pixelRatio = 1;
  private physAcc = 0; private ending = false;
  stageDef = STAGES[0];
  disposed = false;
  dispose() { this.disposed = true; this.audio.mute(true); try { this.audio.ctx?.close(); } catch { /* ignore */ } this.renderer.dispose(); this.renderer.forceContextLoss(); this.world.free(); }

  constructor(canvas: HTMLCanvasElement, public opts: Opts) {
    this.stageDef = STAGES[opts.stage];
    const r = this.renderer = new THREE.WebGLRenderer({ canvas, antialias: false, powerPreference: 'high-performance', preserveDrawingBuffer: opts.capture });
    this.pixelRatio = Math.min(window.devicePixelRatio || 1, opts.quality >= 2 ? 2 : opts.quality === 1 ? 1.5 : 1);
    r.setPixelRatio(this.pixelRatio);
    r.toneMapping = THREE.ACESFilmicToneMapping; r.toneMappingExposure = 0.9;
    r.shadowMap.enabled = true; r.shadowMap.type = THREE.PCFShadowMap;
    this.cam = new THREE.PerspectiveCamera(42, 1, 0.5, 3000);
    this.scene.fog = new THREE.FogExp2(new THREE.Color('#cfc6b2'), 0.0011);
    const tex = makeTextures();
    const sunDir = buildSky(this.scene, r);
    this.sun = new THREE.DirectionalLight('#ffe2b8', 2.6);
    this.sun.position.copy(sunDir).multiplyScalar(250);
    this.sun.castShadow = true;
    const sz = 95; Object.assign(this.sun.shadow.camera, { left: -sz, right: sz, top: sz, bottom: -sz, near: 10, far: 700 });
    this.sun.shadow.mapSize.set(opts.quality >= 1 ? 2048 : 1024, opts.quality >= 1 ? 2048 : 1024);
    this.sun.shadow.bias = -0.0004; this.sun.shadow.normalBias = 0.6;
    this.scene.add(this.sun, this.sun.target);
    this.scene.add(new THREE.HemisphereLight('#bcd0e6', '#5d5040', 0.5));
    buildTerrain(this.scene, tex, opts.quality);
    buildTrees(this.scene, opts.quality);

    this.world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
    this.addGroundCollider();
    this.castle = new Castle(this.stageDef, this.world, this.scene, tex);
    this.units = new Units(this.castle);
    this.ur = new UnitRender(this.scene, this.units, opts.quality >= 1);
    this.arrows = new Arrows(this.scene, this.units, this.castle);
    this.units.arrows = this.arrows;
    this.fx = new FX(this.scene);
    const woodMat = new THREE.MeshStandardMaterial({ map: tex.wood, normalMap: tex.woodN, roughness: 0.85, color: '#b8a58a' });
    this.siege = new Siege(this.scene, this.world, this.castle, this.units, woodMat);
    this.camCtl = new CamCtl(this.cam, canvas);
    this.post = new Post(r, this.scene, this.cam);
    this.post.setTilt(this.tilt);
    this.wireEvents();
    this.buildGarrison();
    this.camCtl.target.set(10, 4, 0); this.camCtl.yaw = 0.9; this.camCtl.pitch = 0.42; this.camCtl.dist = 150;
    this.resize();
    window.addEventListener('resize', () => { if (!this.disposed) this.resize(); });
  }

  on(fn: (ev: string, data?: unknown) => void) { this.listeners.push(fn); }
  emit(ev: string, data?: unknown) { for (const f of this.listeners) f(ev, data); }
  note(s: string) { this.log.push(s); this.emit('log', s); }

  resize() {
    const w = window.innerWidth, h = window.innerHeight;
    this.renderer.setSize(w, h, false); this.cam.aspect = w / h;
    // keep the horizontal view wide on portrait phones
    const hf = Math.tan(THREE.MathUtils.degToRad(29)); this.cam.fov = w / h < 1.25 ? Math.min(78, THREE.MathUtils.radToDeg(2 * Math.atan(hf / (w / h)))) : 42;
    this.cam.updateProjectionMatrix();
    this.post.setSize(w, h, this.pixelRatio); this.fx.setScale(h * this.pixelRatio);
  }

  private addGroundCollider() {
    // physics ground: a triangle mesh of the terrain around the castle (rubble and stones land on it)
    const N = 90, size = 360, step = size / N;
    const verts = new Float32Array((N + 1) * (N + 1) * 3); const idx: number[] = [];
    for (let j = 0; j <= N; j++) for (let i = 0; i <= N; i++) { const x = -size / 2 + i * step + 40, z = -size / 2 + j * step; const k = (j * (N + 1) + i) * 3; verts[k] = x; verts[k + 1] = heightAt(x, z); verts[k + 2] = z; }
    for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) { const a = j * (N + 1) + i, b = a + 1, c = a + N + 1, d = c + 1; idx.push(a, c, b, b, c, d); }
    const body = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed());
    this.world.createCollider(RAPIER.ColliderDesc.trimesh(verts, new Uint32Array(idx)).setFriction(0.9), body);
  }

  private wireEvents() {
    this.castle.onCollapse = (x, y, z, n) => { this.fx.dust(x, y, z, 10 + n * 6); this.audio.thud(this.cam.position.distanceTo(new THREE.Vector3(x, y, z)), true); };
    this.siege.onLaunch = (x, y, z) => { this.fx.smoke(x, y, z, 3, 0.5); };
    this.siege.onImpact = (x, y, z, wall) => { this.fx.dust(x, y, z, wall ? 18 : 10); this.audio.thud(this.cam.position.distanceTo(new THREE.Vector3(x, y, z)), wall); };
    this.units.ev.onKill = (j) => { if (this.units.team[j] === 1) { this.stats.enemyKilled++; this.horn = Math.min(100, this.horn + 0.12); } else this.stats.defLost++; };
    let clashBudget = 0;
    this.units.ev.onClash = (x, z) => { if (clashBudget-- > 0) this.fx.spark(x, heightAt(x, z) + 1.3, z); };
    setInterval(() => { clashBudget = 40; }, 250);
  }

  // ---------- garrison ----------
  private buildGarrison() {
    const c = this.castle; const u = this.units; const g = this.stageDef.garrison;
    this.slots = [];
    c.rings.forEach((ring, ri) => {
      const every = ring.def.mat === 'wood' ? 4 : 1;
      ring.cols.forEach((col, k) => {
        if (k % every) return;
        const inset = u.walkInset(ring); const r = c.radiusAt(ring, col.angle) - inset;
        const ladderNear = ring.ladders.some((l) => Math.abs(Math.atan2(Math.sin(l.angle - col.angle), Math.cos(l.angle - col.angle))) * ring.def.R < 3.5);
        this.slots.push({ ring: ri, a: col.angle, x: Math.cos(col.angle) * r, z: Math.sin(col.angle) * r, y: ring.def.walkY, tower: false, owner: -1, ladderNear });
      });
      for (const t of ring.towerTops) for (let q = 0; q < 3; q++) {
        const a = Math.atan2(t.z, t.x) + (q - 1) * 0.9; const rr = ring.def.mat === 'wood' ? 0.8 : ring.def.towerR * 0.55;
        this.slots.push({ ring: ri, a, x: t.x + Math.cos(a) * rr, z: t.z + Math.sin(a) * rr, y: t.y, tower: true, owner: -1, ladderNear: false });
      }
    });
    // crossbows: towers first, then east-facing wall walk, inner ring higher priority for concentric castles
    const score = (s: Slot) => Math.cos(s.a) * 2 + (s.tower ? 3 : 0) + (s.ladderNear ? -1 : 0) + (c.rings.length > 1 && s.ring === 1 ? 0.5 : 0);
    const free = [...this.slots].sort((a, b) => score(b) - score(a));
    let xb = g.xbow;
    for (const s of free) { if (xb <= 0) break; if (s.owner >= 0) continue; this.place(T.DXbow, s); xb--; }
    // spearmen on the wall next to ladders, the rest in reserve behind the gate
    let sp = g.spear;
    const ladderSlots = this.slots.filter((s) => !s.tower && s.owner < 0).sort((a, b) => (Number(b.ladderNear) * 3 + Math.cos(b.a)) - (Number(a.ladderNear) * 3 + Math.cos(a.a)));
    for (const s of ladderSlots.slice(0, Math.floor(sp * 0.55))) { this.place(T.DSpear, s); sp--; }
    const inner = c.rings[c.rings.length - 1]; const gate = inner.gateCol;
    for (let k = 0; k < sp; k++) { const r = c.radiusAt(inner, gate.angle) - inner.def.thick - 4 - (k % 4) * 1.4; const off = (Math.floor(k / 4) - sp / 8) * 1.3; const a = gate.angle + off / r; const i = u.spawn(T.DSpear, Math.cos(a) * r, Math.sin(a) * r, S.Idle, gate.angle); u.gx[i] = u.x[i]; u.gz[i] = u.z[i]; }
    for (let k = 0; k < g.sword; k++) { const x = c.keepPos.x + 9 + (k % 5) * 1.2, z = (Math.floor(k / 5) - g.sword / 10) * 1.3; const i = u.spawn(T.DSword, x, z, S.Idle, 0); u.gx[i] = x; u.gz[i] = z; }
    // the castellan stands over the gate
    const outer = c.rings[0]; const gt = outer.towerTops.find((t) => Math.hypot(t.x - outer.gateCol.x, t.z - outer.gateCol.z) < 6) ?? outer.towerTops[0];
    const ci = u.spawn(T.Cmdr, gt.x - 0.6, gt.z, S.Slot, 0); u.y[ci] = gt.y; u.gx[ci] = u.x[ci]; u.gz[ci] = u.z[ci]; u.ring[ci] = -1;
    this.stats.startDef = u.count(0);
  }

  private place(t: T, s: Slot) {
    const u = this.units; const i = u.spawn(t, s.x, s.z, S.Slot, s.a);
    u.y[i] = s.y; u.gx[i] = s.x; u.gz[i] = s.z; u.ring[i] = s.tower ? -1 : s.ring; u.ang[i] = s.a; s.owner = i;
    return i;
  }

  // ---------- waves ----------
  startWave(w: number) {
    this.wave = w; this.waveT = 0; this.phase = 'battle';
    const W = WAVES[w]; const u = this.units; const sc = this.opts.scale;
    const blocks = Math.ceil((W.inf * sc) / 60);
    let n = 0;
    for (let b = 0; b < blocks; b++) {
      const cz = (b - (blocks - 1) / 2) * 16 + (this.rnd() - 0.5) * 4, cx = 128 + (b % 2) * 14 + this.rnd() * 6;
      const rel = this.waveT + 6 + b * 3.5 + this.rnd() * 4;
      for (let k = 0; k < 60 && n < W.inf * sc; k++, n++) {
        const gx = cx + Math.floor(k / 10) * 1.5, gz = cz + (k % 10) * 1.25 - 6;
        const i = u.spawn(T.MInf, gx + 45 + this.rnd() * 6, gz, S.Wait, Math.PI);
        if (i < 0) continue; u.gx[i] = gx; u.gz[i] = gz; u.timer[i] = u.time + rel;
      }
    }
    for (let k = 0; k < W.ha * sc; k++) {
      const side = k % 2 ? 1 : -1; const gx = 150 + (k % 8) * 2.4, gz = side * (70 + Math.floor(k / 16) * 2.6);
      const i = u.spawn(T.MHA, gx + 50, gz, S.Wait, Math.PI); if (i < 0) continue; u.gx[i] = gx; u.gz[i] = gz; u.timer[i] = u.time + 3 + (k % 20) * 0.3;
    }
    for (let k = 0; k < W.lancer * sc; k++) {
      const gx = 185 + Math.floor(k / 12) * 2.6, gz = (k % 12 - 6) * 2.2;
      const i = u.spawn(T.MLancer, gx + 40, gz, S.Wait, Math.PI); if (i < 0) continue; u.gx[i] = gx; u.gz[i] = gz; u.timer[i] = u.time + 25;
    }
    for (let k = 0; k < W.trebuchets; k++) { const z = (k - (W.trebuchets - 1) / 2) * 22 + 6; this.siege.addTrebuchet(108 + (k % 2) * 8, z); }
    for (let k = 0; k < W.rams; k++) {
      const x = 118 + k * 14, z = (k ? 1 : -1) * 2;
      const crew: number[] = []; for (let q = 0; q < 8; q++) { const i = u.spawn(T.MInf, x, z, S.Crew, Math.PI); if (i >= 0) crew.push(i); }
      this.siege.addRam(0, x, z, crew);
    }
    this.stats.enemyTotal += Math.round((W.inf + W.ha + W.lancer) * sc + W.rams * 8);
    this.spawnedAll = true;
    this.horn = Math.max(this.horn, w === 0 ? 30 : this.horn);
    this.audio.drum();
    this.emit('wave', w);
    this.note(`${W.title} — ${W.note}`);
    if (!this.opts.capture) this.camCtl.flyTo(new THREE.Vector3(70, 4, 0), 1.35, 0.32, 110);
  }

  enemiesLeft() { const u = this.units; let n = 0; for (let i = 0; i < u.n; i++) if (u.team[i] === 1 && u.alive(i) && u.st[i] !== S.Flee) n++; return n; }

  // ---------- player actions ----------
  blowHorn() {
    if (this.horn < 100 || this.phase !== 'battle') return false;
    this.horn = 0; this.hornUses++;
    this.audio.horn();
    const u = this.units;
    // the enemy mass outside the walls
    let cx = 0, cz = 0, cn = 0;
    for (let i = 0; i < u.n; i++) if (u.team[i] === 1 && u.alive(i) && Math.hypot(u.x[i], u.z[i]) > this.castle.rings[0].def.R + 4) { cx += u.x[i]; cz += u.z[i]; cn++; }
    if (cn) { cx /= cn; cz /= cn; } else { cx = 90; cz = 0; }
    const side = this.rnd() < 0.5 ? -1 : 1;
    const sx = 70, sz = side * 175;
    const dx = cx - sx, dz = cz - sz, dl = Math.hypot(dx, dz);
    const ux = dx / dl, uz = dz / dl;
    // the charge rolls through the siege engines first (only cavalry can reach them), then the enemy mass
    const trebs = this.siege.trebs.filter((t) => t.alive);
    const pts: { x: number; z: number }[] = [{ x: sx, z: sz }, { x: sx + ux * 30, z: sz + uz * 30 }];
    if (trebs.length) {
      trebs.sort((a, b) => Math.abs(a.z - sz) - Math.abs(b.z - sz));
      for (const t of trebs) pts.push({ x: t.x + 4, z: t.z });
      const last = trebs[trebs.length - 1]; pts.push({ x: last.x + 10, z: last.z - side * 25 });
    }
    pts.push({ x: cx, z: cz }, { x: cx - ux * 10 + side * 0, z: cz - uz * 10 - side * 60 });
    pts.push({ x: 150, z: -side * 60 }, { x: 140, z: -side * 200 });
    const path = pts;
    const g = u.waypoints.length; u.waypoints.push(path);
    const n = 60 + this.stageDef.id * 12;
    for (let k = 0; k < n; k++) {
      // wedge: the point leads
      const row = Math.floor(Math.sqrt(k * 2)); const inRow = k - (row * (row + 1)) / 2;
      const lat = (inRow - row / 2) * 2.2, dep = row * 2.6;
      const i = u.spawn(T.Knight, sx - ux * dep + uz * lat, sz - uz * dep - ux * lat, S.Charge, Math.atan2(uz, ux));
      if (i < 0) continue; u.group[i] = g; u.wp[i] = 1; u.gx[i] = lat; u.gz[i] = dep;
    }
    this.note('뿔나팔이 울렸다! 기사단 기병이 측면에서 돌격한다.');
    this.emit('horn');
    if (!this.opts.capture) {
      this.camCtl.follow = () => { let x = 0, z = 0, m = 0; for (let i = 0; i < u.n; i++) if (u.type[i] === T.Knight && u.alive(i)) { x += u.x[i]; z += u.z[i]; m++; } return m ? new THREE.Vector3(x / m, 2, z / m) : null; };
      this.camCtl.goal = { target: new THREE.Vector3(sx, 2, sz), yaw: Math.atan2(-ux, -uz) + side * 0.5, pitch: 0.28, dist: 45 };
      setTimeout(() => { if (this.camCtl.goal) this.camCtl.goal = null; }, 2500);
    }
    return true;
  }

  volley() {
    if (this.skillCd > 0 || this.phase !== 'battle') return false;
    const u = this.units;
    // find the densest enemy cluster within crossbow range
    let best = -1, bc = 0;
    for (let i = 0; i < u.n; i += 3) {
      if (u.team[i] !== 1 || !u.alive(i)) continue;
      if (Math.hypot(u.x[i], u.z[i]) > this.castle.rings[0].def.R + 70) continue;
      let c = 0; u.near(u.x[i], u.z[i], 8, (j) => { if (u.team[j] === 1) c++; });
      if (c > bc) { bc = c; best = i; }
    }
    if (best < 0) return false;
    this.skillCd = 35;
    const tx = u.x[best], tz = u.z[best];
    for (let i = 0; i < u.n; i++) {
      if (u.type[i] !== T.DXbow || u.st[i] !== S.Slot) continue;
      for (let k = 0; k < 2; k++) u.arrows.fire(u.x[i], u.y[i] + 1.4, u.z[i], tx + (this.rnd() - 0.5) * 12, heightAt(tx, tz) + 1, tz + (this.rnd() - 0.5) * 12, 60, 0, STATS[T.DXbow].dmg * 1.2, 0.02);
      u.cd[i] = 2; u.atk[i] = 0.6;
    }
    this.audio.volley();
    this.note('성주의 명령: 일제 사격!');
    return true;
  }

  // ---------- rest phase choices ----------
  restChoice(kind: 'repair' | 'reinforce' | 'heal') {
    const u = this.units; const c = this.castle;
    if (kind === 'repair') {
      const n = c.repair(c.stage.rings[0].mat === 'wood' ? 140 : 420);
      if (c.rings.some((r) => r.gateOpen)) for (const r of c.rings) if (r.gateOpen) { r.gateHp = r.def.gateHp * 0.6; }
      this.note(`석공과 목수들이 무너진 성벽 ${n}개 블록을 다시 쌓았다.`);
    } else if (kind === 'reinforce') {
      // fresh troops march in from the west and man the empty posts
      let k = 0;
      for (const s of this.slots) {
        if (s.owner >= 0 && u.alive(s.owner) && u.st[s.owner] === S.Slot) continue;
        if (k > 70) break;
        const t = k % 3 === 2 ? T.DSpear : T.DXbow;
        const i = u.spawn(t, -c.rings[c.rings.length - 1].def.R * 0.5 + (k % 6), (k % 10 - 5) * 1.2, S.Idle, 0);
        if (i < 0) break;
        u.ring[i] = s.tower ? -3 : s.ring; u.gx[i] = s.x; u.gz[i] = s.z; u.ang[i] = s.a; u.gy[i] = s.y; s.owner = i; u.lad[i] = 0; k++;
      }
      for (let q = 0; q < 30; q++) { const i = u.spawn(T.DSword, c.keepPos.x - 8, (q % 6 - 3) * 1.2, S.Idle, 0); if (i >= 0) { u.gx[i] = c.keepPos.x + 10 + (q % 5); u.gz[i] = (Math.floor(q / 5) - 3) * 1.3; } }
      this.note(`이웃 마을에서 지원병 ${k + 30}명이 도착했다.`);
    } else {
      let healed = 0;
      for (let i = 0; i < u.n; i++) if (u.team[i] === 0 && u.alive(i) && u.hp[i] < u.maxhp[i]) {
        u.hp[i] = u.maxhp[i]; healed++;
        if (healed % 3 === 0) this.fx.emit(u.x[i], u.y[i] + 2, u.z[i], 0, 1.2, 0, 1.5, 0.5, 0.2, 1, 0.85, 0.4, 1);
      }
      // the dead who were only wounded get up
      let raised = 0;
      for (let i = 0; i < u.n && raised < 40; i++) if (u.team[i] === 0 && u.st[i] === S.Dead && u.type[i] !== T.Knight && Math.hypot(u.x[i], u.z[i]) < c.rings[0].def.R) { u.st[i] = S.Idle; u.hp[i] = u.maxhp[i] * 0.6; u.pitch[i] = 0; u.gx[i] = u.x[i]; u.gz[i] = u.z[i]; raised++; }
      this.note(`의무병이 부상병 ${healed}명을 치료했고, 쓰러졌던 ${raised}명이 다시 일어섰다.`);
    }
    this.emit('restChosen', kind);
  }

  plagueChoice(kind: 'quarantine' | 'endure') {
    const u = this.units; const sick: number[] = [];
    for (let i = 0; i < u.n; i++) if (u.sick[i]) sick.push(i);
    if (kind === 'quarantine') {
      for (const i of sick) { u.sick[i] = 1; u.st[i] = S.Idle; u.ring[i] = -1; u.gx[i] = this.castle.keepPos.x - 10; u.gz[i] = (i % 8 - 4); u.timer[i] = -1; }
      this.stats.plague = `격리: 병자 ${sick.length}명을 이번 전투에서 뺐다.`;
      // they walk off and leave
      setTimeout(() => { for (const i of sick) if (u.alive(i)) { u.st[i] = S.Gone; } }, this.opts.capture ? 0 : 9000);
      if (this.opts.capture) for (const i of sick) u.st[i] = S.Gone;
    } else {
      for (const i of sick) { u.sick[i] = 2; u.dmgMul[i] = 0.5; }
      this.stats.plague = `강행: 병자 ${sick.length}명이 약해진 채 싸운다. 병이 번질 수 있다.`;
    }
    this.note(this.stats.plague);
    this.emit('plagueChosen', kind);
  }

  private startPlague() {
    const u = this.units; const defs: number[] = [];
    for (let i = 0; i < u.n; i++) if (u.team[i] === 0 && u.alive(i) && u.type[i] !== T.Cmdr && u.type[i] !== T.Knight) defs.push(i);
    const n = Math.round(defs.length * 0.28);
    for (let k = 0; k < n; k++) { const j = defs.splice(Math.floor(this.rnd() * defs.length), 1)[0]; u.sick[j] = 1; }
    this.phase = 'event';
    this.note('성 안에 역병이 돌기 시작했다. 수비병의 4분의 1이 열에 시달린다.');
    this.emit('plague', n);
  }

  // ---------- main loop ----------
  update(dt: number) {
    dt = Math.min(dt, 1 / 20);
    this.camCtl.update(dt);
    if (this.phase === 'battle' || this.phase === 'rest' || this.phase === 'intro' || this.phase === 'event') {
      this.physAcc += dt;
      let steps = 0;
      while (this.physAcc >= 1 / 60 && steps < 3) { this.world.step(); this.physAcc -= 1 / 60; steps++; }
      if (steps === 3) this.physAcc = 0;
      const simDt = this.phase === 'event' ? dt * 0.2 : dt;
      this.units.step(simDt); this.arrows.step(simDt); this.siege.step(simDt);
      this.castle.update(dt); this.fx.step(dt);
      this.reinforceMove(simDt);
    }
    if (this.phase === 'battle') {
      this.waveT += dt;
      this.castle.keepHp = Math.min(this.castle.keepMax, this.castle.keepHp + dt * 2); this.skillCd = Math.max(0, this.skillCd - dt);
      this.horn = Math.min(100, this.horn + dt * 0.3);
      this.spreadPlague(dt);
      // morale: when a wave has lost most of its men the rest break
      const left = this.enemiesLeft();
      let foot = 0; for (let i = 0; i < this.units.n; i++) if (this.units.team[i] === 1 && this.units.type[i] === T.MInf && this.units.alive(i) && this.units.st[i] !== S.Flee && this.units.st[i] !== S.Wait) foot++;
      if (this.waveT > 30 && (left < 25 || foot < 12 && this.waveT > 45)) for (let i = 0; i < this.units.n; i++) if (this.units.team[i] === 1 && this.units.alive(i)) this.units.morale[i] = -1;
      const u = this.units;
      let melee = 0; for (let i = 0; i < u.n; i++) if (u.atk[i] > 0) melee++;
      this.audio.setDin(melee / 120);
      if (this.waveT > 8 && left === 0 && !this.ending) this.endWave();
      if (this.castle.keepHp <= 0 || u.count(0) === 0) this.finish(false);
      // burning: houses catch fire when the yard is overrun (visual)
    }
    // shadow camera follows the view target
    const t = this.camCtl.target; this.sun.target.position.set(t.x, 0, t.z); this.sun.position.set(t.x, 0, t.z).add(new THREE.Vector3(-110, 190, -150).normalize().multiplyScalar(260));
    this.sun.target.updateMatrixWorld();
    this.arrows.render();
    this.ur.render(0, this.cam.position);
  }

  private reinforceMove(dt: number) {
    // reinforcements walking to their posts and climbing the stairs
    const u = this.units;
    for (let i = 0; i < u.n; i++) {
      if (u.team[i] !== 0 || u.st[i] !== S.Idle || u.lad[i] !== 0) continue;
      const ring = u.ring[i];
      if (ring === -1) continue;
      const tx = u.gx[i], tz = u.gz[i];
      const r = Math.hypot(tx, tz); const inset = ring >= 0 ? this.castle.rings[ring].def.thick : 3;
      const bx = tx * (1 - (inset + 0.8) / r), bz = tz * (1 - (inset + 0.8) / r);
      const dx = bx - u.x[i], dz = bz - u.z[i], d = Math.hypot(dx, dz);
      if (d > 0.5) { const sp = 3; u.x[i] += dx / d * sp * dt; u.z[i] += dz / d * sp * dt; u.hd[i] = Math.atan2(dz, dx); u.speedNow[i] = sp; u.phase[i] += sp * dt * 3.2; u.y[i] = heightAt(u.x[i], u.z[i]); }
      else { u.st[i] = S.Slot; u.x[i] = tx; u.z[i] = tz; u.y[i] = u.gy[i]; u.lad[i] = -1; if (ring === -3) u.ring[i] = -1; }
    }
  }

  private spreadPlague(dt: number) {
    const u = this.units;
    if (this.rnd() > dt * 0.25) return;
    for (let i = 0; i < u.n; i++) if (u.sick[i] === 2 && u.alive(i)) {
      u.near(u.x[i], u.z[i], 3, (j) => { if (u.team[j] === 0 && !u.sick[j] && u.type[j] !== T.Knight && this.rnd() < 0.06) { u.sick[j] = 2; u.dmgMul[j] = 0.5; } });
    }
  }

  private endWave() {
    this.ending = true;
    const w = this.wave;
    // clear the field of the fled
    if (w >= WAVES.length - 1) { this.finish(true); return; }
    this.phase = 'rest';
    this.note(`${WAVES[w].title} 격퇴. 적이 물러나 진형을 다시 짠다.`);
    this.emit('rest', w);
  }

  nextWave() {
    this.ending = false;
    if (this.wave === 1 && !this.stats.plague) { this.startPlague(); return; }
    this.startWave(this.wave + 1);
  }

  finish(win: boolean) {
    if (this.phase === 'end') return;
    this.phase = 'end';
    this.note(win ? '하르벤 성은 버텼다. 바투의 본대는 다음 성을 향해 떠났다.' : '성문이 뚫리고 성채에 적이 들이닥쳤다. 하르벤은 함락되었다.');
    this.emit('end', win);
  }

  /** adaptive quality on slow devices */
  measure(dt: number) {
    this.fpsAcc += dt; this.fpsN++;
    if (this.fpsAcc > 2) { this.fps = this.fpsN / this.fpsAcc; this.fpsAcc = 0; this.fpsN = 0; this.emit('fps', this.fps); if (!this.adapted && this.phase === 'battle' && this.fps < 26) this.degrade(); }
  }
  degrade() {
    this.adapted = true;
    this.pixelRatio = Math.max(0.75, this.pixelRatio * 0.7); this.renderer.setPixelRatio(this.pixelRatio); this.resize();
    for (const set of this.ur.sets) for (const m of Object.values(set)) if (m) (m as THREE.InstancedMesh).castShadow = false;
    this.sun.shadow.mapSize.set(1024, 1024); this.sun.shadow.map?.dispose(); (this.sun.shadow as unknown as { map: null }).map = null;
    this.note('(화질 자동 조정: 이 기기에 맞춰 해상도와 그림자를 낮췄다)');
  }

  render() { if (this.tilt > 0.01) this.post.render(); else this.renderer.render(this.scene, this.cam); }
  setTilt(v: number) { this.tilt = v; this.post.setTilt(v); }
}
