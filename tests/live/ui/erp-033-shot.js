const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.click('button:has-text("01 - Công ty mặc định")').catch(() => {});
  await p.waitForTimeout(500); await p.click('text=T032').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/costing/boms'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr').first().click(); await p.waitForTimeout(800); await p.screenshot({ path: 'erp/w33-bom.png' });
  await p.goto(E + '/#/costing/material-usage'); await p.waitForTimeout(800);
  await p.fill('.report-params input >> nth=0', '01/11/2026').catch(() => {});
  await p.keyboard.press('Tab'); await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w33-usage.png' });
  await p.goto(E + '/#/costing/history'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w33-history.png' });
  await p.goto(E + '/#/costing/material-plan'); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w33-plan.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
