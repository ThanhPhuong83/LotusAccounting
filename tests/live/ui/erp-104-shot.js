// Ảnh mẫu thư riêng theo loại thư nhắc (079): Thư nhắc nợ đã gửi → Mẫu thư nhắc (chọn TK 138 → loại "Phải thu nội bộ / khác"), đổi sang loại trả trước 331;
// Tuổi nợ phải thu khác → thư nhắc DT01 (mẫu phải thu khác) → Sửa mẫu thư (loại cố định) → Xem thử; Giấy báo nợ mới Nợ 331 → ô "Hạn giao hàng / hoá đơn"; tối.
// Chạy t102.py run trước (đơn vị thử T102), xong chạy t102.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'other-debt-reminders';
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
  const row = (code) => p.locator('.split-fill tbody tr', { hasText: code }).first();
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });

  // 1) Mẫu thư nhắc từ màn thư đã gửi: TK 138 → loại phải thu khác chọn sẵn.
  await go('ar/reminders');
  await p.locator('.toolbar select').first().selectOption('138'); await p.waitForTimeout(800);
  await p.click('.toolbar .btn:has-text("Mẫu thư nhắc")'); await p.waitForTimeout(1200);
  const on = await p.locator('.dlg .seg button.on').first().innerText();
  console.log('kind preselected:', on, on.includes('Phải thu nội bộ') ? 'OK' : 'BAD');
  const body = await p.locator('.dlg textarea').inputValue();
  console.log('other default body:', body.includes('{{bang_khoan}}') ? 'OK' : 'BAD');
  await shot('1-other-kind');
  await p.click('.dlg .seg button:has-text("Trả trước nhà cung cấp")'); await p.waitForTimeout(1000);
  const body2 = await p.locator('.dlg textarea').inputValue();
  console.log('prepay default body:', body2.includes('{{bang_tra_truoc}}') ? 'OK' : 'BAD');
  await shot('2-prepay-kind');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 2) Thư nhắc DT01 (TK 138) → Sửa mẫu thư → Xem thử.
  await go('ar/aging-other');
  await row('DT01').click({ button: 'right' }); await p.waitForTimeout(400);
  await p.click('text=Gửi thư nhắc nợ'); await p.waitForTimeout(1800);
  await shot('3-mail-138');
  await p.click('.dlg .link-btn:has-text("mẫu thư")'); await p.waitForTimeout(1200);
  const title = await p.locator('.dlg').last().locator('.dlg-title, h3, header').first().innerText().catch(() => '');
  console.log('fixed kind title:', JSON.stringify(title), title.includes('phải thu nội bộ / phải thu khác') ? 'OK' : 'BAD');
  console.log('no kind seg:', (await p.locator('.dlg').last().locator('.seg button:has-text("Trả trước")').count()) === 0 ? 'OK' : 'BAD');
  await p.locator('.dlg').last().locator('.btn:has-text("Xem thử")').click(); await p.waitForTimeout(1200);
  await shot('4-template-preview');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 3) Giấy báo nợ mới: Nợ 331 → ô hạn giao hàng / hoá đơn.
  await go('cash/bank-debit');
  await p.click('.toolbar .btn-primary'); await p.waitForTimeout(1500);
  const acc = p.locator('.dlg table input').first();
  await acc.click(); await acc.fill('331'); await p.keyboard.press('Enter'); await p.waitForTimeout(600);
  const label = await p.locator('.dlg label.fld:has-text("Hạn giao hàng / hoá đơn")').count();
  console.log('prepay due field:', label === 1 ? 'OK' : 'BAD');
  await shot('5-bn-due');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 4) Giao diện tối: mẫu thư.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await go('ar/reminders');
  await p.click('.toolbar .btn:has-text("Mẫu thư nhắc")'); await p.waitForTimeout(1200);
  await shot('6-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
