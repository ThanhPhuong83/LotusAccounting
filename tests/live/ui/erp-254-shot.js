// Báo đăng nhập từ thiết bị mới (212): trình duyệt tạo mã thiết bị ngẫu nhiên (localStorage erp.device) và gửi kèm X-Erp-Device khi đăng nhập;
// đăng nhập lại cùng trình duyệt giữ nguyên mã; màn Phiên đăng nhập › Chính sách phiên có ô bật báo + chọn đơn vị gửi thư (chỉ xem, không lưu — chính sách dùng chung).
// Chạy: node erp-254-shot.js
const { chromium } = require('playwright');
const E = 'http://localhost:5180';

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    const sent = [];
    pg.on('request', (r) => { if (r.url().endsWith('/api/auth/login')) sent.push(r.headers()['x-erp-device'] || ''); });
    const login = async () => {
      await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
      await pg.waitForTimeout(1500);
    };
    await pg.goto(E); await login();
    const id = await pg.evaluate(() => localStorage.getItem('erp.device'));
    say(/^[0-9a-f]{32}$/.test(id || '') && sent[0] === id, 'đăng nhập gửi mã thiết bị ngẫu nhiên lưu ở trình duyệt: ' + id);
    await pg.evaluate(() => localStorage.removeItem('erp.session')); await pg.goto(E); await pg.reload(); await pg.waitForTimeout(800); await login();
    say(sent.length === 2 && sent[1] === id, 'đăng nhập lại cùng trình duyệt → cùng mã thiết bị');
    await pg.goto(E + '/#/sys/login-sessions'); await pg.reload(); await pg.waitForTimeout(1200);
    await pg.getByRole('button', { name: 'Chính sách phiên' }).click(); await pg.waitForTimeout(800);
    const cb = pg.locator('[data-testid=lp-device-alert]');
    const was = await cb.isChecked();
    say(await cb.isVisible(), 'chính sách phiên có ô báo đăng nhập từ thiết bị mới (đang ' + (was ? 'bật' : 'tắt') + ')');
    if (!was) await cb.check();
    await pg.waitForTimeout(300);
    const opts = await pg.locator('[data-testid=lp-device-company] option').count();
    say(opts >= 2, 'bật → chọn đơn vị gửi thư (' + (opts - 1) + ' đơn vị)');
    await pg.screenshot({ path: 'erp/254-new-device-policy.png', fullPage: true });
    say(errs.filter((e) => !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
