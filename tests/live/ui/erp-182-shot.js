// Kiểm tra đơn vị tính quy đổi trên web (sau `python tests/live/t182.py ui`, trước clean): hộp Đơn vị quy đổi ở danh mục mặt hàng, ô chọn đơn vị trên
// hoá đơn bán (mặc định đơn vị bán, đổi đơn vị quy lại đơn giá, thành tiền theo đơn vị đã nhập), mở lại hoá đơn mua lập theo thùng.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-182';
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

  // 1) Danh mục mặt hàng › Đơn vị quy đổi.
  await p.goto(E + '/#/inventory/items'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'NUOC' }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Đơn vị quy đổi' }).click(); await p.waitForTimeout(800);
  const vals = await p.locator('[data-testid=item-units] input').evaluateAll((xs) => xs.map((x) => x.type === 'checkbox' ? (x.checked ? '✓' : '·') : x.value).join(' '));
  say(vals.includes('Thùng') && vals.includes('Lốc') && vals.includes('24') && (await p.locator('.dlg').innerText()).includes('Đơn vị cơ bản Chai'), `hộp đơn vị quy đổi (${vals})`);
  await p.screenshot({ path: `erp/${name}-units.png` });
  await p.locator('.dlg button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  // 2) Hoá đơn bán: chọn mặt hàng → đơn vị bán mặc định Lốc; đổi Thùng; thành tiền 3 × 150.000.
  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Thêm$|^Mới$/ }).first().click(); await p.waitForTimeout(1200);
  const row = p.locator('.dlg .trade-lines tbody tr').first();
  await row.locator('input').first().click(); await p.keyboard.type('NUOC'); await p.waitForTimeout(500);
  await p.locator('.combo-opt', { hasText: 'NUOC' }).first().click(); await p.waitForTimeout(600);
  const uom = row.locator('select.inp-uom');
  say((await uom.count()) === 1 && (await uom.inputValue()) === 'Lốc', `mặc định đơn vị bán Lốc (${await uom.inputValue().catch(() => '-')})`);
  await uom.selectOption('Thùng'); await p.waitForTimeout(300);
  const nums = row.locator('td input.inp.num, td input[inputmode=decimal]');
  const q = row.locator('td').nth(3).locator('input').first();
  await q.click(); await q.fill('3'); await q.press('Tab');
  const price = row.locator('td').nth(4).locator('input').first();
  await price.click(); await price.fill('150000'); await price.press('Tab'); await p.waitForTimeout(400);
  const rt = await row.innerText();
  say(rt.includes('450.000'), `thành tiền 3 thùng × 150.000 = 450.000 (${rt.replace(/\s+/g, ' ').slice(0, 160)})`);
  say((await uom.getAttribute('title') || '').includes('kho ghi 72'), 'chú thích: kho ghi 72 chai');
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  if (await p.locator('.dlg').count()) { const b = p.locator('.dlg button', { hasText: /Bỏ|Đóng|Không lưu/ }).first(); if (await b.count()) await b.click(); }

  // 3) Mở lại hoá đơn mua lập theo thùng.
  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr').first().dblclick(); await p.waitForTimeout(1500);
  const r2 = p.locator('.dlg .trade-lines tbody tr').first();
  const u2 = await r2.locator('select.inp-uom').inputValue().catch(() => '-');
  const q2 = await r2.locator('td').nth(3).locator('input').first().inputValue();
  say(u2 === 'Thùng' && q2.replace(/\D/g, '') === '10', `mở lại hoá đơn mua: 10 Thùng (${q2} ${u2})`);
  await p.screenshot({ path: `erp/${name}-purchase.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
