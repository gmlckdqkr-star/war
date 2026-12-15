import * as THREE from 'three';
import RAPIER from '@dimforge/rapier3d-compat';
import { Units } from './units';
import { S, STATS, T } from './defs';
import type { Castle } from './castle';
import { heightAt } from './terrain';
import { mulberry32 } from './rng';

// Arrows and bolts fly real ballistic arcs and hit (or miss) individual soldiers.
// Trebuchet stones are rigid bodies in the physics world and break wall blocks on contact.
const ACAP = 3000;
export class Arrows {
  n = 0;
  px = new Float32Array(ACAP); py = new Float32Array(ACAP); pz = new Float32Array(ACAP);
  vx = new Float32Array(ACAP); vy = new Float32Array(ACAP); vz = new Float32Array(ACAP);
  team = new Uint8Array(ACAP); dmg = new Float32Array(ACAP); life = new Float32Array(ACAP); stuck = new Uint8Array(ACAP);
  mesh: THREE.InstancedMesh;
  rnd = mulberry32(5);
  fired = 0;
  private m = new THREE.Matrix4(); private q = new THREE.Quaternion(); private v = new THREE.Vector3(); private s = new THREE.Vector3(1, 1, 1); private f = new THREE.Vector3(0, 0, 1);
  constructor(scene: THREE.Scene, public units: Units, public castle: Castle) {
    const g = new THREE.BoxGeometry(0.03, 0.03, 0.85); g.translate(0, 0, -0.42);
    const fl = new THREE.BoxGeometry(0.1, 0.01, 0.12); fl.translate(0, 0, -0.8);
    const geo = new THREE.BufferGeometry().copy(g);
    this.mesh = new THREE.InstancedMesh(mergeTwo(g, fl), new THREE.MeshStandardMaterial({ color: '#3d2f22', roughness: 0.8 }), ACAP);
    this.mesh.count = 0; this.mesh.frustumCulled = false; this.mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    scene.add(this.mesh); void geo;
  }

  fire(x: number, y: number, z: number, tx: number, ty: number, tz: number, speed: number, team: number, dmg: number, spread: number) {
    let i = this.n < ACAP ? this.n++ : -1;
    if (i < 0) { // reuse the oldest stuck arrow
      let best = 0, bl = Infinity; for (let k = 0; k < ACAP; k++) if (this.life[k] < bl) { bl = this.life[k]; best = k; } i = best;
    }
    const dx = tx - x, dz = tz - z, dh = Math.hypot(dx, dz), dy = ty - y;
    const g = 9.81, v2 = speed * speed;
    const disc = v2 * v2 - g * (g * dh * dh + 2 * dy * v2);
    let ang = disc > 0 ? Math.atan((v2 - Math.sqrt(disc)) / (g * dh)) : Math.PI / 4;
    ang += (this.rnd() - 0.5) * spread * 2;
    const yaw = Math.atan2(dz, dx) + (this.rnd() - 0.5) * spread * 1.4;
    const sp = speed * (1 + (this.rnd() - 0.5) * spread);
    this.px[i] = x; this.py[i] = y; this.pz[i] = z;
    this.vx[i] = Math.cos(yaw) * Math.cos(ang) * sp; this.vz[i] = Math.sin(yaw) * Math.cos(ang) * sp; this.vy[i] = Math.sin(ang) * sp;
    this.team[i] = team; this.dmg[i] = dmg; this.life[i] = 14; this.stuck[i] = 0;
    this.fired++;
  }

