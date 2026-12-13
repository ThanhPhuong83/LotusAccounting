// Kiểm tra nhật ký lỗi hệ thống (192) trên trình duyệt: lỗi JavaScript trên trang tự báo về máy chủ (kèm người dùng), màn Nhật ký lỗi hệ thống
// (thống kê, lọc, tìm), chi tiết nhóm (phân tích nhanh, các lần lỗi, chi tiết stack), đổi trạng thái + ghi chú, nút Tạo lỗi thử, phần Cấu hình.
// Dữ liệu lỗi API / tiến trình nền tạo qua API trước khi mở trình duyệt; cuối kịch bản xoá bằng SQL.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const API = 'http://localhost:5190/api';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function api(method, path, body, token, expect = 200) {
  const r = await fetch(API + path, { method, headers: { 'Content-Type': 'application/json', 'X-Company-Id': '1', ...(token ? { Authorization: 'Bearer ' + token } : {}) },
    body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  if (r.status !== expect) throw new Error(`${method} ${path} ${r.status} ${t}`);
  return t ? JSON.parse(t) : null;
}

async function waitSql(q, want, ms = 8000) {
  const end = Date.now() + ms;
  let v = sql(q);
  while (v !== want && Date.now() < end) { await sleep(300); v = sql(q); }
  return v;
}

(async () => {
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const clean = () => sql("delete from error_groups where (path in ('/api/admin/error-log/test', 'ErrorLogSelfTest') or message like '%UI236%')");
  clean();
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const T = (await api('POST', '/auth/login', { username: 'admin', password: 'Admin@123' })).token;
    const r500 = await api('POST', '/admin/error-log/test', {}, T, 500);
    await api('POST', '/admin/error-log/test?kind=job', {}, T);
    await api('POST', '/client-errors', { message: "Cannot read properties of undefined (reading 'rows') UI236", kind: 'TypeError', stack: 'TypeError: x\n    at Grid (http://localhost:5180/src/components/DataGrid.tsx?t=1:50:3)', url: E + '/#/ar/customers' });
    say(await waitSql("select count(*) from error_groups where (path in ('/api/admin/error-log/test', 'ErrorLogSelfTest') or message like '%UI236%')", '3') === '3', 'tạo 3 nhóm lỗi qua API (API, nền, trình duyệt)');

    const pg = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    pg.on('pageerror', (e) => { if (!e.message.includes('UI236')) errs.push('pageerror: ' + e.message); });
    // 500 của nút "Tạo lỗi thử" là cố ý.
    pg.on('response', (r) => { if (r.status() >= 400 && !(r.status() === 500 && r.url().endsWith('/admin/error-log/test'))) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);

    // Lỗi JavaScript không bắt trên trang → tự báo về máy chủ, kèm người dùng / đơn vị.
    await pg.evaluate(() => setTimeout(() => { throw new Error('Lỗi thử UI236 trên trang'); }, 0));
    await pg.evaluate(() => { Promise.reject(new Error('Promise lỗi UI236')); });
    say(await waitSql("select count(*) from error_events where kind = 'web' and user_id = 1 and company_id = 1 and message like '%UI236%'", '2') === '2',
      'lỗi trên trang + promise bị từ chối tự báo về máy chủ (có người dùng, đơn vị)');
    const pr = sql("select exception_type || '|' || coalesce(path, '') from error_groups where message like 'Promise %UI236'");
    say(pr === 'UnhandledRejection|/', `promise bị từ chối: loại UnhandledRejection + màn hình (${pr})`);

    await pg.goto(E + '/#/sys/error-log'); await pg.waitForTimeout(1500);
    const stats = flat(await pg.locator('[data-testid=el-stats]').innerText());
    say(/Mới \d+/.test(stats) && stats.includes('lần lỗi trong 24 giờ qua'), `thống kê: ${stats}`);
    say((await pg.locator('[data-testid=el-row]').count()) >= 5, 'danh sách nhóm lỗi chưa xử lý');
    await pg.fill('[data-testid=el-q]', r500.error_ref);
    await pg.locator('[data-testid=el-search]').click(); await pg.waitForTimeout(800);
    say((await pg.locator('[data-testid=el-row]').count()) === 1 && flat(await pg.locator('[data-testid=el-row]').innerText()).includes('Kiểm tra nhật ký lỗi: lỗi thử do quản trị tạo.'),
      'tìm theo mã lỗi người dùng báo');
    await pg.fill('[data-testid=el-q]', 'UI236');
    await pg.selectOption('[data-testid=el-kind]', 'web'); await pg.waitForTimeout(800);
    say((await pg.locator('[data-testid=el-row]').count()) === 3, 'lọc trình duyệt + chữ UI236: 3 nhóm');
    await pg.screenshot({ path: 'erp/erp-236-list.png' });

    await pg.locator('[data-testid=el-row]', { hasText: "reading 'rows') UI236" }).click(); await pg.waitForTimeout(1000);
    const d = flat(await pg.locator('[data-testid=el-detail]').innerText());
    say(d.includes('TypeError') && d.includes('Grid (DataGrid.tsx:50)') && d.includes('/#/ar/customers'), 'chi tiết: loại, vị trí, màn hình');
    say(flat(await pg.locator('[data-testid=el-diagnosis]').innerText()).includes('undefined / null'), 'phân tích nhanh theo quy tắc');
    say((await pg.locator('[data-testid=el-analyze]').count()) === 1, 'nút Phân tích bằng AI (quản trị có quyền AI)');
    await pg.locator('[data-testid=el-events] tbody tr').first().click(); await pg.waitForTimeout(600);
    say((await pg.locator('[data-testid=el-event-detail]').innerText()).includes('DataGrid.tsx'), 'xem stack của lần lỗi');
    await pg.selectOption('[data-testid=el-set-status]', 'reviewed');
    await pg.fill('[data-testid=el-resolution]', 'Đang tái hiện ở màn Khách hàng');
    await pg.locator('[data-testid=el-save-status]').click(); await pg.waitForTimeout(800);
    say(sql("select status || '|' || resolution from error_groups where message like '%UI236' and exception_type = 'TypeError'") === 'reviewed|Đang tái hiện ở màn Khách hàng', 'lưu trạng thái Đã xem + ghi chú');
    await pg.screenshot({ path: 'erp/erp-236-detail.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(400);

    await pg.selectOption('[data-testid=el-kind]', ''); await pg.fill('[data-testid=el-q]', '');
    await pg.locator('[data-testid=el-settings-toggle]').click(); await pg.waitForTimeout(800);
    const s = flat(await pg.locator('[data-testid=el-settings]').innerText());
    say(s.includes('Giữ nhật ký') && s.includes('Đang gửi tới') && s.includes('Đang lưu'), 'phần Cấu hình: thời gian giữ, người nhận, số lần đang lưu');
    const n0 = Number(sql("select coalesce(sum(count), 0) from error_groups where path = '/api/admin/error-log/test'"));
    await pg.locator('[data-testid=el-test-api]').click(); await pg.waitForTimeout(1500);
    say(Number(sql("select coalesce(sum(count), 0) from error_groups where path = '/api/admin/error-log/test'")) === n0 + 1, 'nút Tạo lỗi thử ghi thêm một lần');
    await pg.screenshot({ path: 'erp/erp-236-settings.png', fullPage: true });
  } finally {
    clean();
    sql(`delete from audit_log where id > ${auditFrom} and entity in ('error_group', 'error_log_settings')`);
    console.log('dọn:', sql('select count(*) from error_groups'));
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
