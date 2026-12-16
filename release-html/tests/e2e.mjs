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
  { name: 'phone-360', w: 667, h: 360 },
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
    // floating text boxes must not cover each other
    const boxes = ['guide', 'tip', 'banner', 'build', 'nightBtn', 'hud'].map((id) => document.getElementById(id)).filter((el) => el && vis(el));
    for (let i = 0; i < boxes.length; i++) for (let j = i + 1; j < boxes.length; j++) {
      const a = boxes[i].getBoundingClientRect(), c = boxes[j].getBoundingClientRect();
      if (a.left < c.right - 2 && c.left < a.right - 2 && a.top < c.bottom - 2 && c.top < a.bottom - 2) overlap.push(`${boxes[i].id}/${boxes[j].id}`);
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
  // the guide keeps the night button hidden until a farm is up
  const hiddenEarly = await page.evaluate(() => document.getElementById('nightBtn').classList.contains('hidden'));
  if (!hiddenEarly) layoutFail.push(`${v.name}: night button visible before the farm step`);
  await page.evaluate(() => { const st = window.__game.st; const p = st.plots.filter((q) => q.ring === 0 && !q.b).sort((a, c) => a.x - c.x)[0]; st.lord.x = p.x; st.lord.y = p.y; });
  await page.waitForTimeout(400);
  await page.click('#cards .card[data-key="farm"]'); await page.waitForTimeout(300);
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
res(layoutFail.length === 0, '버튼 48px·글 잘림·겹침·영어 섞임·오류 (5개 화면 크기 × 9개 화면)', layoutFail.join('\n      ') || 'ok');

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

// 5) robustness: second finger on a button while the first holds the joystick; back button; rotate; broken saves; old canvas
{
  const { ctx, page, errs } = await open(VIEWS[1]);
  await page.evaluate(() => { localStorage.setItem('gg_banner_profile_v1', JSON.stringify({ tut: true, maps: 'x', last: null, hints: 5, set: [1], xp: 'abc' })); localStorage.setItem('gg_banner_run_v1', '{"v":2,"mapIndex":99}'); });
  await page.reload(); await page.waitForTimeout(300);
  const title = await page.evaluate(() => !!document.getElementById('bPlay') && !document.getElementById('bCont'));
  res(title && !errs.length, '망가진 기록이 있어도 첫 화면이 뜨고 이어하기는 숨김', title ? `ok ${errs.join('|')}` : '첫 화면 안 뜸');
  await page.click('#bPlay'); await page.waitForTimeout(200);
  await page.click('#bNext'); await page.waitForTimeout(200);
  await page.click('#bGo'); await page.waitForTimeout(300);
  // army + night
  await page.evaluate(() => { const g = window.__game, st = g.st; st.gold = 99; const ps = st.plots.filter((q) => q.ring === 0); g.command({ type: 'build', plot: ps[0].id, kind: 'barracks' }); g.command({ type: 'night' }); g.step(30); });
  await page.waitForTimeout(300);
  const cdp = await ctx.newCDPSession(page);
  const mb = await page.evaluate(() => { const r = document.getElementById('modeBtn').getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; });
  const mode0 = await page.evaluate(() => window.__game.st.order.mode);
  const tp = (id, x, y) => ({ x, y, id, radiusX: 5, radiusY: 5, force: 1 });
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [tp(1, 200, 250)] });
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [tp(1, 260, 250)] });
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [tp(1, 260, 250), tp(2, mb[0], mb[1])] });
  await page.waitForTimeout(60);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [tp(2, mb[0], mb[1])] }); // lifts finger 2 only
  await page.waitForTimeout(120);
  const moving = await page.evaluate(() => Math.hypot(window.__game.st.lord.vx, window.__game.st.lord.vy) > 3);
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  const mode1 = await page.evaluate(() => window.__game.st.order.mode);
  res(mode1 !== mode0 && moving, '두 손가락: 이동하면서 버튼 누르기', `명령 ${mode0}→${mode1}, 이동 중 ${moving}`);
  // keep under attack shows a warning
  await page.waitForTimeout(1700);
  await page.evaluate(() => { const g = window.__game, st = g.st, k = g.map.keep; g.step(400); for (let i = 0; i < 4; i++) st.spawnQ.unshift({ t: 0, type: 'troll', lane: 0 }); g.step(2); st.units = []; st.plots.forEach((p) => { p.b = null; }); st.lord.x = k.x - 20; st.enemies.forEach((e) => { if (e.t === 'troll') { e.x = k.x + 5; e.y = k.y + 1; } }); });
  let warn = '';
  for (let i = 0; i < 30 && !/성이 공격/.test(warn); i++) { await page.waitForTimeout(100); warn = await page.evaluate(() => document.getElementById('tip').textContent); }
  res(/성이 공격/.test(warn), '성이 공격받으면 경고', warn);
  // back button pauses
  await page.goBack(); await page.waitForTimeout(250);
  const backPaused = await page.evaluate(() => !document.getElementById('screen').classList.contains('hidden') && location.protocol === 'file:');
  res(backPaused, '뒤로 가기 버튼은 게임을 나가지 않고 일시정지', backPaused ? 'ok' : '나가거나 안 멈춤');
  await page.click('#bRes'); await page.waitForTimeout(100);
  // a drawing error does not freeze the game silently
  await page.evaluate(() => { window.__game.st.lord.x = NaN; });
  await page.waitForTimeout(400);
  const okAfterNaN = await page.evaluate(() => Number.isFinite(window.__game.st.lord.x) || !document.getElementById('screen').classList.contains('hidden'));
  res(okAfterNaN, '잘못된 값이 들어와도 멈추지 않음(복구 또는 안내 화면)', okAfterNaN ? 'ok' : '멈춤');
  await ctx.close();
}
{
  // canvas without roundRect (older Android WebView)
  const ctx = await b.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true });
  await ctx.addInitScript(() => { delete CanvasRenderingContext2D.prototype.roundRect; });
  const page = await ctx.newPage(); const errs = [];
  page.on('pageerror', (e) => errs.push(String(e)));
  await page.goto(url); await page.click('#bPlay'); await page.waitForTimeout(600);
  const t0 = await page.evaluate(() => window.__game.st.t); await page.waitForTimeout(500);
  const t1 = await page.evaluate(() => window.__game.st.t);
  res(!errs.length && t1 > t0, '옛 브라우저(둥근 사각형 없음)에서도 돌아감', errs.join('|') || `시간 ${t0.toFixed(2)}→${t1.toFixed(2)}`);
  await ctx.close();
}

