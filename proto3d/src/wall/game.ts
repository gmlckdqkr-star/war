import * as THREE from 'three';
import RAPIER from '@dimforge/rapier3d-compat';
import { makeTextures } from '../textures';
import { buildTerrain, buildTrees, buildSky, heightAt } from '../terrain';
import { UnitRender } from '../unitRender';
import { FX } from '../fx';
import { Post } from '../post';
import { Audio } from '../audio';
import { T, S } from '../defs';
import { mulberry32, clamp } from '../rng';

// Stage 1 of the wall-command defence: one long curtain wall facing the Mongol host.
// The player drags squads onto wall sections; unmanned sections are taken by ladders,
// trebuchet stones knock real blocks out of the wall and open breaches, and anything that
// gets into the yard runs for the keep door. Doing nothing loses.

export const WALL = { len: 120, z0: -60, h: 9, thick: 3, rows: 6, rowH: 1.5, colW: 2 };
export const NSEC = 6; export const SEC_LEN = WALL.len / NSEC;
const NCOL = WALL.len / WALL.colW;
const WALK_X = -0.35; const KEEP = { x: -42, door: -31.5 };
export const SEC_NAMES = ['바', '마', '라', '다', '나', '가', '성채'];
export const KEEP_SEC = 6;
const secOf = (z: number) => clamp(Math.floor((z - WALL.z0) / SEC_LEN), 0, NSEC - 1);
const secMid = (s: number) => WALL.z0 + (s + 0.5) * SEC_LEN;
const colOf = (z: number) => clamp(Math.floor((z - WALL.z0) / WALL.colW), 0, NCOL - 1);
const TOWERS = Array.from({ length: NSEC + 1 }, (_, i) => WALL.z0 + i * SEC_LEN);

const enum AI { Reserve, Move, Hold, Fight, Climb, Wait, March, OnWall, Yard, Door, Archer, Ride, Stair, Fall, Dead }
const CAP = 1600;

export interface Squad { id: number; name: string; type: T; icon: string; sec: number; members: number[]; start: number }
interface Ladder { z: number; foot: number; state: 'carried' | 'raising' | 'up' | 'falling' | 'down'; t: number; push: number; group: number; mesh: THREE.Group; tilt: number; nextClimb: number; climbers: number }
interface Ball { p: THREE.Vector3; v: THREE.Vector3; mesh: THREE.Mesh; target: THREE.Vector3; t: number }
interface Treb { x: number; z: number; cd: number; arm: THREE.Object3D; swing: number; target: number; warn: number; alive: boolean }
interface Arrow { a: THREE.Vector3; b: THREE.Vector3; t: number; dur: number; target: number; hit: boolean; dmg: number }

export const WAVES = [
  { title: '1차 공격 · 사다리 부대', groups: 5, per: 10, archers: 0, trebs: 0, note: '포로로 끌려온 징집병들이 사다리를 메고 달려온다. 빈 구간은 그대로 뚫린다.' },
  { title: '2차 공격 · 투석기', groups: 6, per: 12, archers: 14, trebs: 2, note: '투석기가 성벽을 노린다. 붉게 깜빡이는 구간에서 병사를 빼고, 무너진 곳은 검방패병으로 막으세요.' },
  { title: '3차 공격 · 총공격', groups: 9, per: 13, archers: 26, trebs: 2, note: '바투의 본대가 몰려온다. 뿔나팔을 아끼지 마세요.' },
];

export class WallGame {
  renderer: THREE.WebGLRenderer; scene = new THREE.Scene(); cam: THREE.PerspectiveCamera; post: Post; fx: FX; audio = new Audio();
  world: RAPIER.World; ur: UnitRender; rnd = mulberry32(1241);
  // camera rig: pan along the wall, zoom between "over the shoulder" and "high overview"
  camZ = -10; camZoom = 0.4; private camShake = 0; private camCur = new THREE.Vector3(); private lookCur = new THREE.Vector3();
  // SoA soldiers (field names match UnitRender's expectations)
  n = 0; x = new Float32Array(CAP); y = new Float32Array(CAP); z = new Float32Array(CAP); hd = new Float32Array(CAP);
  st = new Uint8Array(CAP); type = new Uint8Array(CAP); deadT = new Float32Array(CAP); speedNow = new Float32Array(CAP);
  phase = new Float32Array(CAP); pitch = new Float32Array(CAP); atk = new Float32Array(CAP); hp = new Float32Array(CAP); maxhp = new Float32Array(CAP); sick = new Uint8Array(CAP);
  side = new Uint8Array(CAP); ai = new Uint8Array(CAP); lvl = new Uint8Array(CAP); tx = new Float32Array(CAP); tz = new Float32Array(CAP);
  cd = new Float32Array(CAP); lad = new Int16Array(CAP); sq = new Int8Array(CAP); vx = new Float32Array(CAP); vy = new Float32Array(CAP); vz = new Float32Array(CAP); aux = new Float32Array(CAP);
  // wall blocks
  bPos: THREE.Vector3[] = []; bSize: THREE.Vector3[] = []; bCol: number[] = []; bRow: number[] = []; bHp: number[] = []; bState: number[] = []; bBody: RAPIER.RigidBody[] = [];
  colTop = new Int8Array(NCOL); blockMesh!: THREE.InstancedMesh;
  squads: Squad[] = []; ladders: Ladder[] = []; balls: Ball[] = []; trebs: Treb[] = []; arrows: Arrow[] = [];
  arrowMesh: THREE.InstancedMesh; secMarks: THREE.Mesh[] = []; hilite = -1;
  wave = -1; waveT = 0; time = 0; phaseName: 'ready' | 'battle' | 'break' | 'end' = 'ready'; breakT = 0;
  keepHp = 100; hornReady = true; won = false; insideWarned = false;
  stats = { kills: 0, lost: 0, laddersPushed: 0, breaches: 0 };
  listeners: ((ev: string, d?: unknown) => void)[] = [];
  disposed = false; private physAcc = 0; private woodMat: THREE.MeshStandardMaterial; private stoneMat: THREE.MeshStandardMaterial;
  private M = new THREE.Matrix4(); private Q = new THREE.Quaternion(); private V = new THREE.Vector3(); private Sc = new THREE.Vector3();

