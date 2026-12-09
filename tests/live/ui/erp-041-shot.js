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
  await p.waitForTimeout(500); await p.click('text=T040').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/tax/cit'); await p.waitForTimeout(1000);
  await p.selectOption('select >> nth=0', '2026').catch(() => {}); await p.selectOption('select >> nth=1', '1').catch(() => {});
  await p.click('button:has-text("Tính")'); await p.waitForTimeout(2000); await p.screenshot({ path: 'erp/w41-cit.png', fullPage: true });
  await p.click('button:has-text("Gợi ý từ sổ sách")'); await p.waitForTimeout(1500); await p.screenshot({ path: 'erp/w41-suggest.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await p.click('button:has-text("Lỗ được chuyển")'); await p.waitForTimeout(1200); await p.screenshot({ path: 'erp/w41-losses.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
