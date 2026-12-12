import * as THREE from 'three';
import { heightAt } from './terrain';
import { clamp } from './rng';

// Free camera for touch and mouse: one finger orbits, two fingers pinch-zoom and pan,
// plus smooth flights to preset views (overview, gate, wall walk, follow the charge).
export class CamCtl {
  target = new THREE.Vector3(10, 2, 0);
  yaw = -0.6; pitch = 0.55; dist = 120;
  goal: { target: THREE.Vector3; yaw: number; pitch: number; dist: number } | null = null;
  follow: (() => THREE.Vector3 | null) | null = null;
  private pointers = new Map<number, { x: number; y: number }>();
  private lastPinch = 0; private lastMid = { x: 0, y: 0 };
  userMoved = 0;
  constructor(public cam: THREE.PerspectiveCamera, el: HTMLElement) {
    el.addEventListener('pointerdown', (e) => { el.setPointerCapture(e.pointerId); this.pointers.set(e.pointerId, { x: e.clientX, y: e.clientY }); this.goal = null; this.follow = null; this.resetPinch(); });
    el.addEventListener('pointerup', (e) => { this.pointers.delete(e.pointerId); this.resetPinch(); });
    el.addEventListener('pointercancel', (e) => { this.pointers.delete(e.pointerId); this.resetPinch(); });
    el.addEventListener('pointermove', (e) => {
      const p = this.pointers.get(e.pointerId); if (!p) return;
      const dx = e.clientX - p.x, dy = e.clientY - p.y; p.x = e.clientX; p.y = e.clientY;
      this.userMoved = performance.now();
      if (this.pointers.size === 1) {
        if (e.buttons === 2 || e.shiftKey) this.pan(dx, dy);
        else { this.yaw -= dx * 0.005; this.pitch = clamp(this.pitch + dy * 0.004, 0.04, 1.45); }
      } else if (this.pointers.size === 2) {
        const [a, b] = [...this.pointers.values()];
        const d = Math.hypot(a.x - b.x, a.y - b.y), mx = (a.x + b.x) / 2, my = (a.y + b.y) / 2;
        if (this.lastPinch) { this.dist = clamp(this.dist * (this.lastPinch / d), 4, 420); this.pan(mx - this.lastMid.x, my - this.lastMid.y); }
        this.lastPinch = d; this.lastMid = { x: mx, y: my };
      }
    });
    el.addEventListener('wheel', (e) => { e.preventDefault(); this.goal = null; this.dist = clamp(this.dist * Math.exp(e.deltaY * 0.001), 4, 420); this.userMoved = performance.now(); }, { passive: false });
    el.addEventListener('contextmenu', (e) => e.preventDefault());
  }
  private resetPinch() { this.lastPinch = 0; }
  private pan(dx: number, dy: number) {
    const s = this.dist * 0.0016;
    const fx = Math.sin(this.yaw), fz = Math.cos(this.yaw);
    this.target.x += (-dx * fz - dy * fx) * s * -1; this.target.z += (dx * fx - dy * fz) * s * -1;
    this.target.x = clamp(this.target.x, -260, 260); this.target.z = clamp(this.target.z, -260, 260);
  }
  flyTo(t: THREE.Vector3, yaw: number, pitch: number, dist: number) { this.goal = { target: t.clone(), yaw, pitch, dist }; this.follow = null; }
  update(dt: number) {
    if (this.follow) { const p = this.follow(); if (p) this.target.lerp(p, Math.min(1, dt * 2.5)); }
    if (this.goal) {
      const k = Math.min(1, dt * 1.6);
      this.target.lerp(this.goal.target, k);
      let dy = this.goal.yaw - this.yaw; while (dy > Math.PI) dy -= Math.PI * 2; while (dy < -Math.PI) dy += Math.PI * 2;
      this.yaw += dy * k; this.pitch += (this.goal.pitch - this.pitch) * k; this.dist += (this.goal.dist - this.dist) * k;
    }
    const cp = Math.cos(this.pitch);
    const x = this.target.x + Math.sin(this.yaw) * cp * this.dist, z = this.target.z + Math.cos(this.yaw) * cp * this.dist;
    let y = this.target.y + Math.sin(this.pitch) * this.dist;
    y = Math.max(y, heightAt(x, z) + 1.6);
    this.cam.position.set(x, y, z);
    this.cam.lookAt(this.target);
  }
}