  constructor(canvas: HTMLCanvasElement, public quality = 1, capture = false) {
    const r = this.renderer = new THREE.WebGLRenderer({ canvas, antialias: false, powerPreference: 'high-performance', preserveDrawingBuffer: capture });
    r.setPixelRatio(Math.min(window.devicePixelRatio || 1, quality >= 2 ? 2 : 1.5));
    r.toneMapping = THREE.ACESFilmicToneMapping; r.toneMappingExposure = 0.92;
    r.shadowMap.enabled = true; r.shadowMap.type = THREE.PCFShadowMap;
    this.cam = new THREE.PerspectiveCamera(55, 1, 0.3, 2500);
    this.scene.fog = new THREE.FogExp2(new THREE.Color('#c9c0ad'), 0.0013);
    const tex = makeTextures();
    const sunDir = buildSky(this.scene, r);
    const sun = new THREE.DirectionalLight('#ffe2b8', 2.7); sun.position.copy(sunDir).multiplyScalar(200); sun.castShadow = true;
    Object.assign(sun.shadow.camera, { left: -90, right: 90, top: 90, bottom: -90, near: 10, far: 600 });
    sun.shadow.mapSize.set(2048, 2048); sun.shadow.bias = -0.0004; sun.shadow.normalBias = 0.5;
    this.scene.add(sun, sun.target, new THREE.HemisphereLight('#bcd0e6', '#5d5040', 0.55));
    buildTerrain(this.scene, tex, quality); buildTrees(this.scene, quality);
    this.stoneMat = new THREE.MeshStandardMaterial({ map: tex.stone, normalMap: tex.stoneN, roughness: 0.92, color: '#d8d0c0' });
    this.woodMat = new THREE.MeshStandardMaterial({ map: tex.wood, normalMap: tex.woodN, roughness: 0.85, color: '#b8a58a' });
    this.world = new RAPIER.World({ x: 0, y: -9.81, z: 0 });
    const g = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed());
    this.world.createCollider(RAPIER.ColliderDesc.cuboid(400, 1, 400).setTranslation(0, -1, 0).setFriction(0.9), g);
    this.buildWall(); this.buildCastle(tex);
    this.ur = new UnitRender(this.scene, this as never, true);
    this.fx = new FX(this.scene);
    const ag = new THREE.BoxGeometry(0.03, 0.03, 0.9); this.arrowMesh = new THREE.InstancedMesh(ag, new THREE.MeshBasicMaterial({ color: '#3a2a1c' }), 500); this.arrowMesh.count = 0; this.arrowMesh.frustumCulled = false; this.scene.add(this.arrowMesh);
    for (let s = 0; s < NSEC; s++) {
      const m = new THREE.Mesh(new THREE.BoxGeometry(WALL.thick + 0.4, 0.08, SEC_LEN - 3), new THREE.MeshBasicMaterial({ color: '#ffd36a', transparent: true, opacity: 0, depthWrite: false }));
      m.position.set(0, WALL.h + 0.08, secMid(s)); this.scene.add(m); this.secMarks.push(m);
    }
    this.post = new Post(r, this.scene, this.cam); this.post.setTilt(0);
    this.makeSquads();
    this.resize();
    window.addEventListener('resize', () => { if (!this.disposed) this.resize(); });
  }
  on(f: (ev: string, d?: unknown) => void) { this.listeners.push(f); }
  emit(ev: string, d?: unknown) { for (const f of this.listeners) f(ev, d); }
  alive(i: number) { return this.ai[i] !== AI.Dead && this.st[i] !== S.Dead && this.st[i] !== S.Gone && this.ai[i] !== AI.Fall; }
  dispose() { this.disposed = true; this.audio.mute(true); try { this.audio.ctx?.close(); } catch { /* */ } this.renderer.dispose(); this.renderer.forceContextLoss(); this.world.free(); }

  // ---------------- world building ----------------
  private buildWall() {
    const { rows, rowH, colW, thick } = WALL;
    const geo = new THREE.BoxGeometry(1, 1, 1);
    const total = NCOL * (rows + 1);
    this.blockMesh = new THREE.InstancedMesh(geo, this.stoneMat, total); this.blockMesh.castShadow = true; this.blockMesh.receiveShadow = true;
    this.blockMesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage); this.scene.add(this.blockMesh);
    for (let c = 0; c < NCOL; c++) {
      const z = WALL.z0 + (c + 0.5) * colW;
      for (let r = 0; r <= rows; r++) {
        const merlon = r === rows;
        const size = merlon ? new THREE.Vector3(0.6, 1.2, colW * (c % 2 ? 0.0001 : 0.98)) : new THREE.Vector3(thick, rowH, colW * 0.995);
        const pos = merlon ? new THREE.Vector3(thick / 2 - 0.3, rows * rowH + 0.6, z) : new THREE.Vector3(0, r * rowH + rowH / 2 - 0.3, z);
        // bond pattern: offset odd rows a little so the face reads as masonry, not a grid
        if (!merlon && r % 2) pos.z += 0.0;
        const i = this.bPos.length;
        this.bPos.push(pos); this.bSize.push(size); this.bCol.push(c); this.bRow.push(r); this.bHp.push(r < 3 ? 5 : 3); this.bState.push(0);
        const body = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed().setTranslation(pos.x, pos.y, pos.z).setCanSleep(true).setLinearDamping(0.1).setAngularDamping(0.3));
        this.world.createCollider(RAPIER.ColliderDesc.cuboid(size.x / 2, size.y / 2, Math.max(0.05, size.z / 2)).setDensity(2.3).setFriction(0.8), body);
        this.bBody.push(body);
        this.M.compose(pos, this.Q.identity(), size); this.blockMesh.setMatrixAt(i, this.M);
        // slight per-block tint variation
        const k = 0.85 + this.rnd() * 0.2; this.blockMesh.setColorAt(i, new THREE.Color(k, k * 0.98, k * 0.94));
      }
      this.colTop[c] = rows;
    }
  }
  private mesh(g: THREE.BufferGeometry, m: THREE.Material, x: number, y: number, z: number, ry = 0) { const o = new THREE.Mesh(g, m); o.position.set(x, y, z); o.rotation.y = ry; o.castShadow = true; o.receiveShadow = true; this.scene.add(o); return o; }
  private buildCastle(tex: ReturnType<typeof makeTextures>) {
    const roof = new THREE.MeshStandardMaterial({ map: tex.roof, roughness: 0.9, color: '#9a5a44' });
    const plaster = new THREE.MeshStandardMaterial({ color: '#d9cdb4', roughness: 0.95 });
    // towers at every section boundary (they hold the stairs and never fall in stage 1)
    for (const z of TOWERS) {
      this.mesh(new THREE.CylinderGeometry(3.6, 4.0, 13, 14), this.stoneMat, 0.4, 6.2, z);
      this.mesh(new THREE.ConeGeometry(4.5, 4.5, 14), roof, 0.4, 14.9, z);
      for (let k = 0; k < 10; k++) { const a = k / 10 * Math.PI * 2; this.mesh(new THREE.BoxGeometry(0.8, 1.1, 0.8), this.stoneMat, 0.4 + Math.cos(a) * 3.7, 13.1, z + Math.sin(a) * 3.7); }
      const b = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed().setTranslation(0.4, 6.2, z)); this.world.createCollider(RAPIER.ColliderDesc.cylinder(6.5, 3.9), b);
      // timber stair down the back of the tower
      this.mesh(new THREE.BoxGeometry(8, 0.3, 1.4), this.woodMat, -6, 4.3, z + 4.6, 0).rotation.z = 0.9;
    }
    // walkway planks + inner parapet line
    this.mesh(new THREE.BoxGeometry(0.4, 1.0, WALL.len), this.woodMat, -1.7, WALL.h - 0.3, 0);
    // keep: a big square donjon with corner turrets, the last line
    this.mesh(new THREE.BoxGeometry(18, 24, 20), this.stoneMat, KEEP.x, 11.7, 0);
    for (const [dx, dz] of [[-9, -10], [9, -10], [-9, 10], [9, 10]]) { this.mesh(new THREE.CylinderGeometry(2.4, 2.6, 28, 12), this.stoneMat, KEEP.x + dx, 13.7, dz); this.mesh(new THREE.ConeGeometry(3, 4, 12), roof, KEEP.x + dx, 29.5, dz); }
    this.mesh(new THREE.BoxGeometry(0.6, 5, 4), this.woodMat, KEEP.x + 9.2, 2.4, 0);
    // yard buildings
    const houses = [[-16, -40, 0.1], [-18, -22, -0.05], [-15, 26, 0.08], [-20, 44, 0], [-26, -50, 0.2], [-27, 36, -0.1], [-55, -28, 0], [-55, 30, 0.1]];
    for (const [hx, hz, ry] of houses) { const w = 6 + this.rnd() * 3, d = 8 + this.rnd() * 4, hh = 3.5 + this.rnd() * 1.5; this.mesh(new THREE.BoxGeometry(w, hh, d), plaster, hx, hh / 2 - 0.2, hz, ry); const rf = this.mesh(new THREE.CylinderGeometry(0.01, w * 0.62, 2.6, 4, 1), roof, hx, hh + 1.1, hz, ry + Math.PI / 4); rf.scale.set(1, 1, d / w); }
    // inner curtain closing the yard behind (simple, not destructible)
    this.mesh(new THREE.BoxGeometry(2.4, 7, 134), this.stoneMat, -64, 3.3, 0);
  }

  private makeSquads() {
    const defs: [string, T, string, number][] = [['창병 1대', T.DSpear, '🔱', 16], ['창병 2대', T.DSpear, '🔱', 16], ['석궁 1대', T.DXbow, '🏹', 14], ['석궁 2대', T.DXbow, '🏹', 14], ['검방패대', T.DSword, '🛡', 16]];
    defs.forEach(([name, type, icon, cnt], id) => {
      const sq: Squad = { id, name, type, icon, sec: -1, members: [], start: cnt };
      for (let k = 0; k < cnt; k++) {
        const i = this.spawn(type, 0, KEEP.door + 3 + (k % 4) * 1.2, -14 + id * 7 + Math.floor(k / 4) * 1.2);
        this.sq[i] = id; this.ai[i] = AI.Reserve; sq.members.push(i);
      }
      this.squads.push(sq);
    });
    // the keep's own door guard (not controllable): stops stragglers, but cannot hold a real assault
    for (let k = 0; k < 8; k++) { const i = this.spawn(T.DSword, 0, KEEP.door + 1.5, (k - 2.5) * 1.3); this.ai[i] = AI.Hold; this.sq[i] = -1; this.aux[i] = k; }
  }
  spawn(t: T, side: number, x: number, z: number) {
    let i = -1;
    for (let k = 0; k < this.n; k++) if (this.st[k] === S.Gone) { i = k; break; }
    if (i < 0) { if (this.n >= CAP) return -1; i = this.n++; }
    const hp = t === T.DSpear ? 5 : t === T.DSword ? 8 : t === T.DXbow ? 3 : t === T.Knight ? 30 : 3;
    this.type[i] = t; this.side[i] = side; this.x[i] = x; this.z[i] = z; this.y[i] = heightAt(x, z); this.hd[i] = side ? Math.PI : 0;
    this.st[i] = S.Idle; this.hp[i] = this.maxhp[i] = hp; this.deadT[i] = 0; this.pitch[i] = 0; this.atk[i] = 0; this.sick[i] = 0;
    this.lvl[i] = 0; this.lad[i] = -1; this.sq[i] = -1; this.cd[i] = this.rnd() * 1.5; this.phase[i] = this.rnd() * 6; this.aux[i] = 0; this.speedNow[i] = 0;
    return i;
  }

  // ---------------- player commands ----------------
  assign(squad: number, sec: number) {
    const sq = this.squads[squad]; if (!sq || this.phaseName === 'end') return;
    sq.sec = sec;
    const live = sq.members.filter((i) => this.alive(i));
    live.forEach((i, k) => { this.ai[i] = AI.Move; this.aux[i] = k; });
    this.emit('assign', { squad, sec });
  }
  blowHorn() {
    if (!this.hornReady || this.phaseName !== 'battle') return false;
    this.hornReady = false; this.audio.start(); this.audio.horn();
    for (let k = 0; k < 26; k++) {
      const i = this.spawn(T.Knight, 0, 6 + (k % 4) * 3.2 + this.rnd(), -150 - Math.floor(k / 4) * 5);
      if (i < 0) break; this.ai[i] = AI.Ride; this.hd[i] = Math.PI / 2;
    }
    this.emit('log', '📯 뿔나팔! 구원 기사단이 성벽 앞을 휩쓸며 사다리를 쓰러뜨린다.');
    return true;
  }
  start() { this.audio.start(); this.nextWave(); }
  private nextWave() {
    this.wave++; this.waveT = 0; this.phaseName = 'battle';
    const W = WAVES[this.wave];
    const secs = [0, 1, 2, 3, 4, 5].sort(() => this.rnd() - 0.5);
    for (let gI = 0; gI < W.groups; gI++) {
      const s = secs[gI % NSEC]; const lz = secMid(s) + (this.rnd() - 0.5) * (SEC_LEN - 6);
      const delay = gI * 4 + this.rnd() * 3; const gx = 75 + delay * 3.0 + this.rnd() * 8;
      const L = this.makeLadder(lz, this.ladders.length);
      for (let k = 0; k < W.per; k++) {
        const i = this.spawn(T.MInf, 1, gx + (k % 3) * 1.4 + this.rnd(), lz + (Math.floor(k / 3) - 2) * 1.3 + this.rnd() * 0.6);
        if (i < 0) break; this.ai[i] = AI.March; this.lad[i] = L; this.aux[i] = k;
      }
    }
    for (let k = 0; k < W.archers; k++) { const i = this.spawn(T.MInf, 1, 85 + this.rnd() * 15, (this.rnd() - 0.5) * 100); if (i < 0) break; this.ai[i] = AI.Archer; this.tx[i] = 34 + this.rnd() * 10; this.tz[i] = this.z[i] * 0.8; }
    if (W.trebs) for (const tz of [-28, 30, 2].slice(this.trebs.length, W.trebs)) this.makeTreb(96, tz);
    this.audio.drum();
    this.emit('wave', this.wave); this.emit('log', W.note);
  }
  private makeLadder(z: number, group: number) {
    const g = new THREE.Group();
    const len = 10.6;
    for (const s of [-0.32, 0.32]) { const rail = new THREE.Mesh(new THREE.BoxGeometry(0.1, len, 0.1), this.woodMat); rail.position.set(0, len / 2, s); rail.castShadow = true; g.add(rail); }
    for (let k = 0; k < 14; k++) { const rung = new THREE.Mesh(new THREE.BoxGeometry(0.06, 0.06, 0.7), this.woodMat); rung.position.set(0, 0.5 + k * 0.72, 0); g.add(rung); }
    this.scene.add(g);
    this.ladders.push({ z, foot: 3.6, state: 'carried', t: 0, push: 0, group, mesh: g, tilt: Math.PI / 2, nextClimb: 0, climbers: 0 });
    return this.ladders.length - 1;
  }
  private makeTreb(x: number, z: number) {
    const base = new THREE.Group(); base.position.set(x, heightAt(x, z), z); base.rotation.y = Math.PI;
    const m = this.woodMat;
    const add = (g: THREE.BufferGeometry, px: number, py: number, pz: number, rz = 0) => { const o = new THREE.Mesh(g, m); o.position.set(px, py, pz); o.rotation.z = rz; o.castShadow = true; base.add(o); return o; };
    add(new THREE.BoxGeometry(7, 0.5, 4), 0, 0.4, 0);
    for (const s of [-1.5, 1.5]) { add(new THREE.BoxGeometry(0.5, 7, 0.5), -1.2, 3.6, s, 0.25); add(new THREE.BoxGeometry(0.5, 7, 0.5), 1.2, 3.6, s, -0.25); }
    const arm = new THREE.Group(); arm.position.set(0, 6.8, 0); base.add(arm);
    const beam = new THREE.Mesh(new THREE.BoxGeometry(11, 0.35, 0.35), m); beam.position.x = 2.5; beam.castShadow = true; arm.add(beam);
    const cw = new THREE.Mesh(new THREE.BoxGeometry(1.6, 1.8, 1.6), m); cw.position.set(-2.7, -1, 0); arm.add(cw);
    arm.rotation.z = -0.7;
    this.scene.add(base);
    this.trebs.push({ x, z, cd: 6 + this.rnd() * 4, arm, swing: 0, target: -1, warn: 0, alive: true });
  }

  // ---------------- wall queries ----------------
  wallIntact(z: number) { return this.colTop[colOf(z)] >= WALL.rows; }
  breachAt(z: number) { return this.colTop[colOf(z)] <= 2; }
  /** can a unit on the wall walk from z0 to z1 without crossing a gap */
  spanClear(z0: number, z1: number) { const a = colOf(Math.min(z0, z1)), b = colOf(Math.max(z0, z1)); for (let c = a; c <= b; c++) if (this.colTop[c] < WALL.rows) return false; return true; }
  sectionBreach(s: number) { for (let c = s * 10; c < s * 10 + 10; c++) if (this.colTop[c] <= 2) return WALL.z0 + (c + 0.5) * WALL.colW; return null; }
  sectionDamage(s: number) { let lost = 0; for (let c = s * 10; c < s * 10 + 10; c++) lost += WALL.rows - this.colTop[c]; return lost / (10 * WALL.rows); }
  secDefenders(s: number) { let n = 0; for (let i = 0; i < this.n; i++) if (this.side[i] === 0 && this.alive(i) && this.lvl[i] === 1 && secOf(this.z[i]) === s) n++; return n; }
  secThreat(s: number) { let lad = 0; for (const L of this.ladders) if ((L.state === 'up' || L.state === 'raising') && secOf(L.z) === s) lad++; let onWall = 0; for (let i = 0; i < this.n; i++) if (this.side[i] === 1 && this.alive(i) && this.lvl[i] === 1 && secOf(this.z[i]) === s) onWall++; return { lad, onWall }; }
  enemiesLeft() { let n = 0; for (let i = 0; i < this.n; i++) if (this.side[i] === 1 && this.alive(i) && this.ai[i] !== AI.Archer) n++; return n; }

  // ---------------- damage ----------------
  private hurt(i: number, d: number, fromX = 0, fling = false) {
    if (!this.alive(i)) return;
    this.hp[i] -= d;
    this.fx.emit(this.x[i], this.y[i] + 1.3, this.z[i], (this.rnd() - 0.5) * 2, 1.5, (this.rnd() - 0.5) * 2, 0.5, 0.22, 0.3, 0.55, 0.06, 0.04, 1);
    if (this.hp[i] > 0) return;
    if (this.side[i] === 1) this.stats.kills++; else this.stats.lost++;
    if (this.lvl[i] === 1 || this.ai[i] === AI.Climb || fling) this.fall(i, fromX > this.x[i] ? -1 : 1, fling ? 6 : 1.5);
    else this.die(i);
  }
  private die(i: number) { this.ai[i] = AI.Dead; this.st[i] = S.Dead; this.deadT[i] = 0; this.pitch[i] = (this.rnd() < 0.5 ? -1 : 1) * 1.5; this.y[i] = heightAt(this.x[i], this.z[i]); this.atk[i] = 0; this.speedNow[i] = 0; }
  /** knock a soldier off the wall or a ladder: real ballistic fall, then a body on the ground */
  private fall(i: number, dir: number, power: number) {
    this.ai[i] = AI.Fall; this.st[i] = S.Ragdoll; this.lvl[i] = 0;
    this.vx[i] = dir * (1 + this.rnd() * power); this.vy[i] = 1.5 + this.rnd() * power * 0.5; this.vz[i] = (this.rnd() - 0.5) * 2;
  }

  private hitWall(p: THREE.Vector3) {
    const R = 3.0; let removed = 0;
    for (let j = 0; j < this.bPos.length; j++) {
      if (this.bState[j]) continue;
      const d = this.bPos[j].distanceTo(p); if (d > R) continue;
      this.bHp[j] -= (R - d) * 1.5 + 0.6;
      if (this.bHp[j] <= 0) { this.detach(j, p); removed++; }
    }
    // everything above a removed block loses support
    for (let c = 0; c < NCOL; c++) {
      let top = 0; while (top < WALL.rows && this.bState[c * (WALL.rows + 1) + top] === 0) top++;
      if (top < this.colTop[c]) { for (let r = top + 1; r <= WALL.rows; r++) { const j = c * (WALL.rows + 1) + r; if (!this.bState[j]) this.detach(j, p, 0.5); } }
      const was = this.colTop[c]; this.colTop[c] = top;
      if (was > 2 && top <= 2) { this.stats.breaches++; this.emit('log', `⚠ ${SEC_NAMES[Math.floor(c / 10)]} 구간 성벽이 무너졌다! 돌파구를 검방패대로 막으세요.`); this.emit('breach', Math.floor(c / 10)); }
    }
    this.fx.dust(p.x, p.y, p.z, 40); this.audio.thud(Math.abs(p.z - this.camZ) + 20, true); this.camShake = Math.max(this.camShake, 0.7);
    // soldiers on the wall near the hit are thrown off; those standing on a now-missing walkway fall
    for (let i = 0; i < this.n; i++) {
      if (!this.alive(i) || this.lvl[i] !== 1) continue;
      const dz = Math.abs(this.z[i] - p.z);
      if (dz < 3.2) { if (this.side[i] === 0) this.stats.lost++; else this.stats.kills++; this.hp[i] = 0; this.fall(i, -1, 5); }
    }
    return removed;
  }
  private detach(j: number, from: THREE.Vector3, k = 1) {
    this.bState[j] = 1; const b = this.bBody[j];
    b.setBodyType(RAPIER.RigidBodyType.Dynamic, true);
    const p = this.bPos[j]; const dx = p.x - from.x - 1.2, dy = p.y - from.y + 1, dz = p.z - from.z;
    const m = b.mass() * k * (2.5 + this.rnd() * 3);
    b.applyImpulse({ x: dx * m * 0.6 - m * 0.8, y: dy * m * 0.3 + m * 0.4, z: dz * m * 0.4 }, true);
    b.applyTorqueImpulse({ x: (this.rnd() - 0.5) * m, y: (this.rnd() - 0.5) * m, z: (this.rnd() - 0.5) * m }, true);
  }

  // ---------------- simulation ----------------
  update(dt: number) {
    if (this.disposed) return;
    this.time += dt;
    if (this.phaseName === 'battle' || this.phaseName === 'break') this.waveT += dt;
    this.physAcc += dt; let steps = 0;
    while (this.physAcc >= 1 / 60 && steps < 3) { this.world.step(); this.physAcc -= 1 / 60; steps++; }
    if (steps === 3) this.physAcc = 0;
    this.stepTrebs(dt); this.stepBalls(dt); this.stepLadders(dt); this.stepArrows(dt);
    for (let i = 0; i < this.n; i++) this.stepUnit(i, dt);
    this.fx.step(dt);
    // wave flow
    if (this.phaseName === 'battle') {
      let left = this.enemiesLeft();
      // a few stragglers left: they lose heart and run (prevents stalls on cut-off wall spans or dropped ladders)
      if (left > 0 && left <= 4 && this.waveT > 50) { for (let i = 0; i < this.n; i++) if (this.side[i] === 1 && this.alive(i) && this.ai[i] !== AI.Archer && this.ai[i] !== AI.Door && this.ai[i] !== AI.Yard) { if (this.lvl[i] === 1 || this.ai[i] === AI.Climb) { this.hp[i] = 0; this.fall(i, 1, 2); } else this.st[i] = S.Gone; } left = this.enemiesLeft(); }
      if (left === 0 && this.waveT > 10) {
        for (let i = 0; i < this.n; i++) if (this.side[i] === 1 && this.ai[i] === AI.Archer) { this.ai[i] = AI.March; this.tx[i] = 200; this.lad[i] = -2; }
        if (this.wave >= WAVES.length - 1) this.finish(true);
        else { this.phaseName = 'break'; this.breakT = 9; this.emit('log', '적이 물러난다. 잠시 숨을 돌린다… 부대를 다시 배치하세요.'); this.emit('break', this.wave); }
      }
    } else if (this.phaseName === 'break') { this.breakT -= dt; if (this.breakT <= 0) this.nextWave(); }
    if (this.keepHp <= 0 && this.phaseName !== 'end') this.finish(false);
    // battle noise follows the amount of fighting
    let fighting = 0; for (let i = 0; i < this.n; i++) if (this.atk[i] > 0) fighting++;
    this.audio.setDin(fighting * 0.012);
  }
  private finish(win: boolean) { this.phaseName = 'end'; this.won = win; this.emit('end', win); }

  private stepTrebs(dt: number) {
    for (const t of this.trebs) {
      if (!t.alive) continue;
      t.arm.rotation.z += (t.swing > 0 ? 1.6 : -0.7 - t.arm.rotation.z) * Math.min(1, dt * (t.swing > 0 ? 6 : 1.2));
      if (t.swing > 0) t.swing -= dt;
      if (this.phaseName !== 'battle') continue;
      t.cd -= dt;
      if (t.target < 0 && t.cd < 4) { // pick a target and warn the player first
        const s = Math.floor(this.rnd() * NSEC); t.target = secMid(s) + (this.rnd() - 0.5) * (SEC_LEN - 6); t.warn = 4;
        this.emit('warn', s);
      }
      if (t.target >= 0 && t.cd <= 0) {
        t.swing = 0.6; t.cd = 13 + this.rnd() * 5;
        const target = new THREE.Vector3(WALL.thick / 2, 2 + this.rnd() * 5.5, t.target);
        const p = new THREE.Vector3(t.x - 4, 12, t.z); const T = 3.2;
        const v = target.clone().sub(p).divideScalar(T); v.y = (target.y - p.y + 0.5 * 9.81 * T * T) / T;
        const mesh = new THREE.Mesh(new THREE.IcosahedronGeometry(0.75, 1), this.stoneMat); mesh.castShadow = true; this.scene.add(mesh);
        this.balls.push({ p, v, mesh, target, t: T });
        this.audio.thud(120, false); t.target = -1;
      }
    }
  }
  private stepBalls(dt: number) {
    for (let k = this.balls.length - 1; k >= 0; k--) {
      const b = this.balls[k]; b.t -= dt;
      b.v.y -= 9.81 * dt; b.p.addScaledVector(b.v, dt); b.mesh.position.copy(b.p); b.mesh.rotation.x += dt * 4;
      if (b.t <= 0) {
        if (this.wallIntact(b.target.z) || this.colTop[colOf(b.target.z)] * WALL.rowH > b.target.y - 1) this.hitWall(b.target);
        else { this.fx.dust(b.p.x, b.p.y, b.p.z, 20); }
        // the stone keeps tumbling as a physics body
        const body = this.world.createRigidBody(RAPIER.RigidBodyDesc.dynamic().setTranslation(b.p.x + 0.8, b.p.y, b.p.z).setLinvel(-4, 1, 0));
        this.world.createCollider(RAPIER.ColliderDesc.ball(0.75).setDensity(2.5), body);
        const mesh = b.mesh; const sync = () => { if (this.disposed) return; const t = body.translation(), r = body.rotation(); mesh.position.set(t.x, t.y, t.z); mesh.quaternion.set(r.x, r.y, r.z, r.w); if (!body.isSleeping()) requestAnimationFrame(sync); };
        sync(); this.balls.splice(k, 1);
      }
    }
  }
  private stepLadders(dt: number) {
    for (let li = 0; li < this.ladders.length; li++) {
      const L = this.ladders[li];
      if (L.state === 'carried') {
        // carried by its group: follow the front man
        let fx = 1e9, fz = L.z, alive = 0;
        for (let i = 0; i < this.n; i++) if (this.lad[i] === li && this.alive(i)) { alive++; if (this.x[i] < fx) { fx = this.x[i]; fz = this.z[i]; } }
        if (!alive) { L.state = 'down'; L.mesh.position.set(fx < 1e8 ? fx : 120, 0.2, fz); L.mesh.rotation.set(0, 0, Math.PI / 2); continue; }
        L.mesh.position.set(fx + 0.5, heightAt(fx, fz) + 1.3, fz); L.mesh.rotation.set(0, 0, -Math.PI / 2 + 0.05);
        if (fx < L.foot + 3.5) { L.state = 'raising'; L.t = 0; L.tilt = Math.PI / 2; }
      } else if (L.state === 'raising') {
        L.t += dt; L.tilt = Math.PI / 2 - Math.min(1, L.t / 1.6) * (Math.PI / 2 - 0.23);
        if (L.t >= 1.6) { L.state = 'up'; L.push = 0; L.nextClimb = 0; }
      } else if (L.state === 'up') {
        if (!this.wallIntact(L.z) && this.colTop[colOf(L.z)] < WALL.rows - 1) { this.topple(li); continue; }
        // spearmen on the wall next to the ladder shove it off with their poles
        let pushers = 0;
        for (let i = 0; i < this.n; i++) if (this.side[i] === 0 && this.type[i] === T.DSpear && this.alive(i) && this.lvl[i] === 1 && this.ai[i] !== AI.Fight && Math.abs(this.z[i] - L.z) < 3) { pushers++; this.atk[i] = 0.3; this.hd[i] = 0; }
        L.push = pushers ? L.push + dt * Math.min(3, pushers) : Math.max(0, L.push - dt * 0.5);
        L.tilt = 0.23 + Math.min(0.12, L.push * 0.03) + Math.sin(this.time * 9) * (pushers ? 0.012 : 0);
        if (L.push > 3.2 + L.climbers * 0.6) { this.topple(li); this.stats.laddersPushed++; continue; }
      } else if (L.state === 'falling') {
        L.t += dt; L.tilt = Math.min(Math.PI / 2 - 0.05, L.tilt + dt * (0.6 + L.t * 3));
        if (L.tilt >= Math.PI / 2 - 0.05) { L.state = 'down'; L.t = 0; }
      } else if (L.state === 'down') {
        // survivors of the group pick it up and try again
        L.t += dt;
        let alive = 0; for (let i = 0; i < this.n; i++) if (this.lad[i] === li && this.alive(i) && this.ai[i] === AI.Wait) alive++;
        if (alive >= 3 && L.t > 5 && this.phaseName === 'battle') { L.state = 'raising'; L.t = 0; }
      }
      if (L.state !== 'carried') { L.mesh.position.set(L.foot, heightAt(L.foot, L.z), L.z); L.mesh.rotation.set(0, 0, L.tilt); }
    }
  }
  private topple(li: number) {
    const L = this.ladders[li]; L.state = 'falling'; L.t = 0;
    for (let i = 0; i < this.n; i++) if (this.lad[i] === li && this.ai[i] === AI.Climb) { this.hp[i] = 0; this.stats.kills++; this.fall(i, 1, 3); }
    this.audio.thud(Math.abs(L.z - this.camZ) + 25, false);
    this.emit('push', secOf(L.z));
  }
  private ladderTop(L: Ladder, f: number) { const len = 10.6 * f; return [L.foot - Math.sin(L.tilt) * len, heightAt(L.foot, L.z) + Math.cos(L.tilt) * len]; }

  private stepArrows(dt: number) {
    let k = 0;
    for (let a = this.arrows.length - 1; a >= 0; a--) {
      const A = this.arrows[a]; A.t += dt; const f = A.t / A.dur;
      if (f >= 1) {
        if (A.hit && this.alive(A.target)) this.hurt(A.target, A.dmg, A.a.x);
        this.arrows.splice(a, 1); continue;
      }
      if (k >= 500) continue;
      this.V.lerpVectors(A.a, A.b, f); this.V.y += Math.sin(f * Math.PI) * A.dur * 3.5;
      const nf = Math.min(1, f + 0.02); const nx = A.a.x + (A.b.x - A.a.x) * nf, ny = A.a.y + (A.b.y - A.a.y) * nf + Math.sin(nf * Math.PI) * A.dur * 3.5, nz = A.a.z + (A.b.z - A.a.z) * nf;
      this.M.lookAt(this.V, new THREE.Vector3(nx, ny, nz), THREE.Object3D.DEFAULT_UP); this.M.setPosition(this.V);
      this.arrowMesh.setMatrixAt(k++, this.M);
    }
    this.arrowMesh.count = k; this.arrowMesh.instanceMatrix.needsUpdate = true;
  }
  private shoot(i: number, j: number, hitP: number, dmg: number) {
    const a = new THREE.Vector3(this.x[i], this.y[i] + 1.5, this.z[i]); const b = new THREE.Vector3(this.x[j], this.y[j] + 1.1, this.z[j]);
    const hit = this.rnd() < hitP; if (!hit) { b.x += (this.rnd() - 0.5) * 4; b.z += (this.rnd() - 0.5) * 4; b.y = heightAt(b.x, b.z) + (this.lvl[j] ? WALL.h : 0); }
    this.arrows.push({ a, b, t: 0, dur: Math.max(0.4, a.distanceTo(b) / 48), target: j, hit, dmg });
    this.atk[i] = 0.4; this.hd[i] = Math.atan2(b.z - a.z, b.x - a.x);
  }

  /** move toward (gx,gz) on the current level; returns true when arrived */
  private walk(i: number, gx: number, gz: number, speed: number, dt: number) {
    const dx = gx - this.x[i], dz = gz - this.z[i]; const d = Math.hypot(dx, dz);
    if (d < 0.3) { this.speedNow[i] = 0; return true; }
    const s = Math.min(d, speed * dt);
    let nx = this.x[i] + dx / d * s, nz = this.z[i] + dz / d * s;
    // the curtain wall is solid unless breached: ground units cannot pass through it
    if (this.lvl[i] === 0 && nx < 2.4 && nx > -2.4 && Math.abs(nz) < WALL.len / 2 && !this.breachAt(nz)) {
      nx = this.x[i] > 0 ? 2.4 : -2.4;
    }
    for (const tz of TOWERS) { const ddx = nx - 0.4, ddz = nz - tz; const r = Math.hypot(ddx, ddz); if (this.lvl[i] === 0 && r < 4.3) { nx = 0.4 + ddx / r * 4.3; nz = tz + ddz / r * 4.3; } }
    this.x[i] = nx; this.z[i] = nz; this.hd[i] = Math.atan2(dz, dx); this.speedNow[i] = speed; this.phase[i] += dt * speed * 3.2;
    this.y[i] = this.lvl[i] ? WALL.h : (Math.abs(nx) < 3 && this.breachAt(nz) ? this.colTop[colOf(nz)] * WALL.rowH * 0.8 : heightAt(nx, nz));
    if (this.st[i] !== S.Climb) this.st[i] = S.Move;
    return false;
  }
  private nearest(i: number, side: number, maxD: number, lvl: number) {
    let best = -1, bd = maxD * maxD;
    for (let j = 0; j < this.n; j++) {
      if (this.side[j] !== side || !this.alive(j) || this.lvl[j] !== lvl || this.ai[j] === AI.Climb || this.ai[j] === AI.Reserve) continue;
      const dx = this.x[j] - this.x[i], dz = this.z[j] - this.z[i]; const d = dx * dx + dz * dz;
      if (d < bd) { bd = d; best = j; }
    }
    return best;
  }
  private melee(i: number, j: number, dt: number, dmg: number) {
    const d = Math.hypot(this.x[j] - this.x[i], this.z[j] - this.z[i]);
    this.hd[i] = Math.atan2(this.z[j] - this.z[i], this.x[j] - this.x[i]);
    if (d > 1.3) { if (this.lvl[i] === 1) this.walk(i, WALK_X, this.z[j] - Math.sign(this.z[j] - this.z[i]) * 1.0, 2.6, dt); else this.walk(i, this.x[j], this.z[j], 2.8, dt); return; }
    this.speedNow[i] = 0; this.st[i] = this.lvl[i] ? S.Wall : S.Idle;
    if (this.cd[i] <= 0) { this.cd[i] = 0.9 + this.rnd() * 0.4; this.atk[i] = 0.45; if (this.rnd() < 0.62) { this.hurt(j, dmg, this.x[i]); this.fx.spark(this.x[j], this.y[j] + 1.3, this.z[j]); } }
  }

  private stepUnit(i: number, dt: number) {
    if (this.st[i] === S.Gone) return;
    if (this.atk[i] > 0) this.atk[i] -= dt;
    this.cd[i] -= dt;
    const a = this.ai[i];
    if (a === AI.Dead) { this.deadT[i] += dt; if (this.deadT[i] > 90) this.st[i] = S.Gone; return; }
    if (a === AI.Fall) {
      this.vy[i] -= 9.81 * dt; this.x[i] += this.vx[i] * dt; this.y[i] += this.vy[i] * dt; this.z[i] += this.vz[i] * dt;
      this.pitch[i] += dt * 3 * Math.sign(this.vx[i] || 1);
      // falling bodies hit whoever is standing below
      const g = heightAt(this.x[i], this.z[i]); if (this.y[i] <= g) { this.y[i] = g; this.fx.dust(this.x[i], g, this.z[i], 2); this.die(i); this.pitch[i] = Math.sign(this.pitch[i] || 1) * 1.5; }
      return;
    }
    const t = this.type[i];
    if (this.side[i] === 0) this.defender(i, t, dt); else this.enemy(i, dt);
  }

  private defender(i: number, t: number, dt: number) {
    const a = this.ai[i];
    if (a === AI.Reserve) { this.st[i] = S.Idle; this.speedNow[i] = 0; this.hd[i] = 0; return; }
    if (a === AI.Ride) { // relief knights sweep the foot of the wall
      this.lvl[i] = 0; this.walk(i, this.x[i], this.z[i] + 30, 12, dt); this.st[i] = S.Charge;
      for (let j = 0; j < this.n; j++) if (this.side[j] === 1 && this.alive(j) && this.lvl[j] === 0 && this.ai[j] !== AI.Climb && Math.abs(this.x[j] - this.x[i]) < 2.2 && Math.abs(this.z[j] - this.z[i]) < 2.2) { this.hp[j] = 0; this.stats.kills++; this.fall(j, 1, 4); }
      for (let li = 0; li < this.ladders.length; li++) { const L = this.ladders[li]; if ((L.state === 'up' || L.state === 'raising') && Math.abs(L.z - this.z[i]) < 2.5 && this.x[i] < 12) this.topple(li); }
      if (this.z[i] > 160) this.st[i] = S.Gone;
      return;
    }
    if (this.sq[i] < 0) { // door guard
      const foe = this.nearest(i, 1, 9, 0);
      if (foe >= 0) { this.melee(i, foe, dt, 2); return; }
      if (this.walk(i, KEEP.door + 1.5, (this.aux[i] - 2.5) * 1.3, 2.5, dt)) { this.st[i] = S.Idle; this.hd[i] = 0; }
      return;
    }
    const sq = this.squads[this.sq[i]]; if (!sq || sq.sec < 0) return;
    const melee = t !== T.DXbow;
    if (sq.sec === KEEP_SEC) { // guard the keep door: hunt anything inside the walls
      if (this.lvl[i] === 1) { sq.sec = KEEP_SEC; }
      else {
        const foe = this.nearest(i, 1, 30, 0);
        if (foe >= 0 && this.x[foe] < -1) { this.ai[i] = AI.Fight; if (melee || Math.hypot(this.x[foe] - this.x[i], this.z[foe] - this.z[i]) < 1.6) this.melee(i, foe, dt, t === T.DSword ? 2 : 1.4); else if (this.cd[i] <= 0) { this.cd[i] = 1.8; this.shoot(i, foe, 0.5, 2); } return; }
        const k = this.aux[i]; const a = ((k + 0.5) / sq.members.length - 0.5) * 2.4;
        if (this.walk(i, KEEP.door + 3 + Math.cos(a) * 4, Math.sin(a) * 6, 2.8, dt)) { this.ai[i] = AI.Hold; this.st[i] = S.Idle; this.hd[i] = 0; }
        return;
      }
    }
    const breach = sq.sec === KEEP_SEC ? -999 : melee ? this.sectionBreach(sq.sec) : null;
    // where this soldier should stand
    const k = this.aux[i]; const cnt = sq.members.length;
    const wantLvl = breach !== null ? 0 : 1;
    const gz = breach === -999 ? 0 : breach !== null ? breach + ((k % 6) - 2.5) * 0.9 : secMid(sq.sec) + ((k + 0.5) / cnt - 0.5) * (SEC_LEN - 4);
    const gx = breach !== null ? -3.2 - Math.floor(k / 6) * 1.1 : t === T.DXbow ? 0.45 : WALK_X;
    // fight first: anyone within reach on my level
    if (this.lvl[i] === wantLvl || a === AI.Hold || a === AI.Fight) {
      const foe = this.nearest(i, 1, this.lvl[i] ? 7 : 8, this.lvl[i]);
      if (foe >= 0 && (this.lvl[i] === 0 || this.spanClear(this.z[i], this.z[foe]))) {
        if (melee || Math.hypot(this.x[foe] - this.x[i], this.z[foe] - this.z[i]) < 1.6) { this.ai[i] = AI.Fight; this.melee(i, foe, dt, t === T.DSword ? 2 : 1.4); return; }
      }
      // spearmen also stab the man at the top of a ladder
      if (melee && this.lvl[i] === 1) for (let j = 0; j < this.n; j++) if (this.ai[j] === AI.Climb && this.aux[j] > 0.82 && Math.abs(this.z[j] - this.z[i]) < 1.8 && this.cd[i] <= 0) { this.cd[i] = 1.1; this.atk[i] = 0.45; if (this.rnd() < 0.55) this.hurt(j, 3, this.x[i]); break; }
    }
    if (a === AI.Fight) this.ai[i] = AI.Move;
    // archers loose at the nearest enemy outside the wall
    if (t === T.DXbow && this.lvl[i] === 1 && this.cd[i] <= 0) {
      let best = -1, bd = 80 * 80;
      for (let j = 0; j < this.n; j++) { if (this.side[j] !== 1 || !this.alive(j) || this.x[j] < 1.5) continue; const dx = this.x[j] - this.x[i], dz = (this.z[j] - this.z[i]) * 1.6; const d = dx * dx + dz * dz; if (d < bd) { bd = d; best = j; } }
      if (best >= 0) { this.cd[i] = 2.0 + this.rnd() * 0.8; this.shoot(i, best, this.ai[best] === AI.Climb ? 0.45 : 0.26, 2); }
    }
    // travel: ground <-> wall only through the tower stairs
    if (this.lvl[i] !== wantLvl || (this.lvl[i] === 1 && !this.spanClear(this.z[i], gz))) {
      const towers = TOWERS.filter((tz) => this.lvl[i] === 0 || this.spanClear(this.z[i], tz + Math.sign(this.z[i] - tz) * 3.5));
      if (!towers.length) { this.st[i] = this.lvl[i] ? S.Wall : S.Idle; this.speedNow[i] = 0; return; }
      // pick the tower that minimises the trip to the goal
      let bt = towers[0], bc = 1e9; for (const tz of towers) { const c = Math.abs(this.z[i] - tz) + Math.abs(tz - gz); if (c < bc) { bc = c; bt = tz; } }
      const side = gz >= bt ? 1 : -1;
      if (this.lvl[i] === 1) {
        if (this.walk(i, WALK_X, bt + side * 4.2, 2.6, dt) || Math.abs(this.z[i] - bt) < 4.6) { this.lvl[i] = 0; this.x[i] = -5.5; this.z[i] = bt + 5.5; this.y[i] = heightAt(this.x[i], this.z[i]); }
      } else {
        if (this.walk(i, -5.5, bt + 5.5, 3.0, dt)) { this.lvl[i] = 1; this.x[i] = WALK_X; this.z[i] = bt + side * 4.4; this.y[i] = WALL.h; }
      }
      this.ai[i] = AI.Move; return;
    }
    if (this.walk(i, gx, gz, this.lvl[i] ? 2.4 : 2.8, dt)) {
      this.ai[i] = AI.Hold; this.hd[i] = 0;
      this.st[i] = t === T.DXbow && this.lvl[i] ? S.Slot : this.lvl[i] ? S.Wall : S.Idle;
    }
  }

  private enemy(i: number, dt: number) {
    const a = this.ai[i]; const li = this.lad[i]; const L = li >= 0 ? this.ladders[li] : null;
    if (a === AI.Archer) {
      if (this.phaseName !== 'battle') return;
      if (!this.walk(i, this.tx[i], this.tz[i], 2.6, dt)) return;
      this.hd[i] = Math.PI; this.st[i] = S.Idle;
      if (this.cd[i] <= 0) {
        this.cd[i] = 3.2 + this.rnd() * 1.5;
        let best = -1, bd = 75 * 75;
        for (let j = 0; j < this.n; j++) { if (this.side[j] !== 0 || !this.alive(j) || this.lvl[j] !== 1) continue; const d = (this.x[j] - this.x[i]) ** 2 + (this.z[j] - this.z[i]) ** 2; if (d < bd) { bd = d; best = j; } }
        if (best >= 0) this.shoot(i, best, 0.2, 1);
      }
      return;
    }
    if (a === AI.March) {
      if (li === -2) { if (this.walk(i, 220, this.z[i], 3, dt)) this.st[i] = S.Gone; return; }
      // breach in my target section? go for it instead of the ladder
      const bz = L ? this.sectionBreach(secOf(L.z)) : null;
      if (bz !== null) { if (this.walk(i, -6, bz + (this.aux[i] % 5 - 2) * 0.8, 3.0, dt)) { this.ai[i] = AI.Yard; if (!this.insideWarned) { this.insideWarned = true; this.emit('log', '🔥 돌파구로 적이 들어왔다! 부대를 「성채」로 보내 문을 지키세요.'); } } return; }
      const tz = L ? L.z + ((this.aux[i] % 4) - 1.5) * 1.1 : this.z[i];
      const tx = L && L.state !== 'carried' ? L.foot + 2 + Math.floor(this.aux[i] / 4) * 1.2 : 2.6;
      if (this.walk(i, tx, tz, 3.0, dt) && L && L.state !== 'carried') this.ai[i] = AI.Wait;
      return;
    }
    if (a === AI.Wait) {
      this.st[i] = S.Idle; this.speedNow[i] = 0; this.hd[i] = Math.PI;
      if (!L) return;
      const bz = this.sectionBreach(secOf(L.z)); if (bz !== null) { this.ai[i] = AI.March; return; }
      if (L.state === 'up' && L.nextClimb <= this.time && L.climbers < 4) { L.nextClimb = this.time + 1.4; L.climbers++; this.ai[i] = AI.Climb; this.aux[i] = 0; this.st[i] = S.Climb; }
      return;
    }
    if (a === AI.Climb) {
      if (!L || L.state !== 'up') { this.ai[i] = AI.Wait; return; }
      this.aux[i] += dt / 5.5;
      const [lx, ly] = this.ladderTop(L, Math.min(1, this.aux[i]));
      this.x[i] = lx + 0.35; this.y[i] = ly - 0.9; this.z[i] = L.z; this.hd[i] = Math.PI; this.phase[i] += dt * 5; this.st[i] = S.Climb;
      if (this.aux[i] >= 1) { L.climbers--; this.ai[i] = AI.OnWall; this.lvl[i] = 1; this.x[i] = WALK_X; this.y[i] = WALL.h; this.st[i] = S.Wall; this.emit('climb', secOf(L.z)); }
      return;
    }
    if (a === AI.OnWall) {
      const foe = this.nearest(i, 0, 8, 1);
      if (foe >= 0 && this.spanClear(this.z[i], this.z[foe])) { this.melee(i, foe, dt, 1); return; }
      // nobody here: run along the wall to the nearest tower stair and down into the yard
      let bt = 1e9; for (const tz of TOWERS) if (this.spanClear(this.z[i], tz + Math.sign(this.z[i] - tz) * 3.5) && Math.abs(tz - this.z[i]) < Math.abs(bt - this.z[i])) bt = tz;
      if (bt > 1e8) { this.st[i] = S.Wall; return; }
      const s = this.z[i] >= bt ? 1 : -1;
      if (this.walk(i, WALK_X, bt + s * 4.2, 3.0, dt) || Math.abs(this.z[i] - bt) < 4.6) { this.lvl[i] = 0; this.x[i] = -5.5; this.z[i] = bt + 5.5 * s; this.y[i] = heightAt(this.x[i], this.z[i]); this.ai[i] = AI.Yard; if (!this.insideWarned) { this.insideWarned = true; this.emit('log', '🔥 적이 성 안으로 들어왔다! 부대를 「성채」로 끌어다 놓아 문을 지키세요.'); } this.emit('inside', secOf(bt)); }
      return;
    }
    if (a === AI.Yard || a === AI.Door) {
      const foe = this.nearest(i, 0, 6, 0);
      if (foe >= 0) { this.melee(i, foe, dt, 1); return; }
      if (this.walk(i, KEEP.door + 0.6, ((this.aux[i] * 7.3) % 8) - 4, 3.2, dt) || this.x[i] < KEEP.door + 1.5) {
        this.ai[i] = AI.Door; this.st[i] = S.Idle; this.hd[i] = Math.PI;
        if (this.cd[i] <= 0) { this.cd[i] = 1.0; this.atk[i] = 0.45; this.keepHp -= 0.13; this.audio.thud(40, false); }
      }
    }
  }

  // ---------------- camera + render ----------------
  resize() {
    const w = innerWidth, h = innerHeight; this.renderer.setSize(w, h, false); this.post.setSize(w, h, this.renderer.getPixelRatio());
    this.cam.aspect = w / h; this.cam.fov = w < h ? 70 : 50; this.cam.updateProjectionMatrix(); this.fx.setScale(h);
  }
  camTargets() {
    const z = clamp(this.camZ, -50, 50), k = clamp(this.camZoom, 0, 1);
    // look along the wall from behind one shoulder: the wall recedes up the screen, the field is on the right,
    // the yard on the left. This fits a long wall into a portrait phone. k=0 close, k=1 high overview.
    // portrait-first: the wall runs across the screen, the enemy comes down from the top, the yard is below
    // from above the attackers' side: ladders, climbers, falling men and the wall face are all in view
    const pos = new THREE.Vector3(26 + 30 * k, 18 + 26 * k, z);
    const look = new THREE.Vector3(-3 - 4 * k, 3, z);
    return { pos, look };
  }
  render(dt: number) {
    const { pos, look } = this.camTargets();
    const f = 1 - Math.exp(-dt * 5); this.camCur.lerp(pos, this.camCur.lengthSq() ? f : 1); this.lookCur.lerp(look, this.lookCur.lengthSq() ? f : 1);
    this.camShake = Math.max(0, this.camShake - dt * 1.5);
    const sh = this.camShake * this.camShake * 0.6;
    this.cam.position.set(this.camCur.x + (Math.random() - 0.5) * sh, this.camCur.y + (Math.random() - 0.5) * sh, this.camCur.z + (Math.random() - 0.5) * sh);
    this.cam.lookAt(this.lookCur);
    // wall blocks follow their physics bodies once loose
    for (let j = 0; j < this.bPos.length; j++) {
      if (this.bState[j] !== 1) continue;
      const b = this.bBody[j]; const t = b.translation(), r = b.rotation();
      this.M.compose(this.V.set(t.x, t.y, t.z), this.Q.set(r.x, r.y, r.z, r.w), this.Sc.copy(this.bSize[j])); this.blockMesh.setMatrixAt(j, this.M);
      if (b.isSleeping()) this.bState[j] = 2;
    }
    this.blockMesh.instanceMatrix.needsUpdate = true;
    for (let s = 0; s < NSEC; s++) {
      const m = this.secMarks[s].material as THREE.MeshBasicMaterial;
      const warn = this.trebs.some((t) => t.target >= 0 && secOf(t.target) === s);
      m.color.set(warn ? '#ff3b2f' : '#ffd36a');
      m.opacity = this.hilite === s ? 0.55 : warn ? 0.3 + 0.3 * Math.sin(this.time * 10) : 0;
    }
    this.ur.render(this.time, this.cam.position);
    this.post.render();
  }
  project(x: number, y: number, z: number) { const v = this.V.set(x, y, z).project(this.cam); return { x: (v.x + 1) / 2 * innerWidth, y: (1 - v.y) / 2 * innerHeight, vis: v.z < 1 }; }
  /** screen point -> wall section under it (ray against the wall-top plane), or -1 */
  pickSection(sx: number, sy: number) {
    const ray = new THREE.Raycaster(); ray.setFromCamera(new THREE.Vector2(sx / innerWidth * 2 - 1, -(sy / innerHeight) * 2 + 1), this.cam);
    const o = ray.ray.origin, d = ray.ray.direction;
    { const t = (0 - o.y) / d.y; if (d.y < 0 && o.x + d.x * t < -18) return KEEP_SEC; }
    for (const py of [WALL.h, WALL.h * 0.5, 0]) { if (Math.abs(d.y) < 1e-4) continue; const t = (py - o.y) / d.y; if (t < 0) continue; const px = o.x + d.x * t, pz = o.z + d.z * t; if (px > -12 && px < 14 && Math.abs(pz) < WALL.len / 2 + 2) return secOf(pz); }
    return -1;
  }
}
export { secMid, secOf };
