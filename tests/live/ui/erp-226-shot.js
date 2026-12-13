// Kiểm tra giao diện xác thực 2 lớp (182): bước cài ứng dụng ngay khi đăng nhập (QR), mã khôi phục, hộp "Xác thực 2 lớp" của tôi,
// đăng nhập lại bằng mã ứng dụng + tin cậy thiết bị, màn quản trị (tài khoản / chính sách). Kịch bản tự tạo tài khoản thử, cuối cùng trả chính sách + xoá tài khoản.
const { chromium } = require('playwright');
const crypto = require('crypto');
const { execFileSync } = require('child_process');
const API = 'http://localhost:5190/api';
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const DEFAULT_MFA = { mode: 'off', role_ids: [], admins: true, allow_totp: true, allow_email: true, trusted_days: 30, mail_company_id: null };

function totp(secret, offset = 0) {
  const alpha = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const ch of secret.replace(/=+$/, '')) bits += alpha.indexOf(ch).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((b) => parseInt(b, 2)));
  const step = Math.floor(Date.now() / 1000 / 30) + offset;
  const msg = Buffer.alloc(8);
  msg.writeBigUInt64BE(BigInt(step));
  const h = crypto.createHmac('sha1', key).update(msg).digest();
  const o = h[h.length - 1] & 15;
  return String((h.readUInt32BE(o) & 0x7fffffff) % 1000000).padStart(6, '0');
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function safeTotp(secret) {
  if (Math.floor(Date.now() / 1000) % 30 > 25) await sleep(5000);
  return totp(secret);
}
async function api(method, path, body, token) {
  const r = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: 'Bearer ' + token } : {}) }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${path} -> ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

