// Ảnh + kiểm tra Bảng kê số dư tiền theo ngày và Tính tỷ giá xuất quỹ (sau `python tests/live/t166.py run`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-166';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/cash/daily-balances'); await p.waitForTimeout(1500);
  const di = p.locator('.toolbar input:not(.date-native):not([type=checkbox])');
  await di.nth(0).fill('05/03/2026'); await di.nth(0).press('Tab');
  await di.nth(1).fill('15/03/2026'); await di.nth(1).press('Tab');
  await p.getByRole('button', { name: /^Xem$/ }).first().click(); await p.waitForTimeout(1800);
  const t = await p.locator('.dg-table').first().innerText();
  say(t.includes('Đầu kỳ') && t.includes('Ngan hang A') && t.includes('16.000.000') && t.includes('17.000.000'), 'bảng kê số dư theo ngày: đầu kỳ, cột ngân hàng, tổng 16tr / 17tr');
  await p.screenshot({ path: `erp/${name}-daily.png` });
  await p.goto(E + '/#/cash/fx-out-rate'); await p.waitForTimeout(1500);
  say((await p.locator('.page-pad').innerText()).includes('tỷ giá giao dịch'), 'tính tỷ giá xuất quỹ: báo đơn vị đang ghi theo tỷ giá giao dịch');
  await p.screenshot({ path: `erp/${name}-fx.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