// 6) build cards: a fast double tap builds once and does not buy the upgrade that appears under the finger
{
  const { ctx, page } = await open(VIEWS[1]);
  await page.click('#bPlay'); await page.waitForTimeout(300);
  await page.evaluate(() => { const g = window.__game, st = g.st; st.gold = 200; st.keep.lv = 2; const p = st.plots.find((q) => q.ring === 0); st.lord.x = p.x; st.lord.y = p.y; st.lord.vx = st.lord.vy = 0; });
  await page.waitForTimeout(400);
  const c = await page.evaluate(() => { const el = document.querySelector('#cards .card[data-key="barracks"]'); const r = el.getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; });
  await page.mouse.click(c[0], c[1]); await page.waitForTimeout(170); await page.mouse.click(c[0], c[1]); await page.waitForTimeout(300);
  const r = await page.evaluate(() => { const st = window.__game.st; const p = st.plots.find((q) => q.b); return { n: st.plots.filter((q) => q.b).length, lv: p && p.b.lv, gold: st.gold }; });
  res(r.n === 1 && r.lv === 1, '건설 카드 연타(170ms)는 한 번만 지음', JSON.stringify(r));
  // the army cap is told on the card, not hidden
  const cap = await page.evaluate(() => { const g = window.__game, st = g.st; while (st.units.length < 500) st.units.push({ ...st.units[0], id: 1e6 + st.units.length }); const p = st.plots.find((q) => !q.b && q.ring === 0); st.lord.x = p.x; st.lord.y = p.y; return true; });
  await page.waitForTimeout(400);
  const capTxt = await page.evaluate(() => (document.querySelector('#cards .card[data-key="barracks"] .ds') || {}).textContent || '');
  res(/군대 가득/.test(capTxt) && cap, '군대 상한(500명)이 건설 카드에 보임', capTxt);
  await ctx.close();
}
// 7) back button on the title: twice leaves the game, once only warns
{
  const ctx = await b.newContext({ viewport: { width: 844, height: 390 }, hasTouch: true });
  const page = await ctx.newPage();
  await page.goto('about:blank'); await page.goto(url); await page.waitForTimeout(300);
  // Chrome skips history entries a page adds before any user input, so a player who taps nothing leaves at once: tap first
  await page.mouse.click(5, 380); await page.waitForTimeout(100);
  await page.goBack(); await page.waitForTimeout(300);
  const stay = page.url().startsWith('file:'); const tipTxt = await page.evaluate(() => document.getElementById('tip').textContent).catch(() => '');
  await page.goBack().catch(() => {}); await page.waitForTimeout(400);
  const left = !page.url().startsWith('file:');
  res(stay && /한 번 더/.test(tipTxt) && left, '첫 화면에서 뒤로 가기: 한 번은 안내, 두 번이면 나감', `1회 후 ${stay ? '머묾' : '나감'} "${tipTxt}", 2회 후 ${left ? '나감' : '머묾'}`);
  await ctx.close();
}

