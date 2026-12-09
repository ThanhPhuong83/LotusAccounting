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
  const go = async (route) => { await page.goto(B + '/#/' + route); await page.waitForTimeout(1300); };
  const shot = (n) => page.screenshot({ path: `erp/${n}.png` });

  // Giá thành tháng 03/2026 đã chạy theo vụ việc
  await go('costing/run');
  const sels = page.locator('.toolbar select.tb-select');
  await sels.nth(1).selectOption('2026'); await page.waitForTimeout(500);
  await sels.nth(0).selectOption('3'); await page.waitForTimeout(1500);
  await shot('u01-costing-done');
  // Tháng 04: chưa chạy, chọn theo vụ việc để xem màn nhập
  await sels.nth(0).selectOption('4'); await page.waitForTimeout(1000);
  await sels.nth(2).selectOption('job'); await page.waitForTimeout(400);
  await sels.nth(4).selectOption('material'); await page.waitForTimeout(1200);
  await shot('u02-costing-job-input');

  // Tài sản: dialog đánh giá lại + điều chuyển
  await go('assets/fixed');
  await page.click('tr:has-text("T011TS")'); await page.waitForTimeout(300);
  await page.click('button:has-text("Đánh giá lại")'); await page.waitForTimeout(1200);
  await shot('u03-asset-revalue');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);
  await page.click('button:has-text("Điều chuyển")'); await page.waitForTimeout(1200);
  await shot('u04-asset-transfer');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // B09
  await go('gl/fs-b09');
  await page.waitForTimeout(1500);
  await shot('u05-b09');
  await page.click('button:has-text("Soạn thuyết minh")'); await page.waitForTimeout(800);
  await shot('u06-b09-edit');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);
  await page.locator('text=8. Vốn chủ sở hữu').scrollIntoViewIfNeeded(); await page.waitForTimeout(400);
  await shot('u07-b09-equity');

  await go('tax/vat-return');
  await page.waitForTimeout(1200);
  await shot('u08-vat-return');
  console.log(errs.length ? errs.join('\n') : 'no errors');
  await browser.close();
})();
