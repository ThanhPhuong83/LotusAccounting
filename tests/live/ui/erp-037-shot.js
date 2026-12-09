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
  await p.waitForTimeout(500); await p.click('text=T036').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/project/progress'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w37-progress.png' });
  await p.click('button:has-text("Kết chuyển giá vốn")').catch((e) => errs.push(e.message)); await p.waitForTimeout(1200); await p.screenshot({ path: 'erp/w37-transfer.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.click('button:has-text("Dự toán chi phí")').catch((e) => errs.push(e.message)); await p.waitForTimeout(1800); await p.screenshot({ path: 'erp/w37-estimates.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
