# Thử live: Trung tâm báo cáo + phân quyền từng báo cáo (195) — báo cáo lương bảo mật mặc định chỉ quản trị, cấp theo vai trò; tắt báo cáo → máy chủ
# chặn số liệu; đường dẫn dùng chung (sổ chi tiết) được dùng nếu xem được một báo cáo có nó; sổ TK 334 xét theo báo cáo lương 334; "chỉ xem" chặn
# xuất (đường dẫn xuất riêng + xuất chung theo X-Screen) và ghi nhật ký xuất; đổi tên; yêu thích; dùng gần đây; bộ lọc đã lưu; nhật ký thay đổi.
# Đơn vị thử riêng T239 (xoá khi clean). Chạy: python -I tests/live/t239.py run | clean.
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state239.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def req(method, path, body=None, token=None, headers=None):
    h = {"User-Agent": "t239-script", "X-Company-Id": str(st.get("cid", 1))}
    if token:
        h["Authorization"] = "Bearer " + token
    h.update(headers or {})
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    r = urllib.request.Request(B + urllib.parse.quote(path, safe="/?=&:%,*"), method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(r) as resp:
            return resp.status, resp.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


def call(method, path, body=None, expect=200, token=None, headers=None, raw=False):
    code, out = req(method, path, body, token, headers)
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out if code < 400 else json.loads(txt)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})["token"]


def my(tok):
    return {r["code"]: r for r in call("GET", "/report-center/my", token=tok)["reports"]}


def setting(code, enabled=True, can_export=True, display_name=None, role_ids=None, expect=200, user_ids=None):
    return call("PUT", "/admin/report-center/settings", {"code": code, "enabled": enabled, "can_export": can_export, "display_name": display_name,
                                                          "role_ids": role_ids, "user_ids": user_ids}, token=A, expect=expect)


Y = "from=2026-01-01&to=2026-12-31"
EXPORT = {"title": "THU", "subtitle": None, "columns": [{"title": "A"}], "rows": [["x"]], "totals": None, "file_name": "thu"}
step = sys.argv[1]

