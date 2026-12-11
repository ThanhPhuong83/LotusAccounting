// Ảnh + kiểm tra mã thống kê trên đơn đặt hàng (sau `python tests/live/t140.py run`, trước clean): form đơn có cột Mã thống kê (đúng mã),
// Lập hoá đơn từ đơn mở → form hoá đơn bán điền sẵn mã của dòng đơn. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-140';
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

  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(2000);
  const row = p.locator('.dg-table tbody tr', { hasText: 'Don cho UI 140' }).first();
  await row.dblclick(); await p.waitForTimeout(1800);
  const head = (await p.locator('.dlg thead th').allInnerTexts()).join('|');
  say(head.includes('Mã thống kê'), 'form đơn đặt hàng có cột Mã thống kê');
  const vals = (await p.locator('.dlg tbody input').evaluateAll((xs) => xs.map((x) => x.value))).join('|');
  say(vals.includes('CH'), `dòng đơn hiện mã CH (${vals.slice(0, 120)})`);
  await p.screenshot({ path: `erp/${name}-order.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);

  await row.click(); await p.waitForTimeout(300);
  await p.getByRole('button', { name: /Lập hoá đơn/ }).click(); await p.waitForTimeout(2500);
  const head2 = (await p.locator('.dlg thead th').allInnerTexts()).join('|');
  const vals2 = (await p.locator('.dlg tbody input').evaluateAll((xs) => xs.map((x) => x.value))).join('|');
  say(head2.includes('Mã thống kê') && vals2.includes('CH'), `hoá đơn lập từ đơn: dòng mang mã CH (${vals2.slice(0, 120)})`);
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
