import * as THREE from 'three';
import RAPIER from '@dimforge/rapier3d-compat';
import { Game } from './game';
import { STAGES } from './castle';
import { STORY, WAVES } from './defs';

const q = new URLSearchParams(location.search);
const ui = document.getElementById('ui')!;
let canvas = document.getElementById('c') as HTMLCanvasElement;
const coarse = matchMedia('(pointer: coarse)').matches;
const opts = { stage: Number(q.get('stage') ?? -1), scale: Number(q.get('scale') ?? 1), quality: Number(q.get('q') ?? (coarse ? 1 : 2)), capture: q.has('capture') };
const h = (html: string) => { const d = document.createElement('div'); d.innerHTML = html.trim(); return d.firstElementChild as HTMLElement; };

let game: Game;
let autoStart = false;

async function boot() {
  ui.innerHTML = '';
  const loading = h(`<div class="panel"><div class="card"><h1>한 성의 연대기</h1><p class="sub">제1장 · 1241년 하르벤</p><p>성을 쌓는 중…</p></div></div>`);
  ui.append(loading);
  await RAPIER.init();
  loading.remove();
  if (opts.stage < 0) chooseStage(); else start();
}

function chooseStage() {
  const p = h(`<div class="panel"><div class="card fadein">
    <h1>한 성의 연대기</h1>
    <p class="sub">제1장 · 1241년, 몽골의 서방 원정 — 국경 요새 하르벤</p>
    <p>같은 몽골군을 어떤 성으로 맞을지 고르세요. 성이 자랄수록 얼마나 강해지는지 직접 비교할 수 있어요.</p>
    <div class="choices">${STAGES.map((s) => `<button class="choice" data-s="${s.id}"><b>${s.name}</b><span>${s.year}<br>${s.desc}<br>수비병 ${s.garrison.spear + s.garrison.xbow + s.garrison.sword + 1}명</span></button>`).join('')}</div>
    <div class="choices" style="grid-template-columns:1fr 1fr">
      <button class="choice" data-sc="1"><b>표준 병력</b><span>적 최대 약 1,000명</span></button>
      <button class="choice" data-sc="1.6"><b>대군</b><span>적 최대 약 1,600명 · 고성능 기기</span></button>
    </div>
    <p class="sub" id="scl">병력: 표준</p>
  </div></div>`);
  ui.append(p);
  p.querySelectorAll<HTMLButtonElement>('[data-sc]').forEach((b) => b.onclick = () => { opts.scale = Number(b.dataset.sc); p.querySelector('#scl')!.textContent = '병력: ' + (opts.scale > 1 ? '대군' : '표준'); });
  p.querySelectorAll<HTMLButtonElement>('[data-s]').forEach((b) => b.onclick = () => { opts.stage = Number(b.dataset.s); p.remove(); start(); });
}

function start() {
  game = new Game(canvas, { ...opts, stage: Math.max(0, Math.min(2, opts.stage)) });
  (window as unknown as { __game: Game }).__game = game;
  game.audio.start();
  buildHud();
  if (opts.capture) { Object.assign(window, { __ready: true, __hud: hudTick }); return; }
  if (q.has('auto') || autoStart) { game.startWave(0); } else intro();
  let last = performance.now();
  const me = game;
  const loop = (t: number) => {
    if (me.disposed) return;
    const dt = Math.min(0.05, (t - last) / 1000); last = t;
    game.update(dt); game.render(); game.measure(dt); hudTick();
    requestAnimationFrame(loop);
  };
  requestAnimationFrame(loop);
}