if step == "run":
    A = login("admin", "Admin@123")
    st.update({"audit_from": int(sql("select coalesce(max(id), 0) from audit_log")), "cl_from": int(sql("select coalesce(max(id), 0) from change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T239", "name": "Don vi thu trung tam bao cao", "tax_code": "0101112239", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A)["id"]
    st["cid"] = cid; save()
    r1 = call("POST", "/roles", {"code": "T239KT", "name": "Ke toan 239", "permissions": ["report.view", "voucher.view", "cat.view"]}, token=A)["id"]
    r2 = call("POST", "/roles", {"code": "T239XEM", "name": "Xem 239", "permissions": ["report.view"]}, token=A)["id"]
    st["roles"] = [r1, r2]; save()
    users = []
    for u, rid in (("t239a", r1), ("t239b", r2)):
        users.append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T239@pass1",
                                             "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
    st["users"] = users; save()
    U1, U2 = login("t239a", "T239@pass1"), login("t239b", "T239@pass1")

    # 0. Danh mục khớp endpoint thật.
    adm = call("GET", "/admin/report-center", token=A)
    check(len(adm["reports"]) >= 119 and adm["unresolved"] == [] and adm["gated_endpoints"] >= 90,
          f"danh mục {len(adm['reports'])} báo cáo, {adm['gated_endpoints']} endpoint được chặn, không đường dẫn nào lạc")
    call("GET", "/admin/report-center", token=U1, expect=403)

    # 1. Mặc định: báo cáo thường xem / xuất được; báo cáo lương bảo mật chỉ quản trị.
    m = my(U1)
    check(m["gl/trial-balance"]["can_view"] and m["gl/trial-balance"]["can_export"], "mặc định: Bảng cân đối phát sinh xem + xuất được")
    check(not m["payroll/summary"]["can_view"] and "bảo mật" in m["payroll/summary"]["reason"] and m["payroll/summary"]["confidential"],
          "báo cáo lương bảo mật: chưa cấp vai trò → không xem được")
    check("crm/overview" not in m and "analysis/report" not in m, "báo cáo cần quyền khác (CRM, AI) không có trong danh sách của người thiếu quyền")
    call("GET", f"/reports/trial-balance?{Y}", token=U1)
    for path in ("/reports/payroll-summary?year=2026", "/payroll/employees?year=2026&month=1", "/payroll/employee-summary?year=2026",
                 "/payroll/pit?year=2026&from=1&to=12", f"/reports/account-ledger?account=3341&{Y}", f"/reports/account-summary?account=334&groupBy=partner&{Y}"):
        e = call("GET", path, token=U1, expect=403)
        check(e["code"] == "report_denied", f"chặn số liệu lương: {path.split('?')[0]}")
    call("GET", f"/reports/account-ledger?account=1111&{Y}", token=U1)
    call("GET", "/reports/payroll-summary?year=2026", token=A)

    # 2. Cấp báo cáo lương cho vai trò kế toán: U1 xem được, U2 vẫn không.
    setting("payroll/summary", role_ids=[r1])
    setting("payroll/ledger-334", role_ids=[r1])
    call("GET", "/reports/payroll-summary?year=2026", token=U1)
    call("GET", f"/reports/account-ledger?account=3341&{Y}", token=U1)
    e = call("GET", "/reports/payroll-summary?year=2026", token=U2, expect=403)
    check("vai trò được cấp" in e["message"], "vai trò khác: 'chỉ dành cho vai trò được cấp'")
    check(my(U1)["payroll/summary"]["can_view"] and not my(U2)["payroll/summary"]["can_view"], "/my phản ánh cấp vai trò")
    # 2b. Cấp riêng người dùng (200): thêm U2 (vai trò khác) vào báo cáo lương tổng hợp → U2 xem được, U1 vẫn được theo vai trò; chỉ người dùng (không vai trò)
    # → U1 mất quyền. Người dùng không thuộc đơn vị → 400.
    setting("payroll/summary", role_ids=[r1], user_ids=[users[1]])
    call("GET", "/reports/payroll-summary?year=2026", token=U2)
    check(my(U2)["payroll/summary"]["can_view"] and my(U1)["payroll/summary"]["can_view"], "cấp riêng U2 + vai trò kế toán: cả hai xem được")
    adm_row = {r["code"]: r for r in call("GET", "/admin/report-center", token=A)["reports"]}["payroll/summary"]
    adm_users = {u["username"] for u in call("GET", "/admin/report-center", token=A)["users"]}
    check(adm_row["user_ids"] == [users[1]] and {"t239a", "t239b"} <= adm_users and "admin" not in adm_users, "quản trị: user_ids + danh sách người dùng của đơn vị")
    setting("payroll/summary", user_ids=[users[1]])
    e = call("GET", "/reports/payroll-summary?year=2026", token=U1, expect=403)
    check("người dùng được cấp" in e["message"], f"chỉ cấp người U2 → U1 (vai trò) bị chặn: {e['message']}")
    call("GET", "/reports/payroll-summary?year=2026", token=U2)
    adminid = int(sql("select id from users where username = 'admin'"))
    setting("payroll/summary", user_ids=[adminid], expect=400)
    setting("payroll/summary", role_ids=[r1])
    call("GET", "/reports/payroll-summary?year=2026", token=U2, expect=403)

    # 3. Tắt báo cáo: máy chủ chặn; đường dẫn dùng chung còn báo cáo khác thì vẫn dùng được.
    setting("gl/trial-balance", enabled=False)
    e = call("GET", f"/reports/trial-balance?{Y}", token=U1, expect=403)
    check("đã tắt" in e["message"] and not my(U1)["gl/trial-balance"]["can_view"], "tắt Bảng cân đối phát sinh → chặn số liệu, ẩn khỏi danh sách")
    call("GET", f"/reports/trial-balance?{Y}", token=A)
    setting("gl/account-ledger", enabled=False)
    call("GET", f"/reports/account-ledger?account=1111&{Y}", token=U1)
    print("    (sổ chi tiết tài khoản tắt nhưng sổ quỹ / ngân hàng / công nợ còn bật → đường dẫn sổ chi tiết vẫn dùng được)")
    for c in ("cash/cash-book", "cash/bank-book", "ar/ledger", "ap/ledger"):
        setting(c, enabled=False)
    call("GET", f"/reports/account-ledger?account=1111&{Y}", token=U1, expect=403)
    call("GET", f"/reports/account-ledger?account=3341&{Y}", token=U1)
    print("    (mọi sổ có đường dẫn đều tắt → chặn; TK 334 vẫn theo báo cáo lương 334 đã cấp)")

    # 4. Chỉ xem: chặn đường dẫn xuất riêng + xuất chung theo màn đang mở; xem vẫn được.
    for c in ("gl/fs-b01", "gl/fs-b02", "gl/fs-b03", "gl/fs-b03i"):
        setting(c, can_export=False)
    call("GET", f"/reports/financial?code=B01&{Y}", token=U1)
    e = call("GET", f"/reports/financial/xlsx?code=B01&{Y}", token=U1, expect=403)
    check("chỉ được xem trên màn hình" in e["message"], "BCTC chỉ xem: xuất Excel bị chặn")
    call("GET", f"/reports/financial/pdf?code=B01&{Y}", token=U1, expect=403)
    check(not my(U1)["gl/fs-b01"]["can_export"] and my(U1)["gl/fs-b01"]["can_view"], "/my: chỉ xem")
    call("POST", "/export/xlsx", EXPORT, token=U1, headers={"X-Screen": "gl/fs-b01"}, expect=403)
    n0 = int(sql(f"select count(*) from report_usage where company_id = {cid} and action = 'export'"))
    call("POST", "/export/xlsx", EXPORT, token=U1, headers={"X-Screen": "gl/general-journal"}, raw=True)
    call("POST", "/export/pdf", EXPORT, token=U1, headers={"X-Screen": "sys/companies"}, raw=True)
    call("POST", "/export/xlsx", EXPORT, token=U1, raw=True)
    out = call("GET", f"/reports/financial/xlsx?code=B01&{Y}", token=A, raw=True)
    check(out[:2] == b"PK", "quản trị vẫn xuất được")
    ex = sql(f"select string_agg(report_code || '|' || coalesce(detail, ''), ';' order by id) from report_usage where company_id = {cid} and action = 'export'")
    check(int(sql(f"select count(*) from report_usage where company_id = {cid} and action = 'export'")) == n0 + 2
          and "gl/general-journal|/api/export/xlsx" in ex and "gl/fs-b01|/api/reports/financial/xlsx?code=B01" in ex,
          "nhật ký xuất: xuất chung ghi theo màn báo cáo, xuất riêng ghi đường dẫn; màn không phải báo cáo không ghi")

    # 5. Đổi tên, kiểm dữ liệu, trả về mặc định.
    setting("gl/ctgs", display_name="  Sổ CTGS nội bộ  ")
    check(my(U1)["gl/ctgs"]["display_name"] == "Sổ CTGS nội bộ", "đổi tên báo cáo theo đơn vị (cắt khoảng trắng)")
    setting("gl/ctgs", role_ids=[999999], expect=400)
    setting("gl/ctgs", display_name="x" * 151, expect=400)
    setting("khong/co", expect=400)
    r = setting("gl/ctgs")
    check(not r["customized"] and sql(f"select count(*) from report_settings where company_id = {cid} and report_code = 'gl/ctgs'") == "0",
          "trả về mặc định: xoá dòng cấu hình")

    # 6. Yêu thích, dùng gần đây (không ghi lặp trong 1 phút), bộ lọc đã lưu.
    call("POST", "/report-center/favorites", {"code": "gl/ctgs", "on": True}, token=U1)
    call("POST", "/report-center/favorites", {"code": "gl/ctgs", "on": True}, token=U1)
    check(my(U1)["gl/ctgs"]["favorite"] and not my(U2)["gl/ctgs"]["favorite"], "yêu thích theo người dùng")
    call("POST", "/report-center/favorites", {"code": "gl/ctgs", "on": False}, token=U1)
    check(not my(U1)["gl/ctgs"]["favorite"], "bỏ yêu thích")
    a = call("POST", "/report-center/use", {"code": "gl/ctgs"}, token=U1)
    b = call("POST", "/report-center/use", {"code": "gl/ctgs"}, token=U1)
    check(a["logged"] and not b["logged"] and my(U1)["gl/ctgs"]["uses"] == 1 and my(U1)["gl/ctgs"]["last_used"], "ghi lần mở, không ghi lặp trong 1 phút")
    call("POST", "/report-center/use", {"code": "gl/trial-balance"}, token=U1, expect=403)
    call("POST", "/report-center/use", {"code": "khong/co"}, token=U1, expect=400)
    call("POST", "/saved-filters", {"screen_key": "gl/ctgs", "name": "Quy 1", "payload": json.dumps({"from": "2026-01-01", "to": "2026-03-31"})}, token=U1)
    call("POST", "/saved-filters", {"screen_key": "confirm.131", "name": "Khong phai bao cao", "payload": "{}"}, token=U1)
    pre = call("GET", "/report-center/my", token=U1)["presets"]
    check([(p["screen_key"], p["name"]) for p in pre] == [("gl/ctgs", "Quy 1")] and json.loads(pre[0]["payload"])["to"] == "2026-03-31",
          "bộ lọc đã lưu của báo cáo hiện ở trung tâm (kèm điều kiện), khoá không phải báo cáo bị bỏ")

    # 7. Nhật ký xem / xuất cho quản trị; nhật ký thay đổi + audit.
    us = call("GET", "/admin/report-center/usage?action=export", token=A)
    check(len(us) >= 2 and all(u["action"] == "export" for u in us) and any(u["username"] == "t239a" for u in us), "nhật ký xuất cho quản trị (lọc thao tác)")
    v = call("GET", "/admin/report-center/usage?code=gl/ctgs&action=view", token=A)
    check(len(v) == 1 and v[0]["name"].startswith("Chứng từ ghi sổ"), "nhật ký xem theo báo cáo")
    call("GET", "/admin/report-center/usage", token=U1, expect=403)
    check(int(sql(f"select count(*) from change_log where table_name = 'report_settings' and company_id = {cid}")) >= 10, "nhật ký thay đổi ghi cấu hình báo cáo")
    check(int(sql(f"select count(*) from audit_log where entity = 'report_settings' and company_id = {cid}")) >= 10, "audit ghi lần sửa phân quyền")

    # 8. Thời hạn giữ nhật ký xem / xuất (201): mặc định giữ mãi; đặt 1 tháng → Dọn ngay xoá dòng cũ (2 tháng trước) của đơn vị thử, giữ dòng mới; trả về 0.
    #    Dọn dùng chung mọi đơn vị — chỉ chạy khi CSDL không có dòng nào khác cũ hơn 1 tháng.
    o = call("GET", "/admin/report-center/options", token=A)
    check(o["usage_keep_months"] == 0 and o["usage_total"] >= 3, f"mặc định giữ mãi, đang lưu {o['usage_total']} dòng")
    call("PUT", "/admin/report-center/options", {"usage_keep_months": 121}, token=A, expect=400)
    call("PUT", "/admin/report-center/options", {"usage_keep_months": 1}, token=U1, expect=403)
    if sql("select count(*) from report_usage where at < now() - interval '1 month'") == "0":
        old_id = sql(f"insert into report_usage(company_id, user_id, report_code, action, at) values ({cid}, {users[0]}, 'gl/ctgs', 'view', now() - interval '2 months') returning id").split()[0]
        n_new = int(sql(f"select count(*) from report_usage where company_id = {cid}"))
        call("PUT", "/admin/report-center/options", {"usage_keep_months": 1}, token=A)
        check(call("GET", "/admin/report-center/options", token=A)["usage_keep_months"] == 1, "đặt giữ 1 tháng")
        d = call("POST", "/admin/report-center/options/purge", {}, token=A)
        check(d["deleted"] == 1 and sql(f"select count(*) from report_usage where id = {old_id}") == "0"
              and int(sql(f"select count(*) from report_usage where company_id = {cid}")) == n_new - 1, "Dọn ngay: xoá dòng 2 tháng trước, giữ dòng mới")
        check(sql("select count(*) from change_log where table_name = 'report_center_options'") != "0", "nhật ký thay đổi ghi thời hạn giữ")
    else:
        print("SKIP dọn: CSDL đã có nhật ký xem / xuất cũ hơn 1 tháng (không xoá dữ liệu thật)")
    call("PUT", "/admin/report-center/options", {"usage_keep_months": 0}, token=A)
    check(call("POST", "/admin/report-center/options/purge", {}, token=A)["deleted"] == 0, "giữ mãi → Dọn ngay không xoá")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        sql(f"delete from saved_filters where company_id = {cid}")
        print(sql(f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; delete from user_companies where user_id = {u}; delete from users where id = {u}")
    for r in st.get("roles", []):
        sql(f"delete from roles where id = {r}")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('role', 'user', 'company')")
    sql("update report_center_options set usage_keep_months = 0, updated_at = null, updated_by = null where updated_at is not null")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'report_settings', 'report_center_options') or company_id = {cid or 0})")
        sql(f"delete from audit_log where id > {st['audit_from']} and entity = 'report_center_options'")
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from report_settings"), sql("select count(*) from report_usage"))
