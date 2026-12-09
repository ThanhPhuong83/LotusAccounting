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
  await p.waitForTimeout(500); await p.click('text=T026').catch(() => {}); await p.waitForTimeout(1500);
  const shots = [['gl/ratios', 'w27-ratios'], ['gl/pl-by-job', 'w27-pl'], ['gl/ctgs', 'w27-ctgs'], ['gl/summary-partner', 'w27-sum'], ['gl/reversals', 'w27-rev'], ['gl/post-batch', 'w27-post']];
  for (const [k, n] of shots) {
    await p.goto(E + '/#/' + k); await p.waitForTimeout(1800);
    if (k !== 'gl/ratios' && k !== 'gl/pl-by-job' && k !== 'gl/post-batch') {
      await p.selectOption('.report-params select.tb-select', 'prev-month').catch(() => {}); await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500);
    }
    if (k === 'gl/ctgs') { await p.getByText('PK-11/2026', { exact: true }).first().click().catch(() => {}); await p.waitForTimeout(500); }
    await p.screenshot({ path: `erp/${n}.png` });
  }
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
