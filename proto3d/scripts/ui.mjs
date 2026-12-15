import { createRequire } from 'module';
const require = createRequire(process.env.PW_ROOT + '/'); const { chromium } = require('playwright');
const port = process.env.PORT || '4321';
const browser = await chromium.launch({ args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });
for (const [name, w, h] of [['portrait', 390, 844], ['landscape', 844, 390]]) {
  const page = await browser.newPage({ viewport: { width: w, height: h }, deviceScaleFactor: 2, hasTouch: true, isMobile: true });
  const errs = []; page.on('pageerror', (e) => errs.push(e.message));
  await page.goto(`http://localhost:${port}/?q=1`);
  await page.waitForSelector('[data-s]', { timeout: 60000 });
  await page.screenshot({ path: `out/ui_${name}_1select.png` });
  await page.click('[data-s="1"]');
  await page.waitForTimeout(4000);
  await page.screenshot({ path: `out/ui_${name}_2intro.png` });
  await page.click('.skip');
  await page.waitForTimeout(8000);
  await page.screenshot({ path: `out/ui_${name}_3battle.png` });
  console.log(name, errs.join('|') || 'no errors');
  await page.close();
}
await browser.close();
