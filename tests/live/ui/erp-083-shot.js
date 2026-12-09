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
  await p.screenshot({ path: 'erp/w83-settings.png' });
  await p.goto(E + '/#/cash/bank-debit'); await p.waitForTimeout(2000);
  const di = p.locator('.tb-field input').first();
  await di.fill('01/03/2026'); await di.press('Tab'); await p.waitForTimeout(1500);
  await p.locator('table tbody tr').filter({ hasText: '10/03/2026' }).first().click(); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w83-bn-ncc.png' });
  await p.locator('table tbody tr').filter({ hasText: '15/03/2026' }).first().click(); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w83-bn-expense.png' });
  await p.locator('table tbody tr').filter({ hasText: '10/03/2026' }).first().dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w83-bn-edit.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
