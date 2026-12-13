// Kiểm tra lịch sử nhập dữ liệu (194) trên trình duyệt: nút Lịch sử nhập ở màn Nhập chứng từ từ Excel (lần kiểm tra thử có lỗi, lần bị từ chối do
// API ghi thật), chi tiết lần nhập (lỗi theo dòng, tải tệp gốc), lần ghi có chứng từ tạo ra (dòng ghi bằng SQL) → nút Hoàn tác; màn quản trị Lịch sử nhập
// dữ liệu (lọc, cấu hình lưu tệp). Lần kiểm tra thử không đổi dữ liệu nghiệp vụ; cuối kịch bản xoá các dòng lịch sử thử.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim().split('\n')[0];

// Gửi tệp qua API (python + openpyxl dựng tệp Excel): 1 lần kiểm tra thử có lỗi, 1 lần bị từ chối (thiếu cột).
const PY = String.raw`
import io, json, urllib.request, uuid, openpyxl
B = "http://localhost:5190/api"
def x(h, rows):
    wb = openpyxl.Workbook(); ws = wb.active; ws.append(h)
    for r in rows: ws.append(r)
    b = io.BytesIO(); wb.save(b); return b.getvalue()
tok = json.loads(urllib.request.urlopen(urllib.request.Request(B + "/auth/login", json.dumps({"username": "admin", "password": "Admin@123"}).encode(),
      {"Content-Type": "application/json", "User-Agent": "ui238"})).read())["token"]
def up(path, name, content):
    bd = uuid.uuid4().hex
    data = (f"--{bd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/octet-stream\r\n\r\n").encode() + content + f"\r\n--{bd}--\r\n".encode()
    r = urllib.request.Request(B + path, data, {"Authorization": "Bearer " + tok, "X-Company-Id": "1", "Content-Type": f"multipart/form-data; boundary={bd}", "User-Agent": "ui238"})
    try: urllib.request.urlopen(r).read()
    except urllib.error.HTTPError as e: e.read()
HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Người nộp / nhận", "Diễn giải", "TK Nợ", "TK Có", "Số tiền", "Tài khoản ngân hàng", "Thuế suất GTGT", "Giá trị chưa thuế"]
up("/voucher-import?apply=false&post=false", "phieu-thu-chi-thang-3.xlsx", x(HD, [
    ["PC", "", "06/03/2026", "", "", "Chi tien nuoc", "6427", "1111", 1000000, "", "", ""],
    ["PC", "", "07/03/2026", "", "", "Thieu so tien", "6427", "1111", "", "", "", ""],
    ["PK", "", "08/03/2026", "", "", "TK tong hop", "642", "335", 1000000, "", "", ""]]))
up("/voucher-import?apply=true&post=false", "sai-mau.xlsx", x(["Diễn giải", "Số tiền", "Loại chứng từ"], [["X", 1, "PT"]]))
`;

