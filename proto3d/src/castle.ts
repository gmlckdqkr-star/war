import * as THREE from 'three';
import RAPIER from '@dimforge/rapier3d-compat';
import { RoundedBoxGeometry } from 'three/examples/jsm/geometries/RoundedBoxGeometry.js';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { mulberry32 } from './rng';
import type { Textures } from './textures';

// One main castle that grows through three stages. Every wall is built from individual
// blocks (stone) or logs (palisade) with real rigid bodies, so trebuchet stones knock
// holes in it, everything above a hole falls, and the rubble becomes a breach.

export type Material = 'wood' | 'stone';
export interface RingDef { sides: number; R: number; thick: number; rows: number; rowH: number; colLen: number; mat: Material; walkY: number; towerR: number; towerH: number; gateAngle: number; gateHp: number; }
export interface StageDef { id: number; name: string; year: string; desc: string; rings: RingDef[]; keep: 'hall' | 'donjon' | 'great'; garrison: { spear: number; xbow: number; sword: number }; }

export const STAGES: StageDef[] = [
  { id: 0, name: '목책 요새', year: '1241년 당시', desc: '통나무 울타리와 나무 망루. 투석 한 방에 구멍이 뚫린다.', keep: 'hall',
    rings: [{ sides: 10, R: 24, thick: 0.55, rows: 1, rowH: 4.4, colLen: 0.52, mat: 'wood', walkY: 3.0, towerR: 1.7, towerH: 7.5, gateAngle: 0, gateHp: 420 }],
    garrison: { spear: 50, xbow: 44, sword: 22 } },
  { id: 1, name: '석성', year: '몽골 이후 재건', desc: '두께 2.4m 돌 성벽과 탑 8개. 무너져도 잔해가 쌓일 뿐이다.', keep: 'donjon',
    rings: [{ sides: 8, R: 30, thick: 2.4, rows: 10, rowH: 0.75, colLen: 1.5, mat: 'stone', walkY: 7.5, towerR: 3.4, towerH: 11.5, gateAngle: 0, gateHp: 1100 }],
    garrison: { spear: 60, xbow: 74, sword: 50 } },
  { id: 2, name: '겹성', year: '완성된 요새', desc: '바깥 성벽이 뚫려도 더 높은 안쪽 성벽이 기다린다.', keep: 'great',
    rings: [
      { sides: 12, R: 47, thick: 2.0, rows: 7, rowH: 0.75, colLen: 1.5, mat: 'stone', walkY: 5.25, towerR: 2.8, towerH: 8.5, gateAngle: 0, gateHp: 900 },
      { sides: 8, R: 30, thick: 2.4, rows: 11, rowH: 0.75, colLen: 1.5, mat: 'stone', walkY: 8.25, towerR: 3.4, towerH: 12.5, gateAngle: Math.PI / 4, gateHp: 1300 },
    ],
    garrison: { spear: 80, xbow: 112, sword: 60 } },
];

export interface Column { hp: number; ring: number; side: number; x: number; z: number; dx: number; dz: number; nx: number; nz: number; angle: number; blocks: number[]; intact: number; }
export interface Ring {
  def: RingDef; rot: number; verts: [number, number][]; cols: Column[]; bySide: Column[][]; clear: number;
  gateCol: { x: number; z: number; angle: number; nx: number; nz: number }; gateHp: number; gateOpen: boolean; gateBodies: number[];
  ladders: { angle: number; x: number; z: number; nx: number; nz: number; placed: boolean; hp: number; down: number; tilt: number; mesh?: THREE.Object3D }[];
  openings: { angle: number; half: number; gate: boolean }[];
  towerTops: { x: number; z: number; y: number }[];
}

const enum BS { Fixed = 0, Dynamic = 1, Rubble = 2, Rising = 3 }
const UP = new THREE.Vector3(0, 1, 0);

export class Castle {
  rings: Ring[] = [];
  group = new THREE.Group();
  // block storage
  bBody: RAPIER.RigidBody[] = [];
  bState: number[] = [];
  bMesh: THREE.InstancedMesh[] = [];
  bInst: number[] = [];
  bHome: THREE.Matrix4[] = [];
  bHalf: THREE.Vector3[] = [];
  bCol: Column[] = [];
  bRow: number[] = [];
  bRise: { from: THREE.Matrix4; t: number }[] = [];
  dynamicList: number[] = [];
  stoneMesh!: THREE.InstancedMesh;
  woodMesh!: THREE.InstancedMesh;
  doorMesh!: THREE.InstancedMesh;
  dirty = true;
  keepPos = new THREE.Vector3();
  keepHp = 1; keepMax = 1;
  ladderGroup = new THREE.Group();
  onCollapse: ((x: number, y: number, z: number, n: number) => void) | null = null;
  brokenCount = 0;
  private m4 = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private v = new THREE.Vector3();
  private s = new THREE.Vector3();

