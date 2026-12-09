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
  const openRow = async (no) => {
    await page.click('tr:has-text("' + no + '")'); await page.waitForTimeout(300);
    await page.click('button:has-text("Sửa")'); await page.waitForTimeout(1400);
  };

  // Chuyển kho mang lô (đã ghi sổ)
  await go('inventory/transfers');
  await openRow(process.argv[2]);
  await shot('t01-ck-lot');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // Chuyển kho mới: chọn hàng đích danh → mở ô chọn lô
  await page.click('button:has-text("Mới")'); await page.waitForTimeout(900);
  const row = page.locator('.lines-table tbody tr').first();
  await row.locator('input').first().fill('TDD2'); await page.keyboard.press('Enter'); await page.waitForTimeout(1200);
  await row.locator('.lot-pick input').first().click(); await page.waitForTimeout(600);
  await shot('t02-ck-new-lot');
  await page.keyboard.press('Escape'); await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // Chi phí mua về sau: phần vào giá vốn
  await go('purchase/costs');
  await openRow(process.argv[3]);
  await shot('t03-cp-expensed');
  console.log(errs.length ? errs.join('\n') : 'no errors');
  await browser.close();
})();
