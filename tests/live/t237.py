# Thử live: vận hành hệ thống (193) — trạng thái tác vụ nền (đăng ký chung, giữ khoá cấu hình), chạy ngay (nền, 202) + lịch sử + nhật ký kiểm toán,
# tác vụ tắt / không có → 400 / 404; script máy chủ deploy/backup-db.sh (ảnh chụp chung pg_dump + đếm dòng, manifest, mã băm tệp đính kèm, chép ra ngoài
# thành công / lỗi, bước lỗi được ghi kèm thông báo tiếng Việt) và deploy/restore-drill.sh (CSDL tạm, so số dòng + mã băm, phát hiện lệch, xoá CSDL tạm);
# đánh giá cảnh báo; email cảnh báo qua SMTP giả (không gửi lặp, nhắc lại, báo đã ổn, gửi lỗi được ghi), dọn lịch sử tác vụ cũ; cấu hình + kiểm tra +
# nhật ký thay đổi; quyền.
# Tự chạy tests/live/smtp_sink.py (cổng 2537). Cần Git Bash (C:/Program Files/Git/bin/bash.exe) và PostgreSQL 17 client.
# Chạy: python -I tests/live/t237.py run | clean.
import email, html as htmllib, json, os, re, shutil, subprocess, sys, time, urllib.parse, urllib.request, urllib.error
from email import policy
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
SP = os.path.join(HERE, "state237.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
BASH = "C:/Program Files/Git/bin/bash.exe"
PGBIN = "C:\\Program Files\\PostgreSQL\\17\\bin"
PGURI = "postgresql://postgres@localhost:55700/erp_dev"
BK, OFF, ATT, FAKE = "C:/temp/bk237", "C:/temp/bk237off", "C:/temp/att237", "C:/temp/fake237"
SMTP_DIR, SMTP_PORT = "C:/temp/smtp237", 2537
MAIL_TO = "it.t237@congty.vn"
JOBS = {"intra", "einvoice-sync", "recurring-vouchers", "crm-reminders", "debt-reminders", "todo-digest", "change-log-purge", "error-notify", "error-purge",
        "attachment-sweep", "import-purge", "ops-monitor", "report-export-purge", "report-usage-purge", "report-schedules", "approval-reminders", "webhooks", "ai-schedules", "crm-care-rules", "crm-campaigns", "scrape-alerts", "agents", "dms-retention", "shift-replan"}
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1):
    headers = {"User-Agent": "t237-script", "X-Company-Id": str(company)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + urllib.parse.quote(path, safe="/?=&:%"), method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})["token"]


def wait_for(fn, timeout=8.0, step=0.3):
    end = time.time() + timeout
    while True:
        v = fn()
        if v or time.time() > end:
            return v
        time.sleep(step)


def script(name, fake=False, **env):
    e = dict(os.environ)
    e["PATH"] = (FAKE.replace("/", "\\") + ";" if fake else "") + PGBIN + ";" + e["PATH"]
    e.update({"PGURI": PGURI, "BACKUP_DIR": BK, "LANG": "C.UTF-8"})
    e.update(env)
    r = subprocess.run([BASH, os.path.join(ROOT, "deploy", name)], env=e, capture_output=True, text=True, encoding="utf-8", errors="replace")
    print("   " + (r.stdout + r.stderr).strip().replace("\n", "\n   "))
    return r.returncode


def last_run(kind):
    row = sql(f"select row_to_json(r) from ops_backup_runs r where kind = '{kind}' and id > {st['bk_from']} order by id desc limit 1")
    return json.loads(row) if row else None


def status(A):
    return call("GET", "/admin/ops/status", token=A)


def chk(s, key):
    return next((c for c in s["checks"] if c["key"] == key), None)


def mails():
    return sorted(os.path.join(SMTP_DIR, f) for f in os.listdir(SMTP_DIR))


