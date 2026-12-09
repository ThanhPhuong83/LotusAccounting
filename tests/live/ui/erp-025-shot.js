const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E); await p.evaluate(() => { localStorage.setItem('erp-theme', 'light'); localStorage.setItem('erp-skin', 'moss'); });
  await p.reload();
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.goto(E + '/#/cash/forecast'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w25-forecast-week.png' });
  await p.selectOption('.report-params select', 'month'); await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500);
  await p.locator('.cf-bar').first().click(); await p.waitForTimeout(500);
  await p.screenshot({ path: 'erp/w25-forecast-month.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
