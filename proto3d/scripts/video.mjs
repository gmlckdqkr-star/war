// Scripted trailer capture: runs the real game deterministically and films chosen moments.
// Usage: node scripts/video.mjs <stage> <outdir> [W H]
import { createRequire } from 'module';
const require = createRequire(process.env.PW_ROOT + '/'); const { chromium } = require('playwright');
import fs from 'fs';
const [stage = '1', dir = 'out/frames', W = '1280', H = '720'] = process.argv.slice(2);
fs.mkdirSync(dir, { recursive: true });
const port = process.env.PORT || '4321';
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const page = await browser.newPage({ viewport: { width: +W, height: +H }, deviceScaleFactor: 1 });
page.on('pageerror', (e) => console.log('pageerror', e.message));
await page.goto(`http://localhost:${port}/?capture=1&stage=${stage}&scale=${process.env.SCALE || 1}`);
await page.waitForFunction(() => window.__ready === true, null, { timeout: 120000 });
await page.evaluate(() => { const g = window.__game; g.startWave(0); window.__cam = (x, y, z, yaw, pitch, dist) => { const c = g.camCtl; c.goal = null; c.follow = null; c.target.set(x, y, z); c.yaw = yaw; c.pitch = pitch; c.dist = dist; }; });
let frame = 0;
const FPS = 30;
async function skip(sec) { await page.evaluate((n) => { const g = window.__game; for (let k = 0; k < n; k++) { g.update(1 / 30); if (g.phase === 'rest') { g.restChoice('repair'); g.nextWave(); } if (g.phase === 'event') { g.plagueChoice('endure'); g.startWave(2); } } }, Math.round(sec * 30)); }
// camFn: string body evaluated in page with (t01, g) -> [x,y,z,yaw,pitch,dist] or null
async function shoot(sec, camFn, before) {
  const n = Math.round(sec * FPS);
  if (before) await page.evaluate(before);
  for (let k = 0; k < n; k++) {
    const snap = !process.env.PREVIEW || k === 0 || k === (n >> 1) || k === n - 1;
    await page.evaluate(([t, fn, snap]) => { const g = window.__game; const f = new Function('t', 'g', fn); const c = f(t, g); if (c) window.__cam(...c); g.update(1 / 30); if (snap) { g.render(); window.__hud && window.__hud(); } }, [k / n, camFn, snap]);
    if (!snap) continue;
    await page.screenshot({ path: `${dir}/${String(frame++).padStart(5, '0')}.jpg`, type: 'jpeg', quality: 88 });
  }
}
const t0 = Date.now();
// 1. the army forms up and advances (low, from the enemy flank)
await skip(9);
await shoot(6, `return [160 - t * 22, 2, 6, -1.25 - t * 0.35, 0.1 + t * 0.06, 34 + t * 12];`);
// 2. sweeping establishing shot over the castle as the first blocks hit the walls
await skip(26);
await shoot(6, `return [20, 4, 0, 0.6 + t * 0.9, 0.55 - t * 0.15, 140 - t * 30];`);
// 3. ladders and the wall fight, seen from the wall walk
await skip(12);
await shoot(6, `const r = g.castle.rings[0]; const col = r.cols.filter((x) => Math.cos(x.angle) > 0.5 && Math.abs(x.angle) > 0.3).sort((a, b) => Math.abs(a.angle - 0.45) - Math.abs(b.angle - 0.45))[0]; const a = col.angle; const rr = g.castle.radiusAt(r, a) - g.units.walkInset(r); return [Math.cos(a) * rr, r.def.walkY + 1.6, Math.sin(a) * rr, Math.atan2(-Math.cos(a), -Math.sin(a)) + 0.55 - t * 0.3, 0.2, 10 + t * 4];`);
// 4. wave 2: trebuchet stones smashing the wall (follow a stone)
await page.evaluate(() => { const g = window.__game; let guard = 0; while (g.wave < 1 && guard++ < 30 * 400) { g.update(1 / 30); if (g.phase === 'rest') { g.restChoice('repair'); g.nextWave(); } } });
await skip(14);
await shoot(8, `const b = g.siege.balls.filter((b) => !b.hit).slice(-1)[0]; if (b) { const p = b.body.translation(); window.__lastB = [p.x, p.y, p.z]; } const p = window.__lastB || [34, 4, 0]; return [p[0] * 0.5 + 14, Math.max(3, p[1] * 0.5), p[2] * 0.5, 1.2 + t * 0.2, 0.25, 55];`);
// 5. the horn: relief knights charge the siege engines and the mass
await skip(10);
await page.evaluate(() => { const g = window.__game; g.horn = 100; g.blowHorn(); });
await shoot(10, `const u = g.units; let x = 0, z = 0, m = 0; for (let i = 0; i < u.n; i++) if (u.type[i] === 6 && u.alive(i)) { x += u.x[i]; z += u.z[i]; m++; } if (!m) return null; x /= m; z /= m; const p = window.__kp || [x, z]; p[0] += (x - p[0]) * 0.15; p[1] += (z - p[1]) * 0.15; window.__kp = p; return [p[0], 2, p[1], 2.4 + t * 0.8, 0.5 - t * 0.1, 44 + t * 10];`);
// 6. wave 3: the full host against the walls, miniature look
await page.evaluate(() => { const g = window.__game; let guard = 0; while (g.wave < 2 && guard++ < 30 * 600) { g.update(1 / 30); if (g.phase === 'rest') { g.restChoice('repair'); g.nextWave(); } if (g.phase === 'event') { g.plagueChoice('endure'); g.startWave(2); } } });
await skip(40);
await shoot(7, `g.setTilt(0.95); return [45, 3, 0, 1.0 + t * 0.5, 0.42, 110 - t * 20];`);
await shoot(5, `g.setTilt(0.6); return [44, 2, 6, 0.9 + t * 0.35, 0.32, 38 - t * 6];`);
console.log('frames', frame, 'wall', ((Date.now() - t0) / 1000).toFixed(0) + 's');
await browser.close();
