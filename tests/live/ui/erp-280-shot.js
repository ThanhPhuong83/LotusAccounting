// Chống quét dữ liệu nâng cao (239) trên trình duyệt — chạy độc lập: node erp-280-shot.js.
// Quản trị: Hệ thống › Phiên đăng nhập › thẻ "Chống quét dữ liệu": ngưỡng riêng theo vai trò (kiểm hợp lệ, lưu, bỏ), bản ghi mồi (thêm đối tượng có sẵn
// của đơn vị 1, nhãn "có phát sinh", bỏ), ô "Mở bản ghi mồi thì kết thúc phiên". Kịch bản trả lại mọi thứ bằng SQL ở cuối và xoá dòng kiểm toán mình tạo.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();

(async () => {
  const before = sql("select honey_end_session || '/' || coalesce(updated_at::text, '') || '/' || coalesce(updated_by::text, '') from scrape_guard_settings");
  const auditFrom = sql('select coalesce(max(id), 0) from audit_log');
  const role = sql('select id from roles order by id limit 1');
  const pcode = sql("select p.code from partners p where p.company_id = 1 and exists(select 1 from ledger_entries le where le.partner_id = p.id) order by p.id limit 1");
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    say(sql('select count(*) from scrape_role_limits') === '0' && sql('select count(*) from scrape_honeytokens') === '0' && pcode !== '', `dữ liệu ban đầu sạch; đối tượng thử ${pcode}`);
    const p = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await p.goto(E + '/#/sys/login-sessions'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ls-tab-scrape]').click(); await p.waitForTimeout(1500);

    // Ngưỡng riêng theo vai trò.
    const c0 = p.locator(`[data-testid=sg-role-${role}-0]`);
    say(await c0.inputValue() === '' && (await c0.getAttribute('placeholder')).startsWith('chung:'), 'ô trống, gợi ý mức chung');
    await c0.fill('30');
    await p.locator(`[data-testid=sg-role-save-${role}]`).click(); await p.waitForTimeout(800);
    say((await p.getByText('tối thiểu 60').count()) > 0 && sql('select count(*) from scrape_role_limits') === '0', 'nhập 30 lượt → báo lỗi, không lưu');
    await c0.fill('120');
    await p.fill(`[data-testid=sg-role-${role}-2]`, '20');
    await p.locator(`[data-testid=sg-role-save-${role}]`).click(); await p.waitForTimeout(1000);
    say(sql(`select user_per_minute || '/' || coalesce(export_rows_per_day::text, '-') || '/' || export_files_per_day from scrape_role_limits where role_id = ${role}`) === '120/-/20',
      'lưu 120 lượt / phút, 20 tệp / ngày, dòng theo mức chung');
    say((await p.locator('[data-testid=sg-roles]').getByText('admin').count()) > 0, 'hiện người sửa');

    // Bản ghi mồi.
    await p.selectOption('[data-testid=sg-honey-company]', '1');
    await p.selectOption('[data-testid=sg-honey-entity]', 'partner');
    await p.fill('[data-testid=sg-honey-code]', pcode);
    await p.fill('[data-testid=sg-honey-note]', 'thu giao dien 280');
    await p.locator('[data-testid=sg-honey-add]').click(); await p.waitForTimeout(1000);
    const list = p.locator('[data-testid=sg-honey-list]');
    say((await list.getByText(pcode).count()) > 0 && (await list.getByText('có phát sinh').count()) > 0, 'thêm bản ghi mồi, cảnh báo bản ghi có phát sinh');
    say(await p.locator('[data-testid=sg-honey-add]').isDisabled() && sql('select count(*) from scrape_honeytokens') === '1', 'thêm xong ô mã trống → nút Thêm khoá');
    await p.locator('[data-testid=sg-honey-end]').check();
    await p.locator('[data-testid=sg-save]').click(); await p.waitForTimeout(1000);
    say(sql('select honey_end_session::text from scrape_guard_settings') === 'true', 'bật kết thúc phiên khi mở bản ghi mồi');
    await p.locator('[data-testid=sg-roles]').scrollIntoViewIfNeeded();
    await p.screenshot({ path: 'erp/erp-280-roles-honey.png', fullPage: true });
    const hid = sql('select id from scrape_honeytokens');
    await p.locator(`[data-testid=sg-honey-del-${hid}]`).click(); await p.waitForTimeout(500);
    await p.getByRole('button', { name: 'Bỏ', exact: true }).click(); await p.waitForTimeout(1000);
    say(sql('select count(*) from scrape_honeytokens') === '0', 'bỏ bản ghi mồi');
    await c0.fill(''); await p.fill(`[data-testid=sg-role-${role}-2]`, '');
    await p.locator(`[data-testid=sg-role-save-${role}]`).click(); await p.waitForTimeout(1000);
    say(sql('select count(*) from scrape_role_limits') === '0', 'xoá trắng → vai trò theo mức chung');
  } finally {
    const [hes, at, by] = before.split('/');
    sql(`update scrape_guard_settings set honey_end_session = ${hes}, updated_at = ${at ? `'${at}'` : 'null'}, updated_by = ${by || 'null'}`);
    sql('delete from scrape_role_limits; delete from scrape_honeytokens');
    sql(`delete from audit_log where id > ${auditFrom} and entity = 'scrape_guard'`);
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / máy chủ' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
