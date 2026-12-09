// Ảnh giao diện ERP-ADVANCE-NEXT (a): hoá đơn riêng của dòng thuế GTGT — chạy sau `python tests/live/t085.py run`, tham số: id đơn vị T085.
// Phiếu kế toán của giấy thanh toán tạm ứng (dòng thuế mang hoá đơn + người bán), hộp giấy thanh toán (nhập hoá đơn khi có thuế), bảng kê mua vào.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/gl/journal-vouchers'); await p.reload(); await p.waitForTimeout(2000);
  const fi = p.locator('.tb-field input').first();
  await fi.fill('01/03/2026'); await fi.press('Tab'); await p.waitForTimeout(1500);
  await p.locator('table tbody tr').filter({ hasText: 'PK26030001' }).first().dblclick(); await p.waitForTimeout(1800);
  await p.screenshot({ path: 'erp/w87-pk-invoice.png' });
  const vals = await p.locator('.line-invoice').evaluateAll((els) => els.map((e) => [...e.querySelectorAll('input')].map((i) => i.value).join(' | ')));
  console.log('line invoices in editor:', JSON.stringify(vals));
  await p.keyboard.press('Escape'); await p.waitForTimeout(600);

  await p.goto(E + '/#/cash/advances'); await p.waitForTimeout(2200);
  await p.locator('table tbody tr').filter({ hasText: 'NV01' }).first().click(); await p.waitForTimeout(800);
  await p.locator('button:has-text("Thanh toán tạm ứng")').first().click(); await p.waitForTimeout(1500);
  const dlg = p.locator('.dlg').last();
  const row = dlg.locator('.lines-table tbody tr').first();
  await row.locator('input').first().fill('6427'); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await row.locator('td').nth(2).locator('input').fill('Ve may bay HAN-SGN');
  await row.locator('td').nth(3).locator('input').fill('3000000'); await row.locator('td').nth(3).locator('input').press('Tab');
  await row.locator('select').selectOption('10'); await p.waitForTimeout(400);
  const inv = dlg.locator('.line-invoice').first();
  await inv.locator('input').nth(0).fill('1C26TVN');
  await inv.locator('input').nth(1).fill('0012345');
  await inv.locator('input[aria-label^="Tên"]').fill('Khach san Bien Xanh'); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/w87-settle-invoice.png' });
  console.log('tax code autofilled from catalog:', await inv.locator('input[aria-label="Mã số thuế"]').inputValue());
  await p.keyboard.press('Escape'); await p.waitForTimeout(600);

  await p.goto(E + '/#/tax/vat-in'); await p.waitForTimeout(1500);
  // Hai ô ngày của thanh kỳ báo cáo (ô đang hiện dd/mm/yyyy).
  const all = p.locator('input');
  const dateIdx = [];
  for (let k = 0; k < await all.count() && dateIdx.length < 2; k++) {
    if (/^\d\d\/\d\d\/\d{4}$/.test(await all.nth(k).inputValue().catch(() => ''))) dateIdx.push(k);
  }
  for (const [k, v] of [[dateIdx[0], '01/03/2026'], [dateIdx[1], '31/03/2026']]) {
    await all.nth(k).fill(v); await all.nth(k).press('Tab'); await p.waitForTimeout(200);
  }
  await p.locator('button:has-text("Xem")').click(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w87-vat-in.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
