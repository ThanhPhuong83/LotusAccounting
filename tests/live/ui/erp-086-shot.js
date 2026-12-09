// Ảnh giao diện ERP-T009 (màn chọn dòng gốc của phiếu trả lại hàng mua: số còn trả được theo nhập trước xuất trước, dòng đã xuất hết bị khoá)
// — chạy sau `python tests/live/t009.py run` (đơn vị 1); mở phiếu TM ngày 22/04/2026 rồi "Lấy từ hoá đơn mua".
const { chromium } = require('playwright');
(async () => {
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
  await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
  await p.goto(E + '/#/purchase/returns'); await p.reload(); await p.waitForTimeout(2000);
  const fi = p.locator('.tb-field input').first();
  await fi.fill('01/04/2026'); await fi.press('Tab'); await p.waitForTimeout(1500);
  await p.locator('table tbody tr').filter({ hasText: '22/04/2026' }).first().dblclick(); await p.waitForTimeout(1800);
  await p.locator('button:has-text("Lấy từ")').click(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w86-tm-picker.png' });
  const rows = await p.locator('.dlg tbody tr').evaluateAll((trs) => trs.map((tr) => [tr.className, tr.title, tr.innerText.replace(/\s+/g, ' ')]));
  console.log(JSON.stringify(rows, null, 1));
  // Dòng đã xuất hết: bấm không chọn được.
  await p.locator('.dlg tbody tr.muted').first().click(); await p.waitForTimeout(300);
  console.log('picked after click on blocked row:', await p.locator('.dlg tbody tr.row-picked').count());
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
