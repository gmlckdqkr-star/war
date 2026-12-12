import * as THREE from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { Sky } from 'three/examples/jsm/objects/Sky.js';
import { fbm, mulberry32, smoothstep, clamp } from './rng';
import type { Textures } from './textures';

// The castle sits on a low plateau at the origin. The enemy marches in from the east (+x)
// along a broad valley; forested hills close the other sides and mountains ring the horizon.
export function heightAt(x: number, z: number) {
  const r = Math.hypot(x, z);
  const plateau = 1.2 * (1 - smoothstep(55, 120, r)) - 1.2;
  const hills = (fbm(x * 0.006 + 10, z * 0.006 - 4, 4) - 0.45) * 46 * smoothstep(110, 320, r);
  // keep the eastern approach (the valley) gentle
  const valley = x > 0 ? 1 - 0.8 * (1 - smoothstep(60, 170, Math.abs(z))) * smoothstep(40, 120, x) : 1;
  const mountains = smoothstep(380, 620, r) * (90 + 120 * fbm(x * 0.004, z * 0.004, 3));
  const bumps = (fbm(x * 0.05, z * 0.05, 2) - 0.5) * 0.6 * smoothstep(30, 60, r);
  return plateau + hills * valley + mountains + bumps;
}

export function buildTerrain(scene: THREE.Scene, tex: Textures, quality: number) {
  const size = 1400, seg = quality >= 2 ? 320 : 220;
  const geo = new THREE.PlaneGeometry(size, size, seg, seg);
  geo.rotateX(-Math.PI / 2);
  const pos = geo.attributes.position as THREE.BufferAttribute;
  const col = new Float32Array(pos.count * 3);
  const grassA = new THREE.Color('#5b6b34'), grassB = new THREE.Color('#7d7a42'), soil = new THREE.Color('#6e5a41'), rock = new THREE.Color('#77736a'), snow = new THREE.Color('#d8dade');
  const c = new THREE.Color();
  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i), z = pos.getZ(i);
    const h = heightAt(x, z);
    pos.setY(i, h);
    const n = fbm(x * 0.02, z * 0.02, 3);
    c.copy(grassA).lerp(grassB, n);
    // trampled road from the east to the gate, and bare earth round the walls
    const road = Math.abs(z + Math.sin(x * 0.02) * 6) < 7 + n * 4 && x > 20 ? 1 : 0;
    const r = Math.hypot(x, z);
    const worn = 1 - smoothstep(30, 62, r);
    c.lerp(soil, clamp(road * 0.75 + worn * 0.55 + (n > 0.68 ? 0.3 : 0), 0, 1));
    const e = 2;
    const slope = Math.abs(heightAt(x + e, z) - heightAt(x - e, z)) + Math.abs(heightAt(x, z + e) - heightAt(x, z - e));
    c.lerp(rock, smoothstep(2.5, 6, slope));
    c.lerp(snow, smoothstep(150, 200, h));
    col[i * 3] = c.r; col[i * 3 + 1] = c.g; col[i * 3 + 2] = c.b;
  }
  geo.setAttribute('color', new THREE.BufferAttribute(col, 3));
  geo.computeVertexNormals();
  const t = tex.ground.clone(); t.needsUpdate = true; t.repeat.set(140, 140);
  const mat = new THREE.MeshStandardMaterial({ map: t, vertexColors: true, roughness: 0.95, metalness: 0 });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.receiveShadow = true;
  scene.add(mesh);
  return mesh;
}

