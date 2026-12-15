import * as THREE from 'three';
import { fbm, mulberry32 } from './rng';

// Procedural textures drawn at start-up so the prototype ships with no image files.
type Pix = (u: number, v: number, n: number) => [number, number, number];

function canvasTex(size: number, pix: Pix, freq: number, srgb = true, repeat = 1) {
  const c = document.createElement('canvas');
  c.width = c.height = size;
  const g = c.getContext('2d')!;
  const img = g.createImageData(size, size);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    const u = x / size, v = y / size;
    // tileable noise: blend 4 samples
    const n = tileNoise(u, v, freq);
    const [r, gg, b] = pix(u, v, n);
    const i = (y * size + x) * 4;
    img.data[i] = r; img.data[i + 1] = gg; img.data[i + 2] = b; img.data[i + 3] = 255;
  }
  g.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c);
  t.wrapS = t.wrapT = THREE.RepeatWrapping;
  t.repeat.set(repeat, repeat);
  t.anisotropy = 4;
  if (srgb) t.colorSpace = THREE.SRGBColorSpace;
  return { tex: t, canvas: c };
}

function tileNoise(u: number, v: number, f: number) {
  const a = fbm(u * f, v * f, 5), b = fbm((u - 1) * f, v * f, 5);
  const c = fbm(u * f, (v - 1) * f, 5), d = fbm((u - 1) * f, (v - 1) * f, 5);
  const ab = a * (1 - u) + b * u, cd = c * (1 - u) + d * u;
  return ab * (1 - v) + cd * v;
}

function normalFromCanvas(src: HTMLCanvasElement, strength: number) {
  const s = src.width;
  const g = src.getContext('2d')!;
  const d = g.getImageData(0, 0, s, s).data;
  const h = (x: number, y: number) => d[(((y + s) % s) * s + ((x + s) % s)) * 4] / 255;
  const c = document.createElement('canvas'); c.width = c.height = s;
  const o = c.getContext('2d')!; const img = o.createImageData(s, s);
  for (let y = 0; y < s; y++) for (let x = 0; x < s; x++) {
    const dx = (h(x + 1, y) - h(x - 1, y)) * strength, dy = (h(x, y + 1) - h(x, y - 1)) * strength;
    const l = Math.hypot(dx, dy, 1);
    const i = (y * s + x) * 4;
    img.data[i] = (-dx / l * 0.5 + 0.5) * 255; img.data[i + 1] = (-dy / l * 0.5 + 0.5) * 255; img.data[i + 2] = (1 / l * 0.5 + 0.5) * 255; img.data[i + 3] = 255;
  }
  o.putImageData(img, 0, 0);
  const t = new THREE.CanvasTexture(c); t.wrapS = t.wrapT = THREE.RepeatWrapping; return t;
}

export function makeTextures() {
  const rnd = mulberry32(7);
  // Ground detail: grass with soil patches (tinted further by vertex colours).
  const ground = canvasTex(512, (u, v, n) => {
    const fine = fbm(u * 120, v * 120, 2);
    const k = 0.75 + n * 0.35 + (fine - 0.5) * 0.25;
    return [180 * k, 182 * k, 160 * k];
  }, 10);
  // Stone: rough ashlar face with pits and lichen.
  const stone = canvasTex(256, (u, v, n) => {
    const pit = fbm(u * 40, v * 40, 3);
    const k = 0.62 + n * 0.45 - (pit > 0.72 ? 0.18 : 0);
    const lichen = fbm(u * 6 + 3, v * 6, 3) > 0.62 ? 1 : 0;
    return [205 * k - lichen * 20, 196 * k - lichen * 5, 178 * k - lichen * 30];
  }, 6);
  const stoneN = normalFromCanvas(stone.canvas, 6);
  // Wood: vertical grain for logs, planks and engines.
  const wood = canvasTex(256, (u, v, n) => {
    const grain = Math.sin(u * 90 + n * 14) * 0.5 + 0.5;
    const k = 0.55 + grain * 0.25 + n * 0.25;
    return [150 * k, 108 * k, 70 * k];
  }, 4);
  const woodN = normalFromCanvas(wood.canvas, 4);
  // Roof shingles / thatch.
  const roof = canvasTex(256, (u, v, n) => {
    const row = (v * 16) % 1; const k = 0.5 + n * 0.4 - (row < 0.12 ? 0.2 : 0);
    return [120 * k, 72 * k, 52 * k];
  }, 8);
  void rnd;
  return { ground: ground.tex, stone: stone.tex, stoneN, wood: wood.tex, woodN, roof: roof.tex };
}
export type Textures = ReturnType<typeof makeTextures>;

// Soft round sprite for dust, smoke and fire particles.
export function makeSprite() {
  const c = document.createElement('canvas'); c.width = c.height = 64;
  const g = c.getContext('2d')!;
  const gr = g.createRadialGradient(32, 32, 0, 32, 32, 32);
  gr.addColorStop(0, 'rgba(255,255,255,1)'); gr.addColorStop(0.4, 'rgba(255,255,255,0.55)'); gr.addColorStop(1, 'rgba(255,255,255,0)');
  g.fillStyle = gr; g.fillRect(0, 0, 64, 64);
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; return t;
}
