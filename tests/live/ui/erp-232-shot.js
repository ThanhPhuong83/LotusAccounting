// Kiểm tra Phiên đăng nhập › Giới hạn IP (188): hiện IP đang dùng, thêm dải văn phòng + IP đang dùng, vai trò miễn / dải riêng, thử địa chỉ,
// lưu (bật) rồi mở lại; thử lưu chính sách chặn chính mình → báo lỗi. Cuối kịch bản tắt giới hạn IP bằng SQL.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();

(async () => {
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await browser.newPage({ viewport: { width: 1500, height: 1100 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400 && !r.url().includes('/ip-policy')) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.goto(E + '/#/sys/login-sessions'); await p.waitForTimeout(800);
    await p.locator('[data-testid=ls-tab-ip]').click(); await p.waitForTimeout(1000);
    const cur = (await p.locator('[data-testid=ip-current]').innerText()).trim();
    say(['127.0.0.1', '::1'].includes(cur), `hiện IP đang dùng: ${cur}`);

    // Chặn chính mình: bật với chỉ dải văn phòng.
    await p.locator('[data-testid=ip-enabled]').check();
    await p.locator('[data-testid=ip-add]').click();
    await p.fill('[data-testid=ip-range-0]', '203.0.113.0/24');
    await p.fill('[data-testid=ip-note-0]', 'Văn phòng Hà Nội');
    await p.locator('[data-testid=ip-save]').click(); await p.waitForTimeout(800);
    say(flat(await p.locator('body').innerText()).includes('sẽ chặn chính bạn'), 'lưu chính sách chặn chính mình → báo lỗi');
    say(sql('select ip_enabled from login_policy') === 'f', 'chưa lưu');

    // Thêm IP đang dùng, vai trò kế toán miễn, thử 198.51.100.7.
    await p.locator('[data-testid=ip-add-current]').click();
    const roleCode = sql("select code from roles order by code limit 1");
    await p.locator(`[data-testid=ip-role-ranges-${roleCode}]`).fill('198.51.100.0/24');
    await p.fill('[data-testid=ip-test-input]', '198.51.100.7');
    await p.locator('[data-testid=ip-test]').click(); await p.waitForTimeout(700);
    const tr = flat(await p.locator('[data-testid=ip-test-result]').innerText());
    say(tr.includes('dải chung Bị chặn') && tr.includes('Được'), `thử địa chỉ: ${tr.slice(0, 120)}`);
    await p.screenshot({ path: 'erp/erp-232-ip.png', fullPage: true });
    await p.locator('[data-testid=ip-save]').click(); await p.waitForTimeout(1000);
    say(sql('select ip_enabled from login_policy') === 't' && sql("select ip_ranges::text from login_policy").includes('203.0.113.0/24'), 'đã lưu, bật');
    say(sql(`select ip_ranges::text from roles where code = '${roleCode}'`).includes('198.51.100.0/24'), 'lưu dải riêng vai trò');

    // Mở lại tab: vẫn dùng được (đang ở IP được phép).
    await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ls-tab-ip]').click(); await p.waitForTimeout(1000);
    say(await p.locator('[data-testid=ip-enabled]').isChecked() && (await p.locator('[data-testid=ip-note-0]').inputValue()) === 'Văn phòng Hà Nội', 'mở lại: còn phiên, chính sách đã lưu');
    await p.locator('[data-testid=ls-tab-failures]').click(); await p.waitForTimeout(500);
  } finally {
    sql("update login_policy set ip_enabled = false, ip_ranges = '[]'::jsonb, ip_admins_exempt = false where id = 1; update roles set ip_exempt = false, ip_ranges = '[]'::jsonb; "
      + `delete from audit_log where id > ${auditFrom} and entity = 'ip_policy'`);
    console.log('dọn:', sql('select ip_enabled from login_policy'));
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
