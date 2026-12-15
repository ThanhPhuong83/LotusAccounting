# Thử live: chống quét dữ liệu (236) — chặn bot AI theo User-Agent (403), giới hạn lượt gọi mỗi phút theo tài khoản / theo IP (429, Retry-After),
# dải IP miễn, phát hiện đọc khối lượng lớn / mở lần lượt nhiều bản ghi (sự kiện, kết thúc phiên lý do "scrape"), hạn mức số dòng xuất mỗi ngày
# (lưới Excel / PDF, báo cáo phân tích xuất ngay / xuất nền) + dấu người xuất ở chân trang, email cảnh báo (tác vụ nền scrape-alerts, smtp_sink cổng 2577),
# X-Robots-Tag, phân quyền, nhật ký kiểm toán.
# Giả nhiều địa chỉ IP bằng X-Forwarded-For (API tin proxy loopback). CSDL dev miễn 127.0.0.1 / ::1 nên lượt gọi của admin không bị tính.
# Kịch bản đổi cấu hình chống quét / Nhật ký lỗi / thư điện tử đơn vị 1 rồi trả lại (cả khi clean). Chạy: python -I tests/live/t277.py run | clean.
import email, html as htmllib, io, json, os, shutil, subprocess, sys, time, urllib.request, urllib.error, zipfile
from email import policy
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state277.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
SMTP_PORT, SMTP_DIR, MAIL_TO = 2577, "C:/temp/smtp277", "qtv.t277@congty.vn"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def raw(method, path, body=None, token=None, ip=None, ua="t277-script", company=None, data=None):
    h = {"User-Agent": ua, "X-Company-Id": str(company or st.get("cid") or 1)}
    if token:
        h["Authorization"] = "Bearer " + token
    if ip:
        h["X-Forwarded-For"] = ip
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), dict(e.headers)


def call(method, path, body=None, expect=200, token=None, ip=None, ua="t277-script", company=None):
    code, out, _ = raw(method, path, body, token, ip, ua, company)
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


def login(u, p, ip=None):
    return call("POST", "/auth/login", {"username": u, "password": p}, company=1, ip=ip)["token"]


def wait_for(fn, timeout=8.0, step=0.3):
    end = time.time() + timeout
    while True:
        v = fn()
        if v or time.time() > end:
            return v
        time.sleep(step)


def burst(n, method, path, token=None, ip=None):
    """Gọi n lần, trả danh sách mã trả về (không in từng lượt)."""
    return [raw(method, path, None, token, ip)[0] for _ in range(n)]


def events(after=None):
    return sql(f"select string_agg(kind || ':' || action || ':' || coalesce(u.username, '-') || ':' || count || '/' || limit_value, ',' order by e.id) "
               f"from scrape_events e left join users u on u.id = e.user_id where e.id > {after if after is not None else st['ev_from']}")


def guard(**kw):
    """Cấu hình chống quét: mặc định thử (ngưỡng nhỏ) + ghi đè."""
    base = {"enabled": True, "user_per_minute": 0, "ip_per_minute": 0, "window_minutes": 10, "read_limit": 0, "detail_limit": 0, "end_session": False,
            "notify": True, "block_bots": True, "bot_agents": ["GPTBot", "ClaudeBot", "CCBot"], "exempt_ranges": [{"range": "127.0.0.1", "note": None},
            {"range": "::1", "note": None}], "export_rows_per_day": 0, "export_stamp": True}
    base.update(kw)
    return base


def put_guard(expect=200, **kw):
    return call("PUT", "/admin/login-security/scrape-guard", guard(**kw), token=A, expect=expect)


def fresh(**kw):
    """Lưu cấu hình rồi đặt lại bộ đếm (lượt gọi của các bước trước / lần chạy trước không ảnh hưởng)."""
    put_guard(**kw)
    call("POST", "/admin/login-security/scrape-guard/reset", {}, token=A)


def grid(n, title="Danh sach thu 277"):
    return {"title": title, "subtitle": None, "columns": [{"title": "Mã", "type": "text", "width": 80}, {"title": "Số tiền", "type": "money", "width": 120}],
            "rows": [[f"M{i:04}", 1000 * i] for i in range(n)], "totals": None, "file_name": "thu277"}


