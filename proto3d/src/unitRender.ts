import * as THREE from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { Units, CAP } from './units';
import { T, S, STATS, NTYPES } from './defs';

// Low-poly soldiers drawn with GPU instancing. Each soldier is a few rigid parts (body, two legs,
// weapon arm, shield, horse and four horse legs) posed every frame, so thousands of them can march,
// strike, climb and fall while keeping draw calls small.

type Part = { geo: THREE.BufferGeometry; mesh?: THREE.InstancedMesh };
function paint(g: THREE.BufferGeometry, hex: string) {
  const geo = g.index ? g.toNonIndexed() : g; const c = new THREE.Color(hex);
  const a = new Float32Array(geo.attributes.position.count * 3);
  for (let i = 0; i < a.length; i += 3) { a[i] = c.r; a[i + 1] = c.g; a[i + 2] = c.b; }
  geo.setAttribute('color', new THREE.BufferAttribute(a, 3)); geo.deleteAttribute('uv'); return geo;
}
const box = (w: number, h: number, d: number, x: number, y: number, z: number, col: string, rx = 0, rz = 0) => { const g = new THREE.BoxGeometry(w, h, d); g.rotateX(rx); g.rotateZ(rz); g.translate(x, y, z); return paint(g, col); };
const cyl = (r1: number, r2: number, h: number, x: number, y: number, z: number, col: string, seg = 7, rx = 0, rz = 0) => { const g = new THREE.CylinderGeometry(r1, r2, h, seg); g.rotateX(rx); g.rotateZ(rz); g.translate(x, y, z); return paint(g, col); };
const sph = (r: number, x: number, y: number, z: number, col: string, sx = 1, sy = 1, sz = 1) => { const g = new THREE.SphereGeometry(r, 8, 6); g.scale(sx, sy, sz); g.translate(x, y, z); return paint(g, col); };
const cone = (r: number, h: number, x: number, y: number, z: number, col: string, seg = 8) => { const g = new THREE.ConeGeometry(r, h, seg); g.translate(x, y, z); return paint(g, col); };
const merge = (gs: THREE.BufferGeometry[]) => mergeGeometries(gs)!;

const SKIN = '#c99a78';
interface Look { body: THREE.BufferGeometry; leg: THREE.BufferGeometry; arm: THREE.BufferGeometry; shield?: THREE.BufferGeometry; horse?: THREE.BufferGeometry; hleg?: THREE.BufferGeometry }

function humanBody(cloth: string, cloth2: string, helmet: THREE.BufferGeometry[], extra: THREE.BufferGeometry[] = []) {
  return merge([
    cyl(0.2, 0.25, 0.62, 0, 1.18, 0, cloth, 8),
    cyl(0.25, 0.33, 0.42, 0, 0.82, 0, cloth2, 8), // skirt / coat tails
    box(0.52, 0.12, 0.26, 0, 1.47, 0, cloth), // shoulders
    cyl(0.07, 0.07, 0.1, 0, 1.55, 0, SKIN, 6),
    sph(0.12, 0, 1.68, 0.01, SKIN),
    box(0.3, 0.05, 0.23, 0, 0.98, 0, '#3b2c20'), // belt
    ...helmet, ...extra,
  ]);
}
const legGeo = (col: string, boot: string) => merge([box(0.13, 0.5, 0.15, 0, -0.25, 0, col), box(0.14, 0.38, 0.17, 0, -0.68, 0.01, boot), box(0.14, 0.06, 0.26, 0, -0.87, 0.05, boot)]);
const riderLeg = (col: string, boot: string) => merge([box(0.13, 0.45, 0.15, 0, -0.22, 0, col, 0), box(0.14, 0.45, 0.16, 0, -0.6, 0.02, boot)]);
function arm(col: string, weapon: THREE.BufferGeometry[]) { return merge([box(0.1, 0.56, 0.11, 0, -0.27, 0, col), sph(0.06, 0, -0.58, 0, SKIN), ...weapon]); }

