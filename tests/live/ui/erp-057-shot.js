const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/cash/voucher-import'); await p.reload(); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w58-import-empty.png' });
  await p.setInputFiles('input[type=file]', dir + '/ct-loi.xlsx'); await p.waitForTimeout(300);
  await p.click('button:has-text("Kiểm tra")'); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w58-import-errors.png' });
  await p.setInputFiles('input[type=file]', dir + '/ct-dung.xlsx'); await p.waitForTimeout(300);
  await p.click('button:has-text("Kiểm tra")'); await p.waitForTimeout(2500);
  await p.click('button:has-text("Nhập vào phần mềm")'); await p.waitForTimeout(3000);
  await p.screenshot({ path: 'erp/w58-import-done.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
