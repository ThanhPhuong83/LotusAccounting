// Kiểm tra Trung tâm báo cáo (195) trên trình duyệt: người dùng thường (vai trò chỉ "Xem báo cáo") thấy trang đầu (bộ lọc đã lưu, yêu thích, dùng gần đây,
// nhóm báo cáo), tìm báo cáo, báo cáo bị tắt ẩn khỏi menu + trung tâm, báo cáo lương bảo mật không hiện, tên riêng của đơn vị, báo cáo "chỉ xem" ẩn nút
// xuất ở lưới, mở bộ lọc đã lưu áp điều kiện; quản trị: màn Phân quyền báo cáo (sửa một báo cáo) + nhật ký xem / xuất.
// Cấu hình thử đặt trên đơn vị 1 rồi xoá hết khi xong (đơn vị 1 chưa có cấu hình báo cáo nào trước đó — kịch bản dừng nếu đã có).
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim().split('\n')[0];

const PY = String.raw`
import json, sys, urllib.request
B = "http://localhost:5190/api"
def call(m, p, body=None, tok=None):
    h = {"Content-Type": "application/json", "User-Agent": "ui239", "X-Company-Id": "1"}
    if tok: h["Authorization"] = "Bearer " + tok
    return json.loads(urllib.request.urlopen(urllib.request.Request(B + p, json.dumps(body).encode() if body is not None else None, h, method=m)).read() or b"null")
A = call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
rid = call("POST", "/roles", {"code": "T239UI", "name": "Xem bao cao 239", "permissions": ["report.view"]}, A)["id"]
uid = call("POST", "/users", {"must_change_password": False, "username": "t239ui", "full_name": "Nguoi xem 239", "email": None, "password": "T239@pass1",
                              "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [1]}, A)["id"]
def s(code, **k):
    b = {"code": code, "enabled": True, "can_export": True, "display_name": None, "role_ids": None}; b.update(k)
    call("PUT", "/admin/report-center/settings", b, A)
s("gl/trial-balance", can_export=False)
s("gl/fs-b01", can_export=False)
s("tax/vat-return", can_export=False)
s("gl/ctgs", display_name="Sổ CTGS nội bộ")
s("gl/t-account", enabled=False)
U = call("POST", "/auth/login", {"username": "t239ui", "password": "T239@pass1"})["token"]
call("POST", "/saved-filters", {"screen_key": "gl/ctgs", "name": "Quý 1 năm 2026", "payload": json.dumps({"from": "2026-01-01", "to": "2026-03-31"})}, U)
call("POST", "/report-center/favorites", {"code": "gl/trial-balance", "on": True}, U)
call("POST", "/report-center/use", {"code": "gl/general-journal"}, U)
print(json.dumps({"rid": rid, "uid": uid}))
`;

