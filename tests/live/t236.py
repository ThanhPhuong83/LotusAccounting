# Thử live: nhật ký lỗi hệ thống (192) — lỗi API chưa xử lý (500 + mã lỗi), lỗi tiến trình nền (LogError có ngoại lệ), lỗi trình duyệt (/client-errors,
# không cần đăng nhập, che query nhạy cảm); gom nhóm theo dấu vân tay; lỗi nghiệp vụ 4xx không ghi; trạng thái Đã sửa → lỗi lại thì mở lại, Bỏ qua → không báo;
# tìm theo mã lỗi; quyền (sys.admin xem, phân tích AI cần ai.admin); phân tích AI qua máy chủ AI giả (che email, nhật ký 'errors');
# email tổng hợp qua SMTP giả (tiến trình nền mỗi phút); gửi thử; cấu hình + kiểm tra; dọn quá hạn; nhật ký thay đổi cấu hình; xoá nhóm.
# Tự chạy tests/live/smtp_sink.py (cổng 2536) và tests/live/fake_ai.py (cổng 9566).
# Chạy: python -I tests/live/t236.py run | clean.
import email, html as htmllib, json, os, shutil, subprocess, sys, time, urllib.parse, urllib.request, urllib.error
from email import policy
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state236.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
SMTP_DIR = "C:/temp/smtp236"
SMTP_PORT, AI_PORT, KEY = 2536, 9566, "sk-test-236-abcdWXYZ"
AI_LOG = "C:/temp/fake_ai_236.jsonl"
MAIL_TO = "qtv.t236@congty.vn"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1):
    headers = {"User-Agent": "t236-script", "X-Company-Id": str(company)}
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


def group_by_ref(ref, A):
    g = call("GET", f"/admin/error-log/groups?q={ref}", token=A)["groups"]
    return g[0] if g else None


def track(gid):
    st.setdefault("groups", [])
    if gid not in st["groups"]:
        st["groups"].append(gid); save()


def detail(gid, A):
    return call("GET", f"/admin/error-log/groups/{gid}", token=A)


def events():
    return int(sql("select count(*) from error_events"))


def prov():
    return {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{AI_PORT}", "api_key": KEY, "clear_key": False, "effort": None,
            "max_output_tokens": 4000, "is_active": True, "note": "t236"}