function intro() {
  const box = h(`<div class="story"></div>`); ui.append(box);
  const skip = h(`<button class="btn skip">건너뛰기 ▶</button>`); ui.append(skip);
  let k = 0; let timer = 0;
  const shots = [
    { t: new THREE.Vector3(160, 6, 0), yaw: 1.9, pitch: 0.18, dist: 90 },
    { t: new THREE.Vector3(10, 6, 0), yaw: 0.6, pitch: 0.35, dist: 95 },
    { t: new THREE.Vector3(0, 6, 0), yaw: -0.9, pitch: 0.6, dist: 120 },
    { t: new THREE.Vector3(30, 6, 0), yaw: -1.4, pitch: 0.25, dist: 70 },
  ];
  const show = () => {
    if (k >= STORY.length) { done(); return; }
    box.innerHTML = `<div class="fadein"><div class="t">${STORY[k].t}</div><div class="s">${STORY[k].s}</div></div>`;
    const s = shots[k]; game.camCtl.flyTo(s.t, s.yaw, s.pitch, s.dist);
    k++; timer = window.setTimeout(show, 4200);
  };
  const done = () => { clearTimeout(timer); box.remove(); skip.remove(); game.startWave(0); };
  skip.onclick = done; show();
}

// ---------- HUD ----------
let el: Record<string, HTMLElement> = {};
function buildHud() {
  const top = h(`<div class="top">
    <div class="chip"><b id="wv">전투 준비</b><br><span id="en"></span></div>
    <div class="chip">수비병 <b id="df"></b> · 처치 <b id="kl">0</b><div class="bar"><i id="dfb"></i></div></div>
    <div class="chip">성벽 <b id="wl"></b> · 성문 <b id="gt"></b> · 성채 <b id="kp"></b><div class="bar red"><i id="wlb"></i></div></div>
    <div class="chip" id="fp" style="opacity:.6"></div>
  </div>`);
  const bottom = h(`<div class="bottom">
    <div class="cams">
      <div style="display:flex;gap:6px">
        <button class="btn small" data-cam="all">전경</button><button class="btn small" data-cam="gate">성문</button>
        <button class="btn small" data-cam="wall">성벽 위</button><button class="btn small" data-cam="enemy">적진</button>
      </div>
      <div style="display:flex;gap:6px;align-items:center">
        <label class="chip tilt">미니어처 <input id="tilt" type="range" min="0" max="1" step="0.05" value="0.75"></label>
        <button class="btn small" id="snd">소리 켬</button>
      </div>
    </div>
    <div>
      <button class="btn round" id="vol"><span class="ico">🏹</span>일제사격<div class="fill" id="volf"></div></button>
      <button class="btn round" id="horn"><span class="ico">📯</span>뿔나팔<div class="fill" id="hornf"></div></button>
    </div>
  </div>`);
  const log = h(`<div class="log"></div>`);
  ui.append(top, bottom, log);
  el = Object.fromEntries([...ui.querySelectorAll<HTMLElement>('[id]')].map((e) => [e.id, e]));
  el.log = log;
  bottom.querySelectorAll<HTMLButtonElement>('[data-cam]').forEach((b) => b.onclick = () => camPreset(b.dataset.cam!));
  (el.tilt as HTMLInputElement).oninput = () => game.setTilt(Number((el.tilt as HTMLInputElement).value));
  el.snd.onclick = () => { game.audio.start(); game.audio.mute(!game.audio.muted); el.snd.textContent = game.audio.muted ? '소리 끔' : '소리 켬'; };
  el.horn.onclick = () => { game.audio.start(); game.blowHorn(); };
  el.vol.onclick = () => { game.volley(); };
  game.on((ev, data) => {
    if (ev === 'log') { const d = h(`<div>${data}</div>`); el.log.append(d); setTimeout(() => d.remove(), 9000); while (el.log.children.length > 4) el.log.firstElementChild!.remove(); }
    if (ev === 'rest') restCard(data as number);
    if (ev === 'plague') plagueCard(data as number);
    if (ev === 'end') endCard(data as boolean);
    if (ev === 'wave') showWaveBanner(data as number);
    if (ev === 'fps') el.fp.textContent = `${Math.round(data as number)} fps`;
  });
}

