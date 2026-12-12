// Headless check: load the built game in capture mode, run the battle for N simulated seconds,
// save screenshots and print sim stats. Usage: node scripts/shot.mjs <url-params> <seconds> <prefix> [w h]
import { createRequire } from 'module'; const require = createRequire(process.env.PW_ROOT + '/'); const { chromium } = require('playwright');
const [params = 'stage=1', secs = '60', prefix = 'out/s', W = '1280', H = '720'] = process.argv.slice(2);
const port = process.env.PORT || '4321';
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const page = await browser.newPage({ viewport: { width: +W, height: +H }, deviceScaleFactor: 1 });
const errs = [];
page.on('console', (m) => { if (m.type() === 'error' || m.type() === 'warning') errs.push(m.type() + ': ' + m.text()); });
page.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
await page.goto(`http://localhost:${port}/?capture=1&${params}`);
await page.waitForFunction(() => window.__ready === true, null, { timeout: 120000 });
const shots = (process.env.SHOTS || '0,20,45,70').split(',').map(Number);
const cams = (process.env.CAMS || '').split(';').filter(Boolean);
await page.evaluate(() => { const g = window.__game; g.startWave(0); });
if (process.env.HUD) await page.evaluate(() => window.__hud && (window.__game.on(() => {}), 0));
let t = 0, si = 0; const dt = 1 / 30;
const t0 = Date.now();
while (t <= +secs) {
  if (si < shots.length && t >= shots[si]) {
    if (cams[si]) await page.evaluate((c) => { const g = window.__game; const [x, y, z, yaw, pitch, dist] = c.split(',').map(Number); g.camCtl.target.set(x, y, z); g.camCtl.yaw = yaw; g.camCtl.pitch = pitch; g.camCtl.dist = dist; g.camCtl.goal = null; g.camCtl.follow = null; }, cams[si]);
    const st = await page.evaluate(() => { const g = window.__game; g.update(1 / 30); g.render(); const u = g.units; let a = [0, 0], by = {}; for (let i = 0; i < u.n; i++) if (u.alive(i)) { a[u.team[i]]++; by[u.st[i]] = (by[u.st[i]] || 0) + 1; } return { phase: g.phase, wave: g.wave, alive: a, states: by, n: u.n, arrows: g.arrows.fired, integ: g.castle.integrity().toFixed(3), gate: g.castle.rings[0].gateHp, broken: g.castle.brokenCount, kills: g.stats.enemyKilled, lost: g.stats.defLost, keep: u.reachedKeep, openings: g.castle.rings.map((r) => r.openings.length) }; });
    await page.screenshot({ path: `${prefix}_${String(shots[si]).padStart(3, '0')}.png` });
    console.log(`t=${t.toFixed(1)}`, JSON.stringify(st));
    si++;
  }
  // advance 1 simulated second per evaluate (30 frames), render only at the end
  const ph = await page.evaluate(([bot, plague]) => { const g = window.__game; for (let k = 0; k < 30; k++) g.update(1 / 30);
    if (bot) { // a simple player: horn when the enemy mass is big, volley on cooldown
      let out = 0; const u = g.units; for (let i = 0; i < u.n; i++) if (u.team[i] === 1 && u.alive(i) && Math.hypot(u.x[i], u.z[i]) > g.castle.rings[0].def.R + 5) out++;
      if (g.horn >= 100 && out > 120) g.blowHorn();
      g.volley();
    }
    if (g.phase === 'rest') { g.restChoice(g.castle.rings.some((r) => r.openings.length) || g.castle.integrity() < 0.9 ? 'repair' : (g.units.count(0) < g.stats.startDef * 0.8 ? 'reinforce' : 'heal')); g.nextWave(); }
    if (g.phase === 'event') { g.plagueChoice(plague); g.startWave(2); }
    return g.phase; }, [!!process.env.BOT, process.env.PLAGUE || 'quarantine']);
  if (ph === 'end' && !process.env.KEEP) { const r = await page.evaluate(() => { const g = window.__game; return { win: g.log[g.log.length - 1], wave: g.wave, kills: g.stats.enemyKilled, lost: g.stats.defLost, start: g.stats.startDef, integ: g.castle.integrity().toFixed(2), horn: g.hornUses, by: g.units.deathsBy, keep: Math.round(g.castle.keepHp), t: Math.round(g.units.time) }; }); console.log('END t=' + t, JSON.stringify(r)); await page.screenshot({ path: `${prefix}_end.png` }); break; }
  t += 1;
}
console.log('final', JSON.stringify(await page.evaluate(() => { const g = window.__game; const u = g.units; const by = {}; for (let i = 0; i < u.n; i++) if (u.alive(i)) { const k = u.team[i] + '/' + u.type[i] + '/' + u.st[i]; by[k] = (by[k] || 0) + 1; } return { phase: g.phase, wave: g.wave, waveT: Math.round(g.waveT), by, keep: Math.round(g.castle.keepHp) }; })));
console.log('wall time', ((Date.now() - t0) / 1000).toFixed(1), 's');
console.log(errs.slice(0, 15).join('\n'));
await browser.close();