def mail_settings(enabled):
    return {"enabled": enabled, "host": "localhost", "port": SMTP_PORT, "use_tls": False, "username": None, "password_env": None,
            "from_address": "erp.t236@congty.vn", "from_name": "ERP 236", "remind_overdue": False, "remind_debt": False, "notify_recurring": False,
            "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False}


ADMIN = "admin - Quản trị hệ thống"
COMPANY = sql("select code || ' - ' || name from companies where id = 1")

step = sys.argv[1]
if step == "run":
    shutil.rmtree(SMTP_DIR, ignore_errors=True); os.makedirs(SMTP_DIR)
    if os.path.exists(AI_LOG):
        os.remove(AI_LOG)
    smtp = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP_DIR, str(SMTP_PORT)])
    ai = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(AI_PORT), KEY, AI_LOG], stdout=subprocess.PIPE, text=True)
    ai.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        # Nhóm lỗi thử của lần chạy trước (cùng dấu vân tay) — xoá để đếm từ đầu.
        sql("delete from error_groups where message like 'Kiểm tra nhật ký lỗi:%' or message like '%t236%'")
        st.update({
            "audit_from": int(sql("select coalesce(max(id), 0) from audit_log")), "usage_from": int(sql("select coalesce(max(id), 0) from ai_usage")),
            "mail_from": int(sql("select coalesce(max(id), 0) from mail_log")), "cl_from": int(sql("select coalesce(max(id), 0) from change_log")),
            "mail_existed": sql("select count(*) from mail_settings where company_id = 1") == "1",
            "settings": sql("select row_to_json(s)::text from error_log_settings s where id = 1"),
            "state": sql("select row_to_json(s)::text from error_log_state s where id = 1"),
            "ai_enabled": sql("select enabled from ai_settings where id = 1"),
        }); save()

        # 1. Lỗi API chưa xử lý: 500, câu báo kèm mã lỗi; ghi nhóm + lần.
        r = call("POST", "/admin/error-log/test", {}, expect=500, token=A)
        ref = r.get("error_ref") or ""
        check(len(ref) == 11 and f"(mã lỗi {ref})" in r["message"] and r["message"].startswith("Có lỗi hệ thống"), f"500 kèm mã lỗi: {r}")
        g = wait_for(lambda: group_by_ref(ref, A))
        check(g is not None and g["kind"] == "api" and g["exception_type"] == "InvalidOperationException" and g["path"] == "/api/admin/error-log/test"
              and g["count"] == 1 and g["status"] == "new", f"nhóm lỗi API: {g}")
        gapi = g["id"]; track(gapi)
        check("ErrorLogEndpoints.cs:" in (g["location"] or ""), f"vị trí trong mã: {g['location']}")
        r2 = call("POST", "/admin/error-log/test", {}, expect=500, token=A)
        g2 = wait_for(lambda: (x := group_by_ref(r2["error_ref"], A)) and x["count"] == 2 and x)
        check(g2 and g2["id"] == gapi and r2["error_ref"] != ref, "lỗi lặp lại gom cùng nhóm, mã lỗi mỗi lần khác nhau (2 lần)")

        # 2. Lỗi nghiệp vụ (4xx) không ghi.
        n0 = events()
        call("PUT", f"/admin/error-log/groups/{gapi}/status", {"status": "xyz"}, expect=400, token=A)
        call("GET", "/admin/error-log/groups/999999999", expect=404, token=A)
        call("GET", "/admin/error-log/groups?status=xyz", expect=400, token=A)
        time.sleep(1.2)
        check(events() == n0, "lỗi nghiệp vụ 400 / 404 không ghi nhật ký lỗi")

        # 3. Lỗi tiến trình nền (LogError có ngoại lệ, ngoài yêu cầu).
        call("POST", "/admin/error-log/test?kind=job", {}, token=A)
        gj = wait_for(lambda: next(iter(call("GET", "/admin/error-log/groups?kind=job&q=tiến trình nền", token=A)["groups"]), None))
        check(gj is not None and gj["path"] == "ErrorLogSelfTest" and gj["kind_label"] == "Tiến trình nền", f"nhóm lỗi tiến trình nền: {gj}")
        track(gj["id"])
        dj = detail(gj["id"], A)
        ej = dj["events"][0]
        check(ej["user"] is None and ej["company"] is None and ej["context"] == "Lỗi thử do quản trị #1 tạo." and ej["source"].endswith("ErrorLogSelfTest"),
              f"lần lỗi nền: không người dùng / đơn vị, có câu log + nguồn: {ej}")

        # 4. Lỗi trình duyệt — không đăng nhập; query nhạy cảm bị che.
        body = {"message": "Không đọc được tổng tiền t236 (liên hệ ketoan.t236@congty.vn)", "kind": "TypeError",
                "stack": "TypeError: x\n    at VoucherEditor (http://localhost:5180/src/screens/VoucherEditor.tsx?t=1:120:15)",
                "url": "http://localhost:5180/#/vouchers/25?ticket=bimat236&tab=2"}
        w = call("POST", "/client-errors", body)
        gw_ = wait_for(lambda: group_by_ref(w["error_ref"], A))
        check(gw_ is not None and gw_["kind"] == "web" and gw_["path"] == "/#/vouchers/{id}" and gw_["location"] == "VoucherEditor (VoucherEditor.tsx:120)",
              f"nhóm lỗi trình duyệt: {gw_}")
        gweb = gw_["id"]; track(gweb)
        dw = detail(gweb, A)
        check(dw["events"][0]["path"] == "/#/vouchers/25?ticket=***&tab=2" and dw["events"][0]["user"] is None, f"che ticket, chưa đăng nhập: {dw['events'][0]}")
        w2 = call("POST", "/client-errors", dict(body, url="http://localhost:5180/#/vouchers/31"), token=A)
        ev2 = wait_for(lambda: (d := detail(gweb, A))["count"] == 2 and d["events"][0])
        check(ev2 and ev2["ref"] == w2["error_ref"] and ev2["user"] == ADMIN and ev2["company"] == COMPANY, f"cùng nhóm; đăng nhập → ghi người + đơn vị: {ev2}")
        call("POST", "/client-errors", {"message": "   "}, expect=202)
        w3 = call("POST", "/client-errors", {"message": "Lỗi lạ t236", "kind": "<script>", "url": "http://localhost:5180/"})
        g3 = wait_for(lambda: group_by_ref(w3["error_ref"], A))
        check(g3 and g3["exception_type"] == "Error", "loại không hợp lệ → Error; câu rỗng không ghi")
        track(g3["id"])

        # 5. Chi tiết, tìm kiếm.
        da = detail(gapi, A)
        check(da["events_total"] == 2 and da["events"][0]["user"] == ADMIN and da["events"][0]["method"] == "POST" and da["events"][0]["status_code"] == 500
              and da["events"][0]["company"] == COMPANY, "chi tiết: 2 lần, người, đơn vị, yêu cầu, 500")
        check("Chưa đủ căn cứ" in da["diagnosis"]["cause"] and "InvalidOperationException" in da["latest_detail"] and "ErrorLogEndpoints" in da["latest_detail"],
              "phân tích nhanh + chi tiết ngoại lệ / stack")
        ed = call("GET", f"/admin/error-log/events/{da['events'][1]['id']}", token=A)
        check(ed["ref"] == ref and "at ScarletSails" in ed["detail"], "xem chi tiết từng lần")
        check([x["id"] for x in call("GET", f"/admin/error-log/groups?q={ref.lower()}", token=A)["groups"]] == [gapi], "tìm theo mã lỗi (không phân biệt hoa thường)")
        check([x["id"] for x in call("GET", "/admin/error-log/groups?kind=web&q=t236&status=", token=A)["groups"]] == [g3["id"], gweb], "lọc loại + tìm chữ")

        # 6. Trạng thái: Đã sửa → lỗi lại thì mở lại + chờ báo; Bỏ qua → không báo, chỉ đếm.
        call("PUT", f"/admin/error-log/groups/{gapi}/status", {"status": "fixed", "resolution": "Đã sửa ở bản 236"}, token=A)
        d = detail(gapi, A)
        check(d["status"] == "fixed" and d["resolution"] == "Đã sửa ở bản 236" and d["status_by"] == ADMIN, "lưu Đã sửa + ghi chú + người")
        sql(f"update error_groups set notify_pending = false where id = {gapi}")
        call("POST", "/admin/error-log/test", {}, expect=500, token=A)
        d = wait_for(lambda: (x := detail(gapi, A))["count"] == 3 and x)
        check(d and d["status"] == "new" and d["reopened_at"] and sql(f"select notify_pending from error_groups where id = {gapi}") == "t",
              "đã sửa mà lỗi lại → mở lại (Mới), chờ báo email")
        call("PUT", f"/admin/error-log/groups/{gapi}/status", {"status": "ignored", "resolution": None}, token=A)
        check(sql(f"select notify_pending from error_groups where id = {gapi}") == "f", "Bỏ qua → không báo")
        call("POST", "/admin/error-log/test", {}, expect=500, token=A)
        d = wait_for(lambda: (x := detail(gapi, A))["count"] == 4 and x)
        check(d and d["status"] == "ignored" and sql(f"select notify_pending from error_groups where id = {gapi}") == "f", "Bỏ qua: lỗi lại vẫn Bỏ qua, chỉ tăng số lần")
        opn = [x["id"] for x in call("GET", "/admin/error-log/groups?status=open", token=A)["groups"]]
        check(gapi not in opn and gweb in opn, "lọc 'chưa xử lý xong' không có nhóm Bỏ qua")
        sts = call("GET", "/admin/error-log/groups", token=A)["stats"]
        check(sts["ignored"] >= 1 and sts["new"] >= 3 and sts["last_24h"] >= 8, f"thống kê: {sts}")

        # 7. Cấu hình — kiểm tra.
        base = {"retention_days": 180, "notify_enabled": True, "notify_emails": "", "notify_company_id": None, "notify_interval_minutes": 15}
        r = call("PUT", "/admin/error-log/settings", dict(base, notify_emails="a@congty.vn, sai-email"), expect=400, token=A)
        check(r["message"] == "Email không hợp lệ: sai-email", "email sai")
        call("PUT", "/admin/error-log/settings", dict(base, retention_days=3651), expect=400, token=A)
        call("PUT", "/admin/error-log/settings", dict(base, notify_interval_minutes=0), expect=400, token=A)
        call("PUT", "/admin/error-log/settings", dict(base, notify_company_id=999999), expect=400, token=A)

        # 8. Quyền.
        rv = call("POST", "/roles", {"code": "T236V", "name": "Thu loi 236 xem chung tu", "permissions": ["voucher.view"]}, token=A)["id"]
        rs = call("POST", "/roles", {"code": "T236S", "name": "Thu loi 236 quan tri", "permissions": ["sys.admin"]}, token=A)["id"]
        st["roles"] = [rv, rs]; save()
        uv = call("POST", "/users", {"must_change_password": False, "username": "t236v", "full_name": "t236v", "email": None, "password": "T236@pass1",
                                     "role_id": rv, "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        us = call("POST", "/users", {"must_change_password": False, "username": "t236s", "full_name": "t236s", "email": None, "password": "T236@pass1",
                                     "role_id": rs, "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = [uv, us]; save()
        V = login("t236v", "T236@pass1")
        call("GET", "/admin/error-log/groups", expect=403, token=V)
        call("GET", "/admin/error-log/settings", expect=403, token=V)
        S = login("t236s", "T236@pass1")
        call("GET", "/admin/error-log/groups", token=S)
        r = call("POST", f"/admin/error-log/groups/{gweb}/analyze", {}, expect=403, token=S)
        check(r["message"] == "Phân tích bằng AI cần quyền quản trị AI.", "quản trị hệ thống không có quyền AI → không phân tích AI")

        # 9. Phân tích bằng AI (máy chủ AI giả): che email, lưu kết quả, nhật ký 'errors'.
        call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 0}, token=A)
        sql("delete from ai_providers where note = 't236'")
        call("PUT", "/admin/ai/providers/0", prov(), token=A)
        r = call("POST", f"/admin/error-log/groups/{gweb}/analyze", {}, token=A)
        check(r["text"] == "OK" and r["model"] == "claude-opus-5-5", f"AI trả phân tích: {r}")
        d = detail(gweb, A)
        check(d["ai_analysis"] == "OK" and d["ai_by"] == ADMIN and d["ai_model"] == "claude-opus-5-5", "lưu phân tích AI vào nhóm")
        check(next(x for x in call("GET", "/admin/error-log/groups?kind=web&status=", token=A)["groups"] if x["id"] == gweb)["has_ai"], "danh sách đánh dấu đã phân tích AI")
        req = [json.loads(l) for l in open(AI_LOG, encoding="utf-8") if l.strip()][-1]["body"]
        sent = json.dumps(req, ensure_ascii=False)
        check("<loi>" in sent and "Scarlet Sails ERP" in json.dumps(req.get("system"), ensure_ascii=False) and "ketoan.t236@congty.vn" not in sent
              and "VoucherEditor" in sent and not req.get("tools"), "gửi AI: thông tin lỗi trong <loi>, email đã che, không công cụ")
        u = sql(f"select feature || '|' || status || '|' || (masked > 0) from ai_usage where id > {st['usage_from']} order by id desc limit 1")
        check(u == "errors|ok|true", f"nhật ký sử dụng AI: {u}")

        # 10. Email báo lỗi: tiến trình nền mỗi phút gửi một thư tổng hợp các nhóm chờ báo.
        call("PUT", "/mail/settings", mail_settings(True), token=A)
        call("PUT", "/admin/error-log/settings", dict(base, notify_emails=MAIL_TO, notify_company_id=1, notify_interval_minutes=1), token=A)
        sql("update error_log_state set last_notify_at = null, last_notify_error = null where id = 1")
        s = call("GET", "/admin/error-log/settings", token=A)
        check(s["recipients"] == [MAIL_TO] and not s["recipients_default"] and s["mail_company_id"] == 1, "cấu hình người nhận + đơn vị gửi thư")
        pending = sql("select count(*) from error_groups where notify_pending and status <> 'ignored'")
        print("   chờ tiến trình nền gửi thư (tối đa 100 giây), nhóm chờ báo:", pending)
        sentrow = wait_for(lambda: sql(f"select to_address || '|' || status || '|' || subject from mail_log where id > {st['mail_from']} and kind = 'error-alert' limit 1"),
                           timeout=100, step=2)
        check(sentrow.startswith(f"{MAIL_TO}|sent|[ERP] ") and "lỗi hệ thống mới" in sentrow, f"đã gửi thư báo lỗi: {sentrow}")
        check(sql("select count(*) from error_groups where notify_pending and status <> 'ignored'") == "0"
              and sql(f"select notified_at is not null from error_groups where id = {gweb}") == "t", "nhóm đã báo không báo lại")
        emls = [os.path.join(SMTP_DIR, f) for f in os.listdir(SMTP_DIR)]
        msg = email.message_from_bytes(open(emls[0], "rb").read(), policy=policy.default)
        html = htmllib.unescape(msg.get_body(("html",)).get_content())
        check("Lỗi thử do" not in html and "Kiểm tra nhật ký lỗi: lỗi thử của tiến trình nền." in html and "Không đọc được tổng tiền t236" in html
              and "Nhật ký lỗi hệ thống" in html and "/2026 " in html, "nội dung thư: các nhóm lỗi mới + chỉ dẫn màn xem")
        check(call("GET", "/admin/error-log/settings", token=A)["last_notify_error"] is None, "không có lỗi gửi")
        r = call("POST", "/admin/error-log/settings/test-mail", {}, token=A)
        check(r["recipients"] == [MAIL_TO] and wait_for(lambda: len(os.listdir(SMTP_DIR)) == 2, 5), "gửi thử")
        call("PUT", "/mail/settings", mail_settings(False), token=A)
        r = call("POST", "/admin/error-log/settings/test-mail", {}, expect=400, token=A)
        check("gửi thư" in r["message"], f"chưa bật gửi thư → báo rõ: {r['message']}")

        # 11. Dọn quá hạn.
        call("PUT", "/admin/error-log/settings", dict(base, retention_days=365), token=A)
        sql(f"insert into error_events (group_id, ref, at, kind, exception_type, message) values ({gweb}, 'T236O-LDZZZ', now() - interval '400 days', 'web', 'Error', 'cu')")
        r = call("POST", "/admin/error-log/purge", {}, token=A)
        check(r["deleted"] >= 1 and sql("select count(*) from error_events where ref = 'T236O-LDZZZ'") == "0"
              and sql(f"select count(*) from error_events where group_id = {gweb}") == "2", "xoá lần lỗi quá 365 ngày, giữ lần mới")

        # 12. Nhật ký thay đổi cấu hình (191).
        h = call("GET", "/change-log/record?table=error_log_settings&id=1", token=A)["groups"]
        check(len(h) >= 3 and h[0]["table_label"] == "Cấu hình nhật ký lỗi"
              and any(f["field"] == "retention_days" and f["label"] == "Số ngày giữ" for i in h[0]["items"] for f in i["fields"]), "cấu hình ghi nhật ký thay đổi")

        # 13. Xoá nhóm.
        call("DELETE", f"/admin/error-log/groups/{g3['id']}", token=A)
        call("GET", f"/admin/error-log/groups/{g3['id']}", expect=404, token=A)
        check(sql(f"select count(*) from error_events where group_id = {g3['id']}") == "0", "xoá nhóm xoá cả các lần lỗi")
        call("DELETE", f"/admin/error-log/groups/{g3['id']}", expect=404, token=A)

        n = sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity in ('error_group', 'error_log_settings')")
        check(n == "6", f"nhật ký thao tác: {n}")
        print("TẤT CẢ OK")
    finally:
        smtp.terminate(); ai.terminate()

