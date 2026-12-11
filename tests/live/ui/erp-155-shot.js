// Ảnh + kiểm tra form chi phí mua hàng có ô "Giảm giá hàng mua" (đơn vị bất kỳ): tích → khối chi phí đổi tên "Số tiền giảm giá trên hoá đơn điều chỉnh".
// Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-155';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const p = await ctx.newPage();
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
  await p.goto(E + '/#/purchase/costs'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Thêm$|^Mới$/ }).first().click(); await p.waitForTimeout(1200);
  const box = p.locator('.dlg label:has-text("Giảm giá hàng mua") input[type=checkbox]');
  say((await box.count()) === 1, 'form chi phí mua có ô Giảm giá hàng mua');
  await box.check(); await p.waitForTimeout(400);
  say((await p.locator('.dlg').innerText()).includes('Số tiền giảm giá trên hoá đơn điều chỉnh'), 'khối chi phí đổi thành số tiền giảm giá');
  await p.screenshot({ path: `erp/${name}.png` });
  await p.keyboard.press('Escape');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
