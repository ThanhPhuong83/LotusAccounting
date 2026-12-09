const { chromium } = require('playwright');
(async () => {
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
  await p.click('button:has-text("01 - ")').catch(() => {});
  await p.waitForTimeout(500); await p.click('text=T045').catch(() => {}); await p.waitForTimeout(1500);
  await p.evaluate(() => sessionStorage.setItem('erp.drill.cash/loan-schedule', JSON.stringify({ loan_id: 3 })));
  await p.goto(E + '/#/cash/loan-schedule'); await p.waitForTimeout(1500);
  const d = p.locator('.toolbar input').nth(1); await d.fill('20/03/2026'); await d.press('Tab');
  await p.click('button:has-text("Xem")'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w46-loan-schedule.png' });
  await p.click('button:has-text("Trả nợ vay")'); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w46-repay.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/gl/period-end'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w46-period-end.png' });
  await p.goto(E + '/#/cash/loan-contracts'); await p.waitForTimeout(1500);
  await p.locator('tr', { hasText: 'K1' }).first().dblclick(); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w46-loan-form.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
