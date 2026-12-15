# Thử live: chống quét dữ liệu nâng cao (239) — ngưỡng riêng theo vai trò (tốc độ gọi, số dòng / số tệp xuất mỗi ngày) và bản ghi mồi
# (đối tượng / mặt hàng / khách tiềm năng giả: mở chi tiết hoặc tra cứu theo mã → sự kiện honeytoken, tuỳ chọn kết thúc phiên; áp cả dải IP miễn).
# Giả nhiều địa chỉ IP bằng X-Forwarded-For (API tin proxy loopback). CSDL dev miễn 127.0.0.1 / ::1.
# Kịch bản đổi cấu hình chống quét rồi trả lại (cả khi clean). Chạy: python -I tests/live/t280.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state280.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def raw(method, path, body=None, token=None, ip=None, ua="t280-script", company=None):
    h = {"User-Agent": ua, "X-Company-Id": str(company or st.get("cid") or 1)}
    data = None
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


def call(method, path, body=None, expect=200, token=None, ip=None, company=None):
    code, out, _ = raw(method, path, body, token, ip, company=company)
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


def burst(n, method, path, token=None, ip=None):
    return [raw(method, path, None, token, ip)[0] for _ in range(n)]


def evmax():
    return int(sql("select coalesce(max(id), 0) from scrape_events"))


def events(after):
    return sql(f"select string_agg(kind || ':' || action || ':' || coalesce(u.username, '-') || ':' || count || '/' || limit_value, ',' order by e.id) "
               f"from scrape_events e left join users u on u.id = e.user_id where e.id > {after}")


def guard(**kw):
    base = {"enabled": True, "user_per_minute": 0, "ip_per_minute": 0, "window_minutes": 10, "read_limit": 0, "detail_limit": 0, "end_session": False,
            "notify": False, "block_bots": True, "bot_agents": ["GPTBot", "ClaudeBot", "CCBot"], "exempt_ranges": [{"range": "127.0.0.1", "note": None},
            {"range": "::1", "note": None}], "export_rows_per_day": 0, "export_stamp": True, "export_files_per_day": 0, "stamp_forms": False,
            "honey_end_session": False}
    base.update(kw)
    return base


def put_guard(expect=200, **kw):
    return call("PUT", "/admin/login-security/scrape-guard", guard(**kw), token=A, expect=expect)


def fresh(**kw):
    put_guard(**kw)
    call("POST", "/admin/login-security/scrape-guard/reset", {}, token=A)


def role_limit(rid, upm=None, rows=None, files=None, expect=200):
    return call("PUT", f"/admin/login-security/scrape-guard/role-limits/{rid}",
                {"user_per_minute": upm, "export_rows_per_day": rows, "export_files_per_day": files}, token=A, expect=expect)


def grid(n):
    return {"title": "Danh sach thu 280", "subtitle": None, "columns": [{"title": "Mã", "type": "text", "width": 80}, {"title": "Số tiền", "type": "money", "width": 120}],
            "rows": [[f"M{i:04}", 1000 * i] for i in range(n)], "totals": None, "file_name": "thu280"}


def restore():
    if st.get("guard"):
        g = json.loads(st["guard"])
        bots = "{" + ",".join(g["bot_agents"]) + "}"
        sql(f"update scrape_guard_settings set enabled = {g['enabled']}, user_per_minute = {g['user_per_minute']}, ip_per_minute = {g['ip_per_minute']}, "
            f"window_minutes = {g['window_minutes']}, read_limit = {g['read_limit']}, detail_limit = {g['detail_limit']}, end_session = {g['end_session']}, "
            f"notify = {g['notify']}, block_bots = {g['block_bots']}, bot_agents = '{bots}', exempt_ranges = '{json.dumps(g['exempt_ranges'])}'::jsonb, "
            f"export_rows_per_day = {g['export_rows_per_day']}, export_stamp = {g['export_stamp']}, export_files_per_day = {g['export_files_per_day']}, "
            f"stamp_forms = {g['stamp_forms']}, honey_end_session = {g['honey_end_session']}, "
            f"updated_at = {chr(39) + g['updated_at'] + chr(39) if g['updated_at'] else 'null'}, updated_by = {g['updated_by'] or 'null'} where id = 1")