function horseGeo(coat: string, mane: string, cloth?: string) {
  const parts = [
    sph(0.5, 0, 1.35, 0, coat, 0.82, 0.78, 1.55),
    box(0.3, 0.75, 0.38, 0, 1.72, 0.78, coat, -0.75),
    box(0.24, 0.24, 0.62, 0, 2.03, 1.12, coat, 0.35),
    box(0.06, 0.5, 0.36, 0, 1.92, 0.78, mane, -0.75),
    box(0.1, 0.55, 0.1, 0, 1.3, -0.82, mane, 0.6),
    box(0.06, 0.12, 0.08, 0.08, 2.24, 0.98, coat), box(0.06, 0.12, 0.08, -0.08, 2.24, 0.98, coat),
    box(0.62, 0.1, 0.62, 0, 1.78, -0.05, '#4a3424'), // saddle
  ];
  if (cloth) parts.push(box(0.96, 0.62, 1.5, 0, 1.25, -0.05, cloth)); // caparison
  return merge(parts);
}
const horseLeg = (coat: string) => merge([box(0.12, 0.62, 0.14, 0, -0.31, 0, coat), box(0.1, 0.42, 0.11, 0, -0.82, 0, coat), box(0.13, 0.1, 0.15, 0, -1.06, 0.02, '#2a2420')]);

