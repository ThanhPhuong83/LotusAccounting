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
  await p.waitForTimeout(500); await p.click('text=T050').catch(() => {}); await p.waitForTimeout(1500);
  await p.evaluate(() => sessionStorage.setItem('erp.drill.cash/loan-schedule', JSON.stringify({ loan_id: 9 })));
  await p.goto(E + '/#/cash/loan-schedule'); await p.waitForTimeout(2000);
  await p.click('button:has-text("Lịch theo ngân hàng")'); await p.waitForTimeout(1000);
  await p.click('button:has-text("Dán từ Excel")'); await p.waitForTimeout(300);
  const T = String.fromCharCode(9), N = String.fromCharCode(10);
  const rowsTxt = [['STT', 'Ngày trả', 'Gốc', 'Lãi'], ['1', '25/02/2026', '30.000.000', '1.000.000'], ['2', '25/03/2026', '40.000.000', '800.000'], ['3', '25/04/2026', '30.000.000', '400.000', 'Tất toán'], ['Tổng', '', '100.000.000', '2.200.000']].map((r) => r.join(T)).join(N);
  await p.locator('.dlg textarea').fill(rowsTxt); await p.waitForTimeout(300);
  await p.screenshot({ path: 'erp/w51-bank-paste.png' });
  await p.click('button:has-text("Nhận 3 dòng")'); await p.waitForTimeout(600);
  await p.screenshot({ path: 'erp/w51-bank-schedule.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
