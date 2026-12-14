// Bảo vệ dữ liệu cá nhân (211) trên đơn vị thử T240 (chạy sau `t240.py run` — bước 25 đã đặt 10 ngày, có yêu cầu KH01 đã xử lý, trước clean):
// thẻ yêu cầu (KH01 đã xử lý, người ngoài không hạn); ghi nhận yêu cầu mới cho KH02 → hạn = ngày nhận + 10; tra cứu KH02 → bảng dữ liệu liên quan, trường đã có giá trị
// chọn được; thẻ cấu hình hiện 10 ngày. Không ẩn danh trên màn (đã kiểm ở t240).
// Chạy: node erp-253-shot.js <id đơn vị T240>
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const cid = Number(process.argv[2]);

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/sys/personal-data'); await pg.reload(); await pg.waitForTimeout(1800);
    say(await pg.locator('[data-testid=pdp-no-days]').count() === 0, 'đã đặt số ngày → không cảnh báo');
    const g = flat(await pg.locator('.dg-table').first().innerText());
    say(g.includes('KH01 - Khach mot') && g.includes('Xoá dữ liệu') && g.includes('Đã xử lý') && g.includes('Nguoi ngoai'), 'danh sách yêu cầu: KH01 đã xử lý, người ngoài');
    await pg.click('[data-testid=pdp-new]'); await pg.waitForTimeout(400);
    await pg.locator('[data-testid=pdp-req-partner] input').first().click();
    await pg.keyboard.type('KH02'); await pg.waitForTimeout(400); await pg.keyboard.press('Enter');
    await pg.selectOption('[aria-label="Loại yêu cầu"]', 'access');
    await pg.click('[data-testid=pdp-req-save]'); await pg.waitForTimeout(800);
    say(await pg.getByText(/Đã ghi nhận yêu cầu #\d+ — hạn trả lời/).first().isVisible(), 'ghi nhận yêu cầu KH02 → có hạn trả lời');
    await pg.screenshot({ path: 'erp/253-pdp-requests.png', fullPage: true });
    await pg.locator('.dg-table tbody tr', { hasText: 'KH02' }).first().click(); await pg.waitForTimeout(300);
    await pg.getByRole('button', { name: 'Tra dữ liệu đối tượng' }).click(); await pg.waitForTimeout(1200);
    const mp = flat(await pg.locator('[data-testid=pdp-map]').innerText());
    say(mp.includes('Yêu cầu của chủ thể dữ liệu') && /\d/.test(mp), 'tra cứu KH02: bảng dữ liệu liên quan');
    say(await pg.locator('[aria-label="Ẩn danh Điện thoại"]').isEnabled() && await pg.locator('[aria-label="Ẩn danh Email"]').isDisabled(),
      'trường có giá trị chọn được, trường trống không chọn được');
    await pg.screenshot({ path: 'erp/253-pdp-subject.png', fullPage: true });
    await pg.click('[data-testid=pdp-tab-settings]'); await pg.waitForTimeout(300);
    say(await pg.locator('[aria-label="Số ngày trả lời"]').inputValue() === '10' && await pg.locator('[aria-label="Email người phụ trách"]').inputValue() === 'dpo@t240.vn',
      'cấu hình: 10 ngày, email người phụ trách');
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
