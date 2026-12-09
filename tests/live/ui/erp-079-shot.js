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
  await p.goto(E + '/#/tax/cit-annual'); await p.reload(); await p.waitForTimeout(1500);
  await p.selectOption('.toolbar select', '2025'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w79-cit-settlement.png' });
  await p.goto(E + '/#/tax/payments'); await p.waitForTimeout(800);
  await p.locator('.toolbar input').first().fill('15/03/2026'); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await p.click('button:has-text("Xem")'); await p.waitForTimeout(1800);
  await p.screenshot({ path: 'erp/w79-payments.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
