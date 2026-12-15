import * as THREE from 'three';
import { makeSprite } from './textures';

// Dust clouds when walls fall, smoke from burning houses and trebuchet launches, sparks of clashes.
const PCAP = 6000;
export class FX {
  n = 0;
  pos = new Float32Array(PCAP * 3); vel = new Float32Array(PCAP * 3); life = new Float32Array(PCAP); max = new Float32Array(PCAP);
  size = new Float32Array(PCAP); grow = new Float32Array(PCAP); col = new Float32Array(PCAP * 3); kind = new Uint8Array(PCAP);
  geo = new THREE.BufferGeometry(); points: THREE.Points;
  aSize: THREE.BufferAttribute; aAlpha: THREE.BufferAttribute; aCol: THREE.BufferAttribute; aPos: THREE.BufferAttribute;
  alpha = new Float32Array(PCAP); drawSize = new Float32Array(PCAP);
  fires: { x: number; y: number; z: number; t: number }[] = [];
  constructor(scene: THREE.Scene) {
    this.aPos = new THREE.BufferAttribute(this.pos, 3); this.aPos.setUsage(THREE.DynamicDrawUsage);
    this.aSize = new THREE.BufferAttribute(this.drawSize, 1); this.aAlpha = new THREE.BufferAttribute(this.alpha, 1); this.aCol = new THREE.BufferAttribute(this.col, 3);
    this.geo.setAttribute('position', this.aPos); this.geo.setAttribute('size', this.aSize); this.geo.setAttribute('alpha', this.aAlpha); this.geo.setAttribute('pcol', this.aCol);
    const mat = new THREE.ShaderMaterial({
      uniforms: { map: { value: makeSprite() }, scale: { value: 600 } },
      vertexShader: `attribute float size; attribute float alpha; attribute vec3 pcol; varying float vA; varying vec3 vC; uniform float scale;
        void main(){ vA=alpha; vC=pcol; vec4 mv=modelViewMatrix*vec4(position,1.); gl_PointSize=size*scale/max(1.,-mv.z); gl_Position=projectionMatrix*mv; }`,
      fragmentShader: `uniform sampler2D map; varying float vA; varying vec3 vC; void main(){ vec4 t=texture2D(map,gl_PointCoord); gl_FragColor=vec4(vC,t.a*vA); if(gl_FragColor.a<0.01) discard; }`,
      transparent: true, depthWrite: false,
    });
    this.points = new THREE.Points(this.geo, mat); this.points.frustumCulled = false; scene.add(this.points);
  }
  setScale(h: number) { (this.points.material as THREE.ShaderMaterial).uniforms.scale.value = h * 0.9; }

  emit(x: number, y: number, z: number, vx: number, vy: number, vz: number, life: number, size: number, grow: number, r: number, g: number, b: number, kind = 0) {
    let i = this.n < PCAP ? this.n++ : -1;
    if (i < 0) { i = (Math.random() * PCAP) | 0; }
    this.pos[i * 3] = x; this.pos[i * 3 + 1] = y; this.pos[i * 3 + 2] = z;
    this.vel[i * 3] = vx; this.vel[i * 3 + 1] = vy; this.vel[i * 3 + 2] = vz;
    this.life[i] = life; this.max[i] = life; this.size[i] = size; this.grow[i] = grow; this.kind[i] = kind;
    this.col[i * 3] = r; this.col[i * 3 + 1] = g; this.col[i * 3 + 2] = b;
  }
  dust(x: number, y: number, z: number, amount: number) {
    for (let k = 0; k < amount; k++) {
      const a = Math.random() * 6.28, s = 1 + Math.random() * 4;
      const sh = 0.55 + Math.random() * 0.15;
      this.emit(x + (Math.random() - 0.5) * 2, y + Math.random() * 2, z + (Math.random() - 0.5) * 2, Math.cos(a) * s, 0.5 + Math.random() * 2.5, Math.sin(a) * s, 3 + Math.random() * 4, 1.6 + Math.random() * 1.5, 1.2, sh * 0.95, sh * 0.88, sh * 0.78);
    }
  }
  smoke(x: number, y: number, z: number, amount: number, dark = 0.3) {
    for (let k = 0; k < amount; k++) this.emit(x + (Math.random() - 0.5), y, z + (Math.random() - 0.5), (Math.random() - 0.5) * 0.6 + 0.6, 1.5 + Math.random(), (Math.random() - 0.5) * 0.6, 5 + Math.random() * 4, 1.2, 1.4, dark, dark * 0.95, dark * 0.9);
  }
  spark(x: number, y: number, z: number) {
    for (let k = 0; k < 3; k++) this.emit(x, y, z, (Math.random() - 0.5) * 4, 2 + Math.random() * 2, (Math.random() - 0.5) * 4, 0.35, 0.18, 0, 1, 0.8, 0.45, 1);
  }
  addFire(x: number, y: number, z: number) { this.fires.push({ x, y, z, t: 40 }); }

  step(dt: number) {
    for (let f = this.fires.length - 1; f >= 0; f--) {
      const fi = this.fires[f]; fi.t -= dt; if (fi.t <= 0) { this.fires.splice(f, 1); continue; }
      if (Math.random() < dt * 14) this.emit(fi.x + (Math.random() - 0.5) * 2, fi.y, fi.z + (Math.random() - 0.5) * 2, 0, 2 + Math.random() * 2, 0, 0.8, 0.9, 0.6, 1.0, 0.55, 0.15, 1);
      if (Math.random() < dt * 6) this.smoke(fi.x, fi.y + 2, fi.z, 1, 0.22);
    }
    for (let i = 0; i < this.n; i++) {
      if (this.life[i] <= 0) { this.alpha[i] = 0; continue; }
      this.life[i] -= dt;
      const k = this.kind[i];
      this.vel[i * 3 + 1] += (k === 1 ? -3 : 0.15) * dt;
      const damp = Math.exp(-dt * (k === 1 ? 0.5 : 0.9));
      this.vel[i * 3] *= damp; this.vel[i * 3 + 2] *= damp;
      this.pos[i * 3] += this.vel[i * 3] * dt; this.pos[i * 3 + 1] += this.vel[i * 3 + 1] * dt; this.pos[i * 3 + 2] += this.vel[i * 3 + 2] * dt;
      const t = 1 - this.life[i] / this.max[i];
      this.drawSize[i] = this.size[i] * (1 + this.grow[i] * t * 3);
      this.alpha[i] = (k === 1 ? 1 - t : Math.min(1, t * 6) * (1 - t)) * (k === 1 ? 1 : 0.55);
    }
    this.geo.setDrawRange(0, this.n);
    this.aPos.needsUpdate = true; this.aSize.needsUpdate = true; this.aAlpha.needsUpdate = true; this.aCol.needsUpdate = true;
  }
}
