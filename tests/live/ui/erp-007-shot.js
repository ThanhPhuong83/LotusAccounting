const { chromium } = require('playwright');
(async () => {
  const B = 'http://localhost:5180';
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  const errs = [];
  page.on('console', (m) => m.type() === 'error' && errs.push('console: ' + m.text()));
  page.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  page.on('response', (r) => r.status() >= 400 && !r.url().includes('/disposal/preview') && errs.push(r.status() + ' ' + r.url()));
  await page.goto(B);
  await page.fill('input[autocomplete=username]', 'admin');
  await page.fill('input[type=password]', 'Admin@123');
  await page.keyboard.press('Enter');
  await page.waitForTimeout(1500);
  const setRange = async (from, to) => {
    const inputs = page.locator('.report-params .tb-field input:not(.date-native)');
    await inputs.nth(0).fill(from); await inputs.nth(0).press('Tab');
    await inputs.nth(1).fill(to); await inputs.nth(1).press('Tab');
    await page.click('button:has-text("Xem")');
    await page.waitForTimeout(1200);
  };
  for (const [r, n] of [['gl/fs-b03i', 'q01-b03i'], ['gl/fs-b09', 'q02-b09']]) {
    await page.goto(B + '/#/' + r); await page.waitForTimeout(900);
    await setRange('01/01/2026', '31/03/2026');
    await page.screenshot({ path: `erp/${n}.png` });
  }
  await page.mouse.wheel(0, 1400); await page.waitForTimeout(300);
  await page.screenshot({ path: 'erp/q03-b09-scroll.png' });
  await page.goto(B + '/#/gl/period-end'); await page.waitForTimeout(1000);
  await page.selectOption('.toolbar select >> nth=0', '1');
  await page.selectOption('.toolbar select >> nth=1', '2026');
  await page.waitForTimeout(1200);
  await page.screenshot({ path: 'erp/q04-period-end-jan.png' });
  await page.goto(B + '/#/assets/fixed'); await page.waitForTimeout(1300);
  await page.click('.grid-row:has-text("TTEST1"), tr:has-text("TTEST1")'); await page.waitForTimeout(400);
  await page.screenshot({ path: 'erp/q05-assets-selected.png' });
  // Tài sản khác chưa ghi tăng: mở hộp ghi tăng / ghi giảm
  await page.click('tr:has-text("TS002")'); await page.waitForTimeout(300);
  await page.click('button:has-text("Ghi tăng")'); await page.waitForTimeout(800);
  await page.screenshot({ path: 'erp/q06-increase.png' });
  await page.keyboard.press('Escape'); await page.waitForTimeout(300);
  await page.click('button:has-text("Ghi giảm")'); await page.waitForTimeout(1500);
  await page.screenshot({ path: 'erp/q07-dispose.png' });
  await page.keyboard.press('Escape'); await page.waitForTimeout(300);
  await page.goto(B + '/#/cash/payments'); await page.waitForTimeout(1200);
  await page.click('button:has-text("Mới")'); await page.waitForTimeout(800);
  const combo = page.locator('.lines-table tbody tr').first().locator('input').first();
  await combo.fill('1331'); await page.keyboard.press('Enter'); await page.waitForTimeout(500);
  await page.screenshot({ path: 'erp/q08-pc-vat.png' });
  console.log(errs.length ? errs.join('\n') : 'no errors');
  await browser.close();
})();
