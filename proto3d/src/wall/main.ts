import RAPIER from '@dimforge/rapier3d-compat';
import '../style.css';
import './wall.css';
import { WallGame, WAVES, NSEC, SEC_NAMES, WALL, KEEP_SEC, secMid } from './game';

const q = new URLSearchParams(location.search);
const capture = q.has('capture');
const ui = document.getElementById('ui')!;
const canvas = document.getElementById('c') as HTMLCanvasElement;
const h = (html: string) => { const d = document.createElement('div'); d.innerHTML = html.trim(); return d.firstElementChild as HTMLElement; };
let g: WallGame;
let selected = -1;

async function boot() {
  const loading = h(`<div class="panel"><div class="card"><h1>하르벤 성벽</h1><p>성을 쌓는 중…</p></div></div>`); ui.append(loading);
  await RAPIER.init(); loading.remove();
  g = new WallGame(canvas, Number(q.get('q') ?? 1), capture);
  Object.assign(window, { __game: g });
  buildHud(); wireCamera();
  let last = performance.now();
  const loop = (t: number) => { if (g.disposed) return; const dt = Math.min(0.05, (t - last) / 1000); last = t; if (g.phaseName !== 'ready' && g.phaseName !== 'end') g.update(dt); g.render(dt); tick(); requestAnimationFrame(loop); };
  if (capture) { Object.assign(window, { __ready: true, __tick: tick, __sel: (k: number) => { selected = k; } }); return; }
  requestAnimationFrame(loop);
  const p = h(`<div class="panel"><div class="card fadein">
    <h1>하르벤 성벽</h1><p class="sub">1241년, 몽골군이 국경 요새로 몰려온다</p>
    <p>👆 아래 <b>부대 카드</b>를 끌어서 <b>성벽 구간(가~바)</b>에 놓으세요. 카드를 누르고 성벽을 눌러도 돼요.</p>
    <p>🪜 병사가 없는 구간은 사다리로 그대로 뚫리고, 적이 성채 문을 부수면 집니다.</p>
    <p>🔱 창병은 사다리를 밀어내고, 🏹 석궁은 다가오는 적을 쏘고, 🛡 검방패대는 무너진 성벽을 막아요.</p>
    <p>📯 뿔나팔은 한 번뿐이에요. 성벽 앞을 기사단이 휩쓸어요.</p>
    <button class="btn" id="go" style="margin-top:10px;width:100%">전투 시작 ⚔</button></div></div>`);
  ui.append(p);
  (p.querySelector('#go') as HTMLButtonElement).onclick = () => { p.remove(); g.start(); };
}

let el: Record<string, HTMLElement> = {}; const secEls: HTMLElement[] = []; const sqEls: HTMLElement[] = [];
function buildHud() {
  const hud = h(`<div class="hud"><div class="chip"><b id="wv">전투 준비</b><br><span id="en"></span></div>
    <div class="chip" style="text-align:right">성채 문 <b id="kp">100%</b><div class="keepbar"><i id="kpb" style="width:100%"></i></div><span id="st" style="font-size:11px;opacity:.8"></span></div></div>`);
  const toast = h(`<div class="toast"></div>`);
  const hint = h(`<div class="hint">부대 카드를 성벽 구간으로 끌어다 놓으세요</div>`);
  const tray = h(`<div class="tray"></div>`);
  g.squads.forEach((s, k) => { const c = h(`<div class="sq" data-k="${k}"><span class="ic">${s.icon}</span>${s.name}<span class="loc">대기</span><span class="cnt"></span></div>`); tray.append(c); sqEls.push(c); wireCard(c, k); });
  const horn = h(`<button class="hornb" id="horn"><span class="ic">📯</span>뿔나팔<br>1회</button>`); tray.append(horn);
  horn.onclick = () => { if (g.blowHorn()) (horn as HTMLButtonElement).disabled = true; };
  for (let s = 0; s <= NSEC; s++) { const d = h(`<div class="secl" data-s="${s}"><span class="nm">${SEC_NAMES[s]}</span><span class="th"></span></div>`); ui.append(d); secEls.push(d); d.onclick = () => { if (selected >= 0) { g.assign(selected, s); selected = -1; refreshSel(); } else if (s < NSEC) g.camZ = secMid(s); }; }
  ui.append(hud, toast, hint, tray);
  el = Object.fromEntries([...ui.querySelectorAll<HTMLElement>('[id]')].map((e) => [e.id, e])); el.toast = toast; el.hint = hint;
  g.on((ev, d) => {
    if (ev === 'log') { const t = h(`<div>${d}</div>`); toast.append(t); setTimeout(() => t.remove(), 5000); while (toast.children.length > 2) toast.firstElementChild!.remove(); }
    if (ev === 'wave') banner(WAVES[d as number].title);
    if (ev === 'assign') hint.style.display = 'none';
    if (ev === 'end') endCard(d as boolean);
  });
}
function banner(t: string) { const b = h(`<div class="bigban">${t}</div>`); ui.append(b); setTimeout(() => b.remove(), 2600); }