function looks(): Look[] {
  const L: Look[] = [];
  // 0 Mongol conscript infantry (captives and allies): padded coats, fur caps, spears or axes, wicker shields
  L[T.MInf] = {
    body: humanBody('#7a5a3a', '#6a4c30', [cone(0.15, 0.2, 0, 1.86, 0, '#5a4630'), cyl(0.15, 0.15, 0.08, 0, 1.76, 0, '#3e3026', 8)]),
    leg: legGeo('#5c4a36', '#3a2c20'),
    arm: arm('#7a5a3a', [cyl(0.025, 0.025, 2.2, 0, -0.6, 0.35, '#6b5236', 5, Math.PI / 2 - 0.3), cone(0.05, 0.22, 0, -0.27, 1.38, '#8a8a8a', 5)]),
    shield: cyl(0.32, 0.32, 0.05, 0, 0, 0, '#8b6d45', 10, Math.PI / 2),
  };
  // 1 Mongol horse archer: deel robe, pointed helmet, composite bow; steppe pony
  L[T.MHA] = {
    body: humanBody('#2f5d62', '#2a4f53', [cone(0.14, 0.28, 0, 1.9, 0, '#6e6c66'), cyl(0.15, 0.15, 0.07, 0, 1.75, 0, '#6b4a2e', 8)], [box(0.12, 0.4, 0.1, 0.16, 1.1, -0.18, '#5a3a20')]),
    leg: riderLeg('#2a4f53', '#3a2a1c'),
    arm: arm('#2f5d62', [(() => { const g = new THREE.TorusGeometry(0.55, 0.025, 4, 10, Math.PI * 0.9); g.rotateY(Math.PI / 2); g.rotateX(Math.PI / 2 + 0.2); g.translate(0, -0.58, 0.05); return paint(g, '#4a2f1c'); })()]),
    horse: horseGeo('#8a6a44', '#2b2018'), hleg: horseLeg('#7a5c3a'),
  };
  // 2 Mongol heavy lancer: lamellar armour, lance, armoured horse
  L[T.MLancer] = {
    body: humanBody('#5d5a55', '#7a2f25', [cone(0.14, 0.3, 0, 1.92, 0, '#777'), cyl(0.15, 0.15, 0.1, 0, 1.76, 0, '#555', 8)], [box(0.46, 0.5, 0.3, 0, 1.18, 0, '#6f6a63')]),
    leg: riderLeg('#5d5a55', '#2e2620'),
    arm: arm('#5d5a55', [cyl(0.035, 0.035, 3.6, 0, -0.58, 0.9, '#5a4028', 5, Math.PI / 2), cone(0.06, 0.32, 0, -0.58, 2.85, '#999', 5)]),
    horse: horseGeo('#4b3a2c', '#1d1612', '#6e2a22'), hleg: horseLeg('#3f3026'),
  };
  // 3 defender spearman: blue-ochre tabard, kettle hat, long spear, kite shield
  const kettle = [cyl(0.24, 0.24, 0.03, 0, 1.76, 0, '#8d9096', 12), sph(0.14, 0, 1.76, 0, '#8d9096', 1, 0.8, 1)];
  L[T.DSpear] = {
    body: humanBody('#2e4f86', '#c9a35a', kettle, [box(0.42, 0.55, 0.28, 0, 1.12, 0, '#2e4f86')]),
    leg: legGeo('#6b6152', '#3a2c20'),
    arm: arm('#7d7f86', [cyl(0.03, 0.03, 3.1, 0, -0.58, 0.6, '#6b5236', 5, Math.PI / 2 - 0.15), cone(0.05, 0.28, 0, -0.35, 2.12, '#b0b0b0', 5)]),
    shield: merge([box(0.48, 0.7, 0.06, 0, 0, 0, '#2e4f86'), box(0.12, 0.7, 0.07, 0, 0, 0.002, '#d8c27a'), box(0.48, 0.12, 0.07, 0, 0.1, 0.002, '#d8c27a')]),
  };
  // 4 defender crossbowman: gambeson, kettle hat, crossbow, pavise on the back
  L[T.DXbow] = {
    body: humanBody('#8a7b5e', '#2e4f86', kettle, [box(0.36, 0.4, 0.06, 0, 1.15, -0.2, '#2e4f86')]),
    leg: legGeo('#5f5a4c', '#3a2c20'),
    arm: arm('#8a7b5e', [box(0.08, 0.08, 0.8, 0, -0.56, 0.3, '#5a4028'), box(0.7, 0.04, 0.06, 0, -0.56, 0.62, '#3c3c3c')]),
  };
  // 5 defender man-at-arms: mail, open helm, sword and heater shield
  L[T.DSword] = {
    body: humanBody('#8d9096', '#c9a35a', [sph(0.145, 0, 1.73, 0, '#9da0a6', 1, 1.05, 1), box(0.03, 0.14, 0.05, 0, 1.66, 0.14, '#9da0a6')], [box(0.44, 0.55, 0.3, 0, 1.14, 0, '#c9a35a'), box(0.16, 0.5, 0.31, 0, 1.14, 0.001, '#2e4f86')]),
    leg: legGeo('#8d9096', '#3a2c20'),
    arm: arm('#8d9096', [box(0.05, 0.1, 0.24, 0, -0.6, 0.06, '#4a3424'), box(0.06, 0.03, 0.8, 0, -0.6, 0.58, '#c8c8cc')]),
    shield: merge([box(0.52, 0.62, 0.06, 0, 0.04, 0, '#c9a35a'), cone(0.26, 0.3, 0, -0.42, 0, '#c9a35a', 4), box(0.12, 0.62, 0.07, 0, 0.04, 0.002, '#2e4f86')]),
  };
  // 6 knight of the relief column: great helm, white surcoat with blue chevron, couched lance
  L[T.Knight] = {
    body: humanBody('#e7e2d6', '#e7e2d6', [cyl(0.16, 0.16, 0.34, 0, 1.73, 0, '#a5a8ad', 10), box(0.26, 0.03, 0.05, 0, 1.73, 0.15, '#222')], [box(0.46, 0.58, 0.31, 0, 1.15, 0, '#e7e2d6'), box(0.14, 0.58, 0.32, 0, 1.15, 0.001, '#2e4f86')]),
    leg: riderLeg('#a5a8ad', '#3a2c20'),
    arm: arm('#a5a8ad', [cyl(0.04, 0.05, 3.8, 0, -0.58, 1.0, '#e7e2d6', 6, Math.PI / 2), cone(0.06, 0.34, 0, -0.58, 3.05, '#bbb', 5), box(0.02, 0.3, 0.4, 0.06, -0.5, 2.6, '#2e4f86')]),
    shield: merge([box(0.5, 0.6, 0.06, 0, 0.04, 0, '#2e4f86'), cone(0.25, 0.28, 0, -0.4, 0, '#2e4f86', 4)]),
    horse: horseGeo('#d8d2c4', '#bbb', '#2e4f86'), hleg: horseLeg('#cfc8b8'),
  };
  // 7 the castellan: red cloak, crested helm, banner
  L[T.Cmdr] = {
    body: humanBody('#8d9096', '#7d1f1f', [sph(0.15, 0, 1.74, 0, '#c9a35a', 1, 1.05, 1), box(0.04, 0.2, 0.34, 0, 1.92, 0, '#9b1c1c')], [box(0.56, 1.1, 0.05, 0, 1.0, -0.2, '#8f1d1d')]),
    leg: legGeo('#8d9096', '#2a1f18'),
    arm: arm('#8d9096', [cyl(0.03, 0.03, 3.2, 0, 0.9, 0.05, '#5a4028', 5), box(0.03, 0.8, 1.1, 0, 2.0, 0.6, '#8f1d1d')]),
    shield: merge([box(0.52, 0.62, 0.06, 0, 0.04, 0, '#8f1d1d'), cone(0.26, 0.3, 0, -0.42, 0, '#8f1d1d', 4)]),
  };
  return L;
}

