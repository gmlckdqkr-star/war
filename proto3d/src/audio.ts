// Synthesised sound (no audio files): wind and battle din, the horn of relief, impacts and volleys.
export class Audio {
  ctx: AudioContext | null = null; master!: GainNode; din!: GainNode; noise!: AudioBuffer;
  muted = false;
  start() {
    if (this.ctx) { if (this.ctx.state === 'suspended') this.ctx.resume().catch(() => {}); return; }
    const C = (window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext);
    this.ctx = new C(); this.master = this.ctx.createGain(); this.master.gain.value = 0.7; this.master.connect(this.ctx.destination);
    const len = this.ctx.sampleRate * 2; this.noise = this.ctx.createBuffer(1, len, this.ctx.sampleRate);
    const d = this.noise.getChannelData(0); let b = 0; for (let i = 0; i < len; i++) { b = 0.97 * b + 0.03 * (Math.random() * 2 - 1); d[i] = b * 3; }
    // wind bed
    const wind = this.loopNoise(); const wf = this.ctx.createBiquadFilter(); wf.type = 'lowpass'; wf.frequency.value = 500; const wg = this.ctx.createGain(); wg.gain.value = 0.12; wind.connect(wf).connect(wg).connect(this.master);
    // crowd/battle din, louder with more melee
    const dn = this.loopNoise(); const df = this.ctx.createBiquadFilter(); df.type = 'bandpass'; df.frequency.value = 900; df.Q.value = 0.6; this.din = this.ctx.createGain(); this.din.gain.value = 0; dn.connect(df).connect(this.din).connect(this.master);
  }
  private loopNoise() { const s = this.ctx!.createBufferSource(); s.buffer = this.noise; s.loop = true; s.start(); return s; }
  setDin(level: number) { if (this.ctx) this.din.gain.setTargetAtTime(Math.min(0.5, level), this.ctx.currentTime, 0.4); }
  mute(m: boolean) { this.muted = m; if (this.ctx) this.master.gain.value = m ? 0 : 0.7; }
  horn() {
    const c = this.ctx; if (!c) return; const t = c.currentTime;
    const g = c.createGain(); g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(0.35, t + 0.25); g.gain.setValueAtTime(0.35, t + 1.6); g.gain.linearRampToValueAtTime(0.0, t + 2.6);
    const f = c.createBiquadFilter(); f.type = 'lowpass'; f.frequency.value = 1400; f.Q.value = 3;
    for (const [mul, det] of [[1, 0], [2, 4], [1.5, -3]]) {
      const o = c.createOscillator(); o.type = 'sawtooth'; o.frequency.setValueAtTime(146 * mul, t); o.frequency.linearRampToValueAtTime(155 * mul, t + 0.3); o.frequency.setValueAtTime(155 * mul, t + 1.4); o.frequency.linearRampToValueAtTime(196 * mul, t + 1.6);
      o.detune.value = det; const vib = c.createOscillator(); vib.frequency.value = 5; const vg = c.createGain(); vg.gain.value = 2; vib.connect(vg).connect(o.frequency); vib.start(t); vib.stop(t + 2.7);
      const og = c.createGain(); og.gain.value = mul === 1 ? 0.5 : 0.18; o.connect(og).connect(f); o.start(t); o.stop(t + 2.7);
    }
    f.connect(g).connect(this.master);
  }
  thud(dist: number, big = true) {
    const c = this.ctx; if (!c) return; const t = c.currentTime;
    const s = c.createBufferSource(); s.buffer = this.noise; const f = c.createBiquadFilter(); f.type = 'lowpass'; f.frequency.value = big ? 220 : 600;
    const g = c.createGain(); const v = Math.max(0.05, 1 - dist / 300) * (big ? 1.2 : 0.4); g.gain.setValueAtTime(v, t); g.gain.exponentialRampToValueAtTime(0.001, t + (big ? 1.4 : 0.3));
    s.connect(f).connect(g).connect(this.master); s.start(t, Math.random()); s.stop(t + 1.5);
    if (big) { const o = c.createOscillator(); o.frequency.setValueAtTime(70, t); o.frequency.exponentialRampToValueAtTime(30, t + 0.5); const og = c.createGain(); og.gain.setValueAtTime(v * 0.8, t); og.gain.exponentialRampToValueAtTime(0.001, t + 0.6); o.connect(og).connect(this.master); o.start(t); o.stop(t + 0.7); }
  }
  volley() {
    const c = this.ctx; if (!c) return; const t = c.currentTime;
    const s = c.createBufferSource(); s.buffer = this.noise; const f = c.createBiquadFilter(); f.type = 'highpass'; f.frequency.setValueAtTime(800, t); f.frequency.linearRampToValueAtTime(2500, t + 0.8);
    const g = c.createGain(); g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(0.25, t + 0.2); g.gain.linearRampToValueAtTime(0, t + 1.1);
    s.connect(f).connect(g).connect(this.master); s.start(t, Math.random()); s.stop(t + 1.2);
  }
  drum() {
    const c = this.ctx; if (!c) return; const t = c.currentTime;
    for (let k = 0; k < 3; k++) { const o = c.createOscillator(); o.frequency.setValueAtTime(90, t + k * 0.45); o.frequency.exponentialRampToValueAtTime(45, t + k * 0.45 + 0.3); const g = c.createGain(); g.gain.setValueAtTime(0.4, t + k * 0.45); g.gain.exponentialRampToValueAtTime(0.001, t + k * 0.45 + 0.35); o.connect(g).connect(this.master); o.start(t + k * 0.45); o.stop(t + k * 0.45 + 0.4); }
  }
}
