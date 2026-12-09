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
  await p.goto(E + '/#/cash/bank-confirm'); await p.reload(); await p.waitForTimeout(2000);
  await p.locator('table tbody tr').filter({ hasText: 'chỉ' }).first().click(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w67-bank-confirm-gold.png' });
  await p.click('button:has-text("Bảng xác nhận mới")'); await p.waitForTimeout(1500);
  await p.locator('.card input.num, .card table input').first().fill('29,3'); await p.locator('.card-title').first().click(); await p.waitForTimeout(600);
  await p.screenshot({ path: 'erp/w67-bank-confirm-new.png' });
  await p.goto(E + '/#/cash/bank-debit'); await p.waitForTimeout(2000);
  await p.click('button:has-text("Mới")'); await p.waitForTimeout(1200);
  const combo = p.locator('.modal input[placeholder="Chọn tài khoản…"], [role=dialog] input[placeholder="Chọn tài khoản…"]').first();
  await combo.click(); await combo.fill('VCBV'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w67-bank-debit-gold.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.goto(E + '/#/cash/balances'); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w67-cash-balances.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