(async () => {
  const from = Number(sql('select coalesce(max(id), 0) from import_runs'));
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  execFileSync('python', ['-I', '-c', PY], { encoding: 'utf8' });
  // Lần ghi đã tạo 2 chứng từ (số chứng từ không còn trong CSDL — chỉ để xem nút Hoàn tác / danh sách).
  const runId = sql(`insert into import_runs (company_id, user_id, source, mode, status, http_status, message, total_rows, created_count, started_at, duration_ms,
                       file_name, file_count, file_size, file_note, options)
                     values (1, 1, 'voucher-import', 'apply', 'ok', 200, 'Da tao 2 chung tu.', 3, 2, now() - interval '2 hours', 830,
                       'phieu-chi-thang-2.xlsx', 1, 10240, null, '{"apply":"true","post":"true"}') returning id`);
  sql(`insert into import_run_docs (run_id, doc_kind, doc_id, doc_no) values (${runId}, 'voucher', 999999901, 'PC00991'), (${runId}, 'voucher', 999999902, 'PC00992')`);

  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const pg = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);

    await pg.goto(E + '/#/cash/voucher-import'); await pg.waitForTimeout(1500);
    await pg.click('[data-testid=ih-open]'); await pg.waitForTimeout(1200);
    const rows = pg.locator('[data-testid=ih-row]');
    say(await rows.count() >= 3, `Lịch sử nhập của tôi: ${await rows.count()} lần`);
    const list = flat(await pg.locator('[data-testid=ih-list]').innerText());
    say(list.includes('Bị từ chối') && list.includes('Có lỗi') && list.includes('Kiểm tra thử') && list.includes('Thành công'), 'trạng thái: bị từ chối / có lỗi / kiểm tra thử / thành công');
    say(list.includes('phieu-thu-chi-thang-3.xlsx') && list.includes('2 lỗi'), 'tên tệp + số lỗi');
    await pg.screenshot({ path: 'erp/238-list.png' });

    await rows.filter({ hasText: 'phieu-thu-chi-thang-3.xlsx' }).first().click(); await pg.waitForTimeout(1000);
    const det = flat(await pg.locator('[data-testid=ih-detail]').innerText());
    say(det.includes('Người nhập: ') && det.includes('HTTP 200'), `chi tiết: ${det.slice(0, 120)}`);
    const issues = flat(await pg.locator('[data-testid=ih-issues]').innerText());
    say(issues.includes('3') && issues.includes('4'), `lỗi theo dòng: ${issues.slice(0, 160)}`);
    say(await pg.locator('[data-testid=ih-file]').count() === 1, 'kiểm tra thử có lỗi: có nút Tải tệp gốc');
    say(await pg.locator('[data-testid=ih-undo]').count() === 0, 'kiểm tra thử: không có Hoàn tác');
    const [dl] = await Promise.all([pg.waitForEvent('download'), pg.click('[data-testid=ih-file]')]);
    say(dl.suggestedFilename() === 'phieu-thu-chi-thang-3.xlsx', `tải tệp gốc: ${dl.suggestedFilename()}`);
    await pg.screenshot({ path: 'erp/238-detail.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(400);

    await rows.filter({ hasText: 'phieu-chi-thang-2.xlsx' }).first().click(); await pg.waitForTimeout(1000);
    say((await pg.locator('[data-testid=ih-undo]').innerText()).includes('Hoàn tác (2)'), 'lần ghi có 2 chứng từ: nút Hoàn tác (2)');
    const docs = flat(await pg.locator('[data-testid=ih-docs]').innerText());
    say(docs.includes('PC00991') && docs.includes('Đã xoá'), 'danh sách chứng từ tạo ra + hiện trạng');
    await pg.screenshot({ path: 'erp/238-undo.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);

    await pg.goto(E + '/#/sys/import-history'); await pg.waitForTimeout(1800);
    const all = pg.locator('[data-testid=ih-table] [data-testid=ih-row]');
    say(await all.count() >= 3, `màn quản trị: ${await all.count()} lần nhập`);
    say(flat(await pg.locator('[data-testid=ih-table]').innerText()).includes('Nhập chứng từ từ Excel'), 'cột loại nhập');
    await pg.locator('[data-testid=ih-status] button', { hasText: 'Bị từ chối' }).click(); await pg.waitForTimeout(900);
    const rej = flat(await pg.locator('[data-testid=ih-table]').innerText());
    say(rej.includes('sai-mau.xlsx') && !rej.includes('phieu-chi-thang-2'), 'lọc bị từ chối');
    await pg.locator('[data-testid=ih-status] button', { hasText: 'Tất cả' }).click(); await pg.waitForTimeout(600);
    await pg.click('[data-testid=ih-settings-toggle]'); await pg.waitForTimeout(800);
    say(flat(await pg.locator('[data-testid=ih-settings]').innerText()).includes('Giữ tệp gốc'), 'phần cấu hình lưu tệp');
    await pg.screenshot({ path: 'erp/238-admin.png' });
    say(errs.filter((e) => !e.includes('/auth/')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
    sql(`delete from import_runs where id > ${from}`);
    sql(`delete from audit_log where id > ${auditFrom} and entity = 'import_run'`);
  }
  console.log(ok ? 'ALL OK' : 'SOME BAD');
})();
