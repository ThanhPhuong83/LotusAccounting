// Ảnh nhắc nợ ngoài TK 131 (ERP-GAPS A5): Tuổi nợ phải trả — chi tiết NCC1 có bảng khoản trả trước (hạn giao hàng / hoá đơn, Đặt hạn), thư nhắc
// nhà cung cấp giao hàng cho khoản trả trước; Tuổi nợ phải thu khác (TK 138) + thư nhắc nợ TK 138; Cấu hình thư (cờ tự nhắc mới);
// Thư nhắc nợ đã gửi lọc TK 331; giao diện tối.
// Chạy t094.py run trước (đơn vị thử T094, để nguyên dữ liệu), xong chạy t094.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'other-debt-reminders';
  const cid = Number(process.argv[3]);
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
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const go = async (key) => { await p.goto(E + '/#/'); await p.waitForTimeout(300); await p.goto(E + '/#/' + key); await p.waitForTimeout(1800); };
  const row = (code) => p.locator('.split-fill tbody tr', { hasText: code }).first();

  // 1) Tuổi nợ phải trả: chi tiết NCC1 — bảng khoản trả trước.
  await go('ap/aging');
  await row('NCC1').dblclick(); await p.waitForTimeout(1500);
  console.log('prepaid rows:', (await p.locator('.dlg .plain-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' ')).join(' || '));
  await p.screenshot({ path: `erp/${name}-1-prepaid.png` });
  await p.locator('.dlg .plain-table button', { hasText: 'Đặt hạn' }).first().click(); await p.waitForTimeout(500);
  await p.screenshot({ path: `erp/${name}-2-due.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 2) Thư nhắc nhà cung cấp giao hàng / hoá đơn.
  await row('NCC1').click({ button: 'right' }); await p.waitForTimeout(400);
  await p.click('text=Nhắc giao hàng / hoá đơn cho khoản trả trước'); await p.waitForTimeout(1800);
  console.log('prepay dialog:', (await p.locator('.dlg-foot, .dlg footer').first().innerText().catch(() => '')).replace(/\s+/g, ' '));
  await p.screenshot({ path: `erp/${name}-3-prepay-mail.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 3) Tuổi nợ phải thu khác (TK 138) + thư nhắc nợ.
  await go('ar/aging-other');
  await p.screenshot({ path: `erp/${name}-4-aging-other.png` });
  await row('DT01').click({ button: 'right' }); await p.waitForTimeout(400);
  await p.click('text=Gửi thư nhắc nợ'); await p.waitForTimeout(1800);
  await p.screenshot({ path: `erp/${name}-5-mail-138.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 4) Cấu hình thư, thư đã gửi (TK 331).
  await go('sys/mail');
  await p.screenshot({ path: `erp/${name}-6-mail-settings.png`, fullPage: true });
  await go('ar/reminders');
  await p.locator('.toolbar select').first().selectOption('331'); await p.waitForTimeout(1200);
  await p.screenshot({ path: `erp/${name}-7-log-331.png` });

  // 5) Giao diện tối: chi tiết NCC1.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await go('ap/aging');
  await row('NCC1').dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: `erp/${name}-8-dark.png` });
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