  constructor(public stage: StageDef, public world: RAPIER.World, scene: THREE.Scene, tex: Textures) {
    scene.add(this.group);
    const stoneMat = new THREE.MeshStandardMaterial({ map: tex.stone, normalMap: tex.stoneN, roughness: 0.92, color: '#e6ddd0' });
    const woodMat = new THREE.MeshStandardMaterial({ map: tex.wood, normalMap: tex.woodN, roughness: 0.85, color: '#c9b9a2' });
    const roofMat = new THREE.MeshStandardMaterial({ map: tex.roof, roughness: 0.9, color: '#b07a5c' });
    const darkWood = new THREE.MeshStandardMaterial({ map: tex.wood, roughness: 0.8, color: '#7c5f45' });
    // capacities
    let stoneCount = 0, woodCount = 0;
    for (const d of stage.rings) {
      const per = Math.ceil((2 * d.R * Math.sin(Math.PI / d.sides)) / d.colLen) * d.sides;
      if (d.mat === 'stone') stoneCount += per * (d.rows + 1); else woodCount += per * d.rows;
    }
    const stoneGeo = new RoundedBoxGeometry(1, 1, 1, 1, 0.08);
    const logGeo = (() => { const c = new THREE.CylinderGeometry(0.5, 0.5, 1, 7, 1); const tip = new THREE.ConeGeometry(0.5, 0.18, 7); tip.translate(0, 0.59, 0); return mergeGeometries([c.toNonIndexed(), tip.toNonIndexed()])!; })();
    this.stoneMesh = new THREE.InstancedMesh(stoneGeo, stoneMat, Math.max(1, stoneCount));
    this.woodMesh = new THREE.InstancedMesh(logGeo, woodMat, Math.max(1, woodCount));
    this.doorMesh = new THREE.InstancedMesh(new THREE.BoxGeometry(1, 1, 1), darkWood, 16);
    for (const im of [this.stoneMesh, this.woodMesh, this.doorMesh]) { im.count = 0; im.castShadow = true; im.receiveShadow = true; im.instanceMatrix.setUsage(THREE.DynamicDrawUsage); this.group.add(im); }
    const rnd = mulberry32(11 + stage.id);
    stage.rings.forEach((d, i) => this.buildRing(i, d, rnd, stoneMat, woodMat, roofMat, darkWood));
    this.buildKeep(stage.keep, stoneMat, woodMat, roofMat);
    this.buildYard(rnd, woodMat, roofMat);
    for (const im of [this.stoneMesh, this.woodMesh, this.doorMesh]) { im.instanceMatrix.needsUpdate = true; if (im.instanceColor) im.instanceColor.needsUpdate = true; im.computeBoundingSphere(); }
    this.keepMax = this.keepHp = stage.keep === 'hall' ? 600 : stage.keep === 'donjon' ? 1500 : 2000;
    this.group.add(this.ladderGroup);
    this.ladderMat = woodMat;
    this.recomputeOpenings();
  }
  ladderMat!: THREE.Material;

  // polygon radius in direction a
  radiusAt(ring: Ring, a: number) {
    const n = ring.def.sides, step = (Math.PI * 2) / n;
    let t = (a - ring.rot) % (Math.PI * 2); if (t < 0) t += Math.PI * 2;
    const phi = (t % step) - step / 2;
    return (ring.def.R * Math.cos(step / 2)) / Math.cos(phi);
  }