step = sys.argv[1]
if step == "run":
    try:
        A = login("admin", "Admin@123")
        [st.setdefault(k, int(sql(f"select coalesce(max(id), 0) from {t}"))) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"),
                                                                                     ("ev_from", "scrape_events"))]
        st.setdefault("guard", sql("select row_to_json(s)::text from scrape_guard_settings s where id = 1"))
        st["today"] = sql("select (now() at time zone 'Asia/Ho_Chi_Minh')::date")
        check(json.loads(st["guard"])["honey_end_session"] is False and sql("select count(*) from scrape_role_limits") == "0"
              and sql("select count(*) from scrape_honeytokens") == "0", "migration 237: mặc định không kết thúc phiên, chưa có ngưỡng vai trò / bản ghi mồi")
        save()
        cid = call("POST", "/companies", {"code": "T280", "name": "Don vi thu chong quet 280", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        P = {}
        for code in ("KH01", "KH99"):
            P[code] = call("POST", "/partners", {"code": code, "name": f"Cong ty {code}", "is_customer": True, "is_supplier": False, "is_employee": False,
                                                 "is_active": True}, token=A)["id"]
        VT = call("POST", "/items", {"code": "VT99", "name": "Vat tu du phong", "unit": "Cai", "item_type": "goods", "group_id": None, "inventory_account": None,
                                     "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
                                     "min_stock": 0, "cost_method": "average", "barcode": None, "note": None, "is_active": True}, token=A)["id"]
        LD = call("POST", "/crm/leads", {"code": None, "full_name": "Nguyen Van Moi", "title": None, "company_name": "Cong ty Moi", "tax_code": None, "phone": None,
                                         "email": None, "address": None, "source": None, "interest": None, "expected_value": None, "owner_id": None, "note": None},
                  token=A)["id"]
        LDC = sql(f"select code from crm_leads where id = {LD}")
        st["roles"] = []
        for rc in ("T280R", "T280S"):
            st["roles"].append(call("POST", "/roles", {"code": rc, "name": f"Vai tro {rc}", "permissions": ["cat.view", "voucher.view"]}, token=A)["id"])
            save()
        RR, RS = st["roles"]
        st["users"] = []
        for u, r in (("t280a", RR), ("t280b", RS)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T280@pass1",
                                                       "role_id": r, "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        UA_, UB_ = st["users"]
        SA = login("t280a", "T280@pass1", ip="203.0.113.30")
        SB = login("t280b", "T280@pass1", ip="203.0.113.31")

        # 1. Danh sách vai trò + kiểm nhập + quyền.
        r = call("GET", "/admin/login-security/scrape-guard/role-limits", token=A)
        x = next(v for v in r if v["role_id"] == RR)
        check(x["users"] == 1 and x["user_per_minute"] is None and x["export_rows_per_day"] is None and x["export_files_per_day"] is None,
              f"vai trò T280R: 1 tài khoản, theo mức chung: {x}")
        call("GET", "/admin/login-security/scrape-guard/role-limits", token=SA, ip="203.0.113.30", expect=403)
        call("GET", "/admin/login-security/scrape-guard/honeytokens", token=SB, ip="203.0.113.31", expect=403)
        fresh(user_per_minute=200, ip_per_minute=300)
        m = role_limit(RR, upm=30, rows=50, files=5, expect=400)["message"]
        check("tối thiểu 60" in m and "tối thiểu 100" in m and "tối thiểu 10" in m, f"ngưỡng quá thấp bị từ chối (gộp các lỗi): {m[:160]}")
        m = role_limit(RR, upm=500, expect=400)["message"]
        check("không vượt giới hạn theo IP (300)" in m, f"vượt giới hạn IP bị từ chối: {m[:120]}")
        m = role_limit(RR, upm=0, expect=400)["message"]
        check("không vượt giới hạn theo IP" in m, "không giới hạn (0) khi đang có giới hạn IP bị từ chối")
        role_limit(999999, upm=60, expect=404)

        # 2. Tốc độ gọi theo vai trò: T280R 60 lượt / phút, T280S theo mức chung 200.
        role_limit(RR, upm=60)
        call("POST", "/admin/login-security/scrape-guard/reset", {}, token=A)
        ev = evmax()
        codes = burst(60, "GET", "/partners", SA, "203.0.113.30")
        check(codes.count(200) == 60, f"60 lượt đầu được: {set(codes)}")
        code, out, _ = raw("GET", "/partners", token=SA, ip="203.0.113.30")
        check(code == 429 and "60 lượt / phút" in json.loads(out)["message"], f"lượt 61 của vai trò T280R → 429: {code}")
        codes = burst(120, "GET", "/partners", SB, "203.0.113.31")
        check(codes.count(200) == 120, f"vai trò khác vẫn theo mức chung 200 lượt: {set(codes)}")
        check(events(ev) == "rate_user:throttle:t280a:61/60", f"sự kiện ghi ngưỡng của vai trò: {events(ev)}")
        r = call("GET", "/admin/login-security/scrape-guard/role-limits", token=A)
        x = next(v for v in r if v["role_id"] == RR)
        check(x["user_per_minute"] == 60 and x["updated_by"] == "admin", "danh sách hiện ngưỡng riêng + người sửa")
        fresh(user_per_minute=200, ip_per_minute=0)
        role_limit(RR, upm=0)
        call("POST", "/admin/login-security/scrape-guard/reset", {}, token=A)
        check(set(burst(210, "GET", "/partners", SA, "203.0.113.30")) == {200}, "vai trò không giới hạn (0) → vượt mức chung 200 vẫn được")
        role_limit(RR)
        check(sql(f"select count(*) from scrape_role_limits where role_id = {RR}") == "0", "để trống cả ba → bỏ ngưỡng riêng (xoá dòng)")
        call("POST", "/admin/login-security/scrape-guard/reset", {}, token=A)
        codes = burst(201, "GET", "/partners", SA, "203.0.113.30")
        check(codes.count(200) == 200 and codes[-1] == 429, "bỏ ngưỡng riêng → về mức chung 200")

        # 3. Hạn mức xuất theo vai trò: T280R 100 dòng, 10 tệp / ngày; T280S theo mức chung 1000 dòng, không giới hạn tệp.
        fresh(export_rows_per_day=1000)
        role_limit(RR, rows=100, files=10)
        code, out, _ = raw("POST", "/export/xlsx", grid(60), token=SA, ip="203.0.113.30")
        check(code == 200, "T280R xuất 60 dòng")
        code, out, _ = raw("POST", "/export/xlsx", grid(60), token=SA, ip="203.0.113.30")
        msg = json.loads(out)["message"]
        check(code == 429 and "60 / 100" in msg, f"60 dòng nữa → vượt hạn mức vai trò 100: {msg}")
        codes = [raw("POST", "/export/xlsx", grid(4), token=SA, ip="203.0.113.30")[0] for _ in range(9)]
        check(set(codes) == {200}, f"9 tệp nhỏ nữa được (10 tệp, 96 dòng): {codes}")
        code, out, _ = raw("POST", "/export/pdf", grid(1), token=SA, ip="203.0.113.30")
        msg = json.loads(out)["message"]
        check(code == 429 and "đã xuất 10 tệp" in msg and "10 tệp / ngày" in msg, f"tệp thứ 11 → hết hạn mức số tệp của vai trò: {msg}")
        check(sql(f"select rows || '/' || files from export_usage where user_id = {UA_} and day = '{st['today']}'") == "96/10", "đã xuất: 96 dòng, 10 tệp")
        codes = [raw("POST", "/export/xlsx", grid(60), token=SB, ip="203.0.113.31")[0] for _ in range(12)]
        check(set(codes) == {200}, f"vai trò khác: 12 tệp × 60 dòng (720 / 1000) được: {set(codes)}")
        role_limit(RR, rows=0)
        check(raw("POST", "/export/xlsx", grid(200), token=SA, ip="203.0.113.30")[0] == 200, "vai trò không giới hạn dòng, số tệp theo mức chung (không giới hạn)")
        role_limit(RR)

        # 4. Bản ghi mồi: khai báo.
        fresh()
        H = call("POST", "/admin/login-security/scrape-guard/honeytokens", {"company_id": cid, "entity": "partner", "code": "kh99", "note": "moi doi tuong"}, token=A)["id"]
        r = call("POST", "/admin/login-security/scrape-guard/honeytokens", {"company_id": cid, "entity": "partner", "code": "KH99", "note": None}, token=A, expect=409)
        check("đã là bản ghi mồi" in r["message"], "trùng → 409")
        r = call("POST", "/admin/login-security/scrape-guard/honeytokens", {"company_id": cid, "entity": "partner", "code": "KHXX", "note": None}, token=A, expect=400)
        check('mã "KHXX"' in r["message"], f"mã không có → 400: {r['message']}")
        call("POST", "/admin/login-security/scrape-guard/honeytokens", {"company_id": cid, "entity": "voucher", "code": "KH99", "note": None}, token=A, expect=400)
        HI = call("POST", "/admin/login-security/scrape-guard/honeytokens", {"company_id": cid, "entity": "item", "code": "VT99", "note": None}, token=A)["id"]
        HL = call("POST", "/admin/login-security/scrape-guard/honeytokens", {"company_id": cid, "entity": "lead", "code": LDC, "note": None}, token=A)["id"]
        r = call("GET", "/admin/login-security/scrape-guard/honeytokens", token=A)
        check([(x["entity"], x["label"], x["company_code"], x["has_activity"], x["hits"]) for x in r] ==
              [("partner", "KH99 — Cong ty KH99", "T280", False, 0), ("item", "VT99 — Vat tu du phong", "T280", False, 0),
               ("lead", f"{LDC} — Cong ty Moi", "T280", False, 0)] and r[0]["note"] == "moi doi tuong" and r[0]["entity_label"].startswith("Đối tượng"),
              f"danh sách bản ghi mồi: {[(x['entity'], x['label']) for x in r]}")

        # 5. Mở / tra cứu bản ghi mồi → sự kiện (một lần mỗi tài khoản + bản ghi trong 10 phút); danh sách thường không tính.
        ev = evmax()
        check(raw("GET", "/partners", token=SB, ip="203.0.113.31")[0] == 200, "danh sách đối tượng (bản ghi mồi nằm lẫn) không tính")
        check(raw("GET", f"/crm/customers/{P['KH01']}/360", token=SB, ip="203.0.113.31")[0] in (200, 403), "mở bản ghi thật không tính")
        check(events(ev) is None or events(ev) == "", "chưa có sự kiện")
        check(raw("GET", f"/vouchers?partnerId={P['KH99']}", token=SB, ip="203.0.113.31")[0] == 200, "tra cứu theo bản ghi mồi vẫn trả lời bình thường (không lộ là mồi)")
        burst(3, "GET", f"/vouchers?partnerId={P['KH99']}", SB, "203.0.113.31")
        check(events(ev) == "honeytoken:alert:t280b:1/0", f"một sự kiện cho nhiều lượt mở: {events(ev)}")
        check(sql(f"select company_id || '|' || path || '|' || detail from scrape_events where id > {ev}") ==
              f"{cid}|GET /api/vouchers?partnerId={P['KH99']}|Đối tượng (khách hàng / nhà cung cấp) KH99 — Cong ty KH99 (bản ghi mồi #{H})", "chi tiết sự kiện: đơn vị, đường dẫn, bản ghi")
        ev = evmax()
        raw("GET", f"/crm/customers/{P['KH99']}/360", token=SA, ip="203.0.113.30")
        raw("GET", f"/vouchers?partnerIds={P['KH01']},{P['KH99']}", token=SA, ip="203.0.113.30")
        raw("GET", f"/items/{VT}/units", token=SB, ip="203.0.113.31")
        code = raw("GET", f"/crm/leads/{LD}", token=SB, ip="203.0.113.31")[0]
        check(events(ev) == "honeytoken:alert:t280a:1/0,honeytoken:alert:t280b:1/0,honeytoken:alert:t280b:1/0",
              f"đường dẫn khác / tham số tra cứu / không có quyền ({code}) vẫn ghi: {events(ev)}")
        check(sql(f"select path from scrape_events where id > {ev} and detail like '%#{HI})'") == f"GET /api/items/{VT}/units", "ghi đường dẫn mở mặt hàng")
        ev = evmax()
        raw("PUT", f"/partners/{P['KH99']}", {"code": "KH99"}, token=A)
        check(events(ev) == "honeytoken:alert:admin:1/0", "sửa bản ghi mồi từ IP được miễn (127.0.0.1) vẫn bị phát hiện")
        r = call("GET", "/admin/login-security/scrape-guard/honeytokens", token=A)
        check([x["hits"] for x in r] == [3, 1, 1] and r[0]["last_hit"] is not None, f"số lượt bị mở: {[x['hits'] for x in r]}")
        e = call("GET", f"/admin/login-security/scrape-guard/events?from={st['today']}&to={st['today']}&kind=honeytoken", token=A)
        check(len(e) == 5 and e[0]["kind_label"] == "Mở bản ghi mồi (dấu hiệu dò dữ liệu)" and e[0]["action_label"] == "Cảnh báo", "nhật ký lọc theo loại, có nhãn")
        d = call("GET", "/admin/login-security/scrape-guard", token=A)
        check(d["last24h"].get("honeytoken", 0) >= 5 and "honeytoken" in d["kinds"] and set(d["honey_entities"]) == {"partner", "item", "lead"}
              and d["honey_end_session"] is False, f"cấu hình: thống kê 24 giờ {d['last24h'].get('honeytoken')}, loại bản ghi")

        # 6. Kết thúc phiên ngay khi mở bản ghi mồi.
        fresh(honey_end_session=True)
        ev = evmax()
        code, out, _ = raw("GET", f"/atp/items/{VT}", token=SA, ip="203.0.113.30")
        body = json.loads(out)
        check(code == 401 and body["code"] == "session_ended" and "chống quét dữ liệu" in body["message"], f"mở mặt hàng mồi → đăng xuất: {code} {body}")
        check(raw("GET", "/partners", token=SA, ip="203.0.113.30")[0] == 401, "token cũ không dùng được nữa")
        check(sql(f"select revoked_reason from login_sessions where user_id = {UA_} order by login_at desc limit 1") == "scrape"
              and events(ev) == "honeytoken:end_session:t280a:1/0", f"phiên ghi lý do scrape, sự kiện kết thúc phiên: {events(ev)}")
        SA = login("t280a", "T280@pass1", ip="203.0.113.30")
        check(raw("GET", f"/vouchers?partnerId={P['KH01']}", token=SA, ip="203.0.113.30")[0] == 200, "đăng nhập lại, tra cứu bản ghi thật bình thường")

        # 7. Bỏ bản ghi mồi → mở lại không tính.
        call("DELETE", f"/admin/login-security/scrape-guard/honeytokens/{HI}", token=A)
        call("DELETE", f"/admin/login-security/scrape-guard/honeytokens/{HI}", token=A, expect=404)
        ev = evmax()
        check(raw("GET", f"/items/{VT}/units", token=SA, ip="203.0.113.30")[0] in (200, 403) and events(ev) in (None, ""), "bỏ mồi → mở mặt hàng không còn bị tính")
        check(sql(f"select count(*) from items where id = {VT}") == "1", "bản ghi gốc giữ nguyên")
        fresh()

        # 8. Kiểm toán.
        a = sql(f"select string_agg(action || ':' || detail, ' # ' order by id) from audit_log where id > {st['audit_from']} and entity = 'scrape_guard'")
        check("vai trò T280R: 60 lượt/phút; xuất theo mức chung, theo mức chung" in a and "vai trò T280R: bỏ ngưỡng riêng (theo mức chung)" in a
              and "create:bản ghi mồi: Đối tượng (khách hàng / nhà cung cấp) KH99" in a and "delete:bỏ bản ghi mồi: item" in a and "bản ghi mồi kết thúc phiên True" in a,
              "nhật ký kiểm toán: ngưỡng vai trò, thêm / bỏ bản ghi mồi, cấu hình")
        print("TẤT CẢ OK")
    finally:
        restore()

elif step == "clean":
    restore()
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from scrape_honeytokens where company_id = {cid}; delete from crm_activities where company_id = {cid}; "
                  f"delete from crm_leads where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from export_usage where user_id = {u}; delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from scrape_role_limits where role_id = {r}; delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "ev_from" in st:
        print(sql(f"delete from scrape_events where id > {st['ev_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('scrape_guard', 'role', 'company') "
                  f"or (entity = 'user' and detail like '%t280%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'scrape_guard_settings') "
                  f"or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from scrape_events"), sql("select count(*) from scrape_honeytokens"),
          sql("select count(*) from scrape_role_limits"), sql("select honey_end_session || '/' || export_rows_per_day from scrape_guard_settings"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
