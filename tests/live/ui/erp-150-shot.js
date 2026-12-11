// Ảnh + kiểm tra màn lệnh sản xuất (sau `python tests/live/t150.py run`, trước clean): lệnh LSX2603-001 100%; tab Nguyên vật liệu (NVL1 định mức 302,
// đã xuất 190, còn 112); Thêm lệnh TP2 × 10, báo hoàn thành 5 → 50%; Xuất NVL lệnh đầu → phiếu xuất kho điền sẵn lệnh, Nợ 621, 112; màn Tính giá thành có nút
// lấy SL từ lệnh. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-150';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  // Xem trước giá thành tháng chưa nhập sản phẩm trả 400 có chủ đích (thông báo trên màn) — không tính là lỗi.
  p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/costing/preview')) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const top = p.locator('.split-top .dg-table tbody tr');
  const bottom = p.locator('.split-bottom .dg-table tbody tr');

  await p.goto(E + '/#/costing/production-orders'); await p.waitForTimeout(1500);
  const r0 = (await top.first().innerText()).replace(/\s+/g, ' ');
  say((await top.count()) === 1 && r0.includes('LSX2603-001') && r0.includes('100%'), `lệnh: ${r0.slice(0, 120)}`);
  await top.first().click(); await p.waitForTimeout(1200);
  await p.locator('.panel-tabs button', { hasText: 'Nguyên vật liệu' }).click(); await p.waitForTimeout(400);
  const mats = (await bottom.allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  const n1 = mats.find((t) => t.includes('NVL1')) ?? '';
  say(mats.length === 2 && n1.includes('302') && n1.includes('190') && n1.includes('112'), `NVL1: ${n1}`);
  await p.screenshot({ path: `erp/${name}-materials.png` });

  // Thêm lệnh mới TP2 × 10, báo hoàn thành 5.
  await p.getByRole('button', { name: 'Thêm lệnh', exact: true }).click(); await p.waitForTimeout(800);
  const item = p.locator('.dlg .mini-table tbody tr').first().locator('.combo input, [role=combobox]').first();
  await item.click(); await item.fill('TP2'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  const qty = p.locator('.dlg .mini-table tbody tr').first().locator('td').nth(2).locator('input');
  await qty.fill('10'); await qty.press('Tab');
  await p.screenshot({ path: `erp/${name}-dialog.png` });
  await p.locator('.dlg').getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1500);
  if (await p.locator('.dlg').count()) { say(false, 'hộp thoại lệnh chưa đóng: ' + (await p.locator('.dlg .form-error').innerText().catch(() => '?'))); await p.keyboard.press('Escape'); }
  say((await top.count()) === 2 && (await top.allInnerTexts()).some((t) => t.includes('TP2 × 10')), 'thêm lệnh TP2 × 10');
  await top.filter({ hasText: 'TP2 × 10' }).first().click(); await p.waitForTimeout(1000);
  await p.getByRole('button', { name: 'Báo hoàn thành', exact: true }).click(); await p.waitForTimeout(600);
  const q = p.locator('.dlg .mini-table tbody tr').filter({ hasText: 'TP2' }).locator('input');
  await q.fill('5'); await q.press('Tab');
  await p.locator('.dlg').getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1500);
  if (await p.locator('.dlg').count()) { say(false, 'hộp thoại báo hoàn thành chưa đóng: ' + (await p.locator('.dlg .form-error').innerText().catch(() => '?'))); await p.keyboard.press('Escape'); }
  const tabText = (await p.locator('.panel-tabs').innerText()).replace(/\s+/g, ' ');
  say(tabText.includes('(50%)') && tabText.includes('Báo hoàn thành (1)'), `lệnh mới: ${tabText}`);

  // Xuất NVL theo lệnh đầu.
  await top.filter({ hasText: 'LSX2603-001' }).first().click(); await p.waitForTimeout(1000);
  await p.getByRole('button', { name: 'Xuất NVL', exact: true }).click(); await p.waitForTimeout(2500);
  let lsx = '';
  for (let i = 0; i < 20 && !lsx.includes('LSX2603-001'); i++) {
    await p.waitForTimeout(250);
    lsx = (await p.locator('.dlg label:has-text("Lệnh sản xuất")').first().innerText().catch(() => '')) +
      (await p.locator('.dlg label:has-text("Lệnh sản xuất") input').first().inputValue().catch(() => ''));
  }
  const vals = await p.locator('.dlg input').evaluateAll((els) => els.map((e) => e.value).join(' | ')).catch(() => '');
  say(lsx.includes('LSX2603-001'), `phiếu xuất gắn lệnh: ${lsx.replace(/\s+/g, ' ')}`);
  say(vals.includes('621') && vals.includes('112'), 'phiếu xuất: Nợ 621, NVL1 còn phải xuất 112');
  await p.screenshot({ path: `erp/${name}-issue.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(600);

  await p.goto(E + '/#/costing/run'); await p.waitForTimeout(1500);
  say((await p.getByRole('button', { name: /Lấy SL hoàn thành từ lệnh sản xuất/ }).count()) === 1, 'màn tính giá thành có nút lấy SL từ lệnh');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
