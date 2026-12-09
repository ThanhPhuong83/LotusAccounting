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
  await p.waitForTimeout(500); await p.click('text=T034').catch(() => {}); await p.waitForTimeout(1500);
  const q1 = async () => { await p.fill('.report-params input >> nth=0', '01/01/2026').catch(() => {}); await p.keyboard.press('Tab');
    await p.fill('.report-params input >> nth=1', '31/03/2026').catch(() => {}); await p.keyboard.press('Tab'); await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500); };
  await p.goto(E + '/#/tax/vat-reconcile'); await p.waitForTimeout(1200); await q1(); await p.screenshot({ path: 'erp/w35-reconcile.png' });
  await p.goto(E + '/#/tax/noncash'); await p.waitForTimeout(1200); await q1(); await p.screenshot({ path: 'erp/w35-noncash.png' });
  await p.goto(E + '/#/tax/cit'); await p.waitForTimeout(800); await p.selectOption('select >> nth=1', '1'); await p.click('button:has-text("Tính")'); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w35-cit.png' });
  await p.goto(E + '/#/tax/calendar'); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w35-calendar.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
