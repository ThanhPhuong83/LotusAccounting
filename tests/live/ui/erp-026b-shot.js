const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.click('button:has-text("01 - Công ty mặc định")').catch(() => {}); await p.waitForTimeout(500); await p.click('text=T025').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/gl/journal-vouchers'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w26-debug.png' });
  await p.getByText('PK26110001', { exact: true }).first().click({ timeout: 5000 }); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w26-pk-detail.png', clip: { x: 340, y: 620, width: 1260, height: 200 } });
  await p.click('.toolbar button:has-text("Sửa")'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w26-pk-editor.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