export function buildTrees(scene: THREE.Scene, quality: number) {
  const rnd = mulberry32(42);
  const trunk = new THREE.CylinderGeometry(0.18, 0.28, 3, 5); trunk.translate(0, 1.5, 0);
  const c1 = new THREE.ConeGeometry(2.2, 4.5, 7); c1.translate(0, 4.6, 0);
  const c2 = new THREE.ConeGeometry(1.6, 3.6, 7); c2.translate(0, 6.6, 0);
  const c3 = new THREE.ConeGeometry(1.0, 2.6, 7); c3.translate(0, 8.3, 0);
  const paint = (g: THREE.BufferGeometry, hex: string) => { const cc = new THREE.Color(hex); const a = new Float32Array(g.attributes.position.count * 3); for (let i = 0; i < a.length; i += 3) { a[i] = cc.r; a[i + 1] = cc.g; a[i + 2] = cc.b; } g.setAttribute('color', new THREE.BufferAttribute(a, 3)); return g; };
  const pine = mergeGeometries([paint(trunk, '#4a3526'), paint(c1, '#2f4a2c'), paint(c2, '#34522f'), paint(c3, '#3a5a33')])!;
  const count = quality >= 2 ? 4200 : 2600;
  const mat = new THREE.MeshStandardMaterial({ vertexColors: true, roughness: 0.9, flatShading: true });
  const inst = new THREE.InstancedMesh(pine, mat, count);
  const m = new THREE.Matrix4(), q = new THREE.Quaternion(), s = new THREE.Vector3(), p = new THREE.Vector3();
  const tint = new THREE.Color();
  let n = 0, guard = 0;
  while (n < count && guard++ < count * 20) {
    const x = (rnd() - 0.5) * 1100, z = (rnd() - 0.5) * 1100;
    const r = Math.hypot(x, z);
    if (r < 110 || r > 560) continue;
    // clearings: the valley floor and the battlefield stay open
    if (x > 30 && Math.abs(z) < 95 + fbm(x * 0.01, 3) * 40) continue;
    if (fbm(x * 0.012, z * 0.012, 3) < 0.42) continue;
    const h = heightAt(x, z);
    if (h > 140) continue;
    const sc = 0.8 + rnd() * 0.9;
    p.set(x, h - 0.2, z); q.setFromAxisAngle(new THREE.Vector3(0, 1, 0), rnd() * 6.28); s.set(sc, sc * (0.85 + rnd() * 0.4), sc);
    m.compose(p, q, s); inst.setMatrixAt(n, m);
    tint.setHSL(0.27 + rnd() * 0.06, 0.25 + rnd() * 0.2, 0.75 + rnd() * 0.3); inst.setColorAt(n, tint);
    n++;
  }
  inst.count = n;
  inst.castShadow = true; inst.receiveShadow = true;
  scene.add(inst);
  // scattered boulders on the field
  const rock = new THREE.DodecahedronGeometry(1, 0);
  const rocks = new THREE.InstancedMesh(rock, new THREE.MeshStandardMaterial({ color: '#7b766d', roughness: 1, flatShading: true }), 260);
  for (let i = 0; i < 260; i++) {
    const a = rnd() * 6.28, r = 70 + rnd() * 300; const x = Math.cos(a) * r, z = Math.sin(a) * r;
    const sc = 0.3 + rnd() * 1.4;
    p.set(x, heightAt(x, z) - sc * 0.3, z); q.setFromEuler(new THREE.Euler(rnd() * 3, rnd() * 3, rnd() * 3)); s.set(sc, sc * 0.7, sc);
    m.compose(p, q, s); rocks.setMatrixAt(i, m);
  }
  rocks.castShadow = true; rocks.receiveShadow = true; scene.add(rocks);
}

export function buildSky(scene: THREE.Scene, renderer: THREE.WebGLRenderer) {
  const sky = new Sky(); sky.scale.setScalar(4000);
  const u = sky.material.uniforms;
  u.turbidity.value = 6; u.rayleigh.value = 1.6; u.mieCoefficient.value = 0.006; u.mieDirectionalG.value = 0.86;
  const sun = new THREE.Vector3().setFromSphericalCoords(1, THREE.MathUtils.degToRad(72), THREE.MathUtils.degToRad(215));
  u.sunPosition.value.copy(sun);
  scene.add(sky);
  // bake an environment map from the sky for soft image-based light
  const pm = new THREE.PMREMGenerator(renderer);
  const envScene = new THREE.Scene(); const s2 = new Sky(); s2.scale.setScalar(1000); (s2.material.uniforms.sunPosition.value as THREE.Vector3).copy(sun);
  Object.assign(s2.material.uniforms.turbidity, { value: 6 }); envScene.add(s2);
  const env = pm.fromScene(envScene as unknown as THREE.Scene).texture;
  scene.environment = env;
  scene.environmentIntensity = 0.55;
  return sun;
}