(async () => {
  const A = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
  const roles = await api('GET', '/roles', null, A);
  const rid = roles.find((r) => !r.permissions.includes('sys.admin')).id;
  const uid = (await api('POST', '/users', { must_change_password: false, username: 't226ui', full_name: 'Tran Thi Hai Lop', email: null, password: 'T226@ui1', role_id: rid, is_admin: false, is_active: true, company_ids: [1] }, A)).id;
  await api('PUT', '/admin/login-security/mfa-policy', { ...DEFAULT_MFA, mode: 'roles', role_ids: [rid], admins: false, allow_email: false }, A);

  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 900 } });
    const p = await ctx.newPage();
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    let expect400 = false;
    p.on('response', (r) => { if (r.status() >= 400 && !(expect400 && r.status() === 400)) errs.push(r.status() + ' ' + r.url()); });

    // 1. Bắt buộc, chưa cài: bước đăng nhập hiện QR.
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 't226ui'); await p.fill('input[type=password]', 'T226@ui1'); await p.keyboard.press('Enter');
    await p.waitForSelector('[data-testid=mfa-enroll] img', { timeout: 8000 });
    const t1 = flat(await p.locator('[data-testid=mfa-step]').innerText());
    say(t1.includes('Xác thực 2 lớp') && t1.includes('phải bật xác thực 2 lớp') && t1.includes('Tin cậy thiết bị này 30 ngày'), 'bước đăng nhập: phải cài, có QR, có tin cậy thiết bị');
    const secret = (await p.locator('[data-testid=mfa-enroll] code').innerText()).trim();
    say(/^[A-Z2-7]{32}$/.test(secret), 'khoá nhập tay hiển thị');
    await p.screenshot({ path: 'erp/erp-226-enroll.png' });
    expect400 = true;
    await p.fill('[data-testid=mfa-code]', totp(secret) === '000000' ? '111111' : '000000');
    await p.locator('[data-testid=mfa-verify]').click(); await p.waitForTimeout(800);
    say(flat(await p.locator('.form-error').innerText()).includes('Còn 4 lần'), 'mã sai: báo còn 4 lần');
    expect400 = false;
    await p.fill('[data-testid=mfa-code]', await safeTotp(secret));
    await p.locator('[data-testid=mfa-verify]').click();
    await p.waitForSelector('[data-testid=mfa-recovery]', { timeout: 8000 });
    say((await p.locator('.mfa-codes code').count()) === 10, 'hiện 10 mã khôi phục');
    await p.screenshot({ path: 'erp/erp-226-recovery.png' });
    await p.locator('[data-testid=mfa-recovery-ok]').click(); await p.waitForTimeout(1500);
    say(await p.locator('[data-testid=user-menu]').count() > 0, 'vào phần mềm sau khi lưu mã');

    // 2. Hộp "Xác thực 2 lớp" của tôi.
    await p.locator('[data-testid=user-menu]').click(); await p.waitForTimeout(300);
    await p.locator('[data-testid=my-mfa-open]').click(); await p.waitForTimeout(2500);
    const d = flat(await p.locator('[data-testid=my-mfa]').innerText());
    say(d.includes('Bắt buộc theo vai trò') && d.includes('đã cài ứng dụng xác thực') && d.includes('còn 10 mã khôi phục'), 'hộp của tôi: đã cài, còn 10 mã');
    say((await p.locator('[data-testid=my-mfa-disable]').count()) === 0, 'bắt buộc: không có nút tắt');
    await p.screenshot({ path: 'erp/erp-226-mine.png' });
    await p.locator('.dlg').last().locator('button', { hasText: 'Đóng' }).last().click();

    // 3. Đăng xuất, đăng nhập lại: nhập mã ứng dụng + tin cậy thiết bị; lần sau không hỏi mã.
    await p.locator('[data-testid=user-menu]').click(); await p.waitForTimeout(300);
    await p.locator('.top-menu-item', { hasText: 'Đăng xuất' }).click(); await p.waitForTimeout(1000);
    await p.fill('input[autocomplete=username]', 't226ui'); await p.fill('input[type=password]', 'T226@ui1'); await p.keyboard.press('Enter');
    await p.waitForSelector('[data-testid=mfa-step]', { timeout: 8000 });
    const t2 = flat(await p.locator('[data-testid=mfa-step]').innerText());
    say(t2.includes('Ứng dụng xác thực') && t2.includes('Mã khôi phục') && !t2.includes('Cài ứng dụng'), 'đã cài: chọn ứng dụng / mã khôi phục');
    await p.locator('[data-testid=mfa-trust]').check();
    await p.screenshot({ path: 'erp/erp-226-totp.png' });
    sql(`update user_mfa set last_step = 0 where user_id = ${uid}`);
    await p.fill('[data-testid=mfa-code]', await safeTotp(secret));
    await p.locator('[data-testid=mfa-verify]').click(); await p.waitForTimeout(1500);
    say(await p.locator('[data-testid=user-menu]').count() > 0, 'đăng nhập bằng mã ứng dụng');
    say(!!(await p.evaluate(() => localStorage.getItem('erp.mfaDevice.t226ui'))), 'trình duyệt giữ mã thiết bị tin cậy');
    await p.locator('[data-testid=user-menu]').click(); await p.waitForTimeout(300);
    await p.locator('.top-menu-item', { hasText: 'Đăng xuất' }).click(); await p.waitForTimeout(1000);
    await p.fill('input[autocomplete=username]', 't226ui'); await p.fill('input[type=password]', 'T226@ui1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    say(await p.locator('[data-testid=user-menu]').count() > 0 && (await p.locator('[data-testid=mfa-step]').count()) === 0, 'thiết bị tin cậy: không hỏi mã');
    await ctx.close();

    // 4. Quản trị: tab Xác thực 2 lớp.
    const ctx2 = await browser.newContext({ viewport: { width: 1500, height: 900 } });
    const q = await ctx2.newPage();
    q.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    q.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await q.goto(E);
    await q.fill('input[autocomplete=username]', 'admin'); await q.fill('input[type=password]', 'Admin@123'); await q.keyboard.press('Enter');
    await q.waitForTimeout(1500);
    await q.goto(E + '/#/sys/login-sessions'); await q.waitForTimeout(1200);
    await q.locator('[data-testid=ls-tab-history]').click(); await q.waitForTimeout(1200);
    const h = flat(await q.locator('.dg-table').first().innerText());
    say(h.includes('Mật khẩu + thiết bị tin cậy') && h.includes('Mật khẩu + ứng dụng xác thực') && h.includes('Mật khẩu + cài ứng dụng xác thực'), 'lịch sử: cách đăng nhập 2 lớp');
    await q.locator('[data-testid=ls-tab-mfa]').click(); await q.waitForTimeout(1200);
    const u = flat(await q.locator('.dg-table').first().innerText());
    say(u.includes('t226ui') && u.includes('Đã cài') && u.includes('Bắt buộc 2 lớp'), 'quản trị: tài khoản thử đã cài, bắt buộc');
    await q.screenshot({ path: 'erp/erp-226-admin-users.png' });
    await q.locator('[data-testid=mfa-view-policy]').click(); await q.waitForTimeout(1000);
    say(await q.locator('[data-testid=mfa-mode-roles]').isChecked(), 'chính sách: theo vai trò');
    await q.screenshot({ path: 'erp/erp-226-admin-policy.png', fullPage: true });
    await ctx2.close();
  } finally {
    // Trình duyệt đăng nhập admin đã kết thúc phiên API (một phiên mỗi tài khoản) → đăng nhập lại để trả chính sách.
    const A2 = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
    await api('PUT', '/admin/login-security/mfa-policy', DEFAULT_MFA, A2).catch((e) => console.log('restore', e.message));
    sql(`delete from login_failures where user_id = ${uid}; delete from audit_log where user_id = ${uid} or (entity in ('user', 'auth') and entity_id = '${uid}'); delete from users where id = ${uid}`);
    console.log('dọn:', sql('select count(*) from users'), sql('select mfa_mode from login_policy'));
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