def footer(xlsx_bytes):
    z = zipfile.ZipFile(io.BytesIO(xlsx_bytes))
    s = z.read("xl/worksheets/sheet1.xml").decode("utf-8")
    i = s.find("<oddFooter>")
    return htmllib.unescape(s[i + 11:s.find("</oddFooter>")]) if i >= 0 else ""


def restore():
    """Trả cấu hình chống quét, Nhật ký lỗi, thư điện tử đơn vị 1, số dòng đã xuất hôm nay của admin."""
    if st.get("guard"):
        g = json.loads(st["guard"])
        bots = "{" + ",".join(g["bot_agents"]) + "}"
        sql(f"update scrape_guard_settings set enabled = {g['enabled']}, user_per_minute = {g['user_per_minute']}, ip_per_minute = {g['ip_per_minute']}, "
            f"window_minutes = {g['window_minutes']}, read_limit = {g['read_limit']}, detail_limit = {g['detail_limit']}, end_session = {g['end_session']}, "
            f"notify = {g['notify']}, block_bots = {g['block_bots']}, bot_agents = '{bots}', exempt_ranges = '{json.dumps(g['exempt_ranges'])}'::jsonb, "
            f"export_rows_per_day = {g['export_rows_per_day']}, export_stamp = {g['export_stamp']}, "
            f"updated_at = {chr(39) + g['updated_at'] + chr(39) if g['updated_at'] else 'null'}, updated_by = {g['updated_by'] or 'null'} where id = 1")
    if st.get("errlog"):
        o = json.loads(st["errlog"])
        sql(f"update error_log_settings set notify_emails = '{o['notify_emails'].replace(chr(39), chr(39) * 2)}', "
            f"notify_company_id = {o['notify_company_id'] or 'null'} where id = 1")
    if "mail" in st:
        sql("delete from mail_settings where company_id = 1")
        if st["mail"]:
            m = st["mail"]
            sql(f"insert into mail_settings select * from json_populate_record(null::mail_settings, '{m.replace(chr(39), chr(39) * 2)}'::json)")
    if st.get("paused_job"):
        sql("delete from job_overrides where job = 'scrape-alerts'")
    if "admin_usage" in st:
        sql(f"delete from export_usage where user_id = 1 and day = '{st['today']}'")
        if st["admin_usage"]:
            r, f = st["admin_usage"].split("|")
            sql(f"insert into export_usage (user_id, day, rows, files) values (1, '{st['today']}', {r}, {f})")


