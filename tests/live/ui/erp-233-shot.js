// Kiểm tra Phiên đăng nhập › LDAP / AD (189): nhập cấu hình (cảnh báo không SSL), lưu mật khẩu bind (không hiện lại, ô "giữ mật khẩu đã lưu"),
// kiểm tra kết nối + tìm thử, đồng bộ xem danh sách. Chạy máy chủ LDAP giả cổng 3900; cuối kịch bản đặt lại ldap_settings bằng SQL.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const fs = require('fs');
const path = require('path');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const PORT = 3900;
const BASE = 'dc=lotus,dc=test';
const SVC = 'cn=svc-erp,ou=service,' + BASE;
const DIRF = 'C:/temp/uicheck/fake_ldap_ui233.json';
const LOG = 'C:/temp/uicheck/fake_ldap_ui233.jsonl';
const entry = (cn, sam, mail, uac = 512) => ({ dn: `cn=${cn},ou=staff,${BASE}`, password: 'Ad@pass1',
  attrs: { objectClass: ['top', 'person', 'user'], cn, displayName: cn, sAMAccountName: sam, mail, userAccountControl: String(uac) } });

(async () => {
  fs.writeFileSync(DIRF, JSON.stringify({ base: BASE, service: { dn: SVC, password: 'Svc@pass1' }, entries: [
    entry('Quản trị', 'admin', 'admin@lotus.test'), entry('Kế toán X', 'ketoan.x', 'kx@lotus.test', 514), entry('Nhân viên Y', 'nhanvien.y', 'ny@lotus.test')] }));
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_ldap.py'), String(PORT), DIRF, LOG], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 1100 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.goto(E + '/#/sys/login-sessions'); await p.waitForTimeout(800);
    await p.locator('[data-testid=ls-tab-ldap]').click(); await p.waitForTimeout(1000);
    say(await p.locator('[data-testid=ldap-form]').isVisible(), 'mở tab LDAP / AD');
    say((await p.locator('[data-testid=ldap-user_filter]').getAttribute('placeholder')).includes('sAMAccountName={0}'), 'bộ lọc mặc định hiện ở gợi ý');

    await p.locator('[data-testid=ldap-enabled]').check();
    await p.fill('[data-testid=ldap-host]', '127.0.0.1');
    await p.fill('[data-testid=ldap-port]', String(PORT));
    await p.fill('[data-testid=ldap-base_dn]', BASE);
    await p.fill('[data-testid=ldap-bind_dn]', SVC);
    await p.fill('[data-testid=ldap-bind_password]', 'Svc@pass1');
    say(await p.locator('[data-testid=ldap-plain-warn]').isVisible(), 'cảnh báo khi không dùng SSL');
    await p.locator('[data-testid=ldap-ssl]').check();
    say((await p.locator('[data-testid=ldap-port]').inputValue()) === String(PORT) && !(await p.locator('[data-testid=ldap-plain-warn]').isVisible()), 'bật SSL: cổng tự chọn giữ nguyên, hết cảnh báo');
    await p.locator('[data-testid=ldap-ssl]').uncheck();
    await p.locator('[data-testid=ldap-save]').click(); await p.waitForTimeout(1000);
    say(sql('select enabled::text || coalesce(host, \'\') || port || (bind_password_enc is not null)::text from ldap_settings') === `true127.0.0.1${PORT}true`, 'đã lưu, mật khẩu bind mã hoá');
    say((await p.locator('[data-testid=ldap-bind_password]').inputValue()) === ''
      && (await p.locator('[data-testid=ldap-bind_password]').getAttribute('placeholder')).includes('giữ mật khẩu'), 'không hiện lại mật khẩu bind');

    await p.fill('[data-testid=ldap-test-user]', 'admin');
    await p.locator('[data-testid=ldap-test]').click(); await p.waitForTimeout(800);
    const tr = flat(await p.locator('[data-testid=ldap-test-result]').innerText());
    say(tr.includes('admin@lotus.test') && tr.includes(`cn=Quản trị,ou=staff,${BASE}`), `tìm thử: ${tr.slice(0, 140)}`);

    await p.locator('[data-testid=ldap-sync]').click(); await p.waitForTimeout(800);
    const sm = flat(await p.locator('[data-testid=ldap-sync-summary]').innerText());
    say(sm.startsWith('3 người') && sm.includes('khớp tài khoản ERP 1') && sm.includes('cần khoá 0'), `đồng bộ: ${sm}`);
    say(await p.locator('[data-testid=ldap-sync-apply]').isDisabled(), 'không có gì cần khoá → nút khoá tắt');
    await p.screenshot({ path: 'erp/erp-233-ldap.png', fullPage: true });

    await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ls-tab-ldap]').click(); await p.waitForTimeout(1000);
    say(await p.locator('[data-testid=ldap-enabled]').isChecked() && (await p.locator('[data-testid=ldap-base_dn]').inputValue()) === BASE, 'mở lại: còn phiên, cấu hình đã lưu');
  } finally {
    sql("update ldap_settings set enabled = false, host = null, port = 389, use_ssl = false, bind_dn = null, bind_password_enc = null, base_dn = null, "
      + "user_filter = null, username_attr = null, email_attr = null, match_by = 'username', allow_local_fallback = false, updated_at = null, updated_by = null, last_sync_at = null where id = 1; "
      + `delete from audit_log where id > ${auditFrom} and entity = 'ldap_settings'`);
    console.log('dọn:', sql('select enabled from ldap_settings'));
    srv.kill();
    for (const f of [DIRF, LOG]) if (fs.existsSync(f)) fs.unlinkSync(f);
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