  step(dt: number) {
    const u = this.units;
    for (let i = 0; i < this.n; i++) {
      if (this.life[i] <= 0) continue;
      this.life[i] -= dt;
      if (this.stuck[i]) continue;
      this.vy[i] -= 9.81 * dt;
      const nx = this.px[i] + this.vx[i] * dt, ny = this.py[i] + this.vy[i] * dt, nz = this.pz[i] + this.vz[i] * dt;
      // hit test along the segment (two samples)
      let hit = -1;
      for (let s = 0.5; s <= 1 && hit < 0; s += 0.5) {
        const sx = this.px[i] + (nx - this.px[i]) * s, sy = this.py[i] + (ny - this.py[i]) * s, sz = this.pz[i] + (nz - this.pz[i]) * s;
        u.near(sx, sz, 1.1, (j) => {
          if (hit >= 0 || u.team[j] === this.team[i] || !u.alive(j) || u.st[j] === S.Ragdoll) return;
          const mounted = STATS[u.type[j]].mounted;
          const cy = u.y[j] + (mounted ? 1.9 : 1.05), half = mounted ? 1.2 : 0.85;
          if (Math.abs(sy - cy) > half) return;
          const dx = u.x[j] - sx, dz = u.z[j] - sz;
          if (dx * dx + dz * dz < (mounted ? 0.9 : 0.36)) hit = j;
        });
      }
      this.px[i] = nx; this.py[i] = ny; this.pz[i] = nz;
      if (hit >= 0) {
        // armour and shields: defenders behind merlons are harder to hit
        const cover = u.team[hit] === 0 && u.st[hit] === S.Slot ? (this.castle.stage.rings[0].mat === 'wood' ? 0.35 : 0.65) : 0;
        u.cause = 'arrow' + u.type[hit] ; if (this.rnd() > cover) u.damage(hit, this.dmg[i] * (0.75 + this.rnd() * 0.5), -1);
        this.life[i] = 0; continue;
      }
      const g = heightAt(nx, nz);
      if (ny < g) { this.py[i] = g + 0.05; this.stuck[i] = 1; this.life[i] = Math.min(this.life[i], 10); continue; }
      // walls stop arrows
      const a = Math.atan2(nz, nx), r = Math.hypot(nx, nz);
      for (const ring of this.castle.rings) {
        const rr = this.castle.radiusAt(ring, a);
        if (Math.abs(r - rr) < ring.def.thick / 2 + 0.1) {
          const h = this.castle.walkHeight(ring, a);
          if (ny < h - 0.1 && !this.castle.isPassable(ring, a)) { this.stuck[i] = 1; this.life[i] = Math.min(this.life[i], 8); }
        }
      }
    }
  }

  render() {
    let k = 0;
    for (let i = 0; i < this.n; i++) {
      if (this.life[i] <= 0) continue;
      this.v.set(this.vx[i], this.vy[i], this.vz[i]);
      const len = this.v.length(); if (len < 1e-4) continue;
      this.q.setFromUnitVectors(this.f, this.v.multiplyScalar(1 / len));
      this.m.compose(this.v.set(this.px[i], this.py[i], this.pz[i]), this.q, this.s);
      this.mesh.setMatrixAt(k++, this.m);
    }
    this.mesh.count = k; this.mesh.instanceMatrix.needsUpdate = true;
  }
}

function mergeTwo(a: THREE.BufferGeometry, b: THREE.BufferGeometry) {
  const pa = a.toNonIndexed(), pb = b.toNonIndexed();
  const pos = new Float32Array(pa.attributes.position.array.length + pb.attributes.position.array.length);
  pos.set(pa.attributes.position.array as Float32Array, 0); pos.set(pb.attributes.position.array as Float32Array, pa.attributes.position.array.length);
  const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.BufferAttribute(pos, 3)); g.computeVertexNormals(); return g;
}

export interface Trebuchet { x: number; z: number; yaw: number; t: number; arm: THREE.Object3D; root: THREE.Object3D; hp: number; alive: boolean; ring: number }

export class Siege {
  trebs: Trebuchet[] = [];
  balls: { body: RAPIER.RigidBody; mesh: THREE.Mesh; life: number; hit: boolean }[] = [];
  ballGeo = new THREE.DodecahedronGeometry(0.55, 1);
  ballMat = new THREE.MeshStandardMaterial({ color: '#8d867b', roughness: 1, flatShading: true });
  ramMeshes: THREE.Object3D[] = [];
  rnd = mulberry32(77);
  onLaunch: ((x: number, y: number, z: number) => void) | null = null;
  onImpact: ((x: number, y: number, z: number, wall: boolean) => void) | null = null;
  constructor(public scene: THREE.Scene, public world: RAPIER.World, public castle: Castle, public units: Units, public woodMat: THREE.Material) {}

