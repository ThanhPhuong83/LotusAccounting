const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch();
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  const errs = [];
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/cash/bank-reconcile'); await p.reload(); await p.waitForTimeout(2000);
  const combo = p.locator('.toolbar input').first();
  await combo.click(); await combo.fill('VCBU'); await p.waitForTimeout(500); await p.keyboard.press('Enter'); await p.waitForTimeout(2000);
  await p.click('button:has-text("Lập chứng từ cho dòng chưa có")'); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w68-recon-usd-create.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
