// Kiểm tra màn Hệ thống › Phiên đăng nhập (181) + phiên của tôi + thông báo khi phiên bị kết thúc. Không cần kịch bản dữ liệu trước (dùng admin).
// Cuối kịch bản đăng nhập admin bằng API lần nữa (một phiên mỗi tài khoản) → trình duyệt bị đẩy ra, màn đăng nhập báo lý do.
const { chromium } = require('playwright');
(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1500, height: 950 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  let kicked = false;   // sau khi bị đăng nhập nơi khác, 401 là đúng
  p.on('response', (r) => { if (r.status() >= 400 && !(kicked && r.status() === 401)) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.goto(E + '/#/sys/login-sessions'); await p.waitForTimeout(1500);
  const g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('admin') && g.includes('Đang online') && g.includes('(phiên này)'), 'đang hoạt động: phiên admin hiện tại online');
  await p.screenshot({ path: 'erp/erp-225-active.png' });
  await p.locator('[data-testid=ls-tab-history]').click(); await p.waitForTimeout(1200);
  say((await p.locator('.dg-table tbody tr').count()) > 0, 'lịch sử đăng nhập có dòng');
  await p.locator('[data-testid=ls-tab-failures]').click(); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/erp-225-failures.png' });
  await p.locator('[data-testid=ls-tab-policy]').click(); await p.waitForTimeout(800);
  const f = flat(await p.locator('[data-testid=lp-form]').innerText());
  say(f.includes('Mỗi tài khoản chỉ một phiên') && (await p.locator('[data-testid=lp-max_failed]').inputValue()) === '5', 'chính sách: một phiên, khoá sau 5 lần sai');
  await p.screenshot({ path: 'erp/erp-225-policy.png' });

  await p.locator('[data-testid=user-menu]').click();
  await p.waitForTimeout(300);
  if (await p.locator('[data-testid=my-sessions]').count()) {
    await p.locator('[data-testid=my-sessions]').click(); await p.waitForTimeout(1000);
    const d = flat(await p.locator('.dlg').last().innerText());
    say(d.includes('Phiên đăng nhập của tôi') && d.includes('(phiên này)'), 'hộp phiên của tôi');
    await p.screenshot({ path: 'erp/erp-225-mine.png' });
    await p.locator('.dlg').last().locator('button', { hasText: 'Đóng' }).click();
  } else say(false, 'không mở được menu tài khoản');

  // Đăng nhập admin ở "nơi khác" (API) → phiên trình duyệt kết thúc, thao tác tiếp theo đưa về màn đăng nhập kèm lý do.
  await fetch('http://localhost:5190/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ username: 'admin', password: 'Admin@123' }) });
  kicked = true;
  await p.waitForTimeout(16000);   // bộ nhớ đệm kiểm phiên 15 giây
  await p.locator('[data-testid=ls-tab-active]').click(); await p.waitForTimeout(1500);
  const n = await p.locator('[data-testid=login-notice]').count() ? flat(await p.locator('[data-testid=login-notice]').innerText()) : '';
  say(n.includes('nơi khác'), 'bị đăng nhập nơi khác: màn đăng nhập báo lý do');
  await p.screenshot({ path: 'erp/erp-225-kicked.png' });

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
