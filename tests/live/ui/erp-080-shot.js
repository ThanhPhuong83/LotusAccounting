const { chromium } = require('playwright');
(async () => {
  const [cid, l1, l2] = process.argv.slice(2).map(Number);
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
  for (const [id, name] of [[l2, 'usd'], [l1, 'vnd']]) {
    await p.evaluate((id) => sessionStorage.setItem('erp.drill.cash/loan-schedule', JSON.stringify({ loan_id: id })), id);
    await p.goto(E + '/#/cash/loan-schedule'); await p.reload(); await p.waitForTimeout(2200);
    await p.screenshot({ path: `erp/w80-schedule-${name}.png` });
  }
  await p.evaluate((id) => sessionStorage.setItem('erp.drill.cash/loan-schedule', JSON.stringify({ loan_id: id })), l2);
  await p.goto(E + '/#/cash/loan-schedule'); await p.reload(); await p.waitForTimeout(2200);
  await p.click('button:has-text("Trả nợ vay")'); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w80-repay-usd.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/cash/loan-contracts'); await p.waitForTimeout(1500);
  await p.locator('tr:has-text("L2")').first().dblclick({ timeout: 8000 }); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w80-loan-form.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
