// Ảnh giao diện ERP-FX-BOOK-NEXT (tính lại tỷ giá ghi sổ, nhắc trên hoá đơn mua ngoại tệ) — chạy sau `python tests/live/t084.py run`
// và sửa tỷ giá phiếu báo có ngày 04/03 (để có chứng từ cần tính lại); tham số: id đơn vị T084.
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
  await p.goto(E + '/#/sys/settings'); await p.reload(); await p.waitForTimeout(2000);
  await p.locator('.panel-title:has-text("Ngoại tệ")').scrollIntoViewIfNeeded(); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/w85-settings.png' });
  await p.locator('button:has-text("Tính lại tỷ giá ghi sổ")').click(); await p.waitForTimeout(600);
  const di = p.locator('.dlg input').first();
  await di.fill('01/03/2026'); await di.press('Tab'); await p.waitForTimeout(300);
  await p.locator('button:has-text("Xem trước")').click(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w85-recalc-preview.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(1800);
  const fi = p.locator('.tb-field input').first();
  await fi.fill('01/03/2026'); await fi.press('Tab'); await p.waitForTimeout(1500);
  await p.locator('table tbody tr').filter({ hasText: '05/03/2026' }).first().click(); await p.waitForTimeout(1000);
  await p.locator('.tab:has-text("Bút toán")').click(); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w85-mh-postings.png' });
  await p.locator('table tbody tr').filter({ hasText: '05/03/2026' }).first().dblclick(); await p.waitForTimeout(1800);
  await p.screenshot({ path: 'erp/w85-mh-edit.png', fullPage: true });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
