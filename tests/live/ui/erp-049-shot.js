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
  await p.waitForTimeout(500); await p.click('text=T048').catch(() => {}); await p.waitForTimeout(1500);
  await p.goto(E + '/#/ar/reminders'); await p.waitForTimeout(1500);
  await p.click('button:has-text("Mẫu thư nhắc nợ")'); await p.waitForTimeout(1200);
  await p.click('button:has-text("Thêm mức")'); await p.waitForTimeout(400);
  const combo = p.locator('.dlg input').last(); await combo.click(); await combo.fill('KH01'); await p.waitForTimeout(500); await p.keyboard.press('Enter');
  await p.waitForTimeout(400); await p.click('button:has-text("Xem thử")'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w49-mail-template.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
