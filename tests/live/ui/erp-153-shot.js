// Ảnh + kiểm tra hàng gửi bán đại lý (sau `python tests/live/t153.py run`, trước clean): danh mục Kho có cột TK kho riêng 157 và đại lý; form Thêm kho có ô
// TK kho riêng; bảng tổng hợp theo TK (S11) tháng 02/2026 có TK 157 khớp sổ cái. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-153';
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

  await p.goto(E + '/#/inventory/warehouses'); await p.waitForTimeout(1500);
  const kdl = ((await p.locator('.dg-table tbody tr').allInnerTexts()).find((t) => t.includes('KDL')) ?? '').replace(/\s+/g, ' ');
  say(kdl.includes('157') && kdl.includes('Dai ly A'), `kho đại lý: ${kdl}`);
  await p.getByRole('button', { name: 'Thêm', exact: true }).click(); await p.waitForTimeout(800);
  const form = await p.locator('.dlg').innerText().catch(() => '');
  say(form.includes('TK kho riêng') && form.includes('Đại lý nhận bán'), 'form Thêm kho: ô TK kho riêng, Đại lý nhận bán');
  await p.screenshot({ path: `erp/${name}-warehouse.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/inventory/stock-by-account'); await p.waitForTimeout(1200);
  await p.fill('.report-params input:not(.date-native) >> nth=0', '01/02/2026'); await p.keyboard.press('Tab');
  await p.fill('.report-params input:not(.date-native) >> nth=1', '28/02/2026'); await p.keyboard.press('Tab');
  await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1500);
  const body = (await p.locator('.split-fill').first().innerText()).replace(/\s+/g, ' ');
  say(body.includes('157') && body.includes('Hàng gửi đi bán') && body.includes('500.000'), 'S11: có TK 157 hàng gửi đi bán 500.000');
  await p.screenshot({ path: `erp/${name}-s11.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
