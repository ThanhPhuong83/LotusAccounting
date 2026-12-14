// Kiểm tra SAML 2.0 (217) trên trình duyệt: Phiên đăng nhập › SSO — hiện địa chỉ ACS, thêm nhà cung cấp loại SAML, điền nhanh từ metadata XML của IdP,
// lưu, kiểm tra cấu hình (chứng chỉ), liên kết metadata của phần mềm; trang đăng nhập có nút → IdP giả (fake_saml.py cổng 3958) tự gửi biểu mẫu về ACS
// → vào phần mềm; IdP ký bằng khoá khác → trang đăng nhập báo lỗi chữ ký.
// Tài khoản thử tạo bằng SQL; cuối kịch bản xoá nhà cung cấp, tài khoản, phiên, nhật ký do kịch bản tạo.
const { chromium } = require('playwright');
const { execFileSync, spawn } = require('child_process');
const fs = require('fs');
const path = require('path');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const PORT = 3958;
const IDP = `http://127.0.0.1:${PORT}`;
const WORK = 'C:/temp/uicheck/saml258';
const mode = (m) => fs.writeFileSync(path.join(WORK, 'mode.json'), JSON.stringify(m));

(async () => {
  fs.mkdirSync(WORK, { recursive: true });
  mode({});
  const srv = spawn('python', ['-I', path.join(__dirname, '..', 'fake_saml.py'), String(PORT), WORK], { stdio: ['ignore', 'pipe', 'inherit'] });
  await new Promise((r) => srv.stdout.once('data', r));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const failFrom = Number(sql('select coalesce(max(id), 0) from login_failures'));
  const clFrom = Number(sql('select coalesce(max(id), 0) from change_log'));
  const uid = Number(sql("insert into users(username, full_name, email, password_hash, is_admin, is_active, role_id) "
    + "values ('ui258', 'SAML Tester', 'ui258@lotus.test', 'x', false, true, (select min(id) from roles)) returning id").split('\n')[0]);
  sql(`insert into user_companies(user_id, company_id) values (${uid}, 1)`);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.goto(E + '/#/sys/login-sessions'); await p.waitForTimeout(800);
    await p.locator('[data-testid=ls-tab-sso]').click(); await p.waitForTimeout(1000);
    const acs = flat(await p.locator('[data-testid=sso-acs]').innerText());
    say(acs.includes('/api/auth/sso/saml/acs'), 'hiện địa chỉ ACS: ' + acs);

    await p.locator('[data-testid=sso-add]').click();
    await p.selectOption('[data-testid=sso-f-kind]', 'saml'); await p.waitForTimeout(300);
    say(!(await p.locator('[data-testid=sso-f-client_id]').count()), 'loại SAML: ẩn Client ID / secret');
    const metaXml = await (await fetch(IDP + '/metadata')).text();
    await p.locator('[data-testid=sso-saml-meta] summary').click();
    await p.fill('[data-testid=sso-meta-xml]', metaXml);
    await p.locator('[data-testid=sso-meta-read]').click(); await p.waitForTimeout(800);
    say(await p.inputValue('[data-testid=sso-f-saml_idp_entity_id]') === IDP + '/idp'
      && await p.inputValue('[data-testid=sso-f-saml_sso_url]') === IDP + '/sso'
      && (await p.inputValue('[data-testid=sso-f-saml_cert_pem]')).includes('BEGIN CERTIFICATE'), 'đọc metadata → điền Entity ID, địa chỉ SSO, chứng chỉ');
    await p.fill('[data-testid=sso-f-name]', 'Cong ty SAML UI');
    await p.fill('[data-testid=sso-f-allowed_domains]', 'lotus.test');
    await p.locator('[data-testid=sso-save]').click(); await p.waitForTimeout(1000);
    const pid = Number(sql("select id from sso_providers where name = 'Cong ty SAML UI'"));
    say(pid > 0 && sql(`select kind || ' ' || (saml_cert_pem like '-----BEGIN CERTIFICATE-----%') from sso_providers where id = ${pid}`) === 'saml true', 'đã lưu nhà cung cấp SAML');
    const info = flat(await p.locator(`[data-testid=sso-saml-${pid}]`).innerText());
    say(info.includes('/metadata'), 'dòng nhà cung cấp có liên kết metadata của phần mềm');
    await p.locator(`[data-testid=sso-test-btn-${pid}]`).click(); await p.waitForTimeout(1000);
    say(flat(await p.locator(`[data-testid=sso-test-${pid}]`).innerText()).includes('Fake IdP idp'), 'kiểm tra cấu hình → thông tin chứng chỉ');
    await p.screenshot({ path: 'erp/erp-258-saml-admin.png', fullPage: true });

    // Trình duyệt khác (chưa đăng nhập): bấm nút → IdP → ACS → vào phần mềm.
    const ctx2 = await browser.newContext({ viewport: { width: 1300, height: 860 } });
    const q = await ctx2.newPage();
    q.on('pageerror', (e) => errs.push('pageerror2: ' + e.message));
    await q.goto(E); await q.waitForTimeout(1000);
    say((await q.locator(`[data-testid=sso-${pid}]`).innerText()).includes('Cong ty SAML UI'), 'trang đăng nhập có nút SAML');
    mode({ nameid: 'ui258@lotus.test' });
    await q.locator(`[data-testid=sso-${pid}]`).click();
    await q.waitForURL((u) => u.toString().startsWith(E) && !u.toString().includes('ticket='), { timeout: 15000 }).catch(() => undefined);
    await q.waitForTimeout(2000);
    const top = flat(await q.locator('body').innerText());
    say(top.includes('ui258'), 'quay về và vào phần mềm bằng tài khoản ui258');
    say(sql(`select method from login_sessions where user_id = ${uid} order by id desc limit 1`) === 'sso', 'phiên ghi sso');
    await q.screenshot({ path: 'erp/erp-258-saml-in.png' });

    // IdP ký bằng khoá khác → trang đăng nhập báo lỗi.
    mode({ nameid: 'ui258@lotus.test', sign: 'other-key' });
    const ctx3 = await browser.newContext();
    const r = await ctx3.newPage();
    await r.goto(E); await r.waitForTimeout(1000);
    await r.locator(`[data-testid=sso-${pid}]`).click();
    await r.waitForSelector('.form-error', { timeout: 15000 }).catch(() => undefined);
    say(flat(await r.locator('.form-error').innerText().catch(() => '')).includes('Chữ ký SAML không khớp'), 'ký bằng khoá khác → trang đăng nhập báo lỗi chữ ký');
    await r.screenshot({ path: 'erp/erp-258-saml-bad.png' });
  } finally {
    sql("delete from sso_links where provider_id in (select id from sso_providers where name = 'Cong ty SAML UI'); "
      + "delete from saml_requests; delete from sso_providers where name = 'Cong ty SAML UI'; delete from sso_tickets; "
      + `delete from login_sessions where user_id = ${uid}; delete from login_failures where id > ${failFrom}; `
      + `delete from audit_log where id > ${auditFrom} and (entity in ('sso_provider', 'auth') or user_id = ${uid}); `
      + `delete from change_log where id > ${clFrom} and table_name = 'sso_providers'; `
      + `delete from user_companies where user_id = ${uid}; delete from users where id = ${uid}`);
    console.log('dọn:', sql('select count(*) from sso_providers'), sql("select count(*) from users where username = 'ui258'"));
    srv.kill();
    fs.rmSync(WORK, { recursive: true, force: true });
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
