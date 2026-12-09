// Ảnh kiểm tra trước khi khoá sổ (ERP-CLOSE-CHECK): bấm "Khoá sổ" tháng 2 (dữ liệu dev có chứng từ nháp) → danh sách kiểm tra,
// phải tích xác nhận mới "Vẫn khoá sổ"; xem mục đạt; giao diện tối. Không khoá thật. Chạy khi web 5180 + API 5190 đang chạy.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'close-check';
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.goto(E + '/#/gl/periods'); await p.waitForTimeout(1200);
  await p.selectOption('.toolbar select', '2026'); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-1-periods.png` });
  await p.locator('.period').nth(1).locator('button', { hasText: 'Khoá sổ' }).click();
  await p.waitForSelector('.cc-summary', { timeout: 15000 });
  await p.screenshot({ path: `erp/${name}-2-dialog.png` });
  const lockBtn = p.locator('.dlg-foot button', { hasText: 'khoá sổ' });
  console.log('lock disabled before ack:', await lockBtn.isDisabled());
  await p.locator('.cc-ack input').check();
  console.log('lock disabled after ack:', await lockBtn.isDisabled());
  await p.locator('.cc-passed .link-btn').click(); await p.waitForTimeout(200);
  await p.screenshot({ path: `erp/${name}-3-ack-passed.png` });
  await p.locator('.dlg-foot button', { hasText: 'Đóng' }).click();
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await p.selectOption('.toolbar select', '2026'); await p.waitForTimeout(800);
  await p.locator('.period').nth(0).locator('button', { hasText: 'Kiểm tra' }).click();
  await p.waitForSelector('.cc-summary', { timeout: 15000 });
  await p.screenshot({ path: `erp/${name}-4-dark-jan.png` });
  // Bấm một mục → mở màn xử lý, hộp thoại đóng.
  await p.locator('.cc-list li a[href]').first().click(); await p.waitForTimeout(800);
  console.log('after click hash:', await p.evaluate(() => location.hash), 'dialogs:', await p.locator('.dlg').count());
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
