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
  await p.waitForTimeout(500); await p.click('text=T029').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/sales/quotes'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w30-quotes.png' });
  await p.click('button:has-text("Sửa")'); await p.waitForTimeout(1200); await p.screenshot({ path: 'erp/w30-quote-edit.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w30-orders.png' });
  await p.goto(E + '/#/sales/order-progress'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w30-progress.png' });
  await p.goto(E + '/#/sales/register'); await p.waitForTimeout(1500);
  await p.selectOption('select[aria-label="Cách xem"]', 'salesperson').catch((e) => errs.push(e.message));
  await p.click('button:has-text("Xem")').catch(() => {}); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w30-register-sp.png' });
  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr').first().dblclick().catch(() => {}); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w30-invoice.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
