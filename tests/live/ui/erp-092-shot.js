// Ảnh tệp đính kèm chứng từ (ERP-ATTACH): cột "Tệp" ở danh sách phiếu chi, hộp thoại tệp (tải PDF + ảnh + XML), trình xem PDF / ảnh / XML,
// khung tệp trong form sửa, tệp chờ lưu ở form thêm mới. Tệp mẫu ở C:/temp/uicheck/files. Kịch bản xoá tệp đã tải ở cuối (đơn vị 1 giữ nguyên).
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'attach';
  const F = 'C:/temp/uicheck/files/';
  // Trình đọc PDF chỉ có ở Chrome / Edge thật (Chromium headless để trống khung PDF): CHANNEL=msedge.
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.goto(E + '/#/cash/payments'); await p.waitForTimeout(1500);
  const cell = p.locator('.att-count').first();
  await cell.click();
  await p.waitForSelector('.att-panel');
  await p.locator('.att-panel input[type=file]').setInputFiles([F + 'Hoá đơn C26TAA-88.pdf', F + 'anh-bien-nhan.png', F + 'hd-88.xml']);
  await p.waitForFunction(() => document.querySelectorAll('.att-chip:not(.is-pending)').length === 3, null, { timeout: 15000 });
  await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-1-dialog.png` });
  // Tải lại cùng tệp → báo trùng.
  await p.locator('.att-panel input[type=file]').setInputFiles([F + 'anh-bien-nhan.png']);
  await p.waitForSelector('.toast-error', { timeout: 8000 });
  console.log('duplicate toast:', (await p.locator('.toast-error').first().innerText()).slice(0, 90));
  await p.locator('.att-name').first().click();
  await p.waitForSelector('.att-pdf, .att-noview', { timeout: 10000 }); await p.waitForTimeout(1500);
  await p.screenshot({ path: `erp/${name}-2-pdf.png` });
  await p.keyboard.press('ArrowRight'); await p.waitForSelector('.att-img'); await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-3-image.png` });
  await p.keyboard.press('ArrowRight'); await p.waitForSelector('.att-text'); await p.waitForTimeout(200);
  await p.screenshot({ path: `erp/${name}-4-xml.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(200);
  await p.keyboard.press('Escape'); await p.waitForTimeout(800);
  console.log('list count cell:', await p.locator('.att-count').first().innerText());
  // Form sửa chứng từ: khung tệp ở cuối.
  await p.locator('.att-count').first().locator('xpath=ancestor::tr').dblclick();
  await p.waitForSelector('.dlg .att-chip'); await p.waitForTimeout(500);
  await p.screenshot({ path: `erp/${name}-5-editor.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  // Form thêm mới: tệp chờ lưu.
  await p.locator('.toolbar button', { hasText: 'Mới' }).first().click(); await p.waitForSelector('.dlg .att-panel');
  await p.locator('.dlg .att-panel input[type=file]').setInputFiles([F + 'anh-bien-nhan.png']);
  await p.waitForSelector('.att-chip.is-pending'); await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-6-new-pending.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  // Giao diện tối: hộp thoại tệp.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1500);
  await p.locator('.att-count:not(.is-empty)').first().click(); await p.waitForSelector('.att-chip');
  await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-7-dark.png` });
  // Dọn: xoá các tệp vừa tải qua giao diện.
  for (let i = 0; i < 3; i++) {
    await p.locator('.att-chip button[title="Xoá tệp"]').first().click();
    await p.locator('.dlg-foot button', { hasText: 'Xoá tệp' }).click();
    await p.waitForTimeout(600);
  }
  console.log('chips left:', await p.locator('.att-chip').count());
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
