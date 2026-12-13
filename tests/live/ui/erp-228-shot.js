// Kiểm tra giao diện chính sách mật khẩu (184): tab Mật khẩu (chính sách + tình trạng tài khoản), hộp thêm người dùng (ô "bắt đổi" theo chính sách,
// quy tắc dưới ô mật khẩu), bước "Đặt mật khẩu mới" khi đăng nhập, thanh nhắc sắp hết hạn + hộp đổi mật khẩu có danh sách điều kiện.
// Kịch bản tự tạo tài khoản t228ui; cuối cùng trả chính sách mặc định + xoá tài khoản.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const API = 'http://localhost:5190/api';
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const DEFAULT = { min_length: 8, require_letter: true, require_upper: false, require_lower: false, require_digit: true, require_special: false,
  expire_days: 0, remind_days: 7, history: 0, block_common: false, force_change: true };
async function api(method, p, body, token) {
  const r = await fetch(API + p, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${p} -> ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  let A = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
  const rid = (await api('GET', '/roles', null, A)).find((r) => !r.permissions.includes('sys.admin')).id;
  // Không gửi cờ: theo chính sách → phải đổi ở lần đăng nhập đầu.
  const uid = (await api('POST', '/users', { username: 't228ui', full_name: 'Le Van Mat Khau', email: null, password: 'tam228abcd', role_id: rid, is_admin: false, is_active: true, company_ids: [1] }, A)).id;

  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const page = async () => {
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 900 } });
    const p = await ctx.newPage();
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !(p.allow400 && r.status() === 400)) errs.push(r.status() + ' ' + r.url()); });
    return p;
  };
  const loginUi = async (p, u, pw) => {
    await p.goto(E);
    await p.fill('input[autocomplete=username]', u); await p.fill('input[type=password]', pw); await p.keyboard.press('Enter');
  };
  try {
    // 1. Quản trị: chính sách mật khẩu.
    const a = await page();
    await loginUi(a, 'admin', 'Admin@123');
    await a.waitForSelector('.crumb', { timeout: 8000 });
    A = await a.evaluate(() => JSON.parse(localStorage.getItem('erp.session')).token);
    await a.goto(E + '/#/sys/login-sessions'); await a.waitForTimeout(800);
    await a.locator('[data-testid=ls-tab-password]').click(); await a.waitForTimeout(800);
    await a.locator('[data-testid=pw-view-policy]').click(); await a.waitForTimeout(800);
    say(flat(await a.locator('[data-testid=pp-rules]').innerText()).includes('Tối thiểu 8 ký tự, gồm chữ và số.'), 'chính sách mặc định: 8 ký tự, chữ và số');
    await a.fill('[data-testid=pp-min_length]', '12');
    await a.fill('[data-testid=pp-expire_days]', '30');
    await a.fill('[data-testid=pp-history]', '3');
    for (const k of ['require_upper', 'require_lower', 'require_special', 'block_common']) await a.locator(`[data-testid=pp-${k}]`).check();
    await a.locator('[data-testid=pp-save]').click(); await a.waitForTimeout(1000);
    const rules = flat(await a.locator('[data-testid=pp-rules]').innerText());
    say(rules.includes('Tối thiểu 12 ký tự, gồm chữ hoa, chữ thường, số và ký tự đặc biệt.') && rules.includes('Không trùng 3 mật khẩu gần nhất')
      && rules.includes('Đổi mật khẩu sau mỗi 30 ngày'), 'lưu chính sách: ' + rules);
    await a.screenshot({ path: 'erp/erp-228-policy.png' });

    // 2. Hộp thêm người dùng: quy tắc dưới ô mật khẩu, ô "bắt đổi" bật theo chính sách.
    await a.goto(E + '/#/sys/users'); await a.waitForTimeout(1000);
    await a.locator('.toolbar .btn-primary', { hasText: 'Thêm' }).click(); await a.waitForTimeout(1200);
    const dlg = a.locator('.dlg');
    say(flat(await dlg.innerText()).includes('Tối thiểu 12 ký tự'), 'hộp thêm người dùng: hiện quy tắc mật khẩu');
    say(await dlg.locator('label', { hasText: 'Bắt đổi mật khẩu ở lần đăng nhập tới' }).locator('input').isChecked(), 'ô "bắt đổi mật khẩu" bật sẵn theo chính sách');
    await a.screenshot({ path: 'erp/erp-228-user-dialog.png' });
    await dlg.locator('button', { hasText: 'Huỷ' }).click();

    // 3. Người dùng đăng nhập lần đầu: phải đặt mật khẩu mới.
    const u = await page();
    await loginUi(u, 't228ui', 'tam228abcd');
    await u.waitForSelector('[data-testid=pw-change-step]', { timeout: 8000 });
    say(flat(await u.locator('[data-testid=pw-change-step]').innerText()).includes('phải đổi mật khẩu trước khi vào'), 'đăng nhập: bước đặt mật khẩu mới');
    await u.fill('[data-testid=pw-new]', 'ngan2026');
    await u.fill('[data-testid=pw-again]', 'ngan2026');
    const checks = flat(await u.locator('[data-testid=pw-checks]').innerText());
    say(checks.includes('Tối thiểu 12 ký tự') && checks.includes('Có chữ hoa') && await u.locator('[data-testid=pw-checks] li.ok').count() === 3,
      'danh sách điều kiện: đạt chữ thường, chữ số, nhập lại khớp');
    await u.screenshot({ path: 'erp/erp-228-login-change.png' });
    u.allow400 = true;
    await u.fill('[data-testid=pw-new]', 'Password@2026!'); await u.fill('[data-testid=pw-again]', 'Password@2026!');
    await u.locator('[data-testid=pw-change-save]').click(); await u.waitForTimeout(1000);
    say(flat(await u.locator('.form-error').innerText()).includes('phổ biến'), 'máy chủ chặn mật khẩu phổ biến');
    u.allow400 = false;
    await u.fill('[data-testid=pw-new]', 'Sen-Hong-228-A'); await u.fill('[data-testid=pw-again]', 'Sen-Hong-228-A');
    await u.locator('[data-testid=pw-change-save]').click();
    await u.waitForSelector('.crumb', { timeout: 8000 });
    say((await u.locator('[data-testid=pw-banner]').count()) === 0, 'đổi xong: vào phần mềm, không có thanh nhắc');

    // 4. Sắp hết hạn: thanh nhắc + hộp đổi mật khẩu.
    sql(`update users set password_changed_at = now() - interval '26 days' where id = ${uid}`);
    const u2 = await page();
    await loginUi(u2, 't228ui', 'Sen-Hong-228-A');
    await u2.waitForSelector('[data-testid=pw-banner]', { timeout: 8000 });
    say(flat(await u2.locator('[data-testid=pw-banner]').innerText()).includes('Mật khẩu sẽ hết hạn sau 4 ngày'), 'thanh nhắc: sắp hết hạn sau 4 ngày');
    await u2.screenshot({ path: 'erp/erp-228-banner.png' });
    await u2.locator('[data-testid=pw-banner-change]').click(); await u2.waitForTimeout(800);
    await u2.fill('[data-testid=pw-current]', 'Sen-Hong-228-A');
    await u2.fill('[data-testid=pw-new]', 'Lua-Vang-228-B');
    await u2.fill('[data-testid=pw-again]', 'Lua-Vang-228-B');
    say(await u2.locator('[data-testid=pw-checks] li.ok').count() === 6, 'hộp đổi mật khẩu: đạt đủ 6 điều kiện');
    await u2.screenshot({ path: 'erp/erp-228-change-dialog.png' });
    await u2.locator('[data-testid=pw-save]').click(); await u2.waitForTimeout(1200);
    say((await u2.locator('[data-testid=pw-banner]').count()) === 0, 'đổi mật khẩu xong: thanh nhắc biến mất');

    // 5. Quản trị: tình trạng tài khoản.
    sql(`update users set password_changed_at = now() - interval '40 days' where id = ${uid}`);
    await a.goto(E + '/#/sys/login-sessions'); await a.waitForTimeout(800);
    await a.locator('[data-testid=ls-tab-password]').click(); await a.waitForTimeout(1200);
    const grid = flat(await a.locator('[data-testid=pw-admin]').innerText());
    say(grid.includes('t228ui') && grid.includes('Đã hết hạn'), 'tình trạng tài khoản: t228ui đã hết hạn');
    await a.screenshot({ path: 'erp/erp-228-users.png' });
  } finally {
    const A2 = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
    await api('PUT', '/admin/login-security/password-policy', DEFAULT, A2).catch((e) => console.log('restore', e.message));
    sql(`delete from login_sessions where user_id = ${uid}; delete from login_failures where user_id = ${uid}; delete from audit_log where user_id = ${uid} or (entity in ('user', 'auth') and entity_id = '${uid}') or entity = 'password_policy' and at > now() - interval '1 hour'; delete from users where id = ${uid}`);
    console.log('dọn:', sql('select pw_min_length||\'/\'||pw_expire_days||\'/\'||pw_history||\'/\'||pw_block_common from login_policy'), sql('select count(*) from users'));
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
