// Ảnh tệp đính kèm đề nghị thu / chi + hạn mức dung lượng (080): danh sách đề nghị có cột Tệp, hộp tệp của đề nghị đã gửi duyệt (chỉ xem),
// form sửa đề nghị nháp có khung tệp, form đề nghị mới (tệp chờ), Tuỳ chọn đơn vị → Hạn mức dung lượng tệp, màn Dung lượng tệp có ô hạn mức; tối.
// Chạy t104.py run trước (đơn vị thử T104), đặt hạn mức 2 MB (psql), xong chạy t104.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'cash-request-files';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const go = async (key) => { await p.goto(E + '/#/'); await p.waitForTimeout(300); await p.goto(E + '/#/' + key); await p.waitForTimeout(1800); };
  const row = (text) => p.locator('.split-fill tbody tr', { hasText: text }).first();
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });

  // 1) Danh sách đề nghị: cột Tệp.
  await go('cash/requests');
  const head = await p.locator('.dg-head').first().innerText();
  console.log('file column:', head.includes('Tệp') ? 'OK' : 'BAD');
  await shot('1-list');

  // 2) Đề nghị đã gửi duyệt: hộp tệp chỉ xem, lý do khoá.
  await row('Chờ duyệt').locator('.att-count').click(); await p.waitForTimeout(1200);
  const hint = await p.locator('.dlg .att-hint').innerText();
  console.log('locked hint:', JSON.stringify(hint), hint.includes('gửi duyệt') ? 'OK' : 'BAD');
  console.log('no add button:', (await p.locator('.dlg .btn:has-text("Đính kèm tệp")').count()) === 0 ? 'OK' : 'BAD');
  await shot('2-locked');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 3) Đề nghị nháp: form sửa có khung tệp (thêm được).
  await row('Mua van phong pham').dblclick(); await p.waitForTimeout(1500);
  console.log('form panel files:', (await p.locator('.dlg .att-chip').count()) >= 2 ? 'OK' : 'BAD');
  console.log('form add button:', (await p.locator('.dlg .btn:has-text("Đính kèm tệp")').count()) === 1 ? 'OK' : 'BAD');
  await shot('3-draft-form');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 4) Đề nghị chi mới: khung tệp chờ (tải lên khi lưu).
  await p.click('.toolbar .btn-primary:has-text("Đề nghị chi")'); await p.waitForTimeout(1200);
  await p.locator('.dlg input[type=file]').setInputFiles({ name: 'hoa-don.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n%%EOF\n') });
  await p.waitForTimeout(500);
  console.log('pending chip:', (await p.locator('.dlg .att-chip.is-pending').count()) === 1 ? 'OK' : 'BAD');
  await shot('4-new-pending');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 5) Tuỳ chọn đơn vị: hạn mức dung lượng tệp.
  await go('sys/settings');
  const fld = p.locator('label.fld:has-text("Hạn mức dung lượng tệp")');
  await fld.scrollIntoViewIfNeeded();
  console.log('quota field value:', await fld.locator('input').inputValue());
  await shot('5-settings');

  // 6) Dung lượng tệp: ô hạn mức.
  await go('sys/attachments');
  const kpi = await p.locator('.kpi', { hasText: 'hạn mức của đơn vị' }).innerText().catch(() => '');
  console.log('quota kpi:', JSON.stringify(kpi), kpi.includes('/ 2,0 MB') && kpi.includes('đã dùng') ? 'OK' : 'BAD');
  await shot('6-usage');

  // 7) Giao diện tối: form đề nghị nháp.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await go('cash/requests');
  await row('Mua van phong pham').dblclick(); await p.waitForTimeout(1500);
  await shot('7-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
