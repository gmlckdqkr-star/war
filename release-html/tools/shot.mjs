// Quick visual check: plays the first minute with scripted input and saves screenshots.
import { chromium } from 'playwright';
import { resolve } from 'path';
const out = process.argv[2] || '/tmp/shots';
const b = await chromium.launch();
const page = await b.newPage({ viewport: { width: 844, height: 390 }, deviceScaleFactor: 1, hasTouch: true });
const errs = [];
page.on('pageerror', (e) => errs.push(String(e)));
page.on('console', (m) => { if (m.type() === 'error') errs.push(m.text()); });
await page.goto('file://' + resolve('dist/index.html'));
await page.waitForTimeout(300);
await page.screenshot({ path: `${out}/00_title.png` });
await page.click('#bPlay');
await page.waitForTimeout(800);
await page.screenshot({ path: `${out}/01_start.png` });
// drag joystick toward the right
const drag = async (dx, dy, ms) => {
  await page.mouse.move(150, 280); await page.mouse.down();
  await page.mouse.move(150 + dx, 280 + dy, { steps: 4 });
  await page.waitForTimeout(ms);
  await page.screenshot({ path: `${out}/02_drag_${dx}_${dy}.png` });
  await page.mouse.up();
};
await drag(50, 0, 900);
const s1 = await page.evaluate(() => { const st = window.__game.st; return { lord: [st.lord.x, st.lord.y], plots: st.plots.length }; });
console.log(JSON.stringify(s1));
// walk to the guide plot by script
await page.evaluate(() => { const g = window.__game; const st = g.st; const p = st.plots.filter(q=>q.ring===0).sort((a,b)=>b.x-a.x)[0]; st.lord.x = p.x; st.lord.y = p.y; });
await page.waitForTimeout(500);
await page.screenshot({ path: `${out}/03_plot.png` });
await page.click('#cards .card[data-key="barracks"]');
await page.waitForTimeout(1200);
await page.screenshot({ path: `${out}/04_built.png` });
await page.evaluate(() => { const st = window.__game.st; const p = st.plots.filter(q=>q.ring===0 && !q.b).sort((a,b)=>a.x-b.x)[0]; st.lord.x = p.x; st.lord.y = p.y; });
await page.waitForTimeout(400);
await page.click('#cards .card[data-key="farm"]').catch(()=>{});
await page.waitForTimeout(500);
await page.screenshot({ path: `${out}/05_farm.png` });
await page.click('#nightBtn');
await page.waitForTimeout(500);
await page.evaluate(() => { const st = window.__game.st; st.lord.x += 12; });
await page.waitForTimeout(9000);
await page.screenshot({ path: `${out}/06_night.png` });
await page.click('#modeBtn').catch(()=>{});
await page.waitForTimeout(6000);
await page.screenshot({ path: `${out}/07_follow.png` });
console.log('fps', await page.evaluate(() => window.__perf.fps));
console.log('errors', errs);
await b.close();
