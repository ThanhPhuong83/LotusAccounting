const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/gl/recurring-vouchers'); await p.reload(); await p.waitForTimeout(2000);
  await p.locator('table tbody tr').filter({ hasText: 'Cho thue van phong KH01' }).last().click(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w70-recurring-inv-list.png' });
  await p.click('button:has-text("Sửa")'); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w70-recurring-inv-edit.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
