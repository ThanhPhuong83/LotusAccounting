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
  await p.goto(E + '/#/overview'); await p.reload(); await p.waitForTimeout(2500);
  await p.screenshot({ path: 'erp/w62-overview-todo.png' });
  await p.evaluate(() => document.body.classList.add('dark'));
  await p.evaluate(() => { const b = document.querySelector('[title*="Giao diện"], [aria-label*="tối"]'); });
  await p.goto(E + '/#/overview/todo'); await p.waitForTimeout(2000);
  await p.screenshot({ path: 'erp/w62-todo-screen.png' });
  await p.click('.todo-list li >> nth=0'); await p.waitForTimeout(1500);
  console.log('after click:', p.url());
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
