// Chống quét dữ liệu (236) trên trình duyệt — chạy sau `python -I tests/live/t277.py run`, trước clean: node erp-277-shot.js.
// Quản trị: Hệ thống › Phiên đăng nhập › thẻ "Chống quét dữ liệu": thống kê 24 giờ, nhật ký sự kiện (lọc theo loại), số dòng đã xuất hôm nay,
// lưu cấu hình sai bị báo lỗi, lưu đúng, đặt lại bộ đếm. Kịch bản trả lại cấu hình ban đầu bằng SQL ở cuối.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();

(async () => {
  if (sql("select count(*) from users where username = 't277b'") !== '1') { console.log('Chạy t277.py run trước.'); process.exit(1); }
  const before = sql('select export_rows_per_day || \'/\' || user_per_minute from scrape_guard_settings');
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await p.goto(E + '/#/sys/login-sessions'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ls-tab-scrape]').click(); await p.waitForTimeout(1500);

    say(await p.locator('[data-testid=sg-enabled]').isChecked(), 'đang bật chống quét dữ liệu');
    const stats = flat(await p.locator('[data-testid=sg-stats]').innerText());
    say(/Mở lần lượt nhiều bản ghi \(dò quét\): [1-9]/.test(stats) && /Bot \/ trình thu thập AI bị chặn: [1-9]/.test(stats), `thống kê 24 giờ: ${stats.slice(0, 160)}`);
    say((await p.locator('[data-testid=sg-bots]').inputValue()).split('\n').includes('GPTBot'), 'danh sách mẫu bot');
    const evs = flat(await p.locator('[data-testid=sg-events]').innerText());
    say(evs.includes('t277a') && evs.includes('Kết thúc phiên') && evs.includes('Vượt hạn mức xuất dữ liệu trong ngày'), 'nhật ký sự kiện');
    say(flat(await p.locator('[data-testid=sg-usage]').innerText()).includes('t277b T277B 100 2'), 'đã xuất hôm nay: t277b 100 dòng / 2 tệp');
    await p.screenshot({ path: 'erp/erp-277-panel.png', fullPage: true });

    await p.selectOption('[data-testid=sg-kind]', 'detail_scan'); await p.waitForTimeout(1000);
    const ds = flat(await p.locator('[data-testid=sg-events]').innerText());
    say(ds.includes('Mở lần lượt nhiều bản ghi') && !ds.includes('Vượt hạn mức xuất'), 'lọc nhật ký theo loại');
    await p.locator('[data-testid=sg-events]').screenshot({ path: 'erp/erp-277-events.png' });

    await p.fill('[data-testid=sg-user-rate]', '30');
    await p.locator('[data-testid=sg-save]').click(); await p.waitForTimeout(800);
    say((await p.getByText('tối thiểu 60').count()) > 0 && sql('select user_per_minute from scrape_guard_settings') !== '30', 'nhập 30 lượt / phút → báo lỗi, không lưu');
    await p.fill('[data-testid=sg-user-rate]', '1200');
    await p.fill('[data-testid=sg-export-limit]', '5000');
    await p.locator('[data-testid=sg-save]').click(); await p.waitForTimeout(1000);
    say((await p.getByText('Đã lưu — chống quét dữ liệu đang bật.').count()) > 0 && sql('select export_rows_per_day from scrape_guard_settings') === '5000',
      'lưu hạn mức xuất 5.000 dòng / ngày');
    say(flat(await p.locator('[data-testid=sg-usage]').innerText()).includes('% hạn mức'), 'bảng đã xuất có cột % hạn mức khi đặt hạn mức');
    await p.locator('[data-testid=sg-reset]').click();
    await p.getByRole('button', { name: 'Đặt lại', exact: true }).click(); await p.waitForTimeout(800);
    say((await p.getByText('Đã đặt lại bộ đếm.').count()) > 0, 'đặt lại bộ đếm');
    await p.screenshot({ path: 'erp/erp-277-saved.png', fullPage: true });
  } finally {
    const [rows, rate] = before.split('/');
    sql(`update scrape_guard_settings set export_rows_per_day = ${rows}, user_per_minute = ${rate}`);
  }
  say(errs.length === 0, 'không lỗi trang / máy chủ' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