function camPreset(k: string) {
  const c = game.castle; const R = c.rings[0].def.R;
  if (k === 'all') game.camCtl.flyTo(new THREE.Vector3(20, 3, 0), 1.1, 0.5, 150);
  if (k === 'gate') game.camCtl.flyTo(new THREE.Vector3(R + 16, 2, 0), -Math.PI / 2 + 0.35, 0.3, 42);
  if (k === 'wall') {
    const ring = c.rings[0]; const col = ring.cols.filter((x) => Math.cos(x.angle) > 0.5 && Math.abs(x.angle) > 0.25).sort((a, b) => Math.abs(a.angle - 0.5) - Math.abs(b.angle - 0.5))[0];
    const a = col.angle; const r = c.radiusAt(ring, a) - game.units.walkInset(ring);
    game.camCtl.flyTo(new THREE.Vector3(Math.cos(a) * r, ring.def.walkY + 1.7, Math.sin(a) * r), Math.atan2(-Math.cos(a), -Math.sin(a)) + 0.5, 0.18, 7);
  }
  if (k === 'enemy') game.camCtl.flyTo(new THREE.Vector3(115, 3, 0), Math.PI / 2 - 0.3, 0.22, 60);
}

function hudTick() {
  const g = game; if (!el.wv) return;
  const u = g.units; const def = u.count(0);
  el.wv.textContent = g.wave >= 0 ? WAVES[g.wave].title : '전투 준비';
  el.en.textContent = g.phase === 'battle' ? `남은 적 ${g.enemiesLeft()}명` : g.phase === 'rest' ? '휴식' : '';
  el.df.textContent = String(def); el.kl.textContent = String(g.stats.enemyKilled);
  (el.dfb as HTMLElement).style.width = `${Math.min(100, def / Math.max(1, g.stats.startDef) * 100)}%`;
  const integ = g.castle.integrity(); el.wl.textContent = `${Math.round(integ * 100)}%`; (el.wlb as HTMLElement).style.width = `${integ * 100}%`;
  const ring = g.castle.rings[0]; el.gt.textContent = ring.gateOpen ? '파괴' : `${Math.round(ring.gateHp / ring.def.gateHp * 100)}%`;
  el.kp.textContent = `${Math.max(0, Math.round(g.castle.keepHp / g.castle.keepMax * 100))}%`;
  el.hornf.style.height = `${g.horn}%`; el.horn.classList.toggle('ready', g.horn >= 100 && g.phase === 'battle');
  el.volf.style.height = `${100 - g.skillCd / 35 * 100}%`; el.vol.classList.toggle('ready', g.skillCd <= 0 && g.phase === 'battle');
}

function showWaveBanner(w: number) { const b = h(`<div class="banner"><div class="w">${WAVES[w].title}</div></div>`); ui.append(b); setTimeout(() => b.remove(), 5000); }

function restCard(w: number) {
  if (opts.capture) return;
  const p = h(`<div class="panel"><div class="card fadein">
    <h2>${WAVES[w].title} 격퇴</h2>
    <p>적이 물러나 다시 진형을 짠다. 다음 공격까지 시간은 한 가지 일을 할 만큼만 있다.</p>
    <div class="choices">
      <button class="choice" data-k="repair"><b>성벽 보수</b><span>무너진 성벽 블록을 다시 쌓고 성문을 고친다. 돌이 제자리로 올라가는 모습이 보인다.</span></button>
      <button class="choice" data-k="reinforce"><b>병력 보충</b><span>빈 성벽 자리를 채울 지원병이 서문으로 들어와 계단을 오른다.</span></button>
      <button class="choice" data-k="heal"><b>부상병 치료</b><span>모든 부상병의 체력을 회복하고, 쓰러졌던 병사 일부가 다시 일어선다.</span></button>
    </div></div></div>`);
  ui.append(p);
  p.querySelectorAll<HTMLButtonElement>('[data-k]').forEach((b) => b.onclick = () => {
    game.restChoice(b.dataset.k as 'repair'); p.remove();
    camPreset(b.dataset.k === 'repair' ? 'gate' : 'all');
    const go = h(`<div class="panel" style="background:none;align-items:flex-end;padding-bottom:110px"><button class="btn">다음 공격 맞이하기 ⚔</button></div>`);
    ui.append(go); let fired = false;
    const next = () => { if (fired) return; fired = true; go.remove(); game.nextWave(); };
    (go.querySelector('button') as HTMLButtonElement).onclick = next; setTimeout(next, 14000);
  });
}

