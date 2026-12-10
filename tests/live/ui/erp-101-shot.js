// Ảnh tệp đính kèm mở rộng (078): đơn đặt hàng — cột "Tệp", hộp thoại tệp, khung tệp chờ ở form đơn mới; khách hàng — cột "Tệp" + khung tệp
// trong form sửa; tài sản, khế ước vay — cột "Tệp"; tạm ứng — khung tệp ở giấy thanh toán + cột "Tệp" ở danh sách giấy;
// màn Dung lượng tệp đính kèm (sáng / tối).
// Chạy t099.py run trước (đơn vị thử T099, để nguyên dữ liệu), xong chạy t099.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'attach-owners';
  const cid = Number(process.argv[3]);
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
  const go = async (route) => { await p.goto(E + '/#/'); await p.waitForTimeout(200); await p.goto(E + '/#/' + route); await p.waitForTimeout(1500); };
  const counts = async () => (await p.locator('.att-count').allInnerTexts()).map((t) => t.trim() || '0');
  const esc = async () => { await p.keyboard.press('Escape'); await p.waitForTimeout(300); };

  // 1) Đơn đặt hàng: cột Tệp, mở hộp thoại tệp của đơn.
  await go('sales/orders');
  console.log('orders file counts:', JSON.stringify(await counts()));
  await shot('1-orders');
  await p.locator('.att-count').first().click();
  await p.waitForTimeout(800);
  const dlgFiles = await p.locator('.dlg .att-name').allInnerTexts();
  console.log('order dialog files:', JSON.stringify(dlgFiles), dlgFiles.length === 2 ? 'OK' : 'BAD');
  await shot('2-order-files');
  await esc();

  // 2) Đơn mới: khung tệp chờ (thêm tệp trước khi lưu).
  await p.click('.toolbar .btn-primary');
  await p.waitForTimeout(800);
  await p.setInputFiles('.dlg input[type=file]', { name: 'hop-dong.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n%%EOF\n') });
  await p.waitForTimeout(400);
  const pend = await p.locator('.dlg .att-panel').innerText();
  console.log('new order pending panel:', pend.includes('hop-dong.pdf') ? 'OK' : 'BAD');
  await p.locator('.dlg .att-panel').scrollIntoViewIfNeeded();
  await shot('3-order-new-pending');
  await esc();
  if (await p.locator('.dlg').count()) await p.locator('.dlg .btn', { hasText: 'Đóng' }).first().click().catch(() => {});
  await p.waitForTimeout(300);

  // 3) Khách hàng: cột Tệp, form sửa có khung tệp.
  await go('ar/customers');
  console.log('customers file counts:', JSON.stringify(await counts()));
  await shot('4-customers');
  await p.locator('.dg-row', { hasText: 'KH01' }).first().dblclick().catch(async () => p.locator('tr', { hasText: 'KH01' }).first().dblclick());
  await p.waitForTimeout(900);
  const catPanel = await p.locator('.dlg .cat-files .att-name').allInnerTexts();
  console.log('customer form files:', JSON.stringify(catPanel), catPanel.length === 1 ? 'OK' : 'BAD');
  await shot('5-customer-form');
  await esc();

  // 4) Tài sản, khế ước vay (dữ liệu thử đã xoá chủ → chỉ kiểm cột có mặt).
  await go('assets/fixed');
  console.log('assets has Tệp column:', (await p.locator('.dg-head, thead').first().innerText()).includes('Tệp') ? 'OK' : 'BAD');
  await go('cash/loan-contracts');
  console.log('loans has Tệp column:', (await p.locator('.dg-head, thead').first().innerText()).includes('Tệp') ? 'OK' : 'BAD');

  // 5) Tạm ứng: danh sách giấy thanh toán có cột Tệp; giấy mới có khung tệp.
  await go('cash/advances');
  await p.locator('.tab', { hasText: 'Giấy thanh toán' }).click();
  await p.waitForTimeout(800);
  console.log('settlement file counts:', JSON.stringify(await counts()));
  await shot('6-settlements');
  await p.locator('.toolbar .btn', { hasText: 'Thanh toán tạm ứng' }).first().click();
  await p.waitForTimeout(900);
  if (await p.locator('.dlg .att-panel').count() === 0) {
    // chưa chọn nhân viên → hộp chọn nhân viên
    await p.locator('.dlg .combo input, .dlg input').first().click();
    await p.keyboard.type('NV01'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
    await p.locator('.dlg .btn-primary').click(); await p.waitForTimeout(900);
  }
  await p.setInputFiles('.dlg input[type=file]', { name: 've-may-bay.pdf', mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n%%EOF\n') });
  await p.waitForTimeout(400);
  const settlePanel = await p.locator('.dlg .att-panel').innerText();
  console.log('settle dialog pending:', settlePanel.includes('ve-may-bay.pdf') ? 'OK' : 'BAD');
  await p.locator('.dlg .att-panel').scrollIntoViewIfNeeded();
  await shot('7-settle-pending');
  await esc();

  // 6) Dung lượng tệp đính kèm.
  await go('sys/attachments');
  const kpi = await p.locator('.att-usage .kpi b').allInnerTexts();
  console.log('usage kpis:', JSON.stringify(kpi));
  console.log('largest rows:', await p.locator('.att-usage-big .att-name-cell').count());
  await shot('8-usage');
  await p.locator('.att-usage-big .att-name-cell').first().dblclick();
  await p.waitForTimeout(800);
  console.log('usage → owner dialog:', (await p.locator('.dlg').count()) ? 'OK' : 'BAD');
  await shot('9-usage-owner');
  await esc();
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await p.reload(); await p.waitForTimeout(1500);
  await go('sys/attachments');
  await shot('10-usage-dark');
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));

  console.log('errors:', JSON.stringify(errs));
  await browser.close();
})();
