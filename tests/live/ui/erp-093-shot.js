// Ảnh nhập gói hoá đơn mua (ERP-PINV-ZIP): chọn ZIP (thư mục + ZIP lồng) → các thẻ hoá đơn kèm tệp XML / PDF đã ghép, PDF chưa gắn, tệp bỏ qua;
// xem PDF giữ tạm, gắn PDF chưa ghép vào hoá đơn, lập hoá đơn mua → chứng từ có tệp đính kèm. Chạy erp-093-setup.py setup trước (đơn vị thử T093),
// xong chạy erp-093-setup.py clean. Trình đọc PDF: CHANNEL=msedge.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'pinv-zip';
  const cid = Number(process.argv[3]);
  const F = 'C:/temp/uicheck/files/';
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
  // Chuyển sang đơn vị thử.
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/purchase/xml-import'); await p.reload(); await p.waitForTimeout(1500);
  await p.screenshot({ path: `erp/${name}-0-empty.png` });
  await p.locator('input[type=file][accept*=zip]').setInputFiles([F + 'Hoa don mua thang 12.zip']);
  await p.waitForSelector('.from-inv-wrap', { timeout: 20000 }); await p.waitForTimeout(800);
  console.log('cards:', await p.locator('.from-inv-wrap').count(), '| loose:', await p.locator('.pinv-loose .att-chip').count(),
    '| toast:', (await p.locator('.toast').first().innerText()).slice(0, 120));
  await p.locator('.pinv-problems summary').click(); await p.waitForTimeout(200);
  await p.screenshot({ path: `erp/${name}-1-parsed.png` });
  // Xem PDF chưa gắn.
  await p.locator('.pinv-loose .att-name').first().click();
  await p.waitForSelector('.att-pdf, .att-noview', { timeout: 10000 }); await p.waitForTimeout(1500);
  await p.screenshot({ path: `erp/${name}-2-preview.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  // Gắn PDF chưa ghép vào hoá đơn C26TCC-77.
  const sel = p.locator('.pinv-loose select').first();
  const opt = await sel.locator('option', { hasText: 'C26TCC-77' }).getAttribute('value');
  await sel.selectOption(opt); await p.waitForTimeout(300);
  console.log('loose after assign:', await p.locator('.pinv-loose').count());
  // Lập hoá đơn C26TCC-77.
  const card = p.locator('.from-inv-wrap', { hasText: 'C26TCC-77' });
  if (await card.getByText('Tạo mới tất cả theo hoá đơn').count()) await card.getByText('Tạo mới tất cả theo hoá đơn').click();   // 246: mã chưa có không tự tạo
  await card.locator('button', { hasText: 'Lập hoá đơn mua' }).click();
  await card.locator('.att-chip.is-done').first().waitFor({ timeout: 15000 }); await p.waitForTimeout(500);
  await card.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-3-created.png` });
  console.log('created card:', (await card.locator('.pinv-files').innerText()).replace(/\s+/g, ' ').slice(0, 160));
  // Sang danh sách hoá đơn mua (chọn sẵn chứng từ vừa lập) → cột Tệp → hộp thoại tệp đính kèm.
  await card.locator('.link-btn', { hasText: 'Đã lập' }).click();
  await p.waitForSelector('.att-count:not(.is-empty)', { timeout: 15000 }); await p.waitForTimeout(500);
  console.log('list file cell:', await p.locator('.att-count:not(.is-empty)').first().innerText());
  await p.locator('.att-count:not(.is-empty)').first().click();
  await p.waitForSelector('.dlg .att-chip', { timeout: 15000 }); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-4-voucher.png` });
  console.log('voucher chips:', await p.locator('.dlg .att-chip').count());
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  // Giao diện tối.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.goto(E + '/#/purchase/xml-import'); await p.reload(); await p.waitForTimeout(1500);
  await p.locator('input[type=file][accept*=zip]').setInputFiles([F + 'Hoa don mua thang 12.zip']);
  await p.waitForSelector('.from-inv-wrap', { timeout: 20000 }); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-5-dark.png` });
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