export class UnitRender {
  looks = looks();
  sets: { body: THREE.InstancedMesh; legs: THREE.InstancedMesh; arm: THREE.InstancedMesh; shield?: THREE.InstancedMesh; horse?: THREE.InstancedMesh; hlegs?: THREE.InstancedMesh }[] = [];
  private M = new THREE.Matrix4(); private P = new THREE.Matrix4(); private R = new THREE.Matrix4(); private tmp = new THREE.Matrix4(); private c = new THREE.Color();
  constructor(scene: THREE.Scene, public units: Units, shadows: boolean) {
    const mat = new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 0.78, metalness: 0.05 });
    const caps = [3400, 900, 300, 260, 260, 200, 200, 4];
    for (let t = 0; t < NTYPES; t++) {
      const L = this.looks[t]; const cap = Math.min(CAP, caps[t]);
      const mk = (g: THREE.BufferGeometry, n: number) => { const m = new THREE.InstancedMesh(g, mat, n); m.count = 0; m.frustumCulled = false; m.castShadow = shadows; m.receiveShadow = false; m.instanceMatrix.setUsage(THREE.DynamicDrawUsage); m.setColorAt(0, new THREE.Color(1, 1, 1)); scene.add(m); return m; };
      this.sets[t] = { body: mk(L.body, cap), legs: mk(L.leg, cap * 2), arm: mk(L.arm, cap), shield: L.shield ? mk(L.shield, cap) : undefined, horse: L.horse ? mk(L.horse, cap) : undefined, hlegs: L.hleg ? mk(L.hleg, cap * 4) : undefined };
    }
  }

  render(time: number, camPos: THREE.Vector3) {
    const u = this.units;
    const counts = new Int32Array(NTYPES);
    for (let i = 0; i < u.n; i++) {
      const s = u.st[i]; if (s === S.Gone) continue;
      const t = u.type[i]; const set = this.sets[t]; const k = counts[t];
      if (k >= set.body.instanceMatrix.count) continue;
      // fade old corpses into the ground
      let sink = 0;
      if (s === S.Dead && u.deadT[i] > 45) sink = Math.min(1.2, (u.deadT[i] - 45) * 0.05);
      const mounted = STATS[t].mounted;
      // root
      const yaw = Math.PI / 2 - u.hd[i];
      const lying = s === S.Dead || s === S.Ragdoll;
      this.M.makeTranslation(u.x[i], u.y[i] - sink + (s === S.Dead ? 0.12 : 0), u.z[i]);
      this.M.multiply(this.R.makeRotationY(yaw));
      const moving = u.speedNow[i] > 0.2 && !lying;
      const ph = u.phase[i];
      // horse
      let riderY = 0;
      if (mounted) {
        const hm = this.tmp.copy(this.M);
        if (lying) { hm.multiply(this.R.makeRotationZ(s === S.Dead ? 1.45 : u.pitch[i] * 0.3)); }
        const bob = moving ? Math.abs(Math.sin(ph)) * 0.1 : 0;
        hm.multiply(this.R.makeTranslation(0, bob, 0));
        set.horse!.setMatrixAt(k, hm);
        const hl = [[0.24, 1.08, 0.62], [-0.24, 1.08, 0.62], [0.24, 1.08, -0.62], [-0.24, 1.08, -0.62]];
        for (let q = 0; q < 4; q++) {
          const sw = lying ? 0.4 : moving ? Math.sin(ph + (q === 0 ? 0 : q === 1 ? 0.5 : q === 2 ? 3.1 : 3.6)) * 0.7 : 0;
          this.P.copy(hm).multiply(this.R.makeTranslation(hl[q][0], hl[q][1], hl[q][2])).multiply(this.R.makeRotationX(sw));
          set.hlegs!.setMatrixAt(k * 4 + q, this.P);
        }
        riderY = 0.95 + bob;
        if (s === S.Dead || s === S.Ragdoll) { riderY = 0; }
      }
      // rider/soldier root
      const body = this.tmp.copy(this.M);
      if (riderY) body.multiply(this.R.makeTranslation(0, riderY, -0.05));
      if (lying) {
        const p = u.pitch[i];
        body.multiply(this.R.makeTranslation(0, 0.1, 0)).multiply(this.R.makeRotationX(p));
      } else if (s === S.Climb) body.multiply(this.R.makeRotationX(-0.15));
      // walking bob
      const bob = moving && !mounted ? Math.abs(Math.cos(ph)) * 0.05 : 0;
      if (bob) body.multiply(this.R.makeTranslation(0, bob, 0));
      set.body.setMatrixAt(k, body);
      // legs
      for (let q = 0; q < 2; q++) {
        const side = q === 0 ? 1 : -1;
        let sw = 0;
        if (mounted && riderY) sw = -1.25;
        else if (moving) sw = Math.sin(ph + (q ? Math.PI : 0)) * 0.55 * Math.min(1, u.speedNow[i] / 2);
        else if (s === S.Climb) sw = Math.sin(ph * 1.2 + (q ? Math.PI : 0)) * 0.6 - 0.4;
        else if (lying) sw = q ? 0.25 : -0.15;
        this.P.copy(body).multiply(this.R.makeTranslation(side * 0.11, 0.9, 0)).multiply(this.R.makeRotationX(sw));
        if (mounted && riderY) this.P.multiply(this.R.makeRotationZ(side * 0.35));
        set.legs.setMatrixAt(k * 2 + q, this.P);
      }
      // weapon arm
      let aim = 0;
      const atk = u.atk[i];
      if (STATS[t].ranged) aim = atk > 0 ? -1.45 : (s === S.Slot ? -1.2 : -0.25);
      else if (atk > 0) { const f = atk / 0.45; aim = f > 0.5 ? -2.2 * (1 - f) * 2 - 0.4 : -0.4 + (0.5 - f) * 2.6 * -1 + 1.3 * (1 - f); }
      else if (moving) aim = -0.35 + Math.sin(ph + Math.PI) * 0.25;
      else aim = t === T.DSpear || t === T.MInf ? -0.6 : -0.3;
      if (s === S.Climb) aim = -2.6 + Math.sin(ph * 1.2) * 0.3;
      if (t === T.Knight && s === S.Charge || t === T.Knight || t === T.MLancer) aim = Math.min(aim, -1.35);
      if (t === T.Cmdr) aim = 0.05;
      if (lying) aim = -2.8;
      this.P.copy(body).multiply(this.R.makeTranslation(0.3, 1.45, 0)).multiply(this.R.makeRotationX(aim));
      set.arm.setMatrixAt(k, this.P);
      if (set.shield) {
        this.P.copy(body).multiply(this.R.makeTranslation(-0.33, 1.12, 0.16)).multiply(this.R.makeRotationY(-0.25));
        if (atk > 0 && !STATS[t].ranged) this.P.multiply(this.R.makeTranslation(0, 0.05, 0.1));
        set.shield.setMatrixAt(k, this.P);
      }
      // tint: sickness, wounds, variety
      const vr = 0.86 + ((i * 2654435761) >>> 0) % 1000 / 1000 * 0.24;
      if (u.sick[i]) this.c.setRGB(0.65 * vr, 0.95 * vr, 0.6 * vr);
      else if (u.hp[i] < u.maxhp[i] * 0.4 && u.alive(i)) this.c.setRGB(1.05 * vr, 0.78 * vr, 0.74 * vr);
      else if (s === S.Dead) this.c.setRGB(0.72 * vr, 0.68 * vr, 0.66 * vr);
      else this.c.setRGB(vr, vr, vr);
      set.body.setColorAt(k, this.c); set.arm.setColorAt(k, this.c);
      counts[t]++;
    }
    for (let t = 0; t < NTYPES; t++) {
      const set = this.sets[t], n = counts[t];
      set.body.count = n; set.arm.count = n; set.legs.count = n * 2;
      if (set.shield) set.shield.count = n; if (set.horse) set.horse.count = n; if (set.hlegs) set.hlegs.count = n * 4;
      for (const m of [set.body, set.arm, set.legs, set.shield, set.horse, set.hlegs]) if (m) { m.instanceMatrix.needsUpdate = true; if (m.instanceColor) m.instanceColor.needsUpdate = true; }
    }
    void time; void camPos;
    return counts;
  }
}
