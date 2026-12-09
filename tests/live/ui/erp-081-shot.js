const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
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
  await p.goto(E + '/#/gl/mgmt-reports'); await p.reload(); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w81-single.png' });
  await p.selectOption('select[aria-label="Cách xem"]', 'months'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w81-months.png' });
  await p.selectOption('select[aria-label="Cách xem"]', 'jobs'); await p.waitForTimeout(2000);
  await p.selectOption('select[aria-label="Đơn vị tính"]', '1000'); await p.waitForTimeout(500);
  await p.screenshot({ path: 'erp/w81-jobs.png' });
  await p.click('button:has-text("Thiết kế")'); await p.waitForTimeout(1500);
  await p.screenshot({ path: 'erp/w81-design.png' });
  await p.click('button:has-text("Hướng dẫn công thức")'); await p.waitForTimeout(400);
  await p.click('button:has-text("Kiểm tra công thức")'); await p.waitForTimeout(800);
  await p.screenshot({ path: 'erp/w81-design-help.png' });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);
  await p.click('button:has-text("Từ mẫu có sẵn")'); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w81-samples.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
