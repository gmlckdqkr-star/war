// 30 s portrait play video of the wall-command stage, rendered frame by frame (headless).
// A scripted "player" makes the moves a person would: man sections, answer ladders, plug a breach, blow the horn.
import { createRequire } from 'module';
const require = createRequire(process.env.PW_ROOT + '/'); const { chromium } = require('playwright');
const dir = process.argv[2] || 'out/wv'; const PREVIEW = !!process.env.PREVIEW;
const fs = await import('fs'); fs.mkdirSync(dir, { recursive: true });
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const page = await browser.newPage({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, hasTouch: true, isMobile: true });
await page.goto(`http://localhost:${process.env.PORT || 4321}/?capture&q=1`);
await page.waitForFunction(() => window.__ready, null, { timeout: 60000 });
let frame = 0;
const ff = (sec) => page.evaluate((s) => { const g = window.__game; for (let i = 0; i < s * 30; i++) g.update(1 / 30); g.render(1); }, sec);
async function shoot(sec, fn = '') {
  const n = Math.round(sec * 30);
  for (let k = 0; k < n; k++) {
    const snap = !PREVIEW || k % 30 === 0;
    await page.evaluate(([t, fn, snap]) => { const g = window.__game; if (fn) new Function('t', 'g', fn)(t, g); g.update(1 / 30); if (snap) { g.render(1 / 30); window.__tick(); } }, [k / n, fn, snap]);
    if (snap) await page.screenshot({ path: `${dir}/${String(frame++).padStart(5, '0')}.jpg`, type: 'jpeg', quality: 85 });
  }
}
await page.evaluate(() => { const g = window.__game; g.camZ = -10; g.camZoom = 0.45; g.start(); });
// 1. the host comes down the field; the player drags squads onto the wall
await shoot(2.5, `if (t > 0.3 && !g._a) { window.__sel(0); g._a = 1; } if (t > 0.6 && g._a === 1) { g.assign(0, 2); window.__sel(-1); g._a = 2; }`);
await shoot(2.5, `if (t > 0.2 && !g._b) { g.assign(2, 2); g.assign(1, 1); g.assign(3, 3); g._b = 1; } if (t > 0.7 && !g._c) { g.assign(4, 4); g._c = 1; }`);
// 2. ladders hit the wall at 다; spearmen shove them off, climbers fall
await ff(19);
// follow the busiest ladder
await shoot(8, `let best = null, bc = -1; for (const L of g.ladders) if (L.state === 'up' || L.state === 'falling' || L.state === 'raising') { const c = L.climbers + 1; if (c > bc) { bc = c; best = L; } } if (best) g.camZ += (best.z - g.camZ) * 0.04; g.camZoom += (0.12 - g.camZoom) * 0.03;`);
// 3. wave 2: a trebuchet stone smashes the wall right in front of us, the section collapses
await page.evaluate(() => { const g = window.__game; let n = 0; while (g.wave < 1 && n++ < 30 * 200) g.update(1 / 30); g.camZ = 10; g.camZoom = 0.3; for (const t of g.trebs) { t.cd = 2 + Math.random(); t.target = 10 + (Math.random() - 0.5) * 6; } });
await shoot(6, `for (const tr of g.trebs) if (tr.target < 0 && tr.cd > 4) { tr.cd = 4.2; tr.target = 10 + (Math.random() - 0.5) * 5; } if (g.sectionBreach(3) !== null && g.squads[4].sec !== 3) g.assign(4, 3);`);
// 4. the breach is plugged by the shield wall; then the horn: knights sweep the foot of the wall
await shoot(4, `if (g.sectionBreach(3) !== null && g.squads[4].sec !== 3) g.assign(4, 3);`);
await page.evaluate(() => { const g = window.__game; g.blowHorn(); for (let i = 0; i < 30 * 9; i++) g.update(1 / 30); g.camZ = 0; });
await shoot(7, `g.camZoom += (0.95 - g.camZoom) * 0.02; let x = 0, m = 0; for (let i = 0; i < g.n; i++) if (g.type[i] === 6 && g.alive(i)) { x += g.z[i]; m++; } if (m) g.camZ += (x / m - g.camZ) * 0.06;`);
console.log('frames', frame);
await browser.close();