  private buildRing(ri: number, d: RingDef, rnd: () => number, stoneMat: THREE.Material, woodMat: THREE.Material, roofMat: THREE.Material, darkWood: THREE.Material) {
    const n = d.sides, step = (Math.PI * 2) / n;
    // rotate so the gate sits in the middle of a side
    const rot = d.gateAngle - step / 2;
    const verts: [number, number][] = [];
    for (let k = 0; k < n; k++) verts.push([Math.cos(rot + k * step) * d.R, Math.sin(rot + k * step) * d.R]);
    const ring: Ring = { def: d, rot, verts, cols: [], bySide: [], clear: d.towerR + 0.2, gateCol: { x: 0, z: 0, angle: d.gateAngle, nx: 0, nz: 0 }, gateHp: d.gateHp, gateOpen: false, gateBodies: [], ladders: [], openings: [], towerTops: [] };
    this.rings.push(ring);
    const gateHalf = d.mat === 'wood' ? 2.0 : 2.6;
    const sideLen = 2 * d.R * Math.sin(step / 2);
    for (let k = 0; k < n; k++) {
      const [ax, az] = verts[k], [bx, bz] = verts[(k + 1) % n];
      const dx = (bx - ax) / sideLen, dz = (bz - az) / sideLen;
      const mid = rot + (k + 0.5) * step;
      const nx = Math.cos(mid), nz = Math.sin(mid);
      const side: Column[] = [];
      const isGateSide = Math.abs(Math.atan2(Math.sin(mid - d.gateAngle), Math.cos(mid - d.gateAngle))) < 1e-3;
      for (let s = ring.clear + d.colLen / 2; s < sideLen - ring.clear; s += d.colLen) {
        if (isGateSide && Math.abs(s - sideLen / 2) < gateHalf + (d.mat === 'wood' ? 0.2 : 1.6)) continue;
        const x = ax + dx * s, z = az + dz * s;
        const col: Column = { hp: d.mat === 'wood' ? 1 : 4, ring: ri, side: k, x, z, dx, dz, nx, nz, angle: Math.atan2(z, x), blocks: [], intact: d.rows };
        for (let r = 0; r < d.rows; r++) {
          if (d.mat === 'wood') {
            const h = d.rowH * (0.92 + rnd() * 0.12);
            this.addBlock(col, r, new THREE.Vector3(x, h / 2 - 0.3, z), new THREE.Vector3(d.colLen * 0.5, h / 2, d.colLen * 0.5), 'wood', 0, rnd);
          } else {
            const jitter = (rnd() - 0.5) * 0.04;
            this.addBlock(col, r, new THREE.Vector3(x, r * d.rowH + d.rowH / 2 - 0.15, z), new THREE.Vector3(d.colLen / 2 - 0.01 + jitter, d.rowH / 2 - 0.01, d.thick / 2), 'stone', Math.atan2(-dz, dx), rnd);
          }
        }
        if (d.mat === 'stone' && side.length % 2 === 0) {
          // merlon on the outer edge
          const mx = x + nx * (d.thick / 2 - 0.3), mz = z + nz * (d.thick / 2 - 0.3);
          this.addBlock(col, d.rows, new THREE.Vector3(mx, d.rows * d.rowH + 0.55 - 0.15, mz), new THREE.Vector3(d.colLen * 0.42, 0.55, 0.3), 'stone', Math.atan2(-dz, dx), rnd);
        }
        side.push(col); ring.cols.push(col);
      }
      ring.bySide.push(side);
      // ladder spots on the sides that face the enemy (east)
      if (Math.cos(mid) > -0.35 && !isGateSide) {
        for (const f of [0.3, 0.7]) {
          const s = sideLen * f; const x = ax + dx * s, z = az + dz * s;
          ring.ladders.push({ angle: Math.atan2(z, x), x: x + nx * (d.thick / 2 + 0.6), z: z + nz * (d.thick / 2 + 0.6), nx, nz, placed: false, hp: 4, down: 0, tilt: 0 });
        }
      }
      if (isGateSide) {
        const gx = ax + dx * sideLen / 2, gz = az + dz * sideLen / 2;
        ring.gateCol = { x: gx, z: gz, angle: Math.atan2(gz, gx), nx, nz };
        this.buildGate(ring, gx, gz, dx, dz, nx, nz, gateHalf, stoneMat, woodMat, roofMat, darkWood);
      }
    }
    // towers on every corner (palisade: every other corner)
    for (let k = 0; k < n; k++) {
      if (d.mat === 'wood' && k % 2 === 1) {
        // still need to plug the corner with logs
        const [x, z] = verts[k];
        this.staticMesh(new THREE.CylinderGeometry(d.towerR, d.towerR, 4.2, 9), woodMat, x, 1.8, z);
        this.fixedCollider(RAPIER.ColliderDesc.cylinder(2.1, d.towerR), x, 1.8, z);
        continue;
      }
      const [x, z] = verts[k];
      this.buildTower(ring, x, z, d, stoneMat, woodMat, roofMat);
    }
    // palisade walkway (fighting platform behind the logs)
    if (d.mat === 'wood') {
      const geos: THREE.BufferGeometry[] = [];
      for (let k = 0; k < n; k++) {
        const [ax, az] = verts[k], [bx, bz] = verts[(k + 1) % n];
        const mx = (ax + bx) / 2, mz = (az + bz) / 2; const len = Math.hypot(bx - ax, bz - az);
        const inward = 1.0 / Math.hypot(mx, mz);
        const g = new THREE.BoxGeometry(len - 2.6, 0.18, 1.4); g.rotateY(-Math.atan2(bz - az, bx - ax)); g.translate(mx - mx * inward * 1.05, d.walkY - 0.1, mz - mz * inward * 1.05);
        geos.push(g);
        for (const f of [0.2, 0.5, 0.8]) { const p = new THREE.BoxGeometry(0.18, d.walkY, 0.18); const px = ax + (bx - ax) * f, pz = az + (bz - az) * f; const ir = 1.45 / Math.hypot(px, pz); p.translate(px - px * ir, d.walkY / 2 - 0.1, pz - pz * ir); geos.push(p); }
      }
      const m = new THREE.Mesh(mergeGeometries(geos)!, darkWood); m.castShadow = m.receiveShadow = true; this.group.add(m);
    } else {
      // inner parapet lip so the wall walk reads at a distance
      const geos: THREE.BufferGeometry[] = [];
      for (let k = 0; k < n; k++) {
        const [ax, az] = verts[k], [bx, bz] = verts[(k + 1) % n];
        const mid = rot + (k + 0.5) * step; const nx = Math.cos(mid), nz = Math.sin(mid);
        const len = Math.hypot(bx - ax, bz - az);
        const g = new THREE.BoxGeometry(len - ring.clear * 2, 0.35, 0.25); g.rotateY(-Math.atan2(bz - az, bx - ax));
        g.translate((ax + bx) / 2 - nx * (d.thick / 2 - 0.12), d.rows * d.rowH - 0.15 + 0.17, (az + bz) / 2 - nz * (d.thick / 2 - 0.12));
        geos.push(g);
      }
      // parapet sits on the blocks; it is decorative and is hidden where a column falls (see updateParapet)
      void geos;
    }
  }

