// Ảnh lãi chậm trả trên tiền lãi khế ước vay (ERP-GAPS A4): Lịch trả nợ vay khế ước L1 xem ngày 28/02/2026 — thẻ Tiền lãi quá hạn, cột Lãi còn phải trả,
// cảnh báo; hộp Trả nợ vay gợi ý lãi; khế ước L2 không khai lãi chậm trả; giao diện tối.
// Chạy t093.py run trước (đơn vị thử T093, để nguyên dữ liệu), xong chạy t093.py clean. Tham số: <tên ảnh> <id đơn vị> <id khế ước L1> <id khế ước L2>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'loan-late-interest';
  const cid = Number(process.argv[3]);
  const [l1, l2] = [Number(process.argv[4]), Number(process.argv[5])];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const open = async (loanId, date) => {
    await p.evaluate((id) => sessionStorage.setItem('erp.drill.cash/loan-schedule', JSON.stringify({ loan_id: id })), loanId);
    await p.goto(E + '/#/'); await p.waitForTimeout(300);
    await p.goto(E + '/#/cash/loan-schedule'); await p.waitForTimeout(1500);
    const d = p.locator('.toolbar .tb-field input').nth(1);
    await d.fill(date); await d.press('Tab'); await p.waitForTimeout(200);
    await p.locator('.toolbar button', { hasText: 'Xem' }).click(); await p.waitForTimeout(1500);
    const kpis = await p.locator('.kpi').allInnerTexts();
    console.log(loanId, date, '|', kpis.map((k) => k.replace(/\s+/g, ' ')).join(' || '));
  };

  await open(l1, '28/02/2026');
  await p.screenshot({ path: `erp/${name}-1-schedule.png` });
  await p.locator('.toolbar button', { hasText: 'Trả nợ vay' }).click(); await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-2-repay.png` });
  console.log('repay interest:', await p.locator('.dlg .fld').nth(1).locator('input').inputValue());
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);
  await open(l2, '28/02/2026');
  await p.screenshot({ path: `erp/${name}-3-no-rate.png` });

  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1200);
  await open(l1, '09/02/2026');
  await p.screenshot({ path: `erp/${name}-4-dark.png` });
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
