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
  await p.goto(E + '/#/tax/resource'); await p.reload(); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w78-resource-list.png' });
  await p.locator('tr:has-text("03/2026")').first().dblclick({ timeout: 8000 }); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w78-resource-edit.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/tax/calendar'); await p.waitForTimeout(1800);
  await p.screenshot({ path: 'erp/w78-calendar.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