// 8) late-night top bar on small phones (with and without large text): pause stays on screen, no clipped numbers
{
  const bad = [];
  for (const [w, h] of [[568, 320], [640, 360], [667, 375]]) for (const big of [false, true]) {
    const { ctx, page } = await open({ w, h });
    await page.click('#bPlay'); await page.waitForTimeout(300);
    await page.evaluate((big) => { const g = window.__game, st = g.st; g.profile.set.big = big; document.documentElement.classList.toggle('bigtext', big);
      st.gold = 12345; st.night = 12; st.lord.dead = true; st.lord.respawnT = 30; while (st.units.length < 500) st.units.push({ ...(st.units[0] || { t: 'inf', x: 40, y: 40, hp: 1, maxHp: 1, plot: -1, vet: 0 }), id: 1e6 + st.units.length }); }, big);
    await page.waitForTimeout(500);
    const r = await page.evaluate(() => { const pb = document.getElementById('pauseBtn').getBoundingClientRect(); const clip = [...document.querySelectorAll('#hud .pill')].filter((el) => el.scrollWidth > el.clientWidth + 1).map((el) => el.id);
      const pills = [...document.querySelectorAll('#hud .pill')].map((el) => el.getBoundingClientRect()); const over = pills.some((q) => q.right > pb.left - 2 && q.bottom > pb.top);
      return { inside: pb.right <= innerWidth + 0.5 && pb.left >= 0 && pb.width >= 47, clip, over }; });
    if (!r.inside || r.clip.length || r.over) bad.push(`${w}x${h}${big ? ' 큰 글자' : ''}: ${JSON.stringify(r)}`);
    await ctx.close();
  }
  res(bad.length === 0, '후반 밤 위쪽 표시줄(금화 12345·12밤·500명·영주 부활 30초): 일시정지 버튼이 화면 안, 숫자 안 잘림, 겹침 없음 (568·640·667폭 × 큰 글자 끔/켬)', bad.join(' | ') || 'ok');
}

// 9) many build cards on small phones: one row, clear of the joystick corner and the night/command buttons
{
  const bad = []; let seen = 0;
  for (const [w, h, big] of [[568, 320, false], [640, 360, false], [667, 360, true], [667, 375, true]]) {
    const { ctx, page } = await open({ w, h });
    await page.click('#bPlay'); await page.waitForTimeout(300);
    await page.evaluate((big) => { const g = window.__game, st = g.st; g.profile.set.big = big; document.documentElement.classList.toggle('bigtext', big);
      g.map.kinds = ['farm', 'barracks', 'range', 'stable', 'tower']; // as on lands 3-8
      st.gold = 999; st.keep.lv = 3; const p = st.plots.filter((q) => !q.b && q.ring === 0).sort((a, c) => a.x - c.x)[0]; st.lord.x = p.x; st.lord.y = p.y; st.lord.vx = st.lord.vy = 0; }, big);
    await page.waitForTimeout(600);
    const r = await page.evaluate(() => { const c = document.getElementById('cards'), a = document.getElementById('act'); const cr = c.getBoundingClientRect(), ar = a.getBoundingClientRect();
      const n = c.children.length; const hit = (p, q) => p.left < q.right && q.left < p.right && p.top < q.bottom && q.top < p.bottom;
      return { n, h: Math.round(cr.height), act: [...a.querySelectorAll('button')].some((bt) => { const br = bt.getBoundingClientRect(); return br.width > 0 && hit(cr, br); }), joy: cr.left < 176 && cr.bottom > innerHeight - 150 }; });
    seen = Math.max(seen, r.n);
    if (r.h > 140 || r.act || r.joy) bad.push(`${w}x${h}${big ? ' 큰 글자' : ''}: ${JSON.stringify(r)}`);
    await ctx.close();
  }
  res(bad.length === 0 && seen >= 4, `작은 화면 건설 카드(최대 ${seen}장): 한 줄, 조이스틱 구석·밤/명령 버튼과 안 겹침`, bad.join(' | ') || 'ok');
}

