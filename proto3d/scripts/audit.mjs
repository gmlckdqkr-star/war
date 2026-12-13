import { createRequire } from 'module';
const require = createRequire(process.env.PW_ROOT + '/'); const { chromium } = require('playwright');
const port = process.env.PORT || '4321'; const stage = process.env.STAGE || '1';
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const page = await browser.newPage({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 1, hasTouch: true, isMobile: true });
const errs = []; page.on('pageerror', (e) => errs.push(e.message)); page.on('console', (m) => m.type() === 'error' && errs.push(m.text()));
await page.goto(`http://localhost:${port}/?q=1`);
await page.waitForSelector('[data-s]', { timeout: 60000 });
await page.screenshot({ path: `out/audit/s${stage}_00_select.png` });
await page.click(`[data-s="${stage}"]`);
await page.waitForTimeout(3000); await page.screenshot({ path: `out/audit/s${stage}_01_intro.png` });
await page.click('.skip'); await page.waitForTimeout(3000);
let n = 2;
const shot = async (tag) => { await page.waitForTimeout(1200); await page.screenshot({ path: `out/audit/s${stage}_${String(n++).padStart(2, '0')}_${tag}.png` }); };
const info = () => page.evaluate(() => { const g = window.__game; return { t: g.time?.toFixed?.(0), wave: g.wave, phase: g.phase, left: g.enemiesLeft(), def: g.units.count(0), integ: g.castle.integrity().toFixed(2), keep: g.castle.keepHp, fps: document.getElementById('fp')?.textContent }; });
const ff = (sec) => page.evaluate((s) => { const g = window.__game; for (let i = 0; i < s * 30; i++) { if (g.phase !== 'battle') break; g.update(1 / 30); } }, sec);
await shot('battle_start'); console.log(JSON.stringify(await info()));
for (let step = 0; step < 40; step++) {
  await ff(20);
  const st = await info(); console.log(JSON.stringify(st));
  if (step % 2 === 0) await shot(`w${st.wave}_${st.phase}`);
  if (step === 3) { await page.click('[data-cam="gate"]'); await shot('cam_gate'); await page.click('[data-cam="wall"]'); await shot('cam_wall'); await page.click('[data-cam="all"]'); }
  if (await page.$('[data-k="repair"]')) { await shot('rest_card'); await page.click('[data-k="repair"]'); await shot('after_repair'); await page.click('.panel .btn').catch(() => {}); }
  if (await page.$('[data-k="endure"]')) { await shot('plague_card'); await page.click('[data-k="endure"]'); await page.waitForTimeout(3500); }
  if (await page.$('[data-r]')) { await shot('end_card'); break; }
  if (step === 6) { await page.evaluate(() => { window.__game.horn = 100; }); await page.click('#horn'); await page.waitForTimeout(2500); await shot('horn'); }
}
console.log('errors', errs.slice(0, 10).join(' | ') || 'none');
await browser.close();
