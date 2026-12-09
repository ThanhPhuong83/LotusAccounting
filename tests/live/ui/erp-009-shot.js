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

  // 1. Bảng giá
  await go('sales/price-lists');
  await shot('s01-price-lists');
  await page.click('tr:has-text("BG-T1")'); await page.waitForTimeout(300);
  await page.click('button:has-text("Sửa")'); await page.waitForTimeout(1000);
  await shot('s02-price-list-edit');
  await page.keyboard.press('Escape'); await page.waitForTimeout(300);

  // 2. Hoá đơn bán: chọn khách + hàng → giá từ bảng giá
  await go('sales/invoices');
  await page.click('button:has-text("Mới")'); await page.waitForTimeout(900);
  const head = page.locator('.voucher-head .form-grid input').first();
  await head.fill('KH001'); await page.keyboard.press('Enter'); await page.waitForTimeout(400);
  const itemCombo = page.locator('.lines-table tbody tr').first().locator('input').first();
  await itemCombo.fill('BAN01'); await page.keyboard.press('Enter'); await page.waitForTimeout(900);
  const qty = page.locator('.lines-table tbody tr').first().locator('td:nth-child(4) input');
  await qty.fill('12'); await qty.press('Tab'); await page.waitForTimeout(900);
  await shot('s03-hd-price-auto');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // 3. Hàng bán trả lại: lấy từ hoá đơn bán
  await go('sales/returns');
  await page.click('button:has-text("Mới")'); await page.waitForTimeout(900);
  await page.locator('.voucher-head .form-grid input').first().fill('KH001'); await page.keyboard.press('Enter'); await page.waitForTimeout(400);
  await page.click('button:has-text("Lấy từ")'); await page.waitForTimeout(1500);
  await shot('s04-source-picker');
  await page.locator('.picker-table tbody tr').first().click(); await page.waitForTimeout(200);
  await page.click('.dialog button:has-text("Lấy 1 dòng"), button:has-text("Lấy 1 dòng")'); await page.waitForTimeout(800);
  await shot('s05-tl-from-source');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // 4. Chi phí mua hàng
  await go('purchase/costs');
  await shot('s06-cp-list');
  await page.locator('.split-top tbody tr').first().click(); await page.waitForTimeout(300);
  await page.click('button:has-text("Sửa")'); await page.waitForTimeout(1300);
  await shot('s07-cp-edit');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // 5. Hoá đơn có mặt hàng đích danh: ô chọn lô
  await go('sales/invoices');
  await page.click('tr:has-text("' + process.argv[2] + '")'); await page.waitForTimeout(300);
  console.log('note: HD row selected');
  await page.click('button:has-text("Sửa")'); await page.waitForTimeout(1300);
  await shot('s08-hd-specific');
  await page.keyboard.press('Escape'); await page.waitForTimeout(400);

  // 6. Đơn đặt hàng USD
  await go('sales/orders');
  await shot('s09-orders');
  await page.click('tr:has-text("USD")'); await page.waitForTimeout(300);
  await page.click('button:has-text("Sửa")'); await page.waitForTimeout(1200);
  await shot('s10-order-usd');
  await page.keyboard.press('Escape');

  // 7. Danh mục mặt hàng (cột tính giá xuất)
  await go('sales/items');
  await shot('s11-items');
  console.log(errs.length ? errs.join('\n') : 'no errors');
  await browser.close();
})();
