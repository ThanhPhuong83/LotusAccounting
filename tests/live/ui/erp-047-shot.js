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
  await p.waitForTimeout(500); await p.click('text=T046').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/cash/forecast'); await p.waitForTimeout(1200);
  await p.selectOption('.toolbar select >> nth=0', 'month'); await p.click('button:has-text("Xem")'); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w47-cash-forecast.png' });
  await p.goto(E + '/#/cash/recurring'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w47-recurring.png' });
  await p.locator('tr', { hasText: 'Luong nhan vien' }).first().dblclick(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w47-recurring-form.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