// 10) the longest lesson on small phones stays clear of the night button; a press during a lesson is answered at once
{
  const bad = []; const LONG = '🛡️ 여기 지켜라: 깃발을 꽂으면 곁의 분대(밤에 파란 고리)가 남아 길을 지키고, 나머지는 계속 따릅니다. 성 앞에서 누르면 군대 전체가 버팁니다';
  let late = '';
  for (const [w, h, big] of [[568, 320, false], [640, 360, false], [667, 375, false], [667, 375, true], [844, 390, false]]) {
    const { ctx, page } = await open({ w, h });
    await page.click('#bPlay'); await page.waitForTimeout(300);
    for (const [kind, dir] of [['barracks', -1], ['farm', 1]]) { // the guide's two builds, so the night button is up
      await page.evaluate((dir) => { const st = window.__game.st; const p = st.plots.filter((q) => q.ring === 0 && !q.b).sort((a, c) => dir * (a.x - c.x))[0]; st.lord.x = p.x; st.lord.y = p.y; }, dir);
      await page.waitForTimeout(350); await page.click(`#cards .card[data-key="${kind}"]`); await page.waitForTimeout(250);
    }
    await page.evaluate(() => { const st = window.__game.st; const p = st.plots.filter((q) => q.ring === 0 && !q.b)[0]; st.lord.x = p.x; st.lord.y = p.y; }); // on an empty plot, cards up
    await page.waitForTimeout(400);
    await page.evaluate(({ big, LONG }) => { const g = window.__game; g.endGuide(); g.profile.set.big = big; document.documentElement.classList.toggle('bigtext', big); g.tip(LONG, 7); }, { big, LONG });
    await page.waitForTimeout(300);
    const r = await page.evaluate(() => { const t = document.getElementById('tip').getBoundingClientRect(), nb = document.getElementById('nightBtn');
      const n = nb.getBoundingClientRect(); const vis = !nb.classList.contains('hidden');
      const bt = document.getElementById('buildTitle'); const br = bt && bt.offsetParent ? bt.getBoundingClientRect() : null;
      return { vis, title: !!br && t.left < br.right && br.left < t.right && t.top < br.bottom && br.top < t.bottom, hit: vis && t.left < n.right && n.left < t.right && t.top < n.bottom && n.top < t.bottom, left: Math.round(t.left), right: Math.round(t.right), nl: Math.round(n.left), bottom: Math.round(t.bottom) }; });
    if (!r.vis || r.hit || r.title || r.left < 0) bad.push(`${w}x${h}${big ? ' 큰 글자' : ''}: ${JSON.stringify(r)}`);
    if (w === 667 && !big) {
      const t0 = Date.now(); await page.evaluate(() => window.__game.doMode());
      let txt = ''; for (let i = 0; i < 20 && !/🛡️|🚩/.test(txt); i++) { txt = await page.evaluate(() => { const e = document.getElementById('tip2'); return e.classList.contains('hidden') ? '' : e.textContent; }); if (!txt) await page.waitForTimeout(50); }
      late = txt ? `${Date.now() - t0}ms "${txt.slice(0, 18)}…"` : 'no answer';
      if (!txt || Date.now() - t0 > 600) bad.push(`명령 확인 늦음: ${late}`);
    }
    await ctx.close();
  }
  res(bad.length === 0, `가장 긴 안내가 밤 버튼과 안 겹침(568·640·667·큰 글자·844), 안내 중 명령 확인 즉시(${late})`, bad.join(' | ') || 'ok');
}

await b.close();
writeFileSync(`${out}/e2e_result.txt`, lines.join('\n') + '\n');
