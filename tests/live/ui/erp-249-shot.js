// Nhắc duyệt quá hạn (207) trên đơn vị thử T240 (chạy sau `t240.py run` — bước 21 đã nhắc / báo lên, trước clean): nhật ký có nhắc người duyệt + báo lên,
// cách chạy tự động / chạy ngay; bật báo lên → hiện danh sách người nhận; cấu hình sai → báo lỗi; màn Phê duyệt chứng từ có cột "Đã chờ".
// Chạy: node erp-249-shot.js <id đơn vị T240>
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
    await pg.goto(E + '/#/sys/approval-reminders'); await pg.reload(); await pg.waitForTimeout(1500);
    const log = flat(await pg.locator('[data-testid=ar-log]').innerText());
    say(log.includes('Nhắc người duyệt') && log.includes('Báo lên') && log.includes('t240e@t240.vn') && log.includes('Tự động') && log.includes('Chạy ngay'),
      'nhật ký: nhắc người duyệt, báo lên, tự động / chạy ngay');
    say(await pg.locator('[data-testid=ar-users]').count() === 1, 'đang bật báo lên → danh sách người nhận');
    await pg.screenshot({ path: 'erp/249-approval-reminders.png', fullPage: true });
    await pg.uncheck('[data-testid=ar-escalate]'); await pg.waitForTimeout(200);
    say(await pg.locator('[data-testid=ar-users]').count() === 0, 'tắt báo lên → ẩn danh sách');
    await pg.fill('[aria-label="Quá hạn sau giờ"]', '0');
    await pg.click('[data-testid=ar-save]'); await pg.waitForTimeout(800);
    say(await pg.getByText('Quá hạn sau từ 1 đến 720 giờ.').first().isVisible(), 'quá hạn 0 giờ → báo lỗi');
    await pg.goto(E + '/#/overview/approvals'); await pg.waitForTimeout(1500);
    const all = pg.getByRole('button', { name: /Tất cả/ });
    if (await all.count()) { await all.first().click(); await pg.waitForTimeout(1000); }
    say(flat(await pg.locator('body').innerText()).includes('Đã chờ'), 'màn phê duyệt có cột Đã chờ');
    await pg.screenshot({ path: 'erp/249-approvals.png', fullPage: false });
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo') && !(e.startsWith('400') && e.includes('/api/approval-reminders/'))).length === 0,
      'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
