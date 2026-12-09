const { chromium } = require('playwright');
(async () => {
  const B = 'http://localhost:5180';
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  const errs = [];
  page.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  page.on('response', (r) => { if (r.status() >= 400 && r.url().includes('/api/')) errs.push(r.status() + ' ' + r.url()); });
  await page.goto(B);
  await page.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  await page.fill('input[autocomplete=username]', 'admin');
  await page.fill('input[type=password]', 'Admin@123');
  await page.keyboard.press('Enter');
  await page.waitForTimeout(1500);
  await page.goto(B + '/#/ar/aging'); await page.waitForTimeout(1800);
  await page.screenshot({ path: 'erp/w19-aging.png' });
  const row = page.locator('.split-fill tbody tr').first();
  if (await row.count()) { await row.dblclick(); await page.waitForTimeout(1200); await page.screenshot({ path: 'erp/w19-aging-detail.png' }); await page.keyboard.press('Escape'); }
  await page.goto(B + '/#/ar/opening-invoices'); await page.waitForTimeout(1500);
  await page.click('button:has-text("Thêm")'); await page.waitForTimeout(600);
  await page.screenshot({ path: 'erp/w19-opinv-form.png' });
  await page.keyboard.press('Escape');
  await page.goto(B + '/#/inventory/opening'); await page.waitForTimeout(1500);
  await page.screenshot({ path: 'erp/w19-opening-stock.png' });
  await page.locator('.split-fill tbody tr').first().dblclick(); await page.waitForTimeout(600);
  await page.screenshot({ path: 'erp/w19-opening-form.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