step = sys.argv[1]
if step == "run":
    shutil.rmtree(SMTP_DIR, ignore_errors=True); os.makedirs(SMTP_DIR)
    smtp = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP_DIR, str(SMTP_PORT)])
    try:
        A = login("admin", "Admin@123")
        st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"),
                                                                                     ("ev_from", "scrape_events"), ("mail_from", "mail_log"))})
        st["guard"] = sql("select row_to_json(s)::text from scrape_guard_settings s where id = 1")
        st["errlog"] = sql("select row_to_json(s)::text from error_log_settings s where id = 1")
        st["mail"] = sql("select row_to_json(m)::text from mail_settings m where company_id = 1")
        st["today"] = sql("select (now() at time zone 'Asia/Ho_Chi_Minh')::date")
        st["admin_usage"] = sql(f"select rows || '|' || files from export_usage where user_id = 1 and day = '{st['today']}'")
        check(sql("select count(*) from job_overrides where job = 'scrape-alerts'") == "0", "tác vụ email cảnh báo đang chạy theo lịch mặc định")
        # Tạm dừng tác vụ nền gửi cảnh báo trong lúc thử (bước 8 bấm chạy ngay) — trả lại khi xong / clean.
        call("PUT", "/admin/ops/jobs/scrape-alerts/control", {"paused": True, "interval_seconds": None, "note": "t277"}, token=A, company=1)
        st["paused_job"] = True
        save()
        cid = call("POST", "/companies", {"code": "T277", "name": "Don vi thu chong quet", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        for i in range(3):
            call("POST", "/partners", {"code": f"KH0{i}", "name": f"Khach {i}", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)
        st["roles"] = [call("POST", "/roles", {"code": "T277R", "name": "Nhan vien 277", "permissions": ["cat.view", "voucher.view"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u in ("t277a", "t277b"):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T277@pass1",
                                                       "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        UA_, UB_ = st["users"]

        # 1. Mặc định + quyền + X-Robots-Tag.
        d = call("GET", "/admin/login-security/scrape-guard", token=A)
        g0 = json.loads(st["guard"])
        check(d["enabled"] == g0["enabled"] and d["user_per_minute"] == g0["user_per_minute"] and "GPTBot" in d["bot_agents"] and "ClaudeBot" in d["bot_agents"]
              and set(d["kinds"]) == {"rate_user", "rate_ip", "read_volume", "detail_scan", "bot", "export_quota", "honeytoken"} and not d["emergency_disabled"],
              f"đọc cấu hình: {d['user_per_minute']}/{d['ip_per_minute']}/{d['read_limit']}/{d['detail_limit']}, {len(d['bot_agents'])} mẫu bot")
        check(sql("select enabled || '/' || user_per_minute || '/' || ip_per_minute || '/' || window_minutes || '/' || read_limit || '/' || detail_limit || '/' || "
                  "end_session || '/' || export_rows_per_day || '/' || export_stamp from scrape_guard_settings") in
              ("true/1200/3000/10/3000/600/false/0/true",) or g0["updated_at"] is not None, "mặc định của migration: 1200 / 3000 lượt mỗi phút, 3000 / 600 trong 10 phút, xuất không giới hạn")
        SA = login("t277a", "T277@pass1", ip="203.0.113.10")
        SB = login("t277b", "T277@pass1", ip="203.0.113.10")
        call("GET", "/admin/login-security/scrape-guard", token=SA, ip="203.0.113.10", expect=403)
        code, _, hd = raw("GET", "/partners", token=SA, ip="203.0.113.10")
        check(code == 200 and hd.get("X-Robots-Tag") == "noindex, nofollow, noarchive", f"phản hồi API có X-Robots-Tag: {hd.get('X-Robots-Tag')}")

        # 2. Kiểm nhập.
        r = put_guard(expect=400, user_per_minute=30)
        check("tối thiểu 60" in r["message"], f"tốc độ quá thấp bị từ chối: {r['message'][:120]}")
        r = put_guard(expect=400, exempt_ranges=[{"range": "abc", "note": None}])
        check("abc" in r["message"], f"dải IP sai bị từ chối: {r['message'][:120]}")
        r = put_guard(expect=400, bot_agents=[])
        check("ít nhất một mẫu" in r["message"], "bật chặn bot phải có mẫu")

        # 3. Bot AI: chặn cả khi từ IP được miễn, ghi một sự kiện cho nhiều lượt; mẫu thêm mới; tắt chặn.
        fresh()
        ev = st["ev_from"]
        for _ in range(3):
            r = call("POST", "/auth/login", {"username": "admin", "password": "x"}, ua="Mozilla/5.0 (compatible; ClaudeBot/1.0; +claudebot@anthropic.com)", expect=403)
        check(r["code"] == "bot_blocked", "User-Agent ClaudeBot → 403 trước cả đăng nhập")
        call("GET", "/partners", token=A, ua="Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; GPTBot/1.2; +https://openai.com/gptbot)", expect=403)
        check(events(ev) == "bot:block:-:1/0,bot:block:admin:1/0", f"sự kiện bot: một lần cho mỗi IP + mẫu: {events(ev)}")
        call("GET", "/partners", token=A, ua="EvilScraper/2.0", expect=200)
        put_guard(bot_agents=["GPTBot", "ClaudeBot", "evilscraper"])
        call("GET", "/partners", token=A, ua="EvilScraper/2.0", expect=403)
        put_guard(block_bots=False)
        call("GET", "/partners", token=A, ua="EvilScraper/2.0", expect=200)

        # 4. Giới hạn theo tài khoản: 60 lượt / phút; người khác cùng IP vẫn dùng được; đặt lại bộ đếm.
        fresh(user_per_minute=60)
        ev = int(sql("select coalesce(max(id), 0) from scrape_events"))
        codes = burst(60, "GET", "/partners", SA, "203.0.113.10")
        check(codes.count(200) == 60, f"60 lượt đầu được: {set(codes)}")
        code, out, hd = raw("GET", "/partners", token=SA, ip="203.0.113.10")
        body = json.loads(out)
        check(code == 429 and body["code"] == "rate_limited" and "60 lượt / phút" in body["message"] and hd.get("Retry-After") == "10",
              f"lượt 61 → 429 + Retry-After: {code} {body}")
        check(set(burst(5, "GET", "/partners", SA, "203.0.113.10")) == {429}, "vẫn bị tạm chặn trong phút đó")
        check(raw("GET", "/partners", token=SB, ip="203.0.113.10")[0] == 200, "tài khoản khác cùng IP không bị ảnh hưởng")
        check(events(ev) == "rate_user:throttle:t277a:61/60", f"ghi một sự kiện (không lặp mỗi lượt): {events(ev)}")
        check(raw("GET", "/partners", token=A)[0] == 200, "IP được miễn (127.0.0.1) không bị tính")
        call("POST", "/admin/login-security/scrape-guard/reset", {}, token=A)
        check(raw("GET", "/partners", token=SA, ip="203.0.113.10")[0] == 200, "quản trị đặt lại bộ đếm → dùng lại được")

        # 5. Giới hạn theo IP (kể cả chưa đăng nhập): 120 lượt / phút; IP khác không ảnh hưởng; dải miễn.
        fresh(ip_per_minute=120)
        ev = int(sql("select coalesce(max(id), 0) from scrape_events"))
        codes = burst(120, "GET", "/partners", None, "198.51.100.20")
        check(codes.count(401) == 120, f"120 lượt chưa đăng nhập → 401 bình thường: {set(codes)}")
        code, out, _ = raw("GET", "/partners", ip="198.51.100.20")
        check(code == 429 and "Địa chỉ IP này gọi quá 120" in out.decode("utf-8"), f"lượt 121 từ cùng IP → 429: {code}")
        check(raw("GET", "/partners", ip="198.51.100.21")[0] == 401, "IP khác không bị chặn")
        check(events(ev) == "rate_ip:throttle:-:121/120", f"sự kiện theo IP: {events(ev)}")
        check(sql(f"select ip from scrape_events where id > {ev}") == "198.51.100.20", "ghi đúng IP người dùng (X-Forwarded-For qua proxy tin cậy)")
        put_guard(ip_per_minute=120, exempt_ranges=[{"range": "127.0.0.1", "note": None}, {"range": "::1", "note": None}, {"range": "198.51.100.0/24", "note": "tich hop"}])
        check(raw("GET", "/partners", ip="198.51.100.20")[0] == 401, "thêm dải miễn → IP đó dùng lại được ngay")

        # 6. Đọc bất thường: mở lần lượt nhiều bản ghi / đọc khối lượng lớn → cảnh báo (vẫn cho đọc); tuỳ chọn kết thúc phiên.
        fresh(window_minutes=10, read_limit=100, detail_limit=50)
        ev = int(sql("select coalesce(max(id), 0) from scrape_events"))
        codes = [raw("GET", f"/vouchers/{900000 + i}", token=SA, ip="203.0.113.11")[0] for i in range(51)]
        check(401 not in codes and 429 not in codes, f"51 lượt mở chứng từ theo mã vẫn được trả lời (chỉ cảnh báo): {set(codes)}")
        burst(5, "GET", "/vouchers/900001", SA, "203.0.113.11")
        check(events(ev) == "detail_scan:alert:t277a:51/50", f"dò quét → một cảnh báo: {events(ev)}")
        check(sql(f"select detail || '|' || path from scrape_events where id > {ev}") == "51 lượt mở từng bản ghi trong 10 phút|/api/vouchers/900050", "chi tiết sự kiện")
        ev = int(sql("select coalesce(max(id), 0) from scrape_events"))
        codes = burst(101, "GET", "/partners", SB, "203.0.113.12")
        check(codes.count(200) == 101 and events(ev) == "read_volume:alert:t277b:101/100", f"đọc danh sách 101 lần / 10 phút → cảnh báo: {events(ev)}")
        fresh(window_minutes=10, read_limit=100, detail_limit=50, end_session=True)
        ev = int(sql("select coalesce(max(id), 0) from scrape_events"))
        codes = [raw("GET", f"/vouchers/{900000 + i}", token=SA, ip="203.0.113.11")[0] for i in range(50)]
        code, out, _ = raw("GET", "/vouchers/900099", token=SA, ip="203.0.113.11")
        body = json.loads(out)
        check(set(codes) <= {200, 404} and code == 401 and body["code"] == "session_ended" and "chống quét dữ liệu" in body["message"],
              f"bật kết thúc phiên → lượt 51 bị đăng xuất: {code} {body.get('message', '')[:90]}")
        check(raw("GET", "/partners", token=SA, ip="203.0.113.11")[0] == 401, "token cũ không dùng được nữa")
        check(sql(f"select revoked_reason from login_sessions where user_id = {UA_} order by login_at desc limit 1") == "scrape" and
              events(ev) == "detail_scan:end_session:t277a:51/50", "phiên ghi lý do scrape, sự kiện 'Kết thúc phiên'")
        h = call("GET", f"/admin/login-security/history?from={st['today']}&to={st['today']}", token=A)
        check(any(x["username"] == "t277a" and x["end_label"] == "Đọc dữ liệu bất thường (chống quét dữ liệu)" for x in h), "lịch sử đăng nhập hiện lý do")

        # 7. Hạn mức xuất 100 dòng / ngày + dấu người xuất.
        put_guard(export_rows_per_day=100)
        SB = login("t277b", "T277@pass1", ip="203.0.113.13")
        ev = int(sql("select coalesce(max(id), 0) from scrape_events"))
        code, out, _ = raw("POST", "/export/xlsx", grid(60), token=SB, ip="203.0.113.13")
        f = footer(out)
        check(code == 200 and f.startswith("&LXuất bởi t277b (T277B) lúc ") and f.endswith("&RTrang &P/&N"), f"xuất 60 dòng + dấu người xuất ở chân trang: {f}")
        code, out, _ = raw("POST", "/export/xlsx", grid(60), token=SB, ip="203.0.113.13")
        msg = json.loads(out)["message"]
        check(code == 429 and "Tệp này có 60 dòng, hôm nay bạn đã xuất 60 / 100" in msg, f"60 dòng nữa → vượt hạn mức: {msg}")
        check(raw("POST", "/export/pdf", grid(40), token=SB, ip="203.0.113.13")[0] == 200, "PDF 40 dòng (đủ 100) được")
        code, out, _ = raw("POST", "/export/xlsx", grid(1), token=SB, ip="203.0.113.13")
        check(code == 429 and "đã hết hạn mức 100 dòng" in json.loads(out)["message"], "hết hạn mức → 1 dòng cũng bị từ chối")
        check(sql(f"select rows || '/' || files from export_usage where user_id = {UB_} and day = '{st['today']}'") == "100/2", "đã xuất hôm nay: 100 dòng, 2 tệp")
        check(events(ev) == "export_quota:reject:t277b:120/100,export_quota:reject:t277b:101/100", f"sự kiện vượt hạn mức: {events(ev)}")
        u = call("GET", "/admin/login-security/scrape-guard/exports", token=A)
        check(any(x["username"] == "t277b" and x["rows"] == 100 and x["files"] == 2 for x in u), "màn quản trị: số dòng đã xuất theo tài khoản")
        # Báo cáo phân tích: xuất ngay và xuất nền kiểm hạn mức trước khi chạy (admin — trả lại số liệu ở cuối).
        sql(f"insert into export_usage (user_id, day, rows, files) values (1, '{st['today']}', 100, 1) on conflict (user_id, day) do update set rows = 100")
        q = {"query": {"from": "2026-03-01", "to": "2026-03-31", "group1": "item"}, "columns": ["label"], "title": "T277"}
        code, out, _ = raw("POST", "/report-engine/inventory/stock-analysis/xlsx", q, token=A, company=1)
        check(code == 429 and "đã hết hạn mức" in out.decode("utf-8"), f"báo cáo phân tích xuất ngay → 429: {code}")
        code, out, _ = raw("POST", "/report-engine/inventory/stock-analysis/xlsx", dict(q, background=True), token=A, company=1)
        check(code == 429 and "đã hết hạn mức" in out.decode("utf-8"), f"xuất nền → 429 trước khi vào hàng chờ: {code}")
        put_guard(export_rows_per_day=0, export_stamp=False)
        code, out, _ = raw("POST", "/report-engine/inventory/stock-analysis/xlsx", q, token=A, company=1)
        check(code == 200 and "Xuất bởi" not in footer(out), "bỏ hạn mức → xuất được; tắt dấu → chân trang không ghi người xuất")
        put_guard(export_stamp=True)
        code, out, _ = raw("POST", "/report-engine/inventory/stock-analysis/xlsx", q, token=A, company=1)
        check(code == 200 and footer(out).startswith("&LXuất bởi admin"), f"báo cáo phân tích có dấu người xuất: {footer(out)[:40]}")

        # 8. Email cảnh báo: tác vụ nền gom sự kiện chưa báo (trừ bot) gửi người nhận cảnh báo hệ thống.
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": SMTP_PORT, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp.t277@congty.vn", "from_name": "ERP 277", "remind_overdue": False, "remind_debt": False,
                                       "notify_recurring": False, "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False},
             token=A, company=1)
        sql(f"update error_log_settings set notify_emails = '{MAIL_TO}', notify_company_id = 1 where id = 1")
        # Sự kiện có sẵn trong CSDL dev trước khi thử: đánh dấu đã báo để thư chỉ gồm sự kiện của kịch bản.
        sql(f"update scrape_events set notified_at = coalesce(notified_at, now()) where id <= {st['ev_from']}")
        call("POST", "/admin/ops/jobs/scrape-alerts/run", {}, token=A, company=1, expect=202)
        sent = wait_for(lambda: sql(f"select to_address || '|' || status || '|' || subject from mail_log where id > {st['mail_from']} and kind = 'scrape-alert' limit 1"), 30, 1)
        check(sent.startswith(f"{MAIL_TO}|sent|[ERP] Cảnh báo quét dữ liệu: 9 sự kiện"), f"đã gửi thư cảnh báo: {sent}")
        msg = email.message_from_bytes(open(os.path.join(SMTP_DIR, os.listdir(SMTP_DIR)[0]), "rb").read(), policy=policy.default)
        html = htmllib.unescape(msg.get_body(("html",)).get_content())
        check("Mở lần lượt nhiều bản ghi (dò quét)" in html and "Kết thúc phiên" in html and "t277a" in html and "198.51.100.20" in html
              and "Vượt hạn mức xuất dữ liệu trong ngày" in html and "Bot / trình thu thập AI" not in html, "nội dung thư: các sự kiện, không gồm bot")
        check(sql(f"select count(*) from scrape_events where id > {st['ev_from']} and notified_at is null") == "0", "mọi sự kiện đã đánh dấu đã báo")
        fresh(notify=False, user_per_minute=60)
        burst(61, "GET", "/partners", SB, "203.0.113.14")
        call("POST", "/admin/ops/jobs/scrape-alerts/run", {}, token=A, company=1, expect=202)
        time.sleep(3)
        check(sql(f"select count(*) from mail_log where id > {st['mail_from']} and kind = 'scrape-alert'") == "1"
              and sql(f"select count(*) from scrape_events where id > {st['ev_from']} and notified_at is null") == "0", "tắt email → không gửi, không dồn sự kiện")

        # 9. Nhật ký sự kiện + kiểm toán; tắt hẳn.
        e = call("GET", f"/admin/login-security/scrape-guard/events?from={st['today']}&to={st['today']}&kind=detail_scan", token=A)
        check(len(e) >= 2 and all(x["kind"] == "detail_scan" for x in e) and e[0]["username"] == "t277a" and e[0]["action_label"] == "Kết thúc phiên"
              and e[0]["kind_label"] == "Mở lần lượt nhiều bản ghi (dò quét)", "lọc nhật ký theo loại, có nhãn")
        d = call("GET", "/admin/login-security/scrape-guard", token=A)
        check(d["last24h"]["detail_scan"] >= 2 and d["last24h"]["bot"] >= 2, f"thống kê 24 giờ: {d['last24h']}")
        n = sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'scrape_guard'")
        check(int(n) >= 15, f"nhật ký kiểm toán đổi cấu hình / đặt lại bộ đếm: {n}")
        put_guard(enabled=False, user_per_minute=60)
        check(set(burst(65, "GET", "/partners", SB, "203.0.113.15")) == {200}, "tắt chống quét → không giới hạn")
        call("GET", "/partners", token=A, ua="GPTBot/1.2", expect=200)
        print("TẤT CẢ OK")
    finally:
        smtp.terminate()
        restore()

elif step == "clean":
    restore()
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from partners where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "ev_from" in st:
        print(sql(f"delete from scrape_events where id > {st['ev_from']}"))
    if "mail_from" in st:
        print(sql(f"delete from mail_log where id > {st['mail_from']} and kind = 'scrape-alert'"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('scrape_guard', 'role', 'company', 'mail_settings', 'job') "
                  f"or (entity = 'user' and detail like '%t277%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'mail_settings', "
                  f"'error_log_settings') or company_id = {cid or 0})"))
    shutil.rmtree(SMTP_DIR, ignore_errors=True)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from scrape_events"), sql("select exempt_ranges::text from scrape_guard_settings"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