  addTrebuchet(x: number, z: number) {
    const root = new THREE.Group(); const y = heightAt(x, z); root.position.set(x, y, z);
    const yaw = Math.atan2(-z, -x); root.rotation.y = -yaw + Math.PI / 2;
    const beam = (w: number, h: number, d: number, px: number, py: number, pz: number, rx = 0, rz = 0) => { const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), this.woodMat); m.position.set(px, py, pz); m.rotation.set(rx, 0, rz); m.castShadow = true; m.receiveShadow = true; root.add(m); return m; };
    beam(4.2, 0.3, 0.3, 0, 0.15, -1.6); beam(4.2, 0.3, 0.3, 0, 0.15, 1.6); beam(0.3, 0.3, 3.5, -2, 0.15, 0); beam(0.3, 0.3, 3.5, 2, 0.15, 0);
    for (const s of [-1, 1]) { beam(0.28, 6.2, 0.28, -1.3, 3, s * 1.5, 0, -0.38); beam(0.28, 6.2, 0.28, 1.3, 3, s * 1.5, 0, 0.38); }
    beam(0.25, 0.25, 3.4, 0, 5.8, 0);
    const arm = new THREE.Group(); arm.position.set(0, 5.8, 0); root.add(arm);
    const a = new THREE.Mesh(new THREE.BoxGeometry(0.25, 0.3, 9), this.woodMat); a.position.set(0, 0, 2.2); a.castShadow = true; arm.add(a);
    const cw = new THREE.Mesh(new THREE.BoxGeometry(1.6, 1.6, 1.6), this.woodMat); cw.position.set(0, -1.0, -2.0); cw.castShadow = true; arm.add(cw);
    arm.rotation.x = -0.9;
    this.scene.add(root);
    this.trebs.push({ x, z, yaw, t: 3 + this.rnd() * 6, arm, root, hp: 400, alive: true, ring: 0 });
  }

  addRam(ringIdx: number, x: number, z: number, crew: number[]) {
    const u = this.units; const idx = u.rams.length;
    u.rams.push({ x, z, hp: 300, ring: ringIdx, alive: true, hitT: 0, crew: crew.length });
    for (const i of crew) { u.st[i] = S.Crew; u.group[i] = 1000 + idx; }
    const g = new THREE.Group();
    const roof = new THREE.Mesh(new THREE.CylinderGeometry(0.01, 2.0, 5.4, 3, 1), this.woodMat); roof.rotation.set(0, 0, Math.PI / 2); roof.rotation.order = 'ZYX'; roof.position.y = 2.2; roof.scale.set(1, 1, 0.9); roof.castShadow = true;
    const hide = new THREE.Mesh(new THREE.BoxGeometry(5.4, 0.15, 2.6), new THREE.MeshStandardMaterial({ color: '#6b5440', roughness: 1 })); hide.position.y = 2.7; hide.castShadow = true;
    const log = new THREE.Mesh(new THREE.CylinderGeometry(0.3, 0.35, 6.4, 8), this.woodMat); log.rotation.z = Math.PI / 2; log.position.set(0.6, 1.2, 0); log.castShadow = true; log.name = 'log';
    const tip = new THREE.Mesh(new THREE.ConeGeometry(0.42, 0.6, 8), new THREE.MeshStandardMaterial({ color: '#4a4a4a', metalness: 0.6, roughness: 0.5 })); tip.rotation.z = -Math.PI / 2; tip.position.set(3.9, 1.2, 0); tip.name = 'tip';
    for (const s of [-1, 1]) for (const f of [-1, 1]) { const w = new THREE.Mesh(new THREE.CylinderGeometry(0.5, 0.5, 0.25, 10), this.woodMat); w.rotation.x = Math.PI / 2; w.position.set(f * 1.8, 0.5, s * 1.2); g.add(w); }
    g.add(roof, hide, log, tip); this.scene.add(g); this.ramMeshes.push(g);
  }

  private launch(tb: Trebuchet) {
    const c = this.castle;
    // target: an outer-ring wall column facing the engines; inner ring once the outer one is open
    let ringIdx = 0;
    if (c.rings.length > 1 && c.rings[0].openings.length) ringIdx = this.rnd() < 0.5 ? 1 : 0;
    const ring = c.rings[ringIdx];
    const facing = ring.cols.filter((col) => Math.cos(col.angle - Math.atan2(tb.z, tb.x)) > 0.75 && col.intact > 0);
    if (!facing.length) return;
    const col = facing[Math.floor(this.rnd() * facing.length)];
    const ty = ring.def.mat === 'wood' ? 1.8 : (1 + this.rnd() * (ring.def.rows - 2)) * ring.def.rowH;
    const fx = Math.cos(tb.yaw), fz = Math.sin(tb.yaw);
    const sx = tb.x + fx * 5, sy = heightAt(tb.x, tb.z) + 11, sz = tb.z + fz * 5;
    const T = 3.4 + this.rnd() * 0.5;
    const tx = col.x + col.nx * (ring.def.thick / 2 + 0.2) + (this.rnd() - 0.5) * 2.5, tz = col.z + col.nz * (ring.def.thick / 2 + 0.2) + (this.rnd() - 0.5) * 2.5;
    const vx = (tx - sx) / T, vz = (tz - sz) / T, vy = (ty - sy + 0.5 * 9.81 * T * T) / T;
    const body = this.world.createRigidBody(RAPIER.RigidBodyDesc.dynamic().setTranslation(sx, sy, sz).setLinvel(vx, vy, vz).setCcdEnabled(true).setAngvel({ x: 3, y: 1, z: 2 }));
    this.world.createCollider(RAPIER.ColliderDesc.ball(0.55).setDensity(2.6).setRestitution(0.2).setFriction(0.8), body);
    const mesh = new THREE.Mesh(this.ballGeo, this.ballMat); mesh.castShadow = true; this.scene.add(mesh);
    this.balls.push({ body, mesh, life: 25, hit: false });
    this.onLaunch?.(sx, sy, sz);
  }

  step(dt: number) {
    for (const tb of this.trebs) {
      if (!tb.alive) continue;
      // crews: knights riding past wreck the engine
      this.units.near(tb.x, tb.z, 7, (j) => { if (this.units.type[j] === T.Knight && this.units.alive(j)) tb.hp -= dt * 400; });
      if (tb.hp <= 0) { tb.alive = false; tb.root.rotation.z = 0.5; tb.root.position.y -= 1; tb.arm.rotation.x = 0.6; this.onImpact?.(tb.x, 2, tb.z, false); continue; }
      tb.t -= dt;
      if (tb.t < 1.2 && tb.t > 0) tb.arm.rotation.x = -0.9 + (1.2 - tb.t) / 1.2 * 0.15; // cranking
      if (tb.t <= 0) { tb.t = 8.5 + this.rnd() * 3; this.launch(tb); tb.arm.rotation.x = 1.9; }
      else if (tb.t < 8) tb.arm.rotation.x += (-0.9 - tb.arm.rotation.x) * Math.min(1, dt * 0.8);
    }
    for (let k = this.balls.length - 1; k >= 0; k--) {
      const b = this.balls[k]; b.life -= dt;
      const p = b.body.translation(), v = b.body.linvel();
      if (!b.hit && this.castle.impact(p, v, 0.55)) {
        b.hit = true; b.body.setLinvel({ x: v.x * 0.3, y: v.y * 0.3, z: v.z * 0.3 }, true); this.onImpact?.(p.x, p.y, p.z, true);
        // splash: men near the impact on the wall are thrown
        this.units.cause = 'stone'; this.units.near(p.x, p.z, 3.2, (j) => { if (Math.abs(this.units.y[j] - p.y) < 4 && this.units.y[j] > heightAt(this.units.x[j], this.units.z[j]) + 1.5) this.units.damage(j, 120, -1, (this.units.x[j] - p.x) * 1.5, (this.units.z[j] - p.z) * 1.5); });
      } else if (!b.hit && p.y < heightAt(p.x, p.z) + 0.7) {
        b.hit = true; this.onImpact?.(p.x, p.y, p.z, false);
        this.units.cause = 'stone'; this.units.near(p.x, p.z, 2.5, (j) => this.units.damage(j, 90, -1, (this.units.x[j] - p.x) * 2, (this.units.z[j] - p.z) * 2));
      }
      const r = b.body.rotation(); b.mesh.position.set(p.x, p.y, p.z); b.mesh.quaternion.set(r.x, r.y, r.z, r.w);
      if (b.life <= 0) { this.world.removeRigidBody(b.body); this.scene.remove(b.mesh); this.balls.splice(k, 1); }
    }
    // rams
    const u = this.units;
    u.rams.forEach((r, i) => {
      const m = this.ramMeshes[i]; if (!m) return;
      const ring = this.castle.rings[r.ring]; const g = ring.gateCol;
      m.position.set(r.x, heightAt(r.x, r.z), r.z); m.rotation.y = -Math.atan2(g.z - r.z, g.x - r.x);
      const log = m.getObjectByName('log')!, tip = m.getObjectByName('tip')!;
      const swing = Math.max(0, Math.sin(Math.min(1, r.hitT / 2.4) * Math.PI)) ;
      const off = r.hitT > 2.0 ? (2.4 - r.hitT) * 2.5 : -swing * 0.8;
      log.position.x = 0.6 + off; tip.position.x = 3.9 + off;
      if (!r.alive && !ring.gateOpen) m.rotation.z = 0.05;
    });
  }
}
