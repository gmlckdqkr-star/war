import * as THREE from 'three';
import { EffectComposer } from 'three/examples/jsm/postprocessing/EffectComposer.js';
import { RenderPass } from 'three/examples/jsm/postprocessing/RenderPass.js';
import { ShaderPass } from 'three/examples/jsm/postprocessing/ShaderPass.js';
import { OutputPass } from 'three/examples/jsm/postprocessing/OutputPass.js';

// "Miniature photograph" look: a tilt-shift blur band (sharp in the middle, soft at top and bottom),
// a touch of extra saturation and a vignette, like a macro photo of a table-top diorama.
const TiltShift = {
  uniforms: { tDiffuse: { value: null }, amount: { value: 1.0 }, focus: { value: 0.5 }, band: { value: 0.18 }, dir: { value: new THREE.Vector2(1, 0) }, res: { value: new THREE.Vector2(1, 1) } },
  vertexShader: `varying vec2 vUv; void main(){ vUv=uv; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }`,
  fragmentShader: `uniform sampler2D tDiffuse; uniform float amount, focus, band; uniform vec2 dir, res; varying vec2 vUv;
    void main(){
      float d = max(0., abs(vUv.y - focus) - band);
      float r = clamp(d * 3.2, 0., 1.) * amount * 5.0;
      vec2 st = dir / res * r;
      vec4 c = texture2D(tDiffuse, vUv) * 0.2270270270;
      c += texture2D(tDiffuse, vUv + st * 1.3846153846) * 0.3162162162;
      c += texture2D(tDiffuse, vUv - st * 1.3846153846) * 0.3162162162;
      c += texture2D(tDiffuse, vUv + st * 3.2307692308) * 0.0702702703;
      c += texture2D(tDiffuse, vUv - st * 3.2307692308) * 0.0702702703;
      gl_FragColor = c;
    }`,
};
const Grade = {
  uniforms: { tDiffuse: { value: null }, sat: { value: 1.15 }, vig: { value: 0.35 } },
  vertexShader: `varying vec2 vUv; void main(){ vUv=uv; gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.); }`,
  fragmentShader: `uniform sampler2D tDiffuse; uniform float sat, vig; varying vec2 vUv;
    void main(){ vec4 c=texture2D(tDiffuse,vUv); float l=dot(c.rgb,vec3(.2126,.7152,.0722)); c.rgb=mix(vec3(l),c.rgb,sat);
      vec2 q=vUv-.5; c.rgb*=1.-vig*dot(q,q)*1.8; gl_FragColor=c; }`,
};

export class Post {
  composer: EffectComposer; h1: ShaderPass; v1: ShaderPass; h2: ShaderPass; v2: ShaderPass; grade: ShaderPass;
  enabled = true;
  constructor(public renderer: THREE.WebGLRenderer, scene: THREE.Scene, cam: THREE.Camera) {
    this.composer = new EffectComposer(renderer);
    this.composer.addPass(new RenderPass(scene, cam));
    const mk = (x: number, y: number) => { const p = new ShaderPass(TiltShift); p.uniforms.dir.value = new THREE.Vector2(x, y); return p; };
    this.h1 = mk(1, 0); this.v1 = mk(0, 1); this.h2 = mk(1, 0); this.v2 = mk(0, 1);
    for (const p of [this.h1, this.v1, this.h2, this.v2]) this.composer.addPass(p);
    this.h2.uniforms.amount.value = this.v2.uniforms.amount.value = 0.5;
    this.grade = new ShaderPass(Grade); this.composer.addPass(this.grade);
    this.composer.addPass(new OutputPass());
  }
  setSize(w: number, h: number, pr: number) {
    this.composer.setPixelRatio(pr); this.composer.setSize(w, h);
    for (const p of [this.h1, this.v1, this.h2, this.v2]) p.uniforms.res.value.set(w * pr, h * pr);
  }
  /** strength 0 = off (plain photo), 1 = strong miniature look */
  setTilt(strength: number) {
    for (const p of [this.h1, this.v1]) p.uniforms.amount.value = strength;
    for (const p of [this.h2, this.v2]) p.uniforms.amount.value = strength * 0.5;
    this.grade.uniforms.sat.value = 1.05 + strength * 0.2;
  }
  render() { this.composer.render(); }
}