def mail_html(path):
    msg = email.message_from_bytes(open(path, "rb").read(), policy=policy.default)
    return msg["subject"], htmllib.unescape(msg.get_body(("html",)).get_content())


def mail_settings(enabled):
    return {"enabled": enabled, "host": "localhost", "port": SMTP_PORT, "use_tls": False, "username": None, "password_env": None,
            "from_address": "erp.t237@congty.vn", "from_name": "ERP 237", "remind_overdue": False, "remind_debt": False, "notify_recurring": False,
            "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False}


SETTINGS = {"backup_max_age_hours": 26, "drill_max_age_days": 90, "offsite_required": True, "error_spike_24h": 100000, "disk_min_free_pct": 1,
            "job_error_streak": 3, "job_runs_keep_days": 90, "notify_enabled": True, "notify_emails": MAIL_TO, "notify_company_id": 1, "renotify_hours": 24}

step = sys.argv[1]
if step == "run":
    for d in (BK, OFF, ATT, FAKE, SMTP_DIR):
        shutil.rmtree(d, ignore_errors=True)
    for d in (BK, ATT + "/1/ab", FAKE, SMTP_DIR):
        os.makedirs(d)
    smtp = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP_DIR, str(SMTP_PORT)])
    try:
        A = login("admin", "Admin@123")
        st.update({
            "settings": sql("select row_to_json(s) from ops_settings s where id = 1"), "state": sql("select row_to_json(s) from ops_state s where id = 1"),
            "alerts": sql("select coalesce(json_agg(a), '[]') from ops_alerts a"),
            "audit_from": int(sql("select coalesce(max(id), 0) from audit_log")), "cl_from": int(sql("select coalesce(max(id), 0) from change_log")),
            "mail_from": int(sql("select coalesce(max(id), 0) from mail_log")), "bk_from": int(sql("select coalesce(max(id), 0) from ops_backup_runs")),
            "runs_from": int(sql("select coalesce(max(id), 0) from job_runs")),
            "mail_existed": sql("select count(*) from mail_settings where company_id = 1") == "1",
        })
        save()

        # 1. Quyền: chỉ quản trị hệ thống.
        rv = call("POST", "/roles", {"code": "T237V", "name": "Thu van hanh 237", "permissions": ["voucher.view"]}, token=A)["id"]
        st["roles"] = [rv]; save()
        uv = call("POST", "/users", {"must_change_password": False, "username": "t237v", "full_name": "t237v", "email": None, "password": "T237@pass1",
                                     "role_id": rv, "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = [uv]; save()
        V = login("t237v", "T237@pass1")
        call("GET", "/admin/ops/status", expect=403, token=V)
        call("GET", "/admin/ops/settings", expect=403, token=V)
        call("POST", "/admin/ops/jobs/intra/run", {}, expect=403, token=V)
        call("POST", "/admin/ops/check-now", {}, expect=403, token=V)

        # 2. Trạng thái: mọi tác vụ nền từ bộ lập lịch chung, đã chạy theo lịch kể từ khi máy chủ khởi động.
        s = status(A)
        keys = {j["key"] for j in s["jobs"]}
        check(keys == JOBS, f"đủ {len(JOBS)} tác vụ nền: {sorted(keys)}")
        intra = next(j for j in s["jobs"] if j["key"] == "intra")
        check(intra["enabled"] and intra["interval_label"] == "15 giây" and intra["last_status"] == "ok" and intra["runs_total"] > 0,
              f"giao dịch nội bộ chạy theo lịch 15 giây: {intra['runs_total']} lần")
        sweep = next(j for j in s["jobs"] if j["key"] == "attachment-sweep")
        check(not sweep["enabled"] and "Attachments:Store" in sweep["disabled_reason"], "dọn tệp tắt khi tệp nằm trong CSDL, ghi rõ lý do")
        check(all(chk(s, k) for k in ("backup", "drill", "errors")) and any(c["key"].startswith("disk:") for c in s["checks"]) and s["db_size"] > 0
              and len(s["disks"]) >= 1, "mục kiểm tra: sao lưu, khôi phục thử, lỗi, ổ đĩa; dung lượng CSDL")
        check(any(c["key"] == "job:intra" and c["level"] == "ok" for c in s["checks"]), "tác vụ chạy ổn → mục ổn")

        # 3. Chạy ngay: chạy ở nền (202), ghi lịch sử chạy tay + người chạy + nhật ký kiểm toán.
        call("POST", "/admin/ops/jobs/change-log-purge/run", {}, expect=202, token=A)
        run = wait_for(lambda: sql(f"select status || '|' || trigger || '|' || user_id from job_runs where id > {st['runs_from']} and job = 'change-log-purge' limit 1"), 10)
        check(run == "ok|manual|1", f"lịch sử chạy tay: {run}")
        runs = call("GET", "/admin/ops/jobs/change-log-purge/runs", token=A)
        check(runs[0]["trigger"] == "manual" and runs[0]["username"] == "admin" and runs[0]["duration_ms"] >= 0, "danh sách lịch sử có người chạy")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'run' and entity = 'job' and detail like '%change-log-purge%'") == "1",
              "nhật ký kiểm toán: chạy ngay")
        r = call("POST", "/admin/ops/jobs/attachment-sweep/run", {}, expect=400, token=A)
        check("tắt trong cấu hình máy chủ" in r["message"], f"tác vụ tắt không chạy tay được: {r['message']}")
        call("POST", "/admin/ops/jobs/khong-co/run", {}, expect=404, token=A)
        call("GET", "/admin/ops/jobs/khong-co/runs", expect=404, token=A)

        # 4. Sao lưu bằng script máy chủ: đếm dòng cùng ảnh chụp với pg_dump, mã băm tệp đính kèm, chép ra ngoài.
        for p, c in (("/1/ab/hoa-don.pdf", b"%PDF-1.4 t237"), ("/1/ab/hop-dong.png", b"\x89PNG t237"), ("/ghi-chu.txt", "Tệp đính kèm t237".encode())):
            open(ATT + p, "wb").write(c)
        rc = script("backup-db.sh", ATTACH_DIR=ATT, OFFSITE_CMD=f'mkdir -p {OFF} && cp $BACKUP_FILES {OFF}/')
        b1 = last_run("backup")
        check(rc == 0 and b1 and b1["status"] == "ok" and b1["tables_count"] > 200 and b1["rows_total"] > 0 and b1["files_count"] == 3
              and b1["offsite_status"] == "ok" and b1["size_bytes"] > 0 and b1["disk_free_pct"] is not None and b1["db_name"] == "erp_dev",
              f"sao lưu ghi lịch sử: {b1 and {k: b1[k] for k in ('status', 'tables_count', 'rows_total', 'files_count', 'offsite_status')}}")
        dump = b1["file_path"]
        man = json.load(open(dump + ".manifest.json", encoding="utf-8"))
        check(man["tables"]["accounts"] == int(sql("select count(*) from accounts")) and man["files_count"] == 3 and man["attachments_sha256"].endswith(".sha256"),
              "manifest: số dòng từng bảng + tệp mã băm")
        check(sql(f"select (details->>'accounts')::int from ops_backup_runs where id = {b1['id']}") == str(man["tables"]["accounts"]), "chi tiết số dòng lưu kèm lịch sử")
        check(sorted(os.listdir(OFF)) == sorted(os.path.basename(f) for f in os.listdir(BK)), "OFFSITE_CMD nhận đủ các tệp vừa tạo")
        s = status(A)
        check(s["backups"][0]["id"] == b1["id"] and chk(s, "backup")["level"] == "ok" and chk(s, "offsite")["level"] == "ok", "màn hình: sao lưu ổn, đã chép ra ngoài")

        # 5. Sao lưu lỗi (pg_dump giả lập lỗi): ghi bước lỗi + thông báo tiếng Việt, không để lại tệp dở.
        open(FAKE + "/pg_dump", "w", encoding="utf-8", newline="\n").write("#!/usr/bin/env bash\necho \"pg_dump: lỗi giả lập t237 — đĩa đầy\" >&2\nexit 1\n")
        rc = script("backup-db.sh", fake=True)
        b2 = last_run("backup")
        check(rc != 0 and b2["id"] > b1["id"] and b2["status"] == "error" and "bước pg_dump" in b2["message"] and "lỗi giả lập t237 — đĩa đầy" in b2["message"]
              and b2["file_path"] is None, f"sao lưu lỗi được ghi: {b2['message']}")
        check(not any(f.endswith(".part") for f in os.listdir(BK)), "không để lại tệp .part")
        c = chk(status(A), "backup")
        check(c["level"] == "crit" and "lỗi giả lập" in c["message"], f"bản cuối lỗi → nghiêm trọng: {c['message'][:90]}")

        # 6. Chép ra ngoài lỗi: bản sao lưu vẫn thành công, trạng thái chép lỗi → nghiêm trọng.
        rc = script("backup-db.sh", ATTACH_DIR=ATT, OFFSITE_CMD='echo "không kết nối được kho t237" >&2; exit 3')
        b3 = last_run("backup")
        check(rc == 0 and b3["status"] == "ok" and b3["offsite_status"] == "error" and "mã 3" in b3["offsite_note"] and "không kết nối được kho t237" in b3["offsite_note"],
              f"chép ra ngoài lỗi: {b3['offsite_note']}")
        s = status(A)
        check(chk(s, "backup")["level"] == "ok" and chk(s, "offsite")["level"] == "crit", "sao lưu ổn, chép ra ngoài lỗi → nghiêm trọng")

        # 7. Khôi phục thử bản mới nhất: CSDL tạm, so số dòng + mã băm, ghi kết quả, xoá CSDL tạm.
        rc = script("restore-drill.sh")
        d1 = last_run("restore_drill")
        check(rc == 0 and d1["status"] == "ok" and d1["tables_mismatch"] == 0 and d1["files_count"] == 3 and d1["files_bad"] == 0
              and d1["tables_count"] == b3["tables_count"] and d1["rows_total"] == b3["rows_total"] and d1["backup_run_id"] == b3["id"]
              and d1["backup_age_hours"] is not None and d1["db_name"] == "erp_dev_restoredrill",
              f"khôi phục thử khớp: {d1['tables_count']} bảng, {d1['rows_total']} dòng, tệp {d1['files_count']}")
        check(sql("select count(*) from pg_database where datname = 'erp_dev_restoredrill'") == "0", "đã xoá CSDL tạm")
        check(chk(status(A), "drill")["level"] == "ok", "màn hình: khôi phục thử ổn")

        # 8. Khôi phục thử phát hiện lệch: sửa manifest (số dòng) và tệp mã băm (một tệp) của bản mới nhất.
        mp = b3["file_path"] + ".manifest.json"
        txt = open(mp, encoding="utf-8").read()
        txt = re.sub(r'("accounts" : )(\d+)', lambda m: m.group(1) + str(int(m.group(2)) + 1), txt)
        open(mp, "w", encoding="utf-8", newline="\n").write(txt)
        hp = os.path.join(BK, json.loads(txt)["attachments_sha256"])
        lines = open(hp, encoding="utf-8").read().splitlines()
        lines[0] = "0" * 64 + lines[0][64:]
        open(hp, "w", encoding="utf-8", newline="\n").write("\n".join(lines) + "\n")
        rc = script("restore-drill.sh", **{"DRILL_DB": "erp_dev_t237_restoredrill"})
        d2 = last_run("restore_drill")
        details = json.loads(sql(f"select details from ops_backup_runs where id = {d2['id']}"))
        check(rc != 0 and d2["status"] == "error" and d2["tables_mismatch"] == 1 and d2["files_bad"] == 1 and "1 bảng lệch" in d2["message"]
              and "1 tệp đính kèm sai" in d2["message"] and details["accounts"][0] == details["accounts"][1] + 1 and d2["db_name"] == "erp_dev_t237_restoredrill",
              f"phát hiện lệch: {d2['message']} {details}")
        check(sql("select count(*) from pg_database where datname like '%t237_restoredrill'") == "0", "CSDL tạm đặt tên riêng cũng được xoá")
        r = subprocess.run([BASH, os.path.join(ROOT, "deploy", "restore-drill.sh"), b3["file_path"]], capture_output=True, text=True, encoding="utf-8",
                           env=dict(os.environ, PATH=PGBIN + ";" + os.environ["PATH"], PGURI=PGURI, DRILL_DB="erp_dev"))
        check(r.returncode != 0 and "trùng CSDL đang chạy" in r.stdout + r.stderr, "từ chối khôi phục thử vào CSDL đang chạy")
        r = subprocess.run([BASH, os.path.join(ROOT, "deploy", "restore-drill.sh"), b3["file_path"]], capture_output=True, text=True, encoding="utf-8",
                           env=dict(os.environ, PATH=PGBIN + ";" + os.environ["PATH"], PGURI=PGURI, DRILL_DB="erp_dev_copy"))
        check(r.returncode != 0 and "restoredrill" in r.stdout + r.stderr, "tên CSDL tạm phải chứa 'restoredrill'")
        c = chk(status(A), "drill")
        check(c["level"] == "crit" and "bảng lệch" in c["message"], "màn hình: khôi phục thử lỗi → nghiêm trọng")

        # 9. Cấu hình: kiểm tra, lưu, nhật ký kiểm toán + nhật ký thay đổi.
        g = call("GET", "/admin/ops/settings", token=A)
        check(g["backup_max_age_hours"] == json.loads(st["settings"])["backup_max_age_hours"] and "companies" in g, "đọc cấu hình")
        for bad, word in (({"disk_min_free_pct": 0}, "đĩa"), ({"backup_max_age_hours": 0}, "sao lưu"), ({"notify_emails": "khong-phai-email"}, "email"),
                          ({"renotify_hours": 0}, "Nhắc lại")):
            r = call("PUT", "/admin/ops/settings", dict(SETTINGS, **bad), expect=400, token=A)
            check(word.lower() in r["message"].lower(), f"từ chối cấu hình sai: {r['message']}")
        call("PUT", "/admin/ops/settings", dict(SETTINGS, notify_company_id=99999), expect=400, token=A)
        call("PUT", "/admin/ops/settings", SETTINGS, token=A)
        g = call("GET", "/admin/ops/settings", token=A)
        check(g["recipients"] == [MAIL_TO] and not g["recipients_default"] and g["mail_company_id"] == 1 and g["updated_at"], "lưu cấu hình, người nhận riêng")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ops_settings' and action = 'update'") == "1", "nhật ký kiểm toán: sửa cấu hình")
        cl = call("GET", "/admin/change-log?table=ops_settings", token=A)
        check(any(x.get("table_label") == "Cấu hình vận hành" and x["op"] == "U" for x in cl["groups"])
              and any(t["code"] == "ops_settings" for t in cl["tables"]), "nhật ký thay đổi: Cấu hình vận hành")

        # 10. Email cảnh báo: gửi các cảnh báo mới, không gửi lặp.
        call("PUT", "/mail/settings", mail_settings(True), token=A)
        sql("delete from ops_alerts")
        call("POST", "/admin/ops/check-now", {}, token=A)
        sent = sql(f"select count(*) || '|' || min(to_address) || '|' || min(status) from mail_log where id > {st['mail_from']} and kind = 'ops-alert'")
        check(sent == f"1|{MAIL_TO}|sent", f"đã gửi email cảnh báo: {sent}")
        subj, html = mail_html(mails()[0])
        check(subj.startswith("[ERP] Cảnh báo vận hành:") and "nghiêm trọng" in subj and "Khôi phục thử" in html and "bảng lệch" in html
              and "Chép bản sao lưu ra ngoài máy chủ" in html and "Vận hành hệ thống" in html, f"nội dung thư: {subj}")
        check(sql("select count(*) from ops_alerts where notified_at is null") == "0" and sql("select count(*) from ops_alerts where key in ('drill', 'offsite')") == "2",
              "cảnh báo đã đánh dấu đã gửi")
        check(sql(f"select status || '|' || trigger from job_runs where id > {st['runs_from']} and job = 'ops-monitor' order by id desc limit 1") == "ok|manual",
              "kiểm tra ngay ghi lịch sử tác vụ")
        call("POST", "/admin/ops/check-now", {}, token=A)
        check(len(mails()) == 1, "kiểm tra lại không gửi lặp" + ("" if len(mails()) == 1 else " — thư thêm: " + " | ".join(mail_html(m)[1][:400] for m in mails()[1:])))

        # 11. Nhắc lại sau renotify_hours.
        call("PUT", "/admin/ops/settings", dict(SETTINGS, renotify_hours=1), token=A)
        sql("update ops_alerts set notified_at = now() - interval '61 minutes' where key = 'drill'")
        call("POST", "/admin/ops/check-now", {}, token=A)
        check(wait_for(lambda: len(mails()) == 2, 5), "quá giờ nhắc lại → gửi lại")
        subj, html = mail_html(mails()[1])
        check("Khôi phục thử" in html and "Còn" in html and "đã báo trước đó" in html, "thư nhắc lại nêu cảnh báo còn mở")

        # 12. Hết lỗi → báo "đã ổn trở lại" một lần.
        rc = script("backup-db.sh", ATTACH_DIR=ATT, OFFSITE_CMD=f'cp $BACKUP_FILES {OFF}/')
        rc2 = script("restore-drill.sh")
        check(rc == 0 and rc2 == 0 and last_run("restore_drill")["status"] == "ok", "sao lưu + khôi phục thử lại thành công")
        call("POST", "/admin/ops/check-now", {}, token=A)
        check(wait_for(lambda: len(mails()) == 3, 5), "có thư báo đã ổn")
        subj, html = mail_html(mails()[2])
        check("Đã ổn trở lại" in html and "Khôi phục thử" in html and "Chép bản sao lưu ra ngoài máy chủ" in html, f"thư đã ổn: {subj}")
        check(sql("select count(*) from ops_alerts where key in ('drill', 'offsite', 'backup')") == "0", "cảnh báo đã ổn được xoá")
        call("POST", "/admin/ops/check-now", {}, token=A)
        check(len(mails()) == 3, "không báo đã ổn lặp lại")

        # 13. Gửi thử; gửi lỗi được ghi (màn hình hiện lỗi, tác vụ ghi lỗi).
        r = call("POST", "/admin/ops/settings/test-mail", {}, token=A)
        check(r["recipients"] == [MAIL_TO] and wait_for(lambda: len(mails()) == 4, 5), "gửi thử")
        call("PUT", "/mail/settings", mail_settings(False), token=A)
        r = call("POST", "/admin/ops/settings/test-mail", {}, expect=400, token=A)
        check("gửi thư" in r["message"], f"chưa bật gửi thư → báo rõ: {r['message']}")
        call("PUT", "/admin/ops/settings", dict(SETTINGS, disk_min_free_pct=90), token=A)
        call("POST", "/admin/ops/check-now", {}, token=A)
        s = status(A)
        mon = next(j for j in s["jobs"] if j["key"] == "ops-monitor")
        check(s["last_notify_error"] and "gửi thư" in s["last_notify_error"] and mon["last_status"] == "error" and "Gửi email cảnh báo" in mon["last_error"],
              f"gửi lỗi được ghi: {s['last_notify_error']}")
        check(any(c["key"].startswith("disk:") and c["level"] == "crit" for c in s["checks"])
              and sql("select count(*) from ops_alerts where key like 'disk:%' and notified_at is null") != "0", "ổ đĩa dưới ngưỡng → cảnh báo chờ gửi")

        # 14. Dọn lịch sử tác vụ quá số ngày giữ.
        oid = sql("insert into job_runs (job, started_at, finished_at, duration_ms, status, trigger) values ('intra', now() - interval '100 days', now() - interval '100 days', 1, 'ok', 'schedule') returning id").splitlines()[0]
        call("PUT", "/admin/ops/settings", SETTINGS, token=A)
        call("POST", "/admin/ops/check-now", {}, token=A)
        check(sql(f"select count(*) from job_runs where id = {oid}") == "0", "dọn lịch sử tác vụ cũ hơn 90 ngày")
        print("T237 xong")
    finally:
        smtp.terminate()
        save()

elif step == "clean":
    s = st.get("settings")
    if s:
        o = json.loads(s)
        cols = ["backup_max_age_hours", "drill_max_age_days", "offsite_required", "error_spike_24h", "disk_min_free_pct", "job_error_streak", "job_runs_keep_days",
                "notify_enabled", "renotify_hours"]
        sets = ", ".join(f"{c} = {str(o[c]).lower()}" for c in cols)
        sql(f"""update ops_settings set {sets}, notify_emails = '{o['notify_emails'].replace("'", "''")}', notify_company_id = {o['notify_company_id'] or 'null'},
                updated_at = {"'" + o['updated_at'] + "'" if o['updated_at'] else 'null'}, updated_by = {o['updated_by'] or 'null'} where id = 1""")
    so = st.get("state")
    if so:
        o = json.loads(so)
        q = lambda v: "'" + v.replace("'", "''") + "'" if v else "null"
        sql(f"update ops_state set last_check_at = {q(o['last_check_at'])}, last_notify_at = {q(o['last_notify_at'])}, last_notify_error = {q(o['last_notify_error'])} where id = 1")
    if "alerts" in st:
        sql("delete from ops_alerts")
        a = st["alerts"].replace("'", "''")
        sql(f"insert into ops_alerts select * from json_populate_recordset(null::ops_alerts, '{a}'::json)")
    if "bk_from" in st:
        sql(f"delete from ops_backup_runs where id > {st['bk_from']}")
    if "runs_from" in st:
        sql(f"delete from job_runs where id > {st['runs_from']} and trigger = 'manual'")
    for u in st.get("users", []):
        sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; delete from user_companies where user_id = {u}; delete from users where id = {u}")
    for r in st.get("roles", []):
        sql(f"delete from roles where id = {r}")
    if "mail_existed" in st and not st["mail_existed"]:
        sql("delete from mail_settings where company_id = 1")
    if "mail_from" in st:
        sql(f"delete from mail_log where id > {st['mail_from']} and kind = 'ops-alert'")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ops_settings', 'job', 'role', 'user', 'mail_settings')")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']} and table_name in ('ops_settings', 'roles', 'users', 'user_companies', 'mail_settings')")
    for db in ("erp_dev_restoredrill", "erp_dev_t237_restoredrill"):
        sql(f"drop database if exists {db}")
    for d in (BK, OFF, ATT, FAKE, SMTP_DIR):
        shutil.rmtree(d, ignore_errors=True)
    if os.path.exists(SP):
        os.remove(SP)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from ops_backup_runs"), sql("select count(*) from mail_settings"),
          sql("select notify_enabled || '/' || backup_max_age_hours from ops_settings"))