function plagueCard(n: number) {
  if (opts.capture) return;
  const p = h(`<div class="panel"><div class="card fadein">
    <h2>역병</h2>
    <p>포위가 길어지자 성 안에 열병이 돌았다. 수비병 ${n}명이 앓고 있다. (초록빛으로 보이는 병사들)</p>
    <p class="sub">중세 공성전에서 질병은 칼보다 많은 병사를 죽였다.</p>
    <div class="choices">
      <button class="choice" data-k="quarantine"><b>격리한다</b><span>병자들을 성채 뒤로 보낸다. 이번 전투에서 이들을 잃지만 병은 퍼지지 않는다.</span></button>
      <button class="choice" data-k="endure"><b>버티게 한다</b><span>병자도 자리를 지킨다. 힘이 절반이고 체력이 조금씩 줄며, 옆 사람에게 옮을 수 있다.</span></button>
    </div></div></div>`);
  ui.append(p);
  p.querySelectorAll<HTMLButtonElement>('[data-k]').forEach((b) => b.onclick = () => { game.plagueChoice(b.dataset.k as 'endure'); p.remove(); setTimeout(() => game.startWave(2), 3000); });
}

function endCard(win: boolean) {
  if (opts.capture) return;
  const g = game; const s = g.stats; const st = g.stageDef;
  const p = h(`<div class="panel"><div class="card fadein">
    <h1>${win ? '수성 성공' : '함락'}</h1>
    <p class="sub">하르벤 연대기 · 1241년 · ${st.name}</p>
    <p>${win ? `${st.name}의 하르벤은 몽골군 ${s.enemyTotal.toLocaleString()}명의 세 차례 공격을 막아냈다.` : `${st.name}의 하르벤은 ${g.wave + 1}차 공격에 무너졌다.`}</p>
    <p>적 처치 <b>${s.enemyKilled.toLocaleString()}</b> · 수비병 손실 <b>${s.defLost}</b> / ${s.startDef} · 성벽 ${Math.round(g.castle.integrity() * 100)}% · 뿔나팔 ${g.hornUses}회</p>
    ${s.plague ? `<p class="sub">${s.plague}</p>` : ''}
    <p class="sub">${win ? '역사에서도 1241년 이후 헝가리는 돌로 된 성을 대대적으로 쌓았다. 다음 장: 1396년, 니코폴리스 이후의 오스만.' : '성을 더 키워서 같은 군대를 다시 맞아 보세요. 같은 적을 막아내는 차이가 곧 성의 힘이다.'}</p>
    <div class="choices">
      <button class="choice" data-r="same"><b>같은 성으로 다시</b><span>${st.name}</span></button>
      ${STAGES.filter((x) => x.id !== st.id).map((x) => `<button class="choice" data-r="${x.id}"><b>${x.name}로 다시</b><span>${x.desc}</span></button>`).join('')}
    </div></div></div>`);
  ui.append(p);
  p.querySelectorAll<HTMLButtonElement>('[data-r]').forEach((b) => b.onclick = () => restart(b.dataset.r === 'same' ? st.id : Number(b.dataset.r)));
}

function restart(stage: number) {
  // tear the old battle down and build a fresh one in place (no page reload needed)
  game.dispose();
  const fresh = document.createElement('canvas'); fresh.id = 'c'; canvas.replaceWith(fresh); canvas = fresh;
  ui.innerHTML = ''; el = {};
  opts.stage = stage; autoStart = true; start();
}

boot();
