const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch();
  const p = await browser.newPage({ viewport: { width: 820, height: 520 } });
  await p.goto('file:///C:/temp/uicheck/erp/w72-digest.html');
  await p.screenshot({ path: 'erp/w72-digest.png' });
  const cid = Number(process.argv[2]);
  const q = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  const errs = [];
  q.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await q.goto(E);
  if (await q.locator('input[autocomplete=username]').count()) {
    await q.fill('input[autocomplete=username]', 'admin'); await q.fill('input[type=password]', 'Admin@123'); await q.keyboard.press('Enter');
    await q.waitForTimeout(1500);
  }
  await q.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await q.goto(E + '/#/sys/mail'); await q.reload(); await q.waitForTimeout(2000);
  await q.screenshot({ path: 'erp/w72-mail-settings.png' });
  await q.click('.top-chip >> nth=-1'); await q.waitForTimeout(1000);
  await q.screenshot({ path: 'erp/w72-user-menu.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