  private addBlock(col: Column, row: number, pos: THREE.Vector3, half: THREE.Vector3, kind: Material, yaw: number, rnd: () => number) {
    const idx = this.bBody.length;
    const body = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed().setTranslation(pos.x, pos.y, pos.z).setRotation(this.q.setFromAxisAngle(UP, yaw)).setCanSleep(true).setLinearDamping(0.05).setAngularDamping(0.2));
    const cd = kind === 'wood' ? RAPIER.ColliderDesc.cylinder(half.y, half.x).setDensity(0.7) : RAPIER.ColliderDesc.cuboid(half.x, half.y, half.z).setDensity(2.3);
    cd.setFriction(0.9).setRestitution(0.05);
    this.world.createCollider(cd, body);
    const mesh = kind === 'wood' ? this.woodMesh : this.stoneMesh;
    const inst = mesh.count++;
    const home = new THREE.Matrix4().compose(pos, this.q.setFromAxisAngle(UP, yaw), this.s.set(half.x * 2, half.y * 2, half.z * 2));
    mesh.setMatrixAt(inst, home);
    const c = new THREE.Color();
    if (kind === 'stone') c.setHSL(0.09 + rnd() * 0.03, 0.12 + rnd() * 0.08, 0.62 + rnd() * 0.2); else c.setHSL(0.07, 0.25, 0.55 + rnd() * 0.25);
    mesh.setColorAt(inst, c);
    this.bBody.push(body); this.bState.push(BS.Fixed); this.bMesh.push(mesh); this.bInst.push(inst); this.bHome.push(home); this.bHalf.push(half.clone());
    this.bCol.push(col); this.bRow.push(row); this.bRise.push({ from: new THREE.Matrix4(), t: 0 });
    col.blocks.push(idx);
  }

  private staticMesh(g: THREE.BufferGeometry, m: THREE.Material, x: number, y: number, z: number, ry = 0) {
    const mesh = new THREE.Mesh(g, m); mesh.position.set(x, y, z); mesh.rotation.y = ry; mesh.castShadow = mesh.receiveShadow = true; this.group.add(mesh); return mesh;
  }
  private fixedCollider(cd: RAPIER.ColliderDesc, x: number, y: number, z: number, ry = 0) {
    const b = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed().setTranslation(x, y, z).setRotation(this.q.setFromAxisAngle(UP, ry)));
    this.world.createCollider(cd, b);
  }

  private buildTower(ring: Ring, x: number, z: number, d: RingDef, stoneMat: THREE.Material, woodMat: THREE.Material, roofMat: THREE.Material) {
    if (d.mat === 'wood') {
      // timber watchtower on four posts
      const g: THREE.BufferGeometry[] = [];
      for (const [ox, oz] of [[-1, -1], [1, -1], [-1, 1], [1, 1]]) { const p = new THREE.BoxGeometry(0.3, d.towerH, 0.3); p.translate(ox * 1.2, d.towerH / 2, oz * 1.2); g.push(p); }
      const plat = new THREE.BoxGeometry(3.4, 0.25, 3.4); plat.translate(0, d.towerH - 1.6, 0); g.push(plat);
      const wallB = new THREE.BoxGeometry(3.4, 1.1, 3.4); wallB.translate(0, d.towerH - 1.0, 0); g.push(wallB);
      const lower = new THREE.CylinderGeometry(d.towerR, d.towerR, 4.2, 9); lower.translate(0, 1.8, 0); g.push(lower);
      this.staticMesh(mergeGeometries(g.map((x) => x.toNonIndexed()))!, woodMat, x, 0, z);
      const roof = new THREE.ConeGeometry(2.7, 2.2, 4); roof.rotateY(Math.PI / 4); this.staticMesh(roof, roofMat, x, d.towerH + 0.9, z);
      this.fixedCollider(RAPIER.ColliderDesc.cylinder(d.towerH / 2, 1.8), x, d.towerH / 2, z);
      ring.towerTops.push({ x, z, y: d.towerH - 1.45 });
      return;
    }
    const body = new THREE.CylinderGeometry(d.towerR * 0.95, d.towerR * 1.08, d.towerH, 18, 6);
    const tex = (stoneMat as THREE.MeshStandardMaterial).map!.clone(); tex.needsUpdate = true; tex.repeat.set(4, 3);
    const tm = (stoneMat as THREE.MeshStandardMaterial).clone(); tm.map = tex;
    this.staticMesh(body, tm, x, d.towerH / 2 - 0.2, z);
    // crenellated top
    const g: THREE.BufferGeometry[] = [];
    const ringTop = new THREE.CylinderGeometry(d.towerR * 1.12, d.towerR * 1.02, 0.6, 18); ringTop.translate(0, d.towerH, 0); g.push(ringTop.toNonIndexed());
    for (let i = 0; i < 10; i++) { const a = (i / 10) * Math.PI * 2; const b = new THREE.BoxGeometry(0.8, 0.9, 0.45); b.rotateY(-a); b.translate(Math.cos(a) * d.towerR * 1.02, d.towerH + 0.75, Math.sin(a) * d.towerR * 1.02); g.push(b.toNonIndexed()); }
    this.staticMesh(mergeGeometries(g)!, stoneMat, x, -0.2, z);
    if (d.towerH > 10) { const roof = new THREE.ConeGeometry(d.towerR * 0.9, 4.2, 14); this.staticMesh(roof, roofMat, x, d.towerH + 2.6, z); const c = new THREE.CylinderGeometry(d.towerR * 0.75, d.towerR * 0.75, 1.2, 14); this.staticMesh(c, woodMat, x, d.towerH + 0.6, z); }
    this.fixedCollider(RAPIER.ColliderDesc.cylinder(d.towerH / 2, d.towerR), x, d.towerH / 2, z);
    ring.towerTops.push({ x, z, y: d.towerH + 0.2 - (d.towerH > 10 ? 0 : 0) });
  }

  private buildGate(ring: Ring, gx: number, gz: number, dx: number, dz: number, nx: number, nz: number, half: number, stoneMat: THREE.Material, woodMat: THREE.Material, roofMat: THREE.Material, darkWood: THREE.Material) {
    const d = ring.def; const yaw = Math.atan2(-dz, dx);
    if (d.mat === 'wood') {
      // two gate posts and a fighting platform above
      for (const s of [-1, 1]) { const x = gx + dx * s * (half + 0.15), z = gz + dz * s * (half + 0.15); this.staticMesh(new THREE.CylinderGeometry(0.45, 0.5, 7.2, 8), woodMat, x, 3.3, z); this.fixedCollider(RAPIER.ColliderDesc.cylinder(3.6, 0.5), x, 3.3, z); }
      const top = new THREE.BoxGeometry(half * 2 + 1.6, 0.6, 2.4); this.staticMesh(top, darkWood, gx, 5.8, gz, yaw);
      const roof = new THREE.BoxGeometry(half * 2 + 2.0, 0.2, 2.8); const rm = this.staticMesh(roof, roofMat, gx, 7.4, gz, yaw); rm.rotation.x = 0;
      ring.towerTops.push({ x: gx - nx * 0.3, z: gz - nz * 0.3, y: 6.1 });
    } else {
      // gatehouse: two half-round towers and an arch block over the passage
      for (const s of [-1, 1]) {
        const x = gx + dx * s * (half + 1.9) + nx * 0.6, z = gz + dz * s * (half + 1.9) + nz * 0.6;
        this.buildTower(ring, x, z, { ...d, towerR: 2.4, towerH: d.rows * d.rowH + 3 }, stoneMat, woodMat, roofMat);
      }
      const archH = d.rows * d.rowH - 4.6;
      const arch = new RoundedBoxGeometry(half * 2 + 1.2, archH, d.thick + 0.6, 1, 0.1);
      this.staticMesh(arch, stoneMat, gx, 4.6 + archH / 2 - 0.15, gz, yaw);
      this.fixedCollider(RAPIER.ColliderDesc.cuboid(half + 0.6, archH / 2, d.thick / 2 + 0.3), gx, 4.6 + archH / 2 - 0.15, gz, yaw);
    }
    // door leaves (destructible by rams)
    const doorH = d.mat === 'wood' ? 4.2 : 4.5;
    for (const s of [-1, 1]) {
      const cx = gx + dx * s * half / 2, cz = gz + dz * s * half / 2;
      const idx = this.bBody.length;
      const body = this.world.createRigidBody(RAPIER.RigidBodyDesc.fixed().setTranslation(cx, doorH / 2 - 0.1, cz).setRotation(this.q.setFromAxisAngle(UP, yaw)));
      this.world.createCollider(RAPIER.ColliderDesc.cuboid(half / 2 - 0.02, doorH / 2, 0.16).setDensity(0.8), body);
      const inst = this.doorMesh.count++;
      const home = new THREE.Matrix4().compose(new THREE.Vector3(cx, doorH / 2 - 0.1, cz), this.q.setFromAxisAngle(UP, yaw), new THREE.Vector3(half - 0.04, doorH, 0.32));
      this.doorMesh.setMatrixAt(inst, home);
      this.bBody.push(body); this.bState.push(BS.Fixed); this.bMesh.push(this.doorMesh); this.bInst.push(inst); this.bHome.push(home); this.bHalf.push(new THREE.Vector3(half / 2, doorH / 2, 0.16));
      this.bCol.push(null as unknown as Column); this.bRow.push(-1); this.bRise.push({ from: new THREE.Matrix4(), t: 0 });
      ring.gateBodies.push(idx);
    }
  }

  private buildKeep(kind: StageDef['keep'], stoneMat: THREE.Material, woodMat: THREE.Material, roofMat: THREE.Material) {
    this.keepPos.set(-2, 0, 0);
    if (kind === 'hall') {
      this.staticMesh(new THREE.BoxGeometry(9, 4.2, 6), woodMat, -2, 1.9, 0);
      const roof = new THREE.CylinderGeometry(0.01, 4.6, 9.6, 3, 1); roof.rotateZ(Math.PI / 2); roof.rotateX(Math.PI / 6 * 0); const r = this.staticMesh(roof, roofMat, -2, 5.1, 0); r.rotation.x = Math.PI / 2; r.scale.set(1, 1, 0.7);
      this.fixedCollider(RAPIER.ColliderDesc.cuboid(4.5, 2.1, 3), -2, 1.9, 0);
      return;
    }
    const h = kind === 'great' ? 22 : 17, w = kind === 'great' ? 12 : 10;
    const tex = (stoneMat as THREE.MeshStandardMaterial).map!.clone(); tex.needsUpdate = true; tex.repeat.set(3, 5);
    const tm = (stoneMat as THREE.MeshStandardMaterial).clone(); tm.map = tex;
    this.staticMesh(new RoundedBoxGeometry(w, h, w, 2, 0.3), tm, -2, h / 2 - 0.3, 0);
    for (const [ox, oz] of [[-1, -1], [1, -1], [-1, 1], [1, 1]]) {
      this.staticMesh(new THREE.CylinderGeometry(1.3, 1.3, h + 3, 12), tm, -2 + ox * w / 2, (h + 3) / 2 - 0.3, oz * w / 2);
      this.staticMesh(new THREE.ConeGeometry(1.6, 3.2, 12), roofMat, -2 + ox * w / 2, h + 4.2, oz * w / 2);
    }
    const g: THREE.BufferGeometry[] = [];
    for (let i = 0; i < 16; i++) { const t = i / 16; const side = Math.floor(t * 4); const f = (t * 4) % 1 - 0.5; const ox = [f * w, w / 2, -f * w, -w / 2][side], oz = [-w / 2, f * w, w / 2, -f * w][side]; const b = new THREE.BoxGeometry(0.9, 1, 0.9); b.translate(-2 + ox, h + 0.2, oz); g.push(b); }
    this.staticMesh(mergeGeometries(g)!, stoneMat, 0, 0, 0);
    this.fixedCollider(RAPIER.ColliderDesc.cuboid(w / 2, h / 2, w / 2), -2, h / 2, 0);
    // banner
    const pole = this.staticMesh(new THREE.CylinderGeometry(0.08, 0.08, 6, 6), woodMat, -2, h + 3, 0); void pole;
    const flag = new THREE.Mesh(new THREE.PlaneGeometry(3, 1.8, 8, 2), new THREE.MeshStandardMaterial({ color: '#8f1d1d', side: THREE.DoubleSide, roughness: 0.8 }));
    flag.position.set(-0.5, h + 5, 0); flag.name = 'flag'; this.group.add(flag);
  }

  private buildYard(rnd: () => number, woodMat: THREE.Material, roofMat: THREE.Material) {
    // a few houses and stores along the inner west side (behind the keep, away from the assault)
    const inner = this.rings[this.rings.length - 1];
    const R = inner.def.R * 0.62;
    for (let i = 0; i < 6; i++) {
      const a = Math.PI * 0.62 + (i / 5) * Math.PI * 0.76;
      const x = Math.cos(a) * R, z = Math.sin(a) * R;
      const w = 3 + rnd() * 2, dd = 2.6 + rnd() * 1.4, h = 2.4 + rnd();
      this.staticMesh(new THREE.BoxGeometry(w, h, dd), woodMat, x, h / 2 - 0.2, z, -a);
      const roof = new THREE.CylinderGeometry(0.01, dd * 0.78, w + 0.3, 3, 1); roof.rotateZ(Math.PI / 2);
      const r = this.staticMesh(roof, roofMat, x, h + dd * 0.22, z, -a); r.scale.set(1, 0.8, 1);
    }
  }

  // ---------- runtime ----------
  colAt(ring: Ring, a: number): Column | null {
    const d = ring.def, n = d.sides, step = (Math.PI * 2) / n;
    let t = (a - ring.rot) % (Math.PI * 2); if (t < 0) t += Math.PI * 2;
    const k = Math.min(n - 1, Math.floor(t / step));
    const r = this.radiusAt(ring, a);
    const px = Math.cos(a) * r, pz = Math.sin(a) * r;
    const [ax, az] = ring.verts[k];
    const side = ring.bySide[k];
    if (!side.length) return null;
    const s = (px - ax) * side[0].dx + (pz - az) * side[0].dz;
    let best: Column | null = null, bd = d.colLen * 0.75;
    for (const c of side) { const cs = (c.x - ax) * c.dx + (c.z - az) * c.dz; const dd = Math.abs(cs - s); if (dd < bd) { bd = dd; best = c; } }
    return best;
  }

  /** Height of the standing wall walk at angle a on a ring, or -1 if there is no wall (gap, gate). */
  walkHeight(ring: Ring, a: number) {
    const c = this.colAt(ring, a);
    if (!c) return ring.def.walkY; // towers / gate span stay up
    if (ring.def.mat === 'wood') return c.intact > 0 ? ring.def.walkY : -1;
    return c.intact * ring.def.rowH;
  }

  isPassable(ring: Ring, a: number, pad = 0) {
    for (const o of ring.openings) if (Math.abs(Math.atan2(Math.sin(a - o.angle), Math.cos(a - o.angle))) < o.half - pad) return true;
    return false;
  }

  recomputeOpenings() {
    for (const ring of this.rings) {
      const ops: Ring['openings'] = [];
      if (ring.gateOpen) ops.push({ angle: ring.gateCol.angle, half: 2.0 / ring.def.R, gate: true });
      for (const side of ring.bySide) {
        let runStart = -1;
        const low = (c: Column) => c.intact * ring.def.rowH <= (ring.def.mat === 'wood' ? 0.01 : 1.6);
        for (let i = 0; i <= side.length; i++) {
          const ok = i < side.length && low(side[i]);
          if (ok && runStart < 0) runStart = i;
          if (!ok && runStart >= 0) {
            const width = (i - runStart) * ring.def.colLen;
            if (width >= 1.4) {
              const a0 = side[runStart].angle, a1 = side[i - 1].angle;
              const mid = Math.atan2(Math.sin(a0) + Math.sin(a1), Math.cos(a0) + Math.cos(a1));
              ops.push({ angle: mid, half: (width / 2 - 0.3) / ring.def.R + 0.004, gate: false });
            }
            runStart = -1;
          }
        }
      }
      ring.openings = ops;
    }
    this.dirty = false;
  }

  private knock(idx: number, ix: number, iy: number, iz: number) {
    if (this.bState[idx] !== BS.Fixed) return;
    const b = this.bBody[idx];
    b.setBodyType(RAPIER.RigidBodyType.Dynamic, true);
    b.applyImpulse({ x: ix, y: iy, z: iz }, true);
    b.applyTorqueImpulse({ x: (Math.random() - 0.5) * Math.abs(ix + iz) * 0.3, y: 0, z: (Math.random() - 0.5) * Math.abs(ix + iz) * 0.3 }, true);
    this.bState[idx] = BS.Dynamic; this.dynamicList.push(idx); this.brokenCount++;
    const col = this.bCol[idx];
    if (col) {
      const row = this.bRow[idx];
      if (row < col.intact) {
        // everything above loses support
        const oldIntact = col.intact; col.intact = row;
        for (const j of col.blocks) if (this.bRow[j] > row && this.bState[j] === BS.Fixed) {
          const bb = this.bBody[j]; bb.setBodyType(RAPIER.RigidBodyType.Dynamic, true);
          bb.applyImpulse({ x: ix * 0.15 + (Math.random() - 0.5) * 2, y: 0, z: iz * 0.15 + (Math.random() - 0.5) * 2 }, true);
          this.bState[j] = BS.Dynamic; this.dynamicList.push(j); this.brokenCount++;
        }
        if (oldIntact !== col.intact) this.dirty = true;
        const p = b.translation(); this.onCollapse?.(p.x, p.y, p.z, oldIntact - row);
      }
    }
  }

  /** A projectile at p with velocity v and radius r: break the blocks it hits. Returns true if it struck the wall. */
  impact(p: { x: number; y: number; z: number }, v: { x: number; y: number; z: number }, r: number) {
    const a = Math.atan2(p.z, p.x), pr = Math.hypot(p.x, p.z);
    let hit = false;
    for (const ring of this.rings) {
      const rr = this.radiusAt(ring, a) * Math.cos(0);
      if (Math.abs(pr - rr) > ring.def.thick / 2 + r + 0.3) continue;
      const col = this.colAt(ring, a);
      if (!col) continue;
      const top = ring.def.mat === 'wood' ? ring.def.rowH : (ring.def.rows + 1) * ring.def.rowH;
      if (p.y > top + r) continue;
      const speed = Math.hypot(v.x, v.y, v.z);
      const power = ring.def.mat === 'wood' ? speed * 1.6 : speed * 2.2;
      const side = ring.bySide[col.side]; const ci = side.indexOf(col);
      const rowHit = ring.def.mat === 'wood' ? 0 : Math.max(0, Math.min(ring.def.rows - 1, Math.floor(p.y / ring.def.rowH)));
      if (ring.def.mat === 'wood') {
        // logs snap: the hit log and its neighbours go flying
        for (let o = -2; o <= 2; o++) { const c = side[ci + o]; if (!c) continue; c.hp = 0; for (const j of c.blocks) { const f = power * (o === 0 ? 1 : 0.6); this.knock(j, v.x / speed * f, f * 0.25 + 1, v.z / speed * f); } }
      } else {
        // stone: a column takes several hits before it gives way; each hit chips the parapet
        col.hp -= 1;
        for (const o of [-1, 1]) { const c = side[ci + o]; if (c) c.hp -= 0.35; }
        for (let o = -1; o <= 1; o++) {
          const c = side[ci + o]; if (!c) continue;
          if (c.hp <= 0) {
            const j = c.blocks.find((b) => this.bRow[b] === Math.min(rowHit, c.intact - 1));
            if (j !== undefined) this.knock(j, v.x / speed * power, Math.abs(v.y) / speed * power * 0.2 + 1, v.z / speed * power);
          } else if (o === 0) {
            // chip the top course
            const top = c.blocks.filter((b) => this.bState[b] === BS.Fixed).sort((a, b) => this.bRow[b] - this.bRow[a])[0];
            if (top !== undefined && this.bRow[top] >= c.intact - 1 && Math.random() < 0.7) this.knock(top, v.x / speed * power * 0.4, 2, v.z / speed * power * 0.4);
          }
        }
      }
      hit = true;
    }
    if (hit) this.recomputeOpenings();
    return hit;
  }

  damageGate(ring: Ring, dmg: number) {
    if (ring.gateOpen) return;
    ring.gateHp -= dmg;
    if (ring.gateHp <= 0) {
      ring.gateOpen = true;
      for (const j of ring.gateBodies) {
        const b = this.bBody[j]; b.setBodyType(RAPIER.RigidBodyType.Dynamic, true);
        b.applyImpulse({ x: -ring.gateCol.nx * 120, y: 20, z: -ring.gateCol.nz * 120 }, true);
        this.bState[j] = BS.Dynamic; this.dynamicList.push(j);
      }
      this.recomputeOpenings();
      const g = ring.gateCol; this.onCollapse?.(g.x, 2, g.z, 6);
    }
  }

  /** Rest-phase repair: up to n broken blocks rise back into place, lowest first. */
  repair(n: number) {
    const broken: number[] = [];
    for (let i = 0; i < this.bBody.length; i++) if (this.bCol[i] && this.bState[i] !== BS.Fixed && this.bState[i] !== BS.Rising) broken.push(i);
    broken.sort((a, b) => this.bRow[a] - this.bRow[b]);
    let done = 0;
    for (const j of broken.slice(0, n)) {
      const b = this.bBody[j];
      this.m4.copy(this.bMesh[j].instanceMatrix.array.length ? this.readMatrix(j) : this.bHome[j]);
      this.bRise[j].from.copy(this.m4); this.bRise[j].t = -Math.random() * 1.5 - this.bRow[j] * 0.15;
      b.setBodyType(RAPIER.RigidBodyType.Fixed, false);
      const h = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3(); this.bHome[j].decompose(h, q, s);
      b.setTranslation(h, false); b.setRotation(q, false);
      this.bState[j] = BS.Rising; done++;
    }
    // columns recover as their blocks come back
    for (const ring of this.rings) for (const c of ring.cols) {
      let k = 0; while (k < c.blocks.length && (this.bState[c.blocks[k]] === BS.Fixed || this.bState[c.blocks[k]] === BS.Rising) && this.bRow[c.blocks[k]] === k) k++;
      c.intact = Math.min(k, ring.def.rows);
      if (c.intact >= ring.def.rows) c.hp = ring.def.mat === 'wood' ? 1 : 4;
    }
    this.dynamicList = this.dynamicList.filter((j) => this.bState[j] === BS.Dynamic || this.bState[j] === BS.Rubble);
    this.recomputeOpenings();
    return done;
  }

  private readMatrix(j: number) { const m = new THREE.Matrix4(); this.bMesh[j].getMatrixAt(this.bInst[j], m); return m; }

  update(dt: number) {
    let any = false;
    for (let k = this.dynamicList.length - 1; k >= 0; k--) {
      const j = this.dynamicList[k];
      if (this.bState[j] !== BS.Dynamic) { this.dynamicList.splice(k, 1); continue; }
      const b = this.bBody[j];
      const t = b.translation(), r = b.rotation(), h = this.bHalf[j];
      const isLog = this.bMesh[j] === this.woodMesh;
      this.m4.compose(this.v.set(t.x, t.y, t.z), this.q.set(r.x, r.y, r.z, r.w), this.s.set(h.x * 2, h.y * 2, isLog ? h.x * 2 : h.z * 2));
      this.bMesh[j].setMatrixAt(this.bInst[j], this.m4); any = true;
      if (b.isSleeping() || t.y < -20) { this.bState[j] = BS.Rubble; b.setBodyType(RAPIER.RigidBodyType.Fixed, false); }
    }
    // rising blocks during repair
    for (let j = 0; j < this.bState.length; j++) {
      if (this.bState[j] !== BS.Rising) continue;
      const rs = this.bRise[j]; rs.t += dt;
      const t = Math.max(0, Math.min(1, rs.t / 1.2));
      const e = t * t * (3 - 2 * t);
      const a = new THREE.Vector3(), aq = new THREE.Quaternion(), as = new THREE.Vector3(); rs.from.decompose(a, aq, as);
      const b = new THREE.Vector3(), bq = new THREE.Quaternion(), bs = new THREE.Vector3(); this.bHome[j].decompose(b, bq, bs);
      a.lerp(b, e); a.y += Math.sin(e * Math.PI) * 1.5; aq.slerp(bq, e); as.lerp(bs, e);
      this.m4.compose(a, aq, as); this.bMesh[j].setMatrixAt(this.bInst[j], this.m4); any = true;
      if (t >= 1) this.bState[j] = BS.Fixed;
    }
    if (any) { this.stoneMesh.instanceMatrix.needsUpdate = true; this.woodMesh.instanceMatrix.needsUpdate = true; this.doorMesh.instanceMatrix.needsUpdate = true; }
    for (const ring of this.rings) for (const L of ring.ladders) {
      if (L.placed && !L.mesh) {
        const h = ring.def.walkY + 1.0, len = Math.hypot(h, 1.6);
        const g: THREE.BufferGeometry[] = [];
        for (const s of [-0.28, 0.28]) { const r = new THREE.BoxGeometry(0.08, len, 0.08); r.translate(s, len / 2, 0); g.push(r); }
        for (let y = 0.4; y < len; y += 0.45) { const r = new THREE.BoxGeometry(0.56, 0.05, 0.05); r.translate(0, y, 0); g.push(r); }
        const m = new THREE.Mesh(mergeGeometries(g)!, this.ladderMat); m.castShadow = true;
        const piv = new THREE.Group(); piv.position.set(L.x, 0, L.z); piv.rotation.y = -Math.atan2(L.nz, L.nx) + Math.PI / 2;
        piv.userData.lean = Math.atan2(1.6, h); m.rotation.x = 0; piv.add(m); this.ladderGroup.add(piv); L.mesh = piv;
      }
      if (L.mesh) {
        const piv = L.mesh; const lean = piv.userData.lean as number;
        const goal = L.down > 0 ? 1.45 : 0; L.tilt += (goal - L.tilt) * Math.min(1, dt * (goal ? 2.5 : 1.2));
        (piv.children[0] as THREE.Mesh).rotation.x = -(lean + L.tilt);
        piv.position.y = 0;
        L.down = Math.max(0, L.down - dt);
        piv.visible = L.placed;
      }
    }
    if (this.dirty) this.recomputeOpenings();
    const flag = this.group.getObjectByName('flag') as THREE.Mesh | undefined;
    if (flag) { const p = flag.geometry.attributes.position as THREE.BufferAttribute; const time = performance.now() / 1000; for (let i = 0; i < p.count; i++) { const x = p.getX(i) + 1.5; p.setZ(i, Math.sin(x * 2.2 - time * 5) * 0.18 * x); } p.needsUpdate = true; }
  }

  /** Wall integrity 0..1 for the HUD. */
  integrity() {
    let total = 0, ok = 0;
    for (const ring of this.rings) for (const c of ring.cols) { total += ring.def.rows; ok += c.intact; }
    return total ? ok / total : 1;
  }
}
