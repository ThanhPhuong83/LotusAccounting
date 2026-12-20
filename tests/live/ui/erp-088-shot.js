// Ảnh giao diện ERP-ADVANCE-NEXT (b): trừ lương hoàn ứng → HRM — chạy sau `python tests/live/t086.py run`, tham số: id đơn vị T086.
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
  await p.goto(E + '/#/cash/advances'); await p.reload(); await p.waitForTimeout(2200);
  await p.locator('button:has-text("Trừ lương → HRM")').click(); await p.waitForTimeout(800);
  const pickMonth = async (loc, v) => { const [y, m] = v.split('-'); await loc.locator('select').nth(1).selectOption(String(+y)); await loc.locator('select').nth(0).selectOption(String(+m)); };
  await pickMonth(p.locator('.dlg .month-input'), '2026-03'); await p.waitForTimeout(1200);
  await p.locator('.dlg input[placeholder="VD: HOANUNG"]').fill('HOANUNG');
  await p.screenshot({ path: 'erp/w88-hrm.png' });
  const dl = p.waitForEvent('download');
  await p.locator('.dlg button:has-text("Tải tệp gán khấu trừ")').click();
  const f = await dl;
  console.log('downloaded:', f.suggestedFilename());
  console.log('rows:', JSON.stringify(await p.locator('.dlg tbody tr').allInnerTexts()));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