elif step == "clean":
    s = st.get("settings")
    if s:
        o = json.loads(s)
        sql(f"""update error_log_settings set retention_days = {o['retention_days']}, notify_enabled = {str(o['notify_enabled']).lower()},
                notify_emails = '{o['notify_emails'].replace("'", "''")}', notify_company_id = {o['notify_company_id'] or 'null'},
                notify_interval_minutes = {o['notify_interval_minutes']}, updated_at = {"'" + o['updated_at'] + "'" if o['updated_at'] else 'null'},
                updated_by = {o['updated_by'] or 'null'} where id = 1""")
    so = st.get("state")
    if so:
        o = json.loads(so)
        sql(f"update error_log_state set last_notify_at = {chr(39) + o['last_notify_at'] + chr(39) if o['last_notify_at'] else 'null'}, last_notify_error = null where id = 1")
    if st.get("groups"):
        sql(f"delete from error_groups where id in ({','.join(map(str, st['groups']))})")
    sql("delete from error_groups where message like 'Kiểm tra nhật ký lỗi:%' or message like '%t236%'")
    for u in st.get("users", []):
        sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; delete from user_companies where user_id = {u}; delete from users where id = {u}")
    for r in st.get("roles", []):
        sql(f"delete from roles where id = {r}")
    sql("delete from ai_providers where note = 't236'")
    if st.get("ai_enabled"):
        sql(f"update ai_settings set enabled = {st['ai_enabled'] == 't'} where id = 1")
    if "usage_from" in st:
        sql(f"delete from ai_usage where id > {st['usage_from']} and feature = 'errors'")
    if "mail_existed" in st and not st["mail_existed"]:
        sql("delete from mail_settings where company_id = 1")
    if "mail_from" in st:
        sql(f"delete from mail_log where id > {st['mail_from']} and kind = 'error-alert'")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('error_group', 'error_log_settings', 'role', 'user', 'ai_provider', 'ai_settings', 'mail_settings')")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']} and table_name in ('error_log_settings', 'roles', 'users', 'user_companies', 'ai_providers', 'ai_settings', 'mail_settings')")
    shutil.rmtree(SMTP_DIR, ignore_errors=True)
    if os.path.exists(AI_LOG):
        os.remove(AI_LOG)
    if os.path.exists(SP):
        os.remove(SP)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from error_groups"), sql("select count(*) from ai_providers"),
          sql("select count(*) from mail_settings"), sql("select retention_days || '/' || notify_enabled from error_log_settings"))
