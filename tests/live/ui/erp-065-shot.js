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
  await p.goto(E + '/#/cash/cash-count'); await p.reload(); await p.waitForTimeout(2000);
  await p.locator('table tbody tr').filter({ hasText: 'KKQ2612001' }).first().click(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w65-cashcount-usd-settled.png' });
  await p.click('button:has-text("Bảng kiểm kê mới")'); await p.waitForTimeout(500);
  await p.locator('.card select').first().selectOption('1112'); await p.waitForTimeout(1500);
  const counts = p.locator('table.plain-table').first().locator('tbody tr');
  await counts.nth(0).locator('input').fill('10'); await counts.nth(1).locator('input').fill('3'); await counts.nth(6).locator('input').fill('4');
  await p.locator('h1, .card-title').first().click(); await p.waitForTimeout(600);
  await p.screenshot({ path: 'erp/w65-cashcount-usd-new.png' });
  await p.locator('.card select').nth(1).selectOption('EUR'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w65-cashcount-eur-new.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
