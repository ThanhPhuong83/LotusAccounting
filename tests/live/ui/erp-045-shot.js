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
  await p.waitForTimeout(500); await p.click('text=T044').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/tax/payments'); await p.waitForTimeout(1500);
  const d = p.locator('.toolbar input').first(); await d.fill('31/03/2026'); await d.press('Tab');
  await p.click('button:has-text("Xem")'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w45-tax-payments.png' });
  await p.locator('.dg-body tr, table tbody tr').filter({ hasText: 'Tháng 01/2026' }).filter({ hasText: 'Thuế GTGT' }).first().dblclick(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w45-pay-dialog.png' });
  await p.keyboard.press('Escape');
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
