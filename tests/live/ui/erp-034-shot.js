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
  await p.waitForTimeout(500); await p.click('text=T033').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/assets/movement'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w34-movement.png' });
  await p.goto(E + '/#/assets/by-department'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w34-by-dept.png' });
  await p.goto(E + '/#/assets/counts'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w34-counts.png' });
  await p.locator('.dg-table tbody tr').first().dblclick(); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w34-count-edit.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
