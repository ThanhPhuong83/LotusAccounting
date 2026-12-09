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
  await p.click('button:has-text("01 - Công ty mặc định")').catch(() => {});
  await p.waitForTimeout(500); await p.click('text=T035').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/payroll/payments'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w36-payments.png' });
  await p.click('button:has-text("Nộp bảo hiểm")').catch((e) => errs.push(e.message)); await p.waitForTimeout(1000); await p.screenshot({ path: 'erp/w36-pay-dialog.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.locator('.dg-table tbody tr').nth(1).click().catch(() => {}); await p.waitForTimeout(300);
  await p.click('button:has-text("Trả lương")').catch((e) => errs.push(e.message)); await p.waitForTimeout(1000); await p.screenshot({ path: 'erp/w36-salary-dialog.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/payroll/summary'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w36-summary.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
