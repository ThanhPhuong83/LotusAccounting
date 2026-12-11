// Kiểm tra lối tắt menu Mua hàng (sau `python tests/live/t155.py run`, trước clean): Giảm giá hàng mua chỉ liệt kê chứng từ giảm giá, lập mới đã tích sẵn;
// Hàng hoá, dịch vụ mở danh mục mặt hàng. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-160';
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

  await p.goto(E + '/#/purchase/allowances'); await p.waitForTimeout(1800);
  const grid = p.locator('.dg-table').first();
  const rows = await grid.locator('tbody tr').count();
  const t = await grid.locator('tbody').innerText();
  say(rows === 1 && t.includes('-220.000'), `Giảm giá hàng mua: chỉ chứng từ giảm giá (${rows}: ${t.replace(/\s+/g, ' ').slice(0, 120)})`);
  await p.getByRole('button', { name: /^Mới$/ }).first().click(); await p.waitForTimeout(1500);
  const box = p.locator('.dlg label:has-text("Giảm giá hàng mua") input[type=checkbox]');
  say(await box.isChecked(), 'Mới: đã tích sẵn Giảm giá hàng mua');
  await p.screenshot({ path: `erp/${name}-allowance.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/purchase/costs'); await p.waitForTimeout(1500);
  say((await p.locator('.dg-table').first().locator('tbody tr').count()) >= 1, 'Chi phí mua hàng vẫn liệt kê đủ');
  await p.goto(E + '/#/purchase/items'); await p.waitForTimeout(1500);
  say((await p.locator('.dg-table').first().locator('tbody').innerText()).includes('H155'), 'Mua hàng › Hàng hoá, dịch vụ: danh mục mặt hàng');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
