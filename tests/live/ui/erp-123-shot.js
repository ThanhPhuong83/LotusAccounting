// Ảnh + kiểm tra màn Lệnh chi ngân hàng (pain.001) trên đơn vị 1 (chỉ đọc — không bấm xuất): tải danh sách giấy báo nợ của tài khoản đầu tiên
// từ đầu năm, bảng lịch sử lệnh chi; không lỗi trang / API. Tham số: <tên ảnh>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'payment-orders';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
  await p.reload(); await p.waitForTimeout(1200);
  await p.goto(E + '/#/cash/payment-orders'); await p.waitForTimeout(2000);
  const from = p.locator('.toolbar .tb-field').nth(1).locator('input.inp');
  await from.fill('01/01/2026'); await from.press('Tab');
  await p.getByRole('button', { name: 'Xem' }).click(); await p.waitForTimeout(1500);
  const rows = await p.locator('table.plain-table tbody tr').count();
  const first = (await p.locator('table.plain-table tbody tr').first().innerText()).replace(/\s+/g, ' ').slice(0, 120);
  const title = await p.locator('.panel-title').last().innerText();
  console.log('dòng:', rows, '|', first, '|', title, errs.length === 0 && title.includes('Các lần đã xuất') ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}.png` });
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();
