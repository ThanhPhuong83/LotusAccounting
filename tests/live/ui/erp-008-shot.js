const { chromium } = require('playwright');
(async () => {
  const B = 'http://localhost:5180';
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  const errs = [];
  page.on('console', (m) => m.type() === 'error' && errs.push('console: ' + m.text()));
  page.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  page.on('response', (r) => r.status() >= 400 && errs.push(r.status() + ' ' + r.url()));
  await page.goto(B);
  await page.fill('input[autocomplete=username]', 'admin');
  await page.fill('input[type=password]', 'Admin@123');
  await page.keyboard.press('Enter');
  await page.waitForTimeout(1500);
  const openRow = async (route, no, shot) => {
    await page.goto(B + '/#/' + route); await page.waitForTimeout(1300);
    const inputs = page.locator('.toolbar input:not(.date-native)');
    if (await inputs.count() >= 2) { await inputs.nth(0).fill('01/01/2026'); await inputs.nth(0).press('Tab'); await page.waitForTimeout(800); }
    await page.screenshot({ path: `erp/${shot}-list.png` });
    await page.click(`tr:has-text("${no}")`); await page.waitForTimeout(300);
    await page.click('button:has-text("Sửa")'); await page.waitForTimeout(1500);
    await page.screenshot({ path: `erp/${shot}-edit.png` });
    await page.keyboard.press('Escape'); await page.waitForTimeout(300);
  };
  await openRow('purchase/invoices', process.argv[2], 'r01-mh');
  await openRow('sales/invoices', process.argv[3], 'r02-hd');
  await page.goto(B + '/#/gl/period-end'); await page.waitForTimeout(1000);
  await page.selectOption('.toolbar select >> nth=0', '3');
  await page.selectOption('.toolbar select >> nth=1', '2026');
  await page.waitForTimeout(1200);
  await page.screenshot({ path: 'erp/r03-period-end-mar.png' });
  console.log(errs.length ? errs.join('\n') : 'no errors');
  await browser.close();
})();
