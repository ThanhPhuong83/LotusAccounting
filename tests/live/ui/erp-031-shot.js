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
  await p.waitForTimeout(500); await p.click('text=T030').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/purchase/reorder'); await p.waitForTimeout(2000);
  await p.locator('input[aria-label="Chọn A1"]').check().catch((e) => errs.push(e.message)); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/w31-reorder.png' });
  await p.goto(E + '/#/purchase/prices'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w31-prices.png' });
  await p.goto(E + '/#/purchase/order-progress'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w31-progress.png' });
  await p.goto(E + '/#/purchase/suppliers'); await p.waitForTimeout(1200); await p.goto(E + '/#/sales/items'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr').first().dblclick().catch(() => {}); await p.waitForTimeout(1200); await p.screenshot({ path: 'erp/w31-item.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
