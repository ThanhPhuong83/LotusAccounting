// Passkey (216) qua giao diện, dùng thiết bị xác thực ảo của Chromium (CDP WebAuthn — vân tay giả luôn đúng):
// quản trị bật passkey (tab Phiên đăng nhập › Passkey), người dùng t257ui thêm passkey ở menu tài khoản › Passkey, đăng xuất,
// trang đăng nhập có nút "Đăng nhập bằng passkey" → vào không cần mật khẩu; quản trị thấy và thu hồi passkey.
// Tự tạo vai trò T257UI + người dùng t257ui; cuối kịch bản xoá chúng và trả cấu hình passkey về mặc định (tắt).
// Chạy: node erp-257-shot.js
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const API = 'http://localhost:5190/api';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const call = async (method, path, body, token) => {
  const r = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) },
    body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (!r.ok) throw new Error(`${method} ${path} → ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
};

(async () => {
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const clFrom = Number(sql('select coalesce(max(id), 0) from change_log'));
  const failFrom = Number(sql('select coalesce(max(id), 0) from login_failures'));
  const chFrom = Number(sql('select coalesce(max(id), 0) from passkey_challenges'));
  const A = (await call('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
  let role = null, uid = null;
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    role = (await call('POST', '/roles', { code: 'T257UI', name: 'Thu passkey UI', permissions: ['voucher.view'] }, A)).id;
    uid = (await call('POST', '/users', { must_change_password: false, username: 't257ui', full_name: 'Người thử Passkey', email: null, password: 'Erp@pass1',
      role_id: role, is_admin: false, is_active: true, company_ids: [1] }, A)).id;

    // Quản trị bật passkey trên giao diện.
    const ad = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    ad.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    await ad.goto(E);
    await ad.fill('input[autocomplete=username]', 'admin'); await ad.fill('input[type=password]', 'Admin@123'); await ad.keyboard.press('Enter');
    await ad.waitForTimeout(1500);
    await ad.goto(E + '/#/sys/login-sessions'); await ad.waitForTimeout(800);
    await ad.locator('[data-testid=ls-tab-passkey]').click(); await ad.waitForTimeout(1000);
    say((await ad.locator('[data-testid=pka-rp]').inputValue()) === 'localhost' && (await ad.locator('[data-testid=pka-origins]').inputValue()) === E,
      'gợi ý RP ID + địa chỉ trang theo trang đang mở');
    say(await ad.locator('[data-testid=pka-mfa]').isChecked(), 'mặc định: passkey tính là đã qua 2 lớp');
    await ad.locator('[data-testid=pka-enabled]').check();
    await ad.locator('[data-testid=pka-save]').click(); await ad.waitForTimeout(1000);
    say(sql('select enabled::text || rp_id || array_to_string(origins, \',\') from passkey_settings') === 'truelocalhost' + E, 'đã lưu: bật, RP ID, địa chỉ trang');

    // Người dùng thêm passkey (thiết bị ảo có xác minh người dùng).
    const ctx = await browser.newContext({ viewport: { width: 1400, height: 950 } });
    const p = await ctx.newPage();
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/api/todo')) errs.push(r.status() + ' ' + r.url()); });
    const cdp = await ctx.newCDPSession(p);
    await cdp.send('WebAuthn.enable');
    const { authenticatorId } = await cdp.send('WebAuthn.addVirtualAuthenticator', {
      options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true },
    });
    await p.goto(E); await p.waitForTimeout(800);
    say(await p.locator('[data-testid=login-passkey]').isVisible(), 'trang đăng nhập có nút "Đăng nhập bằng passkey"');
    await p.screenshot({ path: 'erp/erp-257-login.png' });
    await p.fill('input[autocomplete=username]', 't257ui'); await p.fill('input[type=password]', 'Erp@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.locator('[data-testid=user-menu]').click(); await p.waitForTimeout(300);
    await p.locator('[data-testid=my-passkeys-open]').click(); await p.waitForTimeout(800);
    say((await p.locator('[data-testid=pk-list]').innerText()).includes('Chưa có passkey'), 'hộp Passkey: chưa có');
    say(await p.locator('[data-testid=pk-add]').isDisabled(), 'chưa đặt tên → nút thêm tắt');
    await p.fill('[data-testid=pk-name]', 'Laptop thử');
    await p.locator('[data-testid=pk-add]').click(); await p.waitForTimeout(1500);
    say((await p.locator('[data-testid=pk-row]').count()) === 1 && (await p.locator('[data-testid=pk-row]').innerText()).includes('Laptop thử'), 'đã thêm passkey');
    const creds = (await cdp.send('WebAuthn.getCredentials', { authenticatorId })).credentials;
    say(creds.length === 1 && creds[0].isResidentCredential && creds[0].rpId === 'localhost', 'thiết bị giữ passkey có thể phát hiện cho localhost');
    say(sql(`select count(*) from user_passkeys where user_id = ${uid} and alg = -7`) === '1', 'máy chủ lưu khoá ES256');
    await p.screenshot({ path: 'erp/erp-257-my-passkeys.png' });

    // Đăng xuất → đăng nhập bằng passkey.
    await p.keyboard.press('Escape');
    await p.evaluate(() => localStorage.removeItem('erp.session')); await p.goto(E); await p.reload(); await p.waitForTimeout(1000);
    await p.locator('[data-testid=login-passkey]').click(); await p.waitForTimeout(2000);
    say((await p.locator('[data-testid=user-menu]').count()) > 0 && (await p.locator('[data-testid=user-menu]').innerText()).includes('t257ui'), 'đăng nhập bằng passkey → vào không cần mật khẩu');
    say(sql(`select method from login_sessions where user_id = ${uid} order by id desc limit 1`) === 'passkey', 'phiên ghi cách đăng nhập passkey');
    const cnt = (await cdp.send('WebAuthn.getCredentials', { authenticatorId })).credentials[0].signCount;
    say(sql(`select sign_count from user_passkeys where user_id = ${uid}`) === String(cnt), 'bộ đếm chữ ký khớp thiết bị (' + cnt + ')');

    // Quản trị xem + thu hồi.
    await ad.reload(); await ad.waitForTimeout(1000);
    await ad.locator('[data-testid=ls-tab-passkey]').click(); await ad.waitForTimeout(1000);
    say((await ad.locator('[data-testid=pka-row]').innerText()).includes('t257ui'), 'quản trị thấy passkey của t257ui');
    await ad.screenshot({ path: 'erp/erp-257-admin.png', fullPage: true });
    await ad.locator('[data-testid=pka-revoke]').click();
    await ad.locator('.dlg button', { hasText: 'Thu hồi' }).last().click(); await ad.waitForTimeout(1000);
    say((await ad.locator('[data-testid=pka-row]').count()) === 0, 'thu hồi passkey');
    await ad.locator('[data-testid=ls-tab-history]').click(); await ad.waitForTimeout(1200);
    say((await ad.locator('body').innerText()).includes('Passkey'), 'lịch sử đăng nhập hiện cách "Passkey"');

    // Passkey đã thu hồi không vào được nữa.
    await p.evaluate(() => localStorage.removeItem('erp.session')); await p.goto(E); await p.reload(); await p.waitForTimeout(1000);
    const before = errs.length;
    await p.locator('[data-testid=login-passkey]').click(); await p.waitForTimeout(1800);
    say((await p.locator('.form-error').innerText()).includes('không còn trên hệ thống'), 'passkey đã thu hồi → báo lỗi trên trang đăng nhập');
    errs.splice(before);   // 401 mong đợi
    await ctx.close();
  } catch (e) {
    say(false, 'lỗi: ' + e.message);
  } finally {
    sql("update passkey_settings set enabled = false, rp_id = null, rp_name = null, origins = '{}', counts_as_mfa = true, fresh_minutes = 15, updated_at = null, updated_by = null where id = 1");
    if (uid) sql(`delete from login_sessions where user_id = ${uid}; delete from mfa_challenges where user_id = ${uid}; `
      + `delete from audit_log where user_id = ${uid} or (entity in ('user', 'auth') and entity_id = '${uid}'); delete from users where id = ${uid}`);
    if (role) sql(`delete from audit_log where entity = 'role' and entity_id = '${role}'; delete from roles where id = ${role}`);
    sql(`delete from audit_log where id > ${auditFrom} and (entity = 'passkey_settings' or (action = 'login_failed' and detail like '(passkey)%'))`);
    sql(`delete from change_log where id > ${clFrom} and (table_name = 'passkey_settings' or (table_name = 'users' and row_id = '${uid}') `
      + `or (table_name = 'user_companies' and split_part(row_id, ',', 1) = '${uid}') or (table_name = 'roles' and row_id = '${role}'))`);
    sql(`delete from login_failures where id > ${failFrom}; delete from passkey_challenges where id > ${chFrom}`);
    console.log('dọn:', sql('select enabled from passkey_settings'), sql('select count(*) from user_passkeys'), sql("select count(*) from users where username = 't257ui'"));
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();
