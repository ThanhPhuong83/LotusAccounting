// Hoàn thiện chống quét dữ liệu (237) trên trình duyệt — chạy độc lập: node erp-278-shot.js.
// Quản trị: Hệ thống › Phiên đăng nhập › thẻ "Chống quét dữ liệu" › Xuất dữ liệu: số tệp tối đa mỗi ngày (kiểm hợp lệ), ghi dấu cả biểu mẫu
// (khoá khi tắt dấu người xuất). Kịch bản trả lại cấu hình ban đầu bằng SQL ở cuối và xoá dòng kiểm toán mình tạo.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();

(async () => {
  const before = sql("select export_files_per_day || '/' || stamp_forms || '/' || export_stamp || '/' || coalesce(updated_at::text, '') || '/' || coalesce(updated_by::text, '') from scrape_guard_settings");
  const auditFrom = sql('select coalesce(max(id), 0) from audit_log');
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const p = await browser.newPage({ viewport: { width: 1450, height: 950 } });
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await p.goto(E + '/#/sys/login-sessions'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('[data-testid=ls-tab-scrape]').click(); await p.waitForTimeout(1500);

    say(await p.locator('[data-testid=sg-export-files]').inputValue() === '0', 'số tệp / ngày mặc định 0 (không giới hạn)');
    say(!(await p.locator('[data-testid=sg-stamp-forms]').isChecked()), 'ghi dấu cả biểu mẫu mặc định tắt');
    await p.fill('[data-testid=sg-export-files]', '5');
    await p.locator('[data-testid=sg-save]').click(); await p.waitForTimeout(800);
    say((await p.getByText('tối thiểu 10').count()) > 0 && sql('select export_files_per_day from scrape_guard_settings') === '0', 'nhập 5 tệp → báo lỗi, không lưu');
    await p.fill('[data-testid=sg-export-files]', '200');
    await p.locator('[data-testid=sg-stamp-forms]').check();
    await p.locator('[data-testid=sg-save]').click(); await p.waitForTimeout(1000);
    say(sql("select export_files_per_day || '/' || stamp_forms from scrape_guard_settings") === '200/true', 'lưu 200 tệp / ngày, ghi dấu cả biểu mẫu');
    await p.locator('[data-testid=sg-stamp-forms]').scrollIntoViewIfNeeded();
    await p.screenshot({ path: 'erp/erp-278-export.png', fullPage: true });
    await p.locator('[data-testid=sg-stamp]').uncheck();
    say(await p.locator('[data-testid=sg-stamp-forms]').isDisabled(), 'tắt dấu người xuất → khoá ô ghi dấu biểu mẫu');
  } finally {
    const [files, forms, stamp, at, by] = before.split('/');
    sql(`update scrape_guard_settings set export_files_per_day = ${files}, stamp_forms = ${forms}, export_stamp = ${stamp}, updated_at = ${at ? `'${at}'` : 'null'}, updated_by = ${by || 'null'}`);
    sql(`delete from audit_log where id > ${auditFrom} and entity = 'scrape_guard'`);
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / máy chủ' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();
