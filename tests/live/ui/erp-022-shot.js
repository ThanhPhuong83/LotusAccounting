const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E); await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
  await p.waitForTimeout(1500);
  await p.click('button:has-text("01 - Công ty mặc định")').catch(() => {});
  await p.waitForTimeout(500); await p.click('text=T022').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/ar/settlements'); await p.waitForTimeout(1500);
  await p.locator('.toolbar .combo input, .toolbar input[role=combobox]').first().click().catch(() => {});
  await p.keyboard.type('KH01'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w22-settle.png' });
  const payRow = p.locator('tbody tr:has-text("PK26020002")').first();
  if (await payRow.count()) { await payRow.click(); await p.click('button:has-text("Phân bổ chứng từ đã chọn")').catch(() => {}); await p.waitForTimeout(800); await p.screenshot({ path: 'erp/w22-alloc.png' }); await p.keyboard.press('Escape'); }
  await p.goto(E + '/#/ar/invoice-payments'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w22-invpay.png' });
  await p.goto(E + '/#/ar/aging'); await p.waitForTimeout(2000);
  await p.locator('.split-fill tbody tr').first().click({ button: 'right' }); await p.waitForTimeout(400);
  await p.click('text=Gửi thư nhắc nợ').catch(() => {}); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w22-remind.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
