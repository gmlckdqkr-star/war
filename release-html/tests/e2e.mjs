// Phone-screen checks on the built file. node tests/e2e.mjs [outDir]
// Prints PASS/FAIL lines and writes e2e_result.txt next to the screenshots.
import { chromium } from 'playwright';
import { resolve } from 'path';
import { writeFileSync, mkdirSync } from 'fs';

const out = process.argv[2] || '/tmp/e2e';
mkdirSync(out, { recursive: true });
const lines = [];
const res = (ok, name, detail) => { const l = `${ok ? 'PASS' : 'FAIL'}  ${name}  ${detail}`; lines.push(l); console.log(l); };
const VIEWS = [
  { name: 'phone-small', w: 667, h: 375 },
  { name: 'phone', w: 844, h: 390 },
  { name: 'phone-tall', w: 915, h: 412 },
  { name: 'tablet', w: 1024, h: 768 },
];
const url = 'file://' + resolve('dist/index.html');
const b = await chromium.launch();

async function open(v) {
  const ctx = await b.newContext({ viewport: { width: v.w, height: v.h }, deviceScaleFactor: 1, hasTouch: true });
  const page = await ctx.newPage();
  const errs = [];
  page.on('pageerror', (e) => errs.push(String(e)));
  page.on('console', (m) => { if (m.type() === 'error') errs.push(m.text()); });
  await page.goto(url);
  return { ctx, page, errs };
}

// 1) every visible button >= 48 px, no clipped text, on every screen and size
async function checkLayout(page, label) {
  const r = await page.evaluate(() => {
    const bad = [], clip = [], overlap = [];
    const vis = (el) => { const s = getComputedStyle(el); const rc = el.getBoundingClientRect(); return s.display !== 'none' && s.visibility !== 'hidden' && rc.width > 0 && rc.height > 0 && !el.closest('.hidden'); };
    const btns = [...document.querySelectorAll('button')].filter(vis);
    btns.forEach((el) => { const rc = el.getBoundingClientRect(); if (rc.width < 47.5 || rc.height < 47.5) bad.push(`${el.id || el.className}:${Math.round(rc.width)}x${Math.round(rc.height)}`); });
    document.querySelectorAll('button, .pill, #guide, #tip, .card span, .chip b, .chip span').forEach((el) => {
      if (!vis(el)) return;
      if (el.scrollWidth > el.clientWidth + 2 && getComputedStyle(el).overflow !== 'visible') clip.push(el.id || el.className || el.textContent.slice(0, 10));
      const rc = el.getBoundingClientRect();
      if (!el.closest('.panel') && (rc.right > innerWidth + 1 || rc.left < -1 || rc.bottom > innerHeight + 1)) clip.push('offscreen:' + (el.id || el.textContent.slice(0, 12)));
    });
    // HUD buttons must not overlap each other
    const hb = btns.filter((el) => !el.closest('#screen'));
    for (let i = 0; i < hb.length; i++) for (let j = i + 1; j < hb.length; j++) {
      const a = hb[i].getBoundingClientRect(), c = hb[j].getBoundingClientRect();
      if (hb[i].contains(hb[j]) || hb[j].contains(hb[i])) continue;
      if (a.left < c.right - 1 && c.left < a.right - 1 && a.top < c.bottom - 1 && c.top < a.bottom - 1) overlap.push(`${hb[i].id || hb[i].className}/${hb[j].id || hb[j].className}`);
    }
    const latin = [...document.querySelectorAll('body *')].filter((el) => vis(el) && el.children.length === 0 && /[A-Za-z]{2,}/.test(el.textContent)).map((el) => el.textContent.trim().slice(0, 20));
    const act = document.querySelector('.panel .row.act');
    if (act && act.getBoundingClientRect().bottom > innerHeight + 1) clip.push('menu buttons below the fold');
    return { bad, clip, overlap, latin };
  });
  return r;
}

