// Headless check of the wall-command stage: BOT=0 does nothing, BOT=1 plays like a player.
import { createRequire } from 'module';
const require = createRequire(process.env.PW_ROOT + '/'); const { chromium } = require('playwright');
const port = process.env.PORT || '4321'; const BOT = process.env.BOT || '1'; const SHOTS = process.env.SHOTS || '';
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
const page = await browser.newPage({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 1, hasTouch: true, isMobile: true });
const errs = []; page.on('pageerror', (e) => errs.push(e.message));
await page.goto(`http://localhost:${port}/?capture&q=1`);
await page.waitForFunction(() => window.__ready, null, { timeout: 60000 });
await page.evaluate(() => window.__game.start());
let shot = 0;
for (let sec = 0; sec < 420; sec += 5) {
  const r = await page.evaluate(([bot]) => {
    const g = window.__game;
    if (bot === '1') {
      // a reasonable player: man every section, move swords to breaches, horn on wave 3
      if (!g._init) { g.assign(0, 1); g.assign(1, 4); g.assign(2, 2); g.assign(3, 3); g.assign(4, 0); g._init = 1; }
      for (let s = 0; s < 6; s++) if (g.sectionBreach(s) !== null && g.squads[4].sec !== s) g.assign(4, s);
      // cover the most threatened unmanned section with the spear squad that has least to do
      const th = [0,1,2,3,4,5].map((s) => ({ s, t: g.secThreat(s).lad * 2 + g.secThreat(s).onWall * 3, d: g.secDefenders(s) }));
      const worst = th.filter((x) => x.d < 2).sort((a, b) => b.t - a.t)[0];
      if (worst && worst.t >= 2) { const spare = [0, 1].map((k) => ({ k, t: th[g.squads[k].sec]?.t ?? 0 })).sort((a, b) => a.t - b.t)[0]; if (spare.t < worst.t) g.assign(spare.k, worst.s); }
      let inside = 0; for (let i = 0; i < g.n; i++) if (g.side[i] === 1 && g.alive(i) && g.lvl[i] === 0 && g.x[i] < -1) inside++;
      if (inside > 0 && g.squads[4].sec !== 6 && !([0,1,2,3,4,5].some((s) => g.sectionBreach(s) !== null && g.squads[4].sec === s))) g.assign(4, 6);
      if (g.wave === 2 && g.waveT > 25) g.blowHorn();
    }
    for (let k = 0; k < 150; k++) { if (g.phaseName === 'end') break; g.update(1 / 30); }
    return { t: g.time.toFixed(0), w: g.wave, ph: g.phaseName, left: g.enemiesLeft(), keep: g.keepHp.toFixed(0), k: g.stats.kills, lost: g.stats.lost, push: g.stats.laddersPushed, br: g.stats.breaches };
  }, [BOT]);
  if (sec % 30 === 0) console.log(JSON.stringify(r));
  if (SHOTS && sec % 40 === 0) { await page.evaluate(() => { window.__game.render(0.5); window.__tick(); }); await page.screenshot({ path: `out/wall_${BOT}_${shot++}.png` }); }
  if (r.ph === 'end') { console.log('END', JSON.stringify(r)); break; }
}
console.log('errors', errs.slice(0, 5).join(' | ') || 'none');
await browser.close();
