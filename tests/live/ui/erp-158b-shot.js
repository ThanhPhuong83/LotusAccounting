// Kiểm tra nhắc hàng chưa có hoá đơn (sau `python tests/live/t158.py run`, trước clean): Việc cần làm ở Tổng quan, thư đề nghị gửi hoá đơn (xem trước),
// mẫu thư loại "Đề nghị gửi hoá đơn". Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-158b';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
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

  await p.goto(E + '/#/overview'); await p.waitForTimeout(2000);
  const todo = await p.locator('body').innerText();
  say(todo.includes('lần nhận hàng chưa có hoá đơn quá 30 ngày'), 'Tổng quan › Việc cần làm: hàng chưa có hoá đơn quá 30 ngày');
  await p.goto(E + '/#/purchase/invoice-receipts'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr').first().click();
  await p.locator('.toolbar button', { hasText: 'Gửi thư đề nghị hoá đơn' }).click(); await p.waitForTimeout(1500);
  const dlg = p.locator('.dlg');
  const html = await dlg.locator('iframe').getAttribute('srcdoc');
  say((html ?? '').includes('MH26030001') && (await dlg.innerText()).includes('đề nghị xuất hoá đơn'), 'hộp thư: xem trước có bảng hàng chờ, tiêu đề');
  await p.screenshot({ path: `erp/${name}-mail.png` });
  await dlg.locator('button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Mẫu thư' }).click(); await p.waitForTimeout(1500);
  const t = await p.locator('.dlg').innerText();
  say(t.includes('Đề nghị gửi hoá đơn') || t.includes('đề nghị gửi hoá đơn'), 'mẫu thư: loại Đề nghị gửi hoá đơn');
  await p.screenshot({ path: `erp/${name}-tpl.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