function wireCard(c: HTMLElement, k: number) {
  let ghost: HTMLElement | null = null; let sx = 0, sy = 0, moved = false;
  c.addEventListener('pointerdown', (e) => { sx = e.clientX; sy = e.clientY; moved = false; c.setPointerCapture(e.pointerId); });
  c.addEventListener('pointermove', (e) => {
    if (!c.hasPointerCapture(e.pointerId)) return;
    if (!moved && Math.hypot(e.clientX - sx, e.clientY - sy) > 10) { moved = true; ghost = h(`<div class="ghost">${g.squads[k].icon}</div>`); ui.append(ghost); }
    if (ghost) { ghost.style.left = e.clientX + 'px'; ghost.style.top = e.clientY + 'px'; g.hilite = g.pickSection(e.clientX, e.clientY); }
  });
  c.addEventListener('pointerup', (e) => {
    if (ghost) { ghost.style.display = 'none'; const lab = (document.elementFromPoint(e.clientX, e.clientY) as HTMLElement | null)?.closest('.secl') as HTMLElement | null; const s = lab ? Number(lab.dataset.s) : g.pickSection(e.clientX, e.clientY); if (s >= 0) g.assign(k, s); ghost.remove(); ghost = null; g.hilite = -1; selected = -1; }
    else { selected = selected === k ? -1 : k; }
    refreshSel();
  });
}
function refreshSel() { sqEls.forEach((c, k) => c.classList.toggle('sel', k === selected)); }

function wireCamera() {
  const pts = new Map<number, { x: number; y: number }>(); let pinch = 0; let downAt = { x: 0, y: 0, t: 0 }; let dragged = false;
  canvas.addEventListener('pointerdown', (e) => { canvas.setPointerCapture(e.pointerId); pts.set(e.pointerId, { x: e.clientX, y: e.clientY }); downAt = { x: e.clientX, y: e.clientY, t: performance.now() }; dragged = false; if (pts.size === 2) { const [a, b] = [...pts.values()]; pinch = Math.hypot(a.x - b.x, a.y - b.y); } });
  canvas.addEventListener('pointermove', (e) => {
    const p = pts.get(e.pointerId); if (!p) return;
    const dx = e.clientX - p.x, dy = e.clientY - p.y; p.x = e.clientX; p.y = e.clientY;
    if (Math.hypot(e.clientX - downAt.x, e.clientY - downAt.y) > 8) dragged = true;
    if (pts.size === 1) { g.camZ += dx * (0.1 + g.camZoom * 0.1); g.camZoom = Math.min(1, Math.max(0, g.camZoom - dy * 0.003)); }
    else if (pts.size === 2) { const [a, b] = [...pts.values()]; const d = Math.hypot(a.x - b.x, a.y - b.y); g.camZoom = Math.min(1, Math.max(0, g.camZoom - (d - pinch) * 0.004)); pinch = d; }
    g.camZ = Math.max(-50, Math.min(50, g.camZ));
  });
  const up = (e: PointerEvent) => {
    pts.delete(e.pointerId);
    if (!dragged && performance.now() - downAt.t < 350 && selected >= 0) { const s = g.pickSection(e.clientX, e.clientY); if (s >= 0) { g.assign(selected, s); selected = -1; refreshSel(); } }
  };
  canvas.addEventListener('pointerup', up); canvas.addEventListener('pointercancel', (e) => pts.delete(e.pointerId));
  canvas.addEventListener('wheel', (e) => { g.camZoom = Math.min(1, Math.max(0, g.camZoom + e.deltaY * 0.001)); }, { passive: true });
}

