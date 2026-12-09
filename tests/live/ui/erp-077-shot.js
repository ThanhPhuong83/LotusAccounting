const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/sales/invoices'); await p.reload(); await p.waitForTimeout(2200);
  await p.locator('tr:has-text("05/03/2026")').first().dblclick({ timeout: 8000 }); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w77-sale-excise.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);
  await p.locator('tr:has-text("08/03/2026")').first().dblclick({ timeout: 8000 }); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w77-sale-export.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);
  await p.evaluate(() => sessionStorage.setItem('erp.drill.tax/excise', JSON.stringify({ from: '2026-03-01', to: '2026-03-31' })));
  await p.goto(E + '/#/tax/excise'); await p.waitForTimeout(2200);
  await p.screenshot({ path: 'erp/w77-excise-report.png' });
  await p.goto(E + '/#/inventory/items'); await p.waitForTimeout(1800);
  await p.locator('tr:has-text("BIA")').first().dblclick({ timeout: 8000 }); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w77-item-excise.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
