// Ảnh dự báo dòng tiền có thuế kỳ tới (C4): bảng theo tháng có dòng "Nộp thuế ước tính", lọc kỳ T02/2027 xem căn cứ ước tính, tắt "thuế kỳ tới",
// giao diện tối. Ngày xem = hôm nay (dữ liệu t096 lập cho ngày 09/12/2026).
// Chạy t096.py run trước (đơn vị thử T096, để nguyên dữ liệu), xong chạy t096.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'tax-forecast';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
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
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const shot = async (n) => p.screenshot({ path: `erp/${name}-${n}.png` });
  // Khung báo cáo cuộn dọc: kéo xuống danh sách khoản dự kiến.
  const bottom = async () => { await p.locator('.split-fill').first().evaluate((e) => { e.scrollTop = e.scrollHeight; }); await p.waitForTimeout(400); };
  const open = async () => {
    await p.goto(E + '/#/'); await p.waitForTimeout(300);
    await p.goto(E + '/#/cash/forecast'); await p.waitForTimeout(1500);
    await p.selectOption('.toolbar select >> nth=0', 'month');
    await p.fill('.toolbar input[type=number]', '4');
    await p.click('button:has-text("Xem")'); await p.waitForTimeout(2500);
  };
  // 1) Theo tháng, 4 kỳ: dòng thuế đã ghi nhận + thuế ước tính.
  await open();
  await shot('1-month');
  // 2) Lọc kỳ T02/2027: GTGT, TNCN tháng 01 + TNDN quý 4 ước tính kèm căn cứ.
  await p.locator('.cf-table th', { hasText: 'T02/2027' }).click(); await p.waitForTimeout(800);
  await bottom();
  await shot('2-period');
  // 3) Tắt "thuế kỳ tới (ước tính)".
  await p.locator('label', { hasText: 'thuế kỳ tới' }).locator('input').uncheck();
  await p.click('button:has-text("Xem")'); await p.waitForTimeout(2000);
  await shot('3-no-estimates');
  // 4) Giao diện tối.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1500);
  await open();
  await p.locator('.cf-table th', { hasText: 'T01/2027' }).click(); await p.waitForTimeout(800);
  await bottom();
  await shot('4-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();
