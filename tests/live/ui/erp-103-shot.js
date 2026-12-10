// Ảnh đánh giá tỷ giá TK 341 theo từng khế ước: Báo cáo tiền vay năm (cột Đánh giá lại tỷ giá, Dư nợ cuối kỳ ghi sổ, Chênh lệch chưa đánh giá) và Lịch trả nợ
// khế ước KA ngày 20/02/2026 (thẻ Dư nợ ghi sổ + chênh lệch chưa đánh giá), giao diện tối.
// Chạy t101.py run trước (đơn vị thử T101, khế ước USD KA / KB / KC đã đánh giá tháng 01, 02), xong chạy t101.py clean.
// Tham số: <tên ảnh> <id đơn vị> <id khế ước KA>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'loan-fx';
  const cid = Number(process.argv[3]);
  const ka = Number(process.argv[4]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('console', (m) => { if (m.type() === 'error') errs.push('console: ' + m.text()); });
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });

  const report = async () => {
    await p.goto(E + '/#/'); await p.waitForTimeout(200);
    await p.goto(E + '/#/cash/loans'); await p.waitForTimeout(1800);
  };
  await report();
  const heads = await p.locator('.dg-head').first().innerText().catch(() => '');
  for (const h of ['Đánh giá lại tỷ giá', 'Dư nợ cuối kỳ ghi sổ', 'Chênh lệch chưa đánh giá'])
    console.log('column', h, heads.includes(h) ? 'OK' : 'BAD');
  await shot('1-report');
  // Cuộn ngang tới cột tỷ giá.
  await p.evaluate(() => { const s = document.querySelector('.dg-scroll'); if (s) s.scrollLeft = 700; });
  await p.waitForTimeout(300);
  await shot('2-report-fx');

  const schedule = async () => {
    await p.goto(E + '/#/'); await p.waitForTimeout(200);
    await p.evaluate((id) => sessionStorage.setItem('erp.drill.cash/loan-schedule', JSON.stringify({ loan_id: id })), ka);
    await p.goto(E + '/#/cash/loan-schedule'); await p.waitForTimeout(1500);
    const d = p.locator('.toolbar .tb-field:has-text("Đến ngày") input.inp');
    await d.fill('20/02/2026'); await d.press('Tab');
    const resp = p.waitForResponse((r) => r.url().includes('/schedule?'));
    await p.click('.toolbar .btn:has-text("Xem")');
    await resp; await p.waitForTimeout(800);
  };
  await schedule();
  const kpi = await p.locator('.kpi:has-text("Dư nợ ghi sổ")').innerText().catch(() => '');
  console.log('book kpi:', JSON.stringify(kpi), kpi.includes('2.296.500.000') && kpi.includes('chưa đánh giá -1.500.000') ? 'OK' : 'BAD');
  await shot('3-schedule');

  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await schedule();
  await shot('4-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log('errors:', JSON.stringify(errs));
  await browser.close();
})();
