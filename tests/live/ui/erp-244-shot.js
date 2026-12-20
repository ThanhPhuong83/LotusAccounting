// Báo cáo hẹn giờ gửi email (202) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): Xem báo cáo → Hẹn giờ gửi → Thêm lịch từ điều kiện đang xem
// (tần suất / ngày / giờ / kỳ / người nhận) → bảng lịch có lần gửi kế tiếp; Tạm dừng / Bật; Xoá. Không gửi thư (Gửi ngay kiểm ở t240 bước 17).
// Chạy: node erp-244-shot.js <id đơn vị T240>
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
    await pg.goto(E + '/#/sales/sales-analysis'); await pg.reload(); await pg.waitForTimeout(1500);

    // Chưa Xem: mở hộp, nút thêm mờ.
    await pg.getByTestId('report-more').click(); await pg.click('[data-testid=rsch-open]'); await pg.waitForTimeout(800);
    say(await pg.locator('[data-testid=rsch-add]').isDisabled(), 'chưa Xem báo cáo → chưa thêm lịch được');
    say(flat(await pg.locator('[data-testid=rsch-dialog]').innerText()).includes('Chưa có lịch gửi nào'), 'chưa có lịch');
    await pg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    await pg.selectOption('select[aria-label="Cộng nhóm cấp 1"]', 'item');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    await pg.getByTestId('report-more').click(); await pg.click('[data-testid=rsch-open]'); await pg.waitForTimeout(800);
    await pg.click('[data-testid=rsch-add]'); await pg.waitForTimeout(300);
    await pg.fill('[data-testid=rsch-name]', 'Doanh so tuan');
    await pg.selectOption('[data-testid=rsch-frequency]', 'weekly');
    await pg.selectOption('[data-testid=rsch-weekday]', '1');
    await pg.selectOption('[data-testid=rsch-hour]', '8');
    await pg.selectOption('[data-testid=rsch-period]', 'prev_week');
    await pg.selectOption('[data-testid=rsch-format]', 'pdf');
    await pg.fill('[data-testid=rsch-to]', 'khong-email');
    await pg.click('[data-testid=rsch-save]'); await pg.waitForTimeout(800);
    say(await pg.getByText('Email không hợp lệ: khong-email').isVisible(), 'email sai → báo lỗi, chưa lưu');
    await pg.fill('[data-testid=rsch-to]', 'ketoan@t240.vn, giamdoc@t240.vn');
    await pg.screenshot({ path: 'erp/244-schedule-form.png' });
    await pg.click('[data-testid=rsch-save]'); await pg.waitForTimeout(1200);
    const row = flat(await pg.locator('[data-testid=rsch-row]').first().innerText());
    say(row.includes('Doanh so tuan') && row.includes('PDF') && row.includes('Thứ Hai hằng tuần 08:00') && row.includes('Tuần trước') && row.includes('giamdoc@t240.vn')
      && /\d\d\/\d\d\/\d{4}/.test(row), 'lịch mới: ' + row.slice(0, 160));
    await pg.screenshot({ path: 'erp/244-schedule-list.png' });
    await pg.locator('[data-testid=rsch-row]').first().getByRole('button', { name: 'Tạm dừng' }).click(); await pg.waitForTimeout(800);
    say(flat(await pg.locator('[data-testid=rsch-row]').first().innerText()).includes('Tạm dừng'), 'tạm dừng lịch');
    await pg.locator('[data-testid=rsch-row]').first().getByRole('button', { name: 'Bật' }).click(); await pg.waitForTimeout(800);
    await pg.locator('[data-testid=rsch-row]').first().getByRole('button', { name: 'Lịch sử' }).click(); await pg.waitForTimeout(600);
    say(flat(await pg.locator('[data-testid=rsch-runs]').innerText()).includes('Chưa gửi lần nào'), 'lịch sử trống');
    await pg.locator('[data-testid=rsch-row]').first().getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(400);
    await pg.locator('.dlg').last().getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(800);
    say(flat(await pg.locator('[data-testid=rsch-dialog]').innerText()).includes('Chưa có lịch gửi nào'), 'xoá lịch');
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo') && !e.includes('/api/report-schedules')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
