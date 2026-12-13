// Kiểm tra SSO OpenID Connect (190) trên trình duyệt: Phiên đăng nhập › SSO (Redirect URI, thêm nhà cung cấp, kiểm tra cấu hình), trang đăng nhập có nút
// "Đăng nhập bằng …", bấm → nhà cung cấp giả (fake_oidc.py cổng 3902) → quay về và vào phần mềm; người dùng huỷ → trang đăng nhập báo lỗi.
// Tài khoản thử tạo bằng SQL; cuối kịch bản xoá nhà cung cấp, tài khoản, nhật ký.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const fs = require('fs');
const path = require('path');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const PORT = 3902;
const CTRL = 'C:/temp/uicheck/fake_oidc_ui234.json';
const LOG = 'C:/temp/uicheck/fake_oidc_ui234.jsonl';
const ctrl = (mode) => fs.writeFileSync(CTRL, JSON.stringify({ client_id: 'ui234', client_secret: 'Ui234-secret',
  claims: { sub: 'ui-sub-1', email: 'ui234@lotus.test', email_verified: true }, mode }));

(async () => {
  ctrl(null);
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_oidc.py'), String(PORT), CTRL, LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const failFrom = Number(sql('select coalesce(max(id), 0) from login_failures'));
  const uid = Number(sql("insert into users(username, full_name, email, password_hash, is_admin, is_active, role_id) "
    + "values ('ui234', 'SSO Tester', 'ui234@lotus.test', 'x', false, true, (select min(id) from roles)) returning id").split('\n')[0]);
  sql(`insert into user_companies(user_id, company_id) values (${uid}, 1)`);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/auth/sso/complete') && !(r.status() === 400 && r.url().endsWith('/admin/login-security/sso'))) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    say(!(await p.locator('[data-testid=sso-buttons]').count()), 'chưa có nhà cung cấp: không có nút SSO');
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.goto(E + '/#/sys/login-sessions'); await p.waitForTimeout(800);
    await p.locator('[data-testid=ls-tab-sso]').click(); await p.waitForTimeout(1000);
    say((await p.locator('[data-testid=sso-redirect]').innerText()) === E + '/api/auth/sso/callback', 'Redirect URI theo địa chỉ trang');
    say(await p.locator('[data-testid=sso-base-warn]').isVisible(), 'nhắc đặt App__PublicBaseUrl');

    await p.locator('[data-testid=sso-add]').click();
    await p.selectOption('[data-testid=sso-f-kind]', 'oidc');
    await p.fill('[data-testid=sso-f-name]', 'Lotus ID');
    await p.fill('[data-testid=sso-f-authority]', `http://127.0.0.1:${PORT}`);
    await p.fill('[data-testid=sso-f-client_id]', 'ui234');
    await p.fill('[data-testid=sso-f-allowed_domains]', 'lotus.test');
    await p.locator('[data-testid=sso-save]').click(); await p.waitForTimeout(800);
    say(flat(await p.locator('body').innerText()).includes('Bật đăng nhập cần Client secret'), 'bật mà thiếu secret → báo lỗi');
    await p.fill('[data-testid=sso-f-client_secret]', 'Ui234-secret');
    await p.locator('[data-testid=sso-save]').click(); await p.waitForTimeout(1000);
    const pid = Number(sql("select id from sso_providers where name = 'Lotus ID'"));
    say(pid > 0 && !sql(`select client_secret_enc from sso_providers where id = ${pid}`).includes('Ui234-secret'), 'đã lưu, secret mã hoá');
    await p.locator(`[data-testid=sso-test-btn-${pid}]`).click(); await p.waitForTimeout(1000);
    say(flat(await p.locator(`[data-testid=sso-test-${pid}]`).innerText()).includes('Đọc được cấu hình OpenID'), 'kiểm tra cấu hình OpenID');
    await p.screenshot({ path: 'erp/erp-234-sso-admin.png', fullPage: true });

    // Trình duyệt khác (chưa đăng nhập): bấm nút SSO.
    const ctx2 = await browser.newContext({ viewport: { width: 1300, height: 860 } });
    const q = await ctx2.newPage();
    q.on('pageerror', (e) => errs.push('pageerror2: ' + e.message));
    await q.goto(E); await q.waitForTimeout(1000);
    say((await q.locator(`[data-testid=sso-${pid}]`).innerText()).includes('Đăng nhập bằng Lotus ID'), 'trang đăng nhập có nút "Đăng nhập bằng Lotus ID"');
    await q.screenshot({ path: 'erp/erp-234-sso-login.png' });
    await q.locator(`[data-testid=sso-${pid}]`).click();
    await q.waitForTimeout(2500);
    const top = flat(await q.locator('body').innerText());
    say(top.includes('ui234') || top.includes('SSO Tester'), 'quay về và vào phần mềm bằng tài khoản ui234');
    say(!q.url().includes('ticket='), 'địa chỉ trang không còn mã: ' + q.url());
    say(sql(`select method from login_sessions where user_id = ${uid} order by id desc limit 1`) === 'sso', 'phiên ghi sso');

    // Người dùng huỷ ở nhà cung cấp.
    ctrl('deny');
    const ctx3 = await browser.newContext();
    const r = await ctx3.newPage();
    await r.goto(E); await r.waitForTimeout(1000);
    await r.locator(`[data-testid=sso-${pid}]`).click(); await r.waitForTimeout(2000);
    say(flat(await r.locator('.form-error').innerText()).includes('Bạn đã huỷ đăng nhập'), 'huỷ ở nhà cung cấp → trang đăng nhập báo');

    await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ls-tab-sso]').click(); await p.waitForTimeout(1000);
    say((await p.locator('[data-testid=sso-links]').innerText()).includes('ui234'), 'danh sách tài khoản đã gắn');
  } finally {
    sql("delete from sso_providers where name = 'Lotus ID'; delete from sso_tickets; "
      + `delete from login_sessions where user_id = ${uid}; delete from login_failures where id > ${failFrom}; `
      + `delete from audit_log where id > ${auditFrom} and (entity in ('sso_provider', 'auth') or user_id = ${uid}); `
      + `delete from user_companies where user_id = ${uid}; delete from users where id = ${uid}`);
    console.log('dọn:', sql('select count(*) from sso_providers'), sql('select count(*) from users'));
    srv.kill();
    for (const f of [CTRL, LOG]) if (fs.existsSync(f)) fs.unlinkSync(f);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
