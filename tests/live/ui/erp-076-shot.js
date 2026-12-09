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
  await p.goto(E + '/#/purchase/invoices'); await p.reload(); await p.waitForTimeout(2200);
  await p.screenshot({ path: 'erp/w76-list.png' });
  const row = p.locator('tr:has-text("05/03/2026"), [role=row]:has-text("05/03/2026")').first();
  await row.dblclick({ timeout: 8000 }); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w76-import-invoice.png' });
  const dlg = p.locator('.dialog-body, .modal-body').first();
  if (await dlg.count()) { await dlg.evaluate((el) => { el.scrollTop = el.scrollHeight; }); await p.waitForTimeout(400); }
  await p.screenshot({ path: 'erp/w76-import-invoice-bottom.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/tax/payments'); await p.waitForTimeout(400);
  await p.evaluate(() => { const i = document.querySelector('.toolbar input'); return !!i; });
  await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w76-tax-payments.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
