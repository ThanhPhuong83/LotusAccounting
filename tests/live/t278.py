# Thử live: hoàn thiện chống quét dữ liệu (237) — các điểm xuất Excel / PDF riêng (BCTC, thuyết minh, bảng kê, sao lưu Excel, in hàng loạt...)
# cùng tính hạn mức xuất trong ngày (số dòng + số tệp mới) và đóng dấu người xuất theo loại: dữ liệu → luôn (khi bật dấu), biểu mẫu → chỉ khi bật
# "ghi dấu cả biểu mẫu", chứng từ in hàng loạt → không ghi dấu. Điểm xuất không gắn (mẫu nhập liệu) không tính.
# Dùng admin trên đơn vị 1 (dữ liệu sẵn có); lưu và trả lại cấu hình chống quét + số đã xuất hôm nay của admin. Chạy: python -I tests/live/t278.py run | clean.
import html as htmllib, io, json, os, re, subprocess, sys, urllib.request, urllib.error, zipfile
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state278.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
Y = "from=2026-01-01&to=2026-12-31"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def raw(method, path, body=None, token=None):
    h = {"User-Agent": "t278-script", "X-Company-Id": "1"}
    if token:
        h["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), dict(e.headers)


def call(method, path, body=None, expect=200, token=None):
    code, out, _ = raw(method, path, body, token)
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def guard(**kw):
    base = {"enabled": True, "user_per_minute": 0, "ip_per_minute": 0, "window_minutes": 10, "read_limit": 0, "detail_limit": 0, "end_session": False,
            "notify": False, "block_bots": True, "bot_agents": ["GPTBot", "ClaudeBot"], "exempt_ranges": [{"range": "127.0.0.1", "note": None},
            {"range": "::1", "note": None}], "export_rows_per_day": 0, "export_stamp": True, "export_files_per_day": 0, "stamp_forms": False}
    base.update(kw)
    return base


def put_guard(expect=200, **kw):
    return call("PUT", "/admin/login-security/scrape-guard", guard(**kw), token=A, expect=expect)


def footers(xlsx_bytes):
    """Chân trang lẻ của mọi trang tính (bỏ tiền tố namespace)."""
    z = zipfile.ZipFile(io.BytesIO(xlsx_bytes))
    out = []
    for n in sorted(x for x in z.namelist() if x.startswith("xl/worksheets/") and x.endswith(".xml")):
        s = z.read(n).decode("utf-8")
        m = re.search(r"<(?:\w+:)?oddFooter>(.*?)</(?:\w+:)?oddFooter>", s, re.S)
        out.append(htmllib.unescape(m.group(1)) if m else "")
    return out


def usage():
    v = sql(f"select rows || '/' || files from export_usage where user_id = 1 and day = '{st['today']}'")
    return v or "0/0"


def set_usage(rows, files):
    sql(f"insert into export_usage (user_id, day, rows, files) values (1, '{st['today']}', {rows}, {files}) "
        f"on conflict (user_id, day) do update set rows = {rows}, files = {files}")


def get(path, expect=200):
    code, out, h = raw("GET", path, None, A)
    if code != expect:
        print(f"BAD GET {path} -> {code} {out[:200]!r}"); save(); sys.exit(1)
    return out, h


def restore():
    if st.get("guard"):
        g = json.loads(st["guard"])
        bots = "{" + ",".join(g["bot_agents"]) + "}"
        sql(f"update scrape_guard_settings set enabled = {g['enabled']}, user_per_minute = {g['user_per_minute']}, ip_per_minute = {g['ip_per_minute']}, "
            f"window_minutes = {g['window_minutes']}, read_limit = {g['read_limit']}, detail_limit = {g['detail_limit']}, end_session = {g['end_session']}, "
            f"notify = {g['notify']}, block_bots = {g['block_bots']}, bot_agents = '{bots}', exempt_ranges = '{json.dumps(g['exempt_ranges'])}'::jsonb, "
            f"export_rows_per_day = {g['export_rows_per_day']}, export_stamp = {g['export_stamp']}, export_files_per_day = {g['export_files_per_day']}, "
            f"stamp_forms = {g['stamp_forms']}, "
            f"updated_at = {chr(39) + g['updated_at'] + chr(39) if g['updated_at'] else 'null'}, updated_by = {g['updated_by'] or 'null'} where id = 1")
    if "admin_usage" in st:
        sql(f"delete from export_usage where user_id = 1 and day = '{st['today']}'")
        if st["admin_usage"]:
            r, f = st["admin_usage"].split("|")
            sql(f"insert into export_usage (user_id, day, rows, files) values (1, '{st['today']}', {r}, {f})")


step = sys.argv[1]
if step == "run":
    try:
        A = call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
        # Mốc của lần chạy đầu (lần chạy trước dừng giữa chừng chưa clean → giữ mốc cũ để clean dọn hết).
        for k, t in (("audit_from", "audit_log"), ("ev_from", "scrape_events")):
            st.setdefault(k, int(sql(f"select coalesce(max(id), 0) from {t}")))
        st.setdefault("guard", sql("select row_to_json(s)::text from scrape_guard_settings s where id = 1"))
        st.setdefault("today", sql("select (now() at time zone 'Asia/Ho_Chi_Minh')::date"))
        if "admin_usage" not in st:
            st["admin_usage"] = sql(f"select rows || '|' || files from export_usage where user_id = 1 and day = '{st['today']}'")
        save()

        # 1. Cấu hình mới: số tệp / ngày, ghi dấu cả biểu mẫu; kiểm hợp lệ.
        d = call("GET", "/admin/login-security/scrape-guard", token=A)
        check(d["export_files_per_day"] == 0 and d["stamp_forms"] is False, "mặc định: không giới hạn số tệp, không ghi dấu biểu mẫu")
        put_guard(expect=400, export_files_per_day=5)
        put_guard()
        set_usage(0, 0)

        # 2. Điểm xuất dữ liệu (sổ theo dõi công trình): tính 1 tệp + số dòng, có dấu người xuất ở chân trang.
        out, h = get("/construction/export?asOf=2026-12-31")
        f = footers(out)
        rows = sum(len(re.findall(r"<(?:\w+:)?row[ >]", zipfile.ZipFile(io.BytesIO(out)).read(n).decode("utf-8")))
                   for n in zipfile.ZipFile(io.BytesIO(out)).namelist() if n.startswith("xl/worksheets/") and n.endswith(".xml"))
        check(all(x.startswith("&LXuất bởi admin") for x in f) and "attachment" in h.get("Content-Disposition", ""), f"dữ liệu: có dấu người xuất {f}")
        check(usage() == f"{rows}/1", f"tính hạn mức: {usage()} (tệp có {rows} dòng)")
        check(int(h.get("Content-Length", "0")) == len(out), "độ dài phản hồi khớp tệp sau khi ghi dấu")
        zipfile.ZipFile(io.BytesIO(out)).testzip()

        # 3. Biểu mẫu (BCTC B01, thuyết minh): mặc định không ghi dấu nhưng vẫn tính tệp; bật "cả biểu mẫu" → có dấu.
        out, _ = get(f"/reports/financial/xlsx?code=B01&{Y}")
        check(not any("Xuất bởi" in x for x in footers(out)), "BCTC Excel: không ghi dấu khi chưa bật cả biểu mẫu")
        pdf0, _ = get(f"/reports/financial/pdf?code=B01&{Y}")
        check(pdf0[:4] == b"%PDF" and usage().endswith("/3"), f"BCTC PDF tính hạn mức: {usage()}")
        put_guard(stamp_forms=True)
        out, _ = get(f"/reports/financial/xlsx?code=B01&{Y}")
        check(all(x.startswith("&LXuất bởi admin") or "&LXuất bởi admin" in x for x in footers(out)), f"bật cả biểu mẫu → BCTC Excel có dấu {footers(out)}")
        pdf1, _ = get(f"/reports/financial/pdf?code=B01&{Y}")
        check(pdf1[:4] == b"%PDF" and len(pdf1) > len(pdf0), f"BCTC PDF có thêm dấu người xuất ({len(pdf0)} → {len(pdf1)} byte)")
        out, _ = get(f"/reports/financial-notes/xlsx?{Y}")
        check(any("Xuất bởi admin" in x for x in footers(out)), "thuyết minh BCTC có dấu")
        put_guard(stamp_forms=True, export_stamp=False)
        out, _ = get(f"/reports/financial/xlsx?code=B01&{Y}")
        check(not any("Xuất bởi" in x for x in footers(out)), "tắt dấu người xuất → biểu mẫu cũng không ghi")
        put_guard()

        # 4. Chứng từ in hàng loạt: chỉ tính hạn mức.
        before = int(usage().split("/")[1])
        pdf, _ = get(f"/vouchers/pdf-batch?type=PK&{Y}")
        check(pdf[:4] == b"%PDF" and int(usage().split("/")[1]) == before + 1, f"in hàng loạt tính 1 tệp: {usage()}")

        # 5. Điểm xuất không gắn (mẫu nhập liệu) không tính.
        u0 = usage()
        get("/cost-import/template")
        check(usage() == u0, "tải mẫu nhập liệu không tính hạn mức")

        # 6. Hạn mức số tệp / ngày: chung cho điểm xuất riêng và xuất lưới.
        put_guard(export_files_per_day=10)
        set_usage(50, 9)
        get(f"/reports/financial/xlsx?code=B01&{Y}")
        check(usage().endswith("/10"), f"tệp thứ 10 được: {usage()}")
        code, body, h = raw("GET", f"/reports/financial/xlsx?code=B01&{Y}", None, A)
        j = json.loads(body.decode("utf-8"))
        check(code == 429 and j["code"] == "export_quota" and "đã xuất 10 tệp" in j["message"] and "Content-Disposition" not in h,
              f"tệp thứ 11 → 429: {j['message']}")
        code, body, _ = raw("POST", "/export/xlsx", {"title": "Thu 278", "subtitle": None, "columns": [{"title": "Mã", "type": "text", "width": 80}],
                                                    "rows": [["A"]], "totals": None, "file_name": "t278"}, A)
        check(code == 429 and "tệp" in json.loads(body)["message"], "xuất lưới cũng bị chặn khi hết số tệp")
        check(usage().endswith("/10"), "không cộng thêm tệp khi bị từ chối")
        ev = sql(f"select string_agg(kind || ':' || action || ':' || count || '/' || limit_value, ',' order by id) from scrape_events where id > {st['ev_from']}")
        check(ev.endswith("export_quota:reject:11/10,export_quota:reject:11/10"), f"sự kiện vượt số tệp: {ev}")

        # 7. Hạn mức số dòng cũng áp cho điểm xuất riêng.
        put_guard(export_rows_per_day=100)
        set_usage(100, 0)
        code, body, h = raw("GET", "/construction/export?asOf=2026-12-31", None, A)
        check(code == 429 and "hết hạn mức 100 dòng" in json.loads(body)["message"], f"hết hạn mức dòng → 429 {json.loads(body)['message'][:80]}")
        put_guard()
        n = sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'scrape_guard' and action = 'update'")
        check(int(n) >= 5, f"kiểm toán ghi cấu hình mới: {n}")
        print("TẤT CẢ OK")
    finally:
        restore()

elif step == "clean":
    restore()
    if "ev_from" in st:
        print(sql(f"delete from scrape_events where id > {st['ev_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity = 'scrape_guard'"))
    print(sql("select export_files_per_day || '/' || stamp_forms || '/' || export_rows_per_day from scrape_guard_settings"),
          sql(f"select rows || '/' || files from export_usage where user_id = 1"), sql("select count(*) from scrape_events"))
    if os.path.exists(SP):
        os.remove(SP)
