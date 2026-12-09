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
  await p.waitForTimeout(500); await p.click('text=T037').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/crm/segments'); await p.waitForTimeout(2200);
  await p.locator('input[aria-label="Chọn KH04"]').check().catch((e) => errs.push(e.message));
  await p.locator('input[aria-label="Chọn KH05"]').check().catch((e) => errs.push(e.message)); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/w38-segments.png' });
  await p.click('button:has-text("Tạo lịch chăm sóc")'); await p.waitForTimeout(800); await p.screenshot({ path: 'erp/w38-bulk.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/crm/performance'); await p.waitForTimeout(2200); await p.screenshot({ path: 'erp/w38-performance.png' });
  await p.goto(E + '/#/crm/pipeline'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w38-pipeline.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
