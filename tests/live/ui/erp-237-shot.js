// Kiểm tra màn Vận hành hệ thống (193) trên trình duyệt: tổng quan + thẻ mục kiểm tra, bảng tác vụ nền (Chạy ngay, Lịch sử chạy), bảng sao lưu /
// khôi phục thử (dữ liệu ghi thẳng bằng SQL như script máy chủ ghi), ổ đĩa, phần Ngưỡng & email, Hướng dẫn cài đặt, nút Kiểm tra ngay.
// Cuối kịch bản xoá dữ liệu thử bằng SQL.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
// SQL qua stdin (UTF-8): tham số dòng lệnh psql trên Windows hỏng chữ có dấu — khôi phục ops_alerts (thông báo tiếng Việt) cần đường này.
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-At', '-v', 'ON_ERROR_STOP=1'],
  { input: q, encoding: 'utf8', env: { ...process.env, PGCLIENTENCODING: 'UTF8' } }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function waitSql(q, want, ms = 10000) {
  const end = Date.now() + ms;
  let v = sql(q);
  while (v !== want && Date.now() < end) { await sleep(300); v = sql(q); }
  return v;
}

(async () => {
  const auditFrom = Number(sql('select coalesce(max(id), 0) from audit_log'));
  const bkFrom = Number(sql('select coalesce(max(id), 0) from ops_backup_runs'));
  const runsFrom = Number(sql('select coalesce(max(id), 0) from job_runs'));
  const alerts = sql("select coalesce(json_agg(a), '[]') from ops_alerts a");
  const state = sql('select row_to_json(s) from ops_state s where id = 1');
  // Lịch sử như script máy chủ ghi (chữ không dấu: tham số dòng lệnh psql trên Windows hỏng chữ có dấu).
  sql(`insert into ops_backup_runs (kind, started_at, finished_at, status, host, db_name, file_path, size_bytes, tables_count, rows_total, files_count, files_bytes,
         duration_ms, offsite_status, disk_free_pct)
       values ('backup', now() - interval '30 hours', now() - interval '30 hours' + interval '40 seconds', 'ok', 'erp-srv01', 'erp_dev',
               '/var/backups/scarletsails-erp/erp_dev_ui237_a.dump', 268435456, 268, 1250000, 5120, 2147483648, 40000, 'ok', 62.5),
              ('backup', now() - interval '6 hours', now() - interval '6 hours' + interval '42 seconds', 'ok', 'erp-srv01', 'erp_dev',
               '/var/backups/scarletsails-erp/erp_dev_ui237_b.dump', 270532608, 268, 1252000, 5130, 2150000000, 42000, 'skipped', 61.8)`);
  const okId = sql("select id from ops_backup_runs where file_path like '%ui237_b.dump'");
  sql(`insert into ops_backup_runs (kind, started_at, finished_at, status, host, db_name, file_path, size_bytes, tables_count, rows_total, files_count, files_bad,
         tables_mismatch, duration_ms, backup_run_id, backup_age_hours)
       values ('restore_drill', now() - interval '5 hours', now() - interval '5 hours' + interval '3 minutes', 'ok', 'erp-srv01', 'erp_dev_restoredrill',
               '/var/backups/scarletsails-erp/erp_dev_ui237_b.dump', 270532608, 268, 1252000, 5130, 0, 0, 180000, ${okId}, 1.0)`);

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

    await pg.goto(E + '/#/sys/ops'); await pg.waitForTimeout(1800);
    const banner = flat(await pg.locator('[data-testid=ops-banner]').innerText());
    say(banner.includes('mục cần xử lý') || banner.includes('vận hành ổn'), `tổng quan: ${banner}`);
    const checks = pg.locator('[data-testid=ops-check]');
    say(await checks.count() >= 5, `thẻ mục kiểm tra: ${await checks.count()}`);
    say(await pg.locator('[data-testid=ops-check][data-key=backup][data-level=ok]').count() === 1, 'sao lưu 6 giờ trước → ổn');
    const off = flat(await pg.locator('[data-testid=ops-check][data-key=offsite]').innerText());
    say(off.includes('Cần xem') && off.includes('OFFSITE_CMD'), 'chưa chép ra ngoài → cần xem, chỉ cách đặt OFFSITE_CMD');
    say(await pg.locator('[data-testid=ops-check][data-key=drill][data-level=ok]').count() === 1, 'khôi phục thử 5 giờ trước → ổn');
    say(await pg.locator('[data-testid=ops-job]').count() === 19, 'bảng tác vụ nền: 19 tác vụ');
    const intra = flat(await pg.locator('[data-testid=ops-job][data-key=intra]').innerText());
    say(intra.includes('Giao dịch nội bộ') && intra.includes('15 giây') && intra.includes('Ổn'), `giao dịch nội bộ: ${intra.slice(0, 120)}`);
    const sweep = flat(await pg.locator('[data-testid=ops-job][data-key=attachment-sweep]').innerText());
    say(sweep.includes('Tắt') && sweep.includes('Attachments:Store'), 'dọn tệp: Tắt + lý do');
    say(await pg.locator('[data-testid=ops-job][data-key=attachment-sweep] [data-testid=ops-run]').isDisabled(), 'tác vụ tắt: nút Chạy ngay mờ');
    const bk = flat(await pg.locator('[data-testid=ops-backups]').innerText());
    say(bk.includes('erp-srv01') && bk.includes('256 MB') && bk.includes('268 / 1.252.000') && bk.includes('Chưa chép') && bk.includes('Đã chép'),
      'bảng sao lưu: máy, dung lượng, bảng / dòng, chép ra ngoài');
    const dr = flat(await pg.locator('[data-testid=ops-drills]').innerText());
    say(dr.includes('Thành công') && dr.includes('5.130 / 0') && dr.includes('1 giờ') && dr.includes('3 phút'), 'bảng khôi phục thử: tệp kiểm / sai, tuổi bản sao lưu, thời gian');
    say((await pg.locator('[data-testid=ops-disks] tbody tr').count()) >= 1, 'ổ đĩa máy chủ ứng dụng');
    await pg.screenshot({ path: 'erp/erp-237-ops.png', fullPage: true });

    // Chạy ngay → chạy ở nền, lịch sử có lần chạy tay.
    await pg.locator('[data-testid=ops-job][data-key=change-log-purge] [data-testid=ops-run]').click();
    say(await waitSql(`select count(*) from job_runs where id > ${runsFrom} and job = 'change-log-purge' and trigger = 'manual'`, '1') === '1', 'Chạy ngay: có lần chạy tay');
    await pg.waitForTimeout(2800);
    say(flat(await pg.locator('[data-testid=ops-job][data-key=change-log-purge]').innerText()).includes('Ổn'), 'bảng tự làm tươi sau khi chạy');
    await pg.locator('[data-testid=ops-job][data-key=change-log-purge] [data-testid=ops-history]').click(); await pg.waitForTimeout(800);
    const runs = flat(await pg.locator('[data-testid=ops-runs]').innerText());
    say(runs.includes('Chạy tay · admin') && runs.includes('Thành công'), 'lịch sử chạy: chạy tay, người chạy, kết quả');
    await pg.screenshot({ path: 'erp/erp-237-history.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(400);

    // Kiểm tra ngay.
    await pg.locator('[data-testid=ops-check-now]').click(); await pg.waitForTimeout(1500);
    say(await waitSql(`select count(*) from job_runs where id > ${runsFrom} and job = 'ops-monitor' and trigger = 'manual'`, '1') === '1', 'Kiểm tra ngay: ghi lần chạy tác vụ theo dõi');

    await pg.locator('[data-testid=ops-settings-toggle]').click(); await pg.waitForTimeout(800);
    const s = flat(await pg.locator('[data-testid=ops-settings]').innerText());
    say(s.includes('Bản sao lưu cũ nhất cho phép') && s.includes('Khôi phục thử lại sau tối đa') && s.includes('Đang gửi tới'), 'phần Ngưỡng & email');
    say(await pg.locator('[data-testid=ops-backup-hours]').inputValue() === sql('select backup_max_age_hours from ops_settings'), 'ngưỡng đọc từ cấu hình');
    await pg.locator('[data-testid=ops-guide-toggle]').click(); await pg.waitForTimeout(500);
    const g = flat(await pg.locator('[data-testid=ops-guide]').innerText());
    say(g.includes('scarletsails-erp-restore-drill') && g.includes('OFFSITE_CMD') && g.includes('CREATEDB'), 'hướng dẫn cài đặt: lịch sao lưu, chép ngoài, khôi phục thử');
    await pg.screenshot({ path: 'erp/erp-237-settings.png', fullPage: true });
  } finally {
    sql(`delete from ops_backup_runs where id > ${bkFrom}`);
    sql(`delete from job_runs where id > ${runsFrom} and trigger = 'manual'`);
    sql(`delete from audit_log where id > ${auditFrom} and entity = 'job'`);
    sql('delete from ops_alerts');
    sql(`insert into ops_alerts select * from json_populate_recordset(null::ops_alerts, '${alerts.replace(/'/g, "''")}'::json)`);
    const o = JSON.parse(state);
    const q = (v) => (v ? `'${v.replace(/'/g, "''")}'` : 'null');
    sql(`update ops_state set last_check_at = ${q(o.last_check_at)}, last_notify_at = ${q(o.last_notify_at)}, last_notify_error = ${q(o.last_notify_error)} where id = 1`);
    console.log('dọn:', sql('select count(*) from ops_backup_runs'));
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();