function tick() {
  if (!el.wv) return;
  el.wv.textContent = g.wave >= 0 ? `${g.wave + 1}/3 · ${WAVES[g.wave].title.split(' · ')[1]}` : '전투 준비';
  el.en.textContent = g.phaseName === 'battle' ? `남은 적 ${g.enemiesLeft()}명` : g.phaseName === 'break' ? `다음 공격까지 ${Math.ceil(g.breakT)}초` : '';
  const kp = Math.max(0, Math.round(g.keepHp)); el.kp.textContent = kp + '%'; el.kpb.style.width = kp + '%';
  el.st.textContent = `처치 ${g.stats.kills} · 사다리 ${g.stats.laddersPushed}개 밀어냄`;
  { const p = g.project(-31, 8, 0); const d = secEls[KEEP_SEC]; d.style.display = p.vis ? '' : 'none'; d.style.left = p.x + 'px'; d.style.top = p.y + 'px';
    let inside = 0, guard = 0; for (let i = 0; i < g.n; i++) if (g.alive(i) && g.lvl[i] === 0 && g.x[i] < -1) { if (g.side[i] === 1) inside++; else if (g.squads[g.sq[i]]?.sec === KEEP_SEC) guard++; }
    d.querySelector('.th')!.textContent = [guard ? `🛡${guard}` : '', inside ? `🔥${inside}` : ''].filter(Boolean).join(' '); d.classList.toggle('danger', inside > 0 && guard < 3); }
  for (let s = 0; s < NSEC; s++) {
    const p = g.project(-0.5, WALL.h + 4.2, secMid(s)); const d = secEls[s];
    // off-screen sections stick to the screen edge so threats are never hidden
    const off = p.x < 30 ? -1 : p.x > innerWidth - 30 ? 1 : 0;
    const dist = Math.abs(secMid(s) - g.camZ);
    d.style.display = ''; d.style.left = (off < 0 ? 48 : off > 0 ? innerWidth - 48 : p.x) + 'px';
    d.style.top = (off ? p.y + 70 + (dist / 20) * 46 : p.y) + 'px';
    d.querySelector('.nm')!.textContent = (off < 0 ? '◀ ' : '') + SEC_NAMES[s] + (off > 0 ? ' ▶' : '');
    const def = g.secDefenders(s); const th = g.secThreat(s); const br = g.sectionBreach(s) !== null; const dmg = g.sectionDamage(s);
    const icons = [def ? `🛡${def}` : '', th.lad ? `🪜${th.lad}` : '', th.onWall ? `⚔${th.onWall}` : '', br ? '💥돌파구' : dmg > 0.05 ? `🧱${Math.round((1 - dmg) * 100)}%` : ''].filter(Boolean).join(' ');
    d.querySelector('.th')!.textContent = icons;
    d.classList.toggle('danger', (th.lad > 0 || th.onWall > 0 || br) && def < 3);
    d.classList.toggle('empty', def === 0);
  }
  g.squads.forEach((s, k) => {
    const alive = s.members.filter((i) => g.alive(i)).length; const c = sqEls[k];
    c.querySelector('.loc')!.textContent = alive === 0 ? '전멸' : s.sec < 0 ? '대기' : s.sec === KEEP_SEC ? '성채' : `${SEC_NAMES[s.sec]} 구간`;
    c.querySelector('.cnt')!.textContent = `${alive}/${s.start}`;
    c.classList.toggle('idle', s.sec < 0 && alive > 0); c.classList.toggle('dead', alive === 0);
  });
  (el.horn as HTMLButtonElement).disabled = !g.hornReady || g.phaseName !== 'battle';
}

function endCard(win: boolean) {
  if (capture) return;
  const s = g.stats;
  const p = h(`<div class="panel"><div class="card fadein"><h1>${win ? '수성 성공' : '함락'}</h1>
    <p>${win ? '하르벤은 세 차례 공격을 모두 막아냈다.' : `${g.wave + 1}차 공격에서 성채 문이 부서졌다.`}</p>
    <p>적 처치 <b>${s.kills}</b> · 수비병 손실 <b>${s.lost}</b> · 밀어낸 사다리 <b>${s.laddersPushed}</b> · 무너진 구간 <b>${s.breaches}</b></p>
    <button class="btn" style="width:100%" onclick="location.reload()">다시 하기</button></div></div>`);
  ui.append(p);
}
boot();
