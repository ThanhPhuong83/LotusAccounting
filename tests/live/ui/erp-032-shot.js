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
  await p.waitForTimeout(500); await p.click('text=T031').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/inventory/stocktakes'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w32-stocktakes.png' });
  await p.locator('.dg-table tbody tr').first().dblclick(); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w32-stocktake-edit.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.locator('.dg-table tbody tr').nth(1).dblclick(); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w32-stocktake-done.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/inventory/by-warehouse'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w32-by-warehouse.png' });
  await p.goto(E + '/#/inventory/slow-moving'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w32-slow.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