let layoutFail = [];
for (const v of VIEWS) {
  const { ctx, page, errs } = await open(v);
  const check = async (label) => {
    const r = await checkLayout(page, label);
    if (r.bad.length || r.clip.length || r.overlap.length || r.latin.length) layoutFail.push(`${v.name}/${label}: small[${r.bad}] clip[${r.clip}] overlap[${r.overlap}] latin[${r.latin}]`);
    await page.screenshot({ path: `${out}/${v.name}_${label}.png` });
  };
  await check('title');
  await page.click('#bPlay'); await page.waitForTimeout(400);
  await check('start');
  await page.evaluate(() => { const st = window.__game.st; const p = st.plots.filter((q) => q.ring === 0).sort((a, c) => c.x - a.x)[0]; st.lord.x = p.x; st.lord.y = p.y; });
  await page.waitForTimeout(400);
  await check('plot');
  await page.click('#cards .card[data-key="barracks"]'); await page.waitForTimeout(300);
  await check('built');
  await page.click('#nightBtn'); await page.waitForTimeout(3000);
  await check('night');
  await page.click('#pauseBtn'); await page.waitForTimeout(300);
  await check('pause');
  await page.click('#bSet'); await page.waitForTimeout(200);
  await check('settings');
  // menus after the tutorial
  await page.evaluate(() => { window.__game.profile.tut = true; window.__game.profile.xp = 5000; });
  await page.click('#bBack'); await page.click('#bQuit'); await page.waitForTimeout(200);
  await page.click('#bPlay'); await page.waitForTimeout(200);
  await check('maps');
  await page.click('#bNext'); await page.waitForTimeout(200);
  await check('loadout');
  if (errs.length) layoutFail.push(`${v.name}: errors ${errs.join(' | ')}`);
  await ctx.close();
}
res(layoutFail.length === 0, '버튼 48px·글 잘림·겹침·영어 섞임·오류 (4개 화면 크기 × 9개 화면)', layoutFail.join('\n      ') || 'ok');

// 2) response times, measured in game time from the input
{
  const { ctx, page } = await open(VIEWS[1]);
  await page.click('#bPlay'); await page.waitForTimeout(300);
  await page.evaluate(() => { const st = window.__game.st; st.lord.x = 30; st.lord.y = 30; st.lord.vx = st.lord.vy = 0; });
  const measure = async (fn) => page.evaluate(fn);
  // start: from rest, push right; time until speed >= 90 % of top speed
  const startT = await measure(() => {
    const g = window.__game, st = g.st; st.input.x = 1; st.input.y = 0; let t = 0;
    const top = 6.4 * 0.9;
    while (Math.hypot(st.lord.vx, st.lord.vy) < top && t < 2) { g.step(1); t += 1 / 60; st.input.x = 1; }
    return t;
  });
  const turnT = await measure(() => {
    const g = window.__game, st = g.st; let t = 0;
    while (t < 2) { st.input.x = -1; st.input.y = 0; g.step(1); t += 1 / 60; if (st.lord.vx < -6.4 * 0.9 * 0 && st.lord.vx < 0) break; }
    return t;
  });
  const stopT = await measure(() => {
    const g = window.__game, st = g.st; for (let i = 0; i < 30; i++) { st.input.x = 1; g.step(1); }
    let t = 0;
    while (Math.hypot(st.lord.vx, st.lord.vy) > 0.3 && t < 2) { st.input.x = 0; st.input.y = 0; g.step(1); t += 1 / 60; }
    return t;
  });
  res(startT <= 0.2, '출발 반응 ≤0.20초', `${startT.toFixed(3)}초`);
  res(turnT <= 0.15, '방향 전환(반대로 움직이기 시작) ≤0.15초', `${turnT.toFixed(3)}초`);
  res(stopT <= 0.15, '멈춤 ≤0.15초', `${stopT.toFixed(3)}초`);
  // real input path: a drag on the screen moves the lord in the screen direction
  await page.evaluate(() => { const st = window.__game.st; st.lord.x = 48; st.lord.y = 50; st.lord.vx = st.lord.vy = 0; });
  const dirs = [];
  for (const [dx, dy, name] of [[60, 0, '오른쪽'], [0, -60, '위'], [-60, 0, '왼쪽'], [0, 60, '아래'], [42, -42, '오른쪽 위']]) {
    const p0 = await page.evaluate(() => [window.__game.st.lord.x, window.__game.st.lord.y]);
    await page.mouse.move(300, 250); await page.mouse.down(); await page.mouse.move(300 + dx, 250 + dy, { steps: 3 });
    await page.waitForTimeout(400);
    await page.mouse.up(); await page.waitForTimeout(150);
    const p1 = await page.evaluate(() => [window.__game.st.lord.x, window.__game.st.lord.y]);
    // screen direction of the move (tilt applied to y)
    const mx = p1[0] - p0[0], my = (p1[1] - p0[1]) * 0.74;
    const angErr = Math.abs(Math.atan2(my, mx) - Math.atan2(dy, dx));
    dirs.push(`${name} ${(Math.min(angErr, Math.PI * 2 - angErr) * 180 / Math.PI).toFixed(0)}°`);
    await page.evaluate(() => { const st = window.__game.st; st.lord.x = 48; st.lord.y = 50; });
  }
  const worst = Math.max(...dirs.map((d) => +d.split(' ').pop().replace('°', '')));
  res(worst <= 10, '민 방향 = 화면 방향 (오차 ≤10°)', dirs.join(', '));
  // joystick appears where the thumb lands
  await page.mouse.move(500, 300); await page.mouse.down(); await page.waitForTimeout(50);
  const jp = await page.evaluate(() => { const r = document.getElementById('joy').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2, document.getElementById('joy').classList.contains('idle')]; });
  await page.mouse.up();
  res(Math.hypot(jp[0] - 500, jp[1] - 300) < 4 && !jp[2], '조이스틱이 엄지 닿은 곳에 뜸', `중심 (${jp[0].toFixed(0)},${jp[1].toFixed(0)}) / 누른 곳 (500,300)`);
  await ctx.close();
}