(async () => {
  if (sql('select count(*) from report_settings where company_id = 1') !== '0') { console.log('Đơn vị 1 đã có cấu hình báo cáo — dừng để không xoá nhầm.'); process.exit(1); }
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const clFrom = Number(sql('select coalesce(max(id), 0) from change_log'));
  const usageFrom = Number(sql('select coalesce(max(id), 0) from report_usage'));
  const ids = JSON.parse(execFileSync('python', ['-I', '-c', PY], { encoding: 'utf8' }).trim().split('\n').pop());

  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const login = async (pg, u, p) => {
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', u); await pg.fill('input[type=password]', p); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
  };
  try {
    const pg = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await login(pg, 't239ui', 'T239@pass1');

    await pg.goto(E + '/#/report/center'); await pg.waitForTimeout(1800);
    const presets = flat(await pg.locator('[data-testid=rc-presets]').innerText());
    say(presets.includes('Quý 1 năm 2026') && presets.includes('Sổ CTGS nội bộ'), 'bộ lọc đã lưu (kèm tên báo cáo đã đổi)');
    say(flat(await pg.locator('[data-testid=rc-favs]').innerText()).includes('Bảng cân đối phát sinh các tài khoản'), '★ yêu thích');
    say(flat(await pg.locator('[data-testid=rc-recent]').innerText()).includes('Sổ nhật ký chung'), 'dùng gần đây');
    const groups = flat(await pg.locator('[data-testid=rc-groups]').innerText());
    say(groups.includes('Tổng hợp') && groups.includes('Thuế') && !groups.includes('Khách hàng (CRM)'), 'nhóm báo cáo theo phân hệ (không có phân hệ thiếu quyền)');
    await pg.screenshot({ path: 'erp/239-center.png' });

    await pg.fill('[data-testid=rc-search]', 'so chu T'); await pg.waitForTimeout(500);
    say((await pg.locator('[data-testid=rc-item][data-key="gl/t-account"]').count()) === 0, 'báo cáo bị tắt không hiện khi tìm');
    await pg.fill('[data-testid=rc-search]', 'luong'); await pg.waitForTimeout(500);
    say((await pg.locator('[data-testid=rc-item][data-key="payroll/summary"]').count()) === 0
        && (await pg.locator('[data-testid=rc-item][data-key="payroll/payslips"]').count()) === 0, 'báo cáo lương bảo mật không hiện với vai trò chưa cấp');
    await pg.fill('[data-testid=rc-search]', 'can doi phat sinh'); await pg.waitForTimeout(500);
    const tb = pg.locator('[data-testid=rc-item][data-key="gl/trial-balance"]');
    say((await tb.count()) === 1 && flat(await tb.innerText()).includes('Chỉ xem'), 'tìm không dấu + nhãn "Chỉ xem"');
    await pg.screenshot({ path: 'erp/239-search.png' });

    await pg.goto(E + '/#/gl/t-account'); await pg.waitForTimeout(1200);
    say(!flat(await pg.locator('.crumb').innerText()).includes('chữ T'), 'mở thẳng báo cáo bị tắt → không vào được');
    await pg.goto(E + '/#/gl/trial-balance'); await pg.waitForTimeout(1500);
    const side = flat(await pg.locator('.side').innerText());
    say(!side.includes('Sổ chữ T') && side.includes('Sổ CTGS nội bộ'), 'menu trái: ẩn báo cáo tắt, hiện tên riêng của đơn vị');
    await pg.locator('.report-params button', { hasText: 'Xem' }).first().click().catch(() => undefined);
    await pg.waitForTimeout(1500);
    say((await pg.locator('.dg-view-only').count()) > 0 && (await pg.locator('button[title="Xuất Excel (.xlsx)"]').count()) === 0,
        'báo cáo chỉ xem: lưới ẩn nút xuất, hiện "Chỉ được xem trên màn hình"');
    await pg.screenshot({ path: 'erp/239-viewonly.png' });
    // Nút xuất / in riêng của màn (BCTC, tờ khai XML) cũng ẩn khi "chỉ xem"; nút khác giữ nguyên.
    await pg.goto(E + '/#/gl/fs-b01'); await pg.waitForTimeout(1800);
    const fsBtns = flat(await pg.locator('.report-params').innerText());
    say(fsBtns.includes('Xem') && !fsBtns.includes('In (PDF)') && !/\bExcel\b/.test(fsBtns), 'BCTC chỉ xem: ẩn Excel / In (PDF) — ' + fsBtns.slice(0, 80));
    await pg.goto(E + '/#/tax/vat-return'); await pg.waitForTimeout(1800);
    const vatBtns = flat(await pg.locator('.report-params').innerText());
    say(vatBtns.includes('Bảng kê bán ra') && !vatBtns.includes('Xuất XML'), 'tờ khai GTGT chỉ xem: ẩn Xuất XML, giữ Bảng kê');
    await pg.screenshot({ path: 'erp/239-viewonly-vat.png' });

    await pg.goto(E + '/#/report/center'); await pg.waitForTimeout(1500);
    await pg.locator('[data-testid=rc-presets] button', { hasText: 'Quý 1 năm 2026' }).click(); await pg.waitForTimeout(1500);
    say(flat(await pg.locator('.crumb').innerText()).includes('Sổ CTGS nội bộ'), 'mở bộ lọc đã lưu → vào đúng báo cáo (tên riêng ở thanh đường dẫn)');
    const dates = await pg.locator('.report-params input').evaluateAll((els) => els.map((e) => e.value));
    say(dates.some((v) => v.includes('31/03/2026') || v.includes('2026-03-31')), 'điều kiện của bộ lọc đã áp: ' + dates.join(', '));
    await pg.screenshot({ path: 'erp/239-preset.png' });

    // Quản trị: Phân quyền báo cáo.
    const pa = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    pa.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    await login(pa, 'admin', 'Admin@123');
    await pa.goto(E + '/#/report/settings'); await pa.waitForTimeout(1800);
    const tbl = flat(await pa.locator('[data-testid=rs-table]').innerText());
    say(tbl.includes('Sổ CTGS nội bộ') && tbl.includes('Tên gốc') && tbl.includes('Chỉ quản trị (chưa cấp)') && tbl.includes('Tắt'), 'bảng phân quyền: tên riêng, bảo mật, tắt');
    await pa.locator('[data-testid=rs-row][data-key="payroll/summary"]').click(); await pa.waitForTimeout(600);
    await pa.click('[data-testid=rs-limit]'); await pa.waitForTimeout(300);
    say(flat(await pa.locator('[data-testid=rs-roles]').innerText()).includes('Xem bao cao 239'), 'hộp sửa: chọn vai trò được xem');
    // Cấp riêng người dùng (200): tìm + chọn người, lưu → bảng hiện "Người dùng: …".
    await pa.fill('[data-testid=rs-user-search]', 'xem 239'); await pa.waitForTimeout(300);
    await pa.locator('[data-testid=rs-users] label', { hasText: 'Nguoi xem 239' }).locator('input').check();
    await pa.screenshot({ path: 'erp/239-settings-users.png' });
    await pa.click('[data-testid=rs-save]'); await pa.waitForTimeout(1200);
    say(flat(await pa.locator('[data-testid=rs-row][data-key="payroll/summary"]').innerText()).includes('Người dùng: Nguoi xem 239'), 'cấp riêng người dùng → bảng hiện tên người');
    await pa.locator('[data-testid=rs-row][data-key="payroll/summary"]').click(); await pa.waitForTimeout(600);
    await pa.screenshot({ path: 'erp/239-settings.png' });
    await pa.keyboard.press('Escape'); await pa.waitForTimeout(300);
    await pa.locator('[data-testid=rs-tabs] button', { hasText: 'Nhật ký' }).click(); await pa.waitForTimeout(1200);
    say(flat(await pa.locator('[data-testid=ru-table]').innerText()).includes('Nguoi xem 239'), 'nhật ký xem / xuất có lần xem của người dùng thử');
    say(/Giữ nhật ký xem \/ xuất.*0 = giữ mãi.*Đang lưu [\d.]+ dòng/.test(flat(await pa.locator('[data-testid=ru-keep]').innerText())), 'nhật ký: thời hạn giữ + số dòng đang lưu');
    await pa.screenshot({ path: 'erp/239-usage.png' });
    // /api/todo trả 403 cho vai trò không có quyền chứng từ (có sẵn từ trước, không thuộc báo cáo) — bỏ qua.
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
    sql(`delete from report_settings where company_id = 1`);
    sql(`delete from report_favorites where user_id = ${ids.uid}; delete from saved_filters where user_id = ${ids.uid}; delete from report_usage where id > ${usageFrom}`);
    sql(`delete from login_sessions where user_id = ${ids.uid}; delete from login_failures where user_id = ${ids.uid}; delete from user_companies where user_id = ${ids.uid}; delete from users where id = ${ids.uid}`);
    sql(`delete from roles where id = ${ids.rid}`);
    sql(`delete from audit_log where id > ${auditFrom} and entity in ('report_settings', 'role', 'user')`);
    sql(`delete from change_log where id > ${clFrom} and table_name in ('report_settings', 'roles', 'users', 'user_companies')`);
  }
  console.log(ok ? 'ALL OK' : 'SOME BAD');
})();
