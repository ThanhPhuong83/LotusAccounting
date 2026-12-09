const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E); await p.evaluate(() => { localStorage.setItem('erp-theme', 'light'); localStorage.setItem('erp-skin', 'moss'); });
  await p.reload();
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.click('button:has-text("01 - Công ty mặc định")').catch(() => {});
  await p.waitForTimeout(500); await p.click('text=T025').catch(() => {}); await p.waitForTimeout(1500);
  const shots = [['cash/balances', 'w26-balances'], ['cash/loans', 'w26-loans'], ['cash/requests', 'w26-requests'], ['cash/journal-payments', 'w26-journal']];
  for (const [k, n] of shots) { await p.goto(E + '/#/' + k); await p.waitForTimeout(1800); await p.screenshot({ path: `erp/${n}.png` }); }
  await p.goto(E + '/#/cash/receipt-from-invoices'); await p.waitForTimeout(1200);
  await p.locator('.toolbar .combo input, .toolbar input[role=combobox]').first().click().catch(() => {});
  await p.keyboard.type('KH01'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(1200);
  await p.locator('.from-inv-wrap tbody input[type=checkbox]').first().check().catch(() => {}); await p.waitForTimeout(400);
  await p.screenshot({ path: 'erp/w26-from-inv.png' });
  await p.goto(E + '/#/gl/journal-vouchers'); await p.waitForTimeout(1500);
  await p.locator('.split-fill tbody tr:has-text("Giải ngân")').first().dblclick().catch(() => {}); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w26-pk-loan.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
