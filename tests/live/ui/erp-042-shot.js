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
  await p.click('button:has-text("01 - ")').catch(() => {});
  await p.waitForTimeout(500); await p.click('text=T041').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/tax/cit-annual'); await p.waitForTimeout(1000);
  await p.selectOption('select >> nth=0', '2026'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w42-cit-annual.png' });
  await p.locator('.fs-page').evaluate((el) => { el.scrollTop = el.scrollHeight; }); await p.waitForTimeout(500);
  await p.screenshot({ path: 'erp/w42-cit-annual-03-2a.png' });
  await p.selectOption('select >> nth=0', '2025'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w42-cit-annual-2025.png' });
  await p.click('button:has-text("Ghi nhận lỗ năm nay")'); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w42-record-loss.png' });
  await p.keyboard.press('Escape');
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
