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
  await p.waitForTimeout(500); await p.click('text=T043').catch(() => {}); await p.waitForTimeout(1500);
  await p.evaluate(() => sessionStorage.setItem('erp.drill.tax/vat-reduction', JSON.stringify({ from: '2026-03-01', to: '2026-03-31' })));
  await p.goto(E + '/#/tax/vat-reduction'); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w44-vat-reduction.png' });
  await p.click('button:has-text("Theo chứng từ")'); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w44-vat-reduction-invoices.png' });
  await p.click('button:has-text("Tờ khai 01/GTGT")'); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w44-vat-return-link.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