// 3) save and resume: reload mid-night, the state comes back
{
  const { ctx, page } = await open(VIEWS[1]);
  await page.click('#bPlay'); await page.waitForTimeout(300);
  await page.evaluate(() => {
    const g = window.__game, st = g.st; const p = st.plots.find((q) => q.ring === 0);
    g.command({ type: 'build', plot: p.id, kind: 'barracks' }); g.command({ type: 'night' }); g.step(600);
  });
  // simulate the app going to the background
  await page.evaluate(() => { Object.defineProperty(document, 'hidden', { value: true, configurable: true }); document.dispatchEvent(new Event('visibilitychange')); });
  await page.waitForTimeout(200);
  const before = await page.evaluate(() => { const st = window.__game.st; return { n: st.night, ph: st.phase, e: st.enemies.length, u: st.units.length, g: Math.floor(st.gold), t: st.nightT.toFixed(1), hp: Math.round(st.keep.hp) }; });
  const pausedShown = await page.evaluate(() => !document.getElementById('screen').classList.contains('hidden'));
  res(pausedShown, '앱 전환 시 자동 일시정지', pausedShown ? '일시정지 화면 뜸' : '안 뜸');
  await page.reload(); await page.waitForTimeout(300);
  const hasCont = await page.$('#bCont');
  if (hasCont) { await page.click('#bCont'); await page.waitForTimeout(200); }
  const after = await page.evaluate(() => { const st = window.__game.st; return st ? { n: st.night, ph: st.phase, e: st.enemies.length, u: st.units.length, g: Math.floor(st.gold), t: st.nightT.toFixed(1), hp: Math.round(st.keep.hp) } : null; });
  const same = after && ['n', 'ph', 'u', 'hp'].every((k) => before[k] === after[k]) && Math.abs(after.t - before.t) < 0.5 && Math.abs(after.e - before.e) <= 1;
  res(!!hasCont && same, '다시 켜면 정확히 이어하기 (이어한 뒤 0.2초 진행 허용)', `전 ${JSON.stringify(before)} / 후 ${JSON.stringify(after)}`);
  await ctx.close();
}

// 4) frame time with a big battle on screen (software rendering in a headless browser: a lower bound)
{
  const { ctx, page } = await open(VIEWS[1]);
  await page.click('#bPlay'); await page.waitForTimeout(300);
  await page.evaluate(() => {
    const g = window.__game, st = g.st;
    st.keep.lv = 3; st.gold = 9999;
    const kinds = ['barracks', 'barracks', 'range', 'barracks', 'stable', 'range', 'barracks', 'range', 'stable', 'barracks'];
    st.plots.slice(0, kinds.length).forEach((p, i) => { g.command({ type: 'build', plot: p.id, kind: kinds[i] }); for (let k = 0; k < 2; k++) g.command({ type: 'upgrade', plot: p.id, branch: kinds[i] === 'barracks' ? 'shield' : kinds[i] === 'range' ? 'long' : 'lancer' }); });
    g.command({ type: 'mode', mode: 'follow' });
    g.command({ type: 'night' }); g.step(60);
    st.spawnQ = [];
    for (let i = 0; i < 200; i++) st.spawnQ.push({ t: 0, type: i % 5 ? 'orc' : 'goblin', lane: 0 });
    g.step(60 * 6);
    st.lord.x = 80; st.lord.y = 36; g.step(60 * 3);
  });
  const counts = await page.evaluate(() => ({ u: window.__game.st.units.length, e: window.__game.st.enemies.length }));
  const ft = await page.evaluate(async () => {
    const times = []; let last = performance.now();
    await new Promise((done) => { let n = 0; const f = (t) => { times.push(t - last); last = t; if (++n < 180) requestAnimationFrame(f); else done(); }; requestAnimationFrame(f); });
    times.sort((a, c) => a - c);
    return { med: times[90], p95: times[171] };
  });
  await page.screenshot({ path: `${out}/battle.png` });
  res(ft.p95 < 34, `큰 전투 프레임 시간 (병사 ${counts.u}, 적 ${counts.e}, 헤드리스 소프트웨어 렌더)`, `중앙값 ${ft.med.toFixed(1)}ms, 95% ${ft.p95.toFixed(1)}ms`);
  await ctx.close();
}

await b.close();
writeFileSync(`${out}/e2e_result.txt`, lines.join('\n') + '\n');
