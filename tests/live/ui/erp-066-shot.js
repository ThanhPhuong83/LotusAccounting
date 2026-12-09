const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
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
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/cash/currencies'); await p.reload(); await p.waitForTimeout(2000);
  await p.locator('table tbody tr').filter({ hasText: 'XAU' }).first().click(); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w66-currencies-gold.png' });
  await p.click('button:has-text("Thêm loại tiền / vàng")'); await p.waitForTimeout(600);
  await p.screenshot({ path: 'erp/w66-currency-add.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/cash/payments'); await p.waitForTimeout(2000);
  await p.locator('table tbody tr').filter({ hasText: 'Mua vang mieng' }).first().dblclick(); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w66-voucher-gold.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.goto(E + '/#/cash/cash-count'); await p.waitForTimeout(2000);
  await p.locator('table tbody tr').filter({ hasText: 'chỉ XAU' }).first().click(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w66-cashcount-gold-settled.png' });
  await p.click('button:has-text("Bảng kiểm kê mới")'); await p.waitForTimeout(500);
  await p.locator('.card select').first().selectOption('1113'); await p.waitForTimeout(1500);
  const rows = p.locator('table.plain-table').first().locator('tbody tr');
  await rows.nth(0).locator('input').fill('2'); await rows.nth(3).locator('input').fill('3');
  await p.locator('.card-title').first().click(); await p.waitForTimeout(600);
  await p.screenshot({ path: 'erp/w66-cashcount-gold-new.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
