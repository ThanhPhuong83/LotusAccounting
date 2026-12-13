# Thử live: nhật ký thay đổi theo trường (191) — trigger ghi cũ → mới kèm người sửa / yêu cầu; thêm / sửa / xoá đối tượng; sửa chứng từ (dòng xoá rồi ghi lại
# được gộp: dòng không đổi bỏ qua, dòng sửa / thêm / xoá), khoá ngoại hiện "mã - tên"; không ghi cột bí mật / tự cập nhật (băm mật khẩu, đăng nhập cuối);
# kết nối từ pool không mang người dùng của yêu cầu trước; quyền xem theo bảng + đơn vị; tra cứu chung (lọc bảng / trường / người / thao tác / chữ);
# số năm giữ + xoá quá hạn. Chạy: python -I tests/live/t235.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state235.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1):
    headers = {"User-Agent": "t235-script", "X-Company-Id": str(company)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:220] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})


def hist(table, rid, token, expect=200, company=1):
    return call("GET", f"/change-log/record?table={table}&id={rid}", token=token, expect=expect, company=company)


def fields(item):
    return {f["field"]: (f["old"], f["new"]) for f in item["fields"]}


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")["token"]
    admin_id = int(sql("select id from users where username = 'admin'"))
    st["cl_from"] = int(sql("select coalesce(max(id), 0) from change_log"))
    st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log")); save()

    # 1. Đối tượng: thêm / sửa / xoá.
    pid = call("POST", "/partners", {"code": "T235P", "name": "Công ty Thử 235", "tax_code": "0101235235", "phone": "0901", "is_customer": True,
                                     "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    st["partner"] = pid; save()
    p = [x for x in call("GET", "/partners", token=A) if x["id"] == pid][0]
    call("PUT", f"/partners/{pid}", dict(p, phone="0902", name="Công ty Thử 235 (mới)"), token=A)
    call("PUT", f"/partners/{pid}", dict(p, phone="0902", name="Công ty Thử 235 (mới)"), token=A)   # không đổi gì → không ghi
    h = hist("partners", pid, A)["groups"]
    check(len(h) == 2 and h[0]["op"] == "U" and h[1]["op"] == "I", f"2 lần: thêm + sửa (lưu lại y nguyên không ghi) — {[g['op'] for g in h]}")
    f = fields(h[0]["items"][0])
    check(f == {"name": ("Công ty Thử 235", "Công ty Thử 235 (mới)"), "phone": ("0901", "0902")}, f"sửa: cũ → mới từng trường {f}")
    check(h[0]["user_id"] == admin_id and h[0]["user"].startswith("admin - ") and h[0]["source"] == f"PUT /api/partners/{pid}",
          f"người sửa + yêu cầu: {h[0]['user']} / {h[0]['source']}")
    check(h[0]["record"] == "T235P - Công ty Thử 235 (mới)" and h[0]["table_label"] == "Đối tượng", "tên bản ghi, tên bảng")
    lab = {x["field"]: x["label"] for x in h[0]["items"][0]["fields"]}
    check(lab["phone"] == "Điện thoại" and lab["name"] == "Tên", "nhãn trường")
    fi = fields(h[1]["items"][0])
    check(fi["code"] == (None, "T235P") and fi["is_customer"] == (None, "Có") and "is_supplier" not in fi and "id" not in fi and "created_at" not in fi,
          "thêm: giá trị ban đầu (Có; bỏ cờ Không, mã số, cột hệ thống)")

    # 2. Chứng từ: dòng xoá rồi ghi lại khi sửa → gộp; khoá ngoại hiện mã - tên.
    v = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-02-10", "description": "Thu nhat ky 235", "currency": "VND", "exchange_rate": 1,
                                   "post": False, "lines": [
                                       {"debit_account": "6427", "credit_account": "1111", "amount": 100000, "description": "Dòng A"},
                                       {"debit_account": "6428", "credit_account": "1111", "amount": 200000, "description": "Dòng B"}]}, token=A)
    vid = v["id"]
    st["voucher"] = vid; save()
    call("PUT", f"/vouchers/{vid}", {"voucher_type": "PK", "voucher_date": "2026-02-10", "description": "Thu nhat ky 235 (sua)", "currency": "VND",
                                     "exchange_rate": 1, "post": False, "lines": [
                                         {"debit_account": "6427", "credit_account": "1111", "amount": 150000, "description": "Dòng A"},
                                         {"debit_account": "6428", "credit_account": "1111", "amount": 200000, "description": "Dòng B"},
                                         {"debit_account": "6421", "credit_account": "1111", "amount": 50000, "description": "Dòng C"}]}, token=A)
    LINES3 = [{"debit_account": "6427", "credit_account": "1111", "amount": 150000, "description": "Dòng A"},
              {"debit_account": "6428", "credit_account": "1111", "amount": 200000, "description": "Dòng B"},
              {"debit_account": "6421", "credit_account": "1111", "amount": 50000, "description": "Dòng C"}]
    raw = int(sql(f"select count(*) from change_log where id > {st['cl_from']} and parent_table = 'vouchers' and parent_id = '{vid}'"))
    check(raw == 2 + 3 + 2 + 3 - 3 or raw >= 7, f"CSDL ghi từng dòng (thêm 2; sửa: xoá 2 + thêm 3) — {raw} dòng")
    h = hist("vouchers", vid, A)["groups"]
    check([g["op"] for g in h] == ["U", "I"], f"lịch sử chứng từ: tạo + sửa — {[g['op'] for g in h]}")
    items = h[0]["items"]
    head = [i for i in items if not i["child"]][0]
    hf = fields(head)
    check(hf["description"] == ("Thu nhat ky 235", "Thu nhat ky 235 (sua)"), f"đầu phiếu: diễn giải {hf.get('description')}")
    check(hf["total_amount"] == ("300000", "400000"), f"tổng tiền {hf.get('total_amount')}")
    lines = [i for i in items if i["child"] and i["table"] == "voucher_lines"]
    ops = sorted((i["op"], i["line"]) for i in lines)
    check(ops == [("I", 3), ("U", 1)], f"dòng: sửa dòng 1, thêm dòng 3, dòng 2 không đổi không hiện — {ops}")
    l1 = [i for i in lines if i["op"] == "U"][0]
    check(fields(l1).get("amount") == ("100000", "150000") and "description" not in fields(l1), f"dòng 1: chỉ số tiền đổi {fields(l1)}")
    check(h[1]["items"][0]["op"] == "I" and len([i for i in h[1]["items"] if i["child"]]) == 2, "tạo: đầu phiếu + 2 dòng")
    # Gán đối tượng ở đầu phiếu: chép xuống mọi dòng — hiện mã - tên.
    call("PUT", f"/vouchers/{vid}", {"voucher_type": "PK", "voucher_date": "2026-02-10", "description": "Thu nhat ky 235 (sua)", "currency": "VND",
                                     "exchange_rate": 1, "partner_id": 1, "post": False, "lines": LINES3}, token=A)
    h = hist("vouchers", vid, A)["groups"]
    hf = fields([i for i in h[0]["items"] if not i["child"]][0])
    check(set(hf) == {"partner_id", "partner_name", "partner_address"} and hf["partner_id"][0] is None and hf["partner_id"][1].startswith("KH001 - "), f"đối tượng hiện mã - tên: {hf}")
    pl = [fields(i) for i in h[0]["items"] if i["child"]]
    check(len(pl) == 3 and all(list(x) == ["partner_id"] for x in pl), "mỗi dòng chỉ đổi đối tượng")

    # 3. Phân quyền + đơn vị.
    rid = call("POST", "/roles", {"code": "T235R", "name": "Thu nhat ky 235", "permissions": ["voucher.view"]}, token=A)["id"]
    st["role"] = rid; save()
    uid = call("POST", "/users", {"must_change_password": True, "username": "t235u", "full_name": "Người thử 235", "email": None, "password": "Erp@pass235",
                                  "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
    st["user"] = uid; save()
    # Người dùng phải đổi mật khẩu: đổi không cần phiên → nhật ký không mang người dùng của yêu cầu trước (pool kết nối).
    ch = login("t235u", "Erp@pass235")["password_change"]
    U = call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "Erp@pass235new"})["token"]
    row = sql(f"select coalesce(user_id::text, 'null') || '|' || source || '|' || changes::text from change_log where id > {st['cl_from']} "
              f"and table_name = 'users' and row_id = '{uid}' and op = 'U' order by id desc limit 1")
    check(row.startswith("null|POST /api/auth/password-change/complete|") and "must_change_password" in row and "hash" not in row,
          f"đổi mật khẩu khi chưa có phiên: không người sửa, không ghi băm mật khẩu — {row[:140]}")
    before = sql(f"select count(*) from change_log where table_name = 'users' and row_id = '{uid}'")
    login("t235u", "Erp@pass235new")
    check(sql(f"select count(*) from change_log where table_name = 'users' and row_id = '{uid}'") == before, "đăng nhập (đổi đăng nhập cuối / đếm sai) không ghi nhật ký")
    U = login("t235u", "Erp@pass235new")["token"]
    hist("vouchers", vid, U)
    r = hist("partners", pid, U, expect=403)
    check("không có quyền" in r["message"], "không có quyền danh mục → 403")
    hist("users", uid, U, expect=403)
    call("GET", "/admin/change-log", token=U, expect=403)
    call("GET", "/change-log/record?table=ledger_entries&id=1", token=A, expect=404)
    A = login("admin", "Admin@123")["token"]
    sql("insert into change_log(company_id, table_name, row_id, op, changes) values (999, 'partners', '-777', 'U', '{\"phone\": [\"1\", \"2\"]}')")
    hist("partners", "-777", A, expect=404)   # bản ghi của đơn vị khác
    hu = hist("users", uid, A)["groups"]
    fu = fields(hu[-1]["items"][0])
    check("password_hash" not in fu and fu["role_id"][1] == "T235R - Thu nhat ky 235" and fu["must_change_password"] == (None, "Có"),
          "người dùng: không ghi mật khẩu, vai trò hiện mã - tên")
    child = [i for g in hu for i in g["items"] if i["table"] == "user_companies"]
    check(len(child) == 1 and child[0]["op"] == "I", "đơn vị của người dùng hiện trong lịch sử người dùng")

    # 4. Xoá: vẫn xem được lịch sử, giá trị lúc xoá.
    call("DELETE", f"/vouchers/{vid}", token=A)
    h = hist("vouchers", vid, A)["groups"]
    check(h[0]["op"] == "D" and h[0]["record"] == fields(h[0]["items"][0])["voucher_no"][0] and len([i for i in h[0]["items"] if i["op"] == "D"]) == 4,
          f"xoá chứng từ: đầu phiếu + 3 dòng, tên bản ghi lấy từ giá trị đã ghi ({h[0]['record']})")
    call("DELETE", f"/partners/{pid}", token=A)
    h = hist("partners", pid, A)["groups"]
    check(h[0]["op"] == "D" and fields(h[0]["items"][0])["code"] == ("T235P", None), "xoá đối tượng: giữ giá trị lúc xoá")

    # 5. Tra cứu chung.
    g = call("GET", "/admin/change-log?table=partners&q=T235P", token=A)
    check([x["op"] for x in g["groups"]] == ["D", "I"] and len(g["tables"]) > 50, f"lọc bảng + chữ (khớp giá trị đã ghi): {[x['op'] for x in g['groups']]}")
    g = call("GET", f"/admin/change-log?table=partners&q={pid}", token=A)
    check([x["op"] for x in g["groups"] if x["row_id"] == str(pid)] == ["D", "U", "I"], "lọc theo mã bản ghi: đủ thêm / sửa / xoá")
    g = call("GET", f"/admin/change-log?table=partners&field=phone&op=U", token=A)
    check(any(x["row_id"] == str(pid) for x in g["groups"]) and all(x["op"] == "U" for x in g["groups"]), "lọc theo trường + thao tác")
    g = call("GET", f"/admin/change-log?table=vouchers&user_id={admin_id}&q=Thu%20nhat%20ky%20235", token=A)
    check(len(g["groups"]) == 3 and all(x["table"] == "vouchers" for x in g["groups"]), f"lọc chứng từ (gồm dòng) theo người — {len(g['groups'])} nhóm")
    call("GET", "/admin/change-log?from=2026-02-10&to=2026-02-01", token=A, expect=400)

    # 6. Số năm giữ + xoá quá hạn.
    s = call("GET", "/admin/change-log/settings", token=A)
    check(s["retention_years"] == 0 and s["total"] > 0, f"mặc định giữ mãi ({s['total']} dòng)")
    call("PUT", "/admin/change-log/settings", {"retention_years": 101}, token=A, expect=400)
    old = sql("insert into change_log(at, table_name, row_id, op, changes) values (now() - interval '3 years', 'partners', '-235', 'U', '{}') returning id").split("\n")[0]
    keep = sql("insert into change_log(at, table_name, row_id, op, changes) values (now() - interval '1 year', 'partners', '-235', 'U', '{}') returning id").split("\n")[0]
    st["fake"] = [old, keep]; save()
    check(call("POST", "/admin/change-log/purge", token=A)["deleted"] == 0, "giữ mãi: không xoá gì")
    call("PUT", "/admin/change-log/settings", {"retention_years": 2}, token=A)
    check(sql("select count(*) from change_log where table_name = 'change_log_settings'") != "0", "đổi số năm giữ cũng được ghi nhật ký")
    r = call("POST", "/admin/change-log/purge", token=A)
    check(r["deleted"] >= 1 and sql(f"select count(*) from change_log where id = {old}") == "0" and sql(f"select count(*) from change_log where id = {keep}") == "1",
          f"giữ 2 năm: xoá dòng 3 năm trước, giữ dòng 1 năm ({r['deleted']})")
    call("PUT", "/admin/change-log/settings", {"retention_years": 0}, token=A)
    n = int(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'change_log_settings'"))
    check(n == 4, f"nhật ký thao tác: 2 lần đổi số năm giữ + 2 lần xoá ngay ({n})")
    print("TẤT CẢ OK")

elif step == "clean":
    for t, k in (("partner", "partners"),):
        pass
    if st.get("voucher"):
        sql(f"delete from voucher_lines where voucher_id = {st['voucher']}; delete from vouchers where id = {st['voucher']}")
    if st.get("partner"):
        sql(f"delete from partners where id = {st['partner']}")
    if st.get("user"):
        u = st["user"]
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; delete from password_change_challenges where user_id = {u}; "
                  f"delete from password_history where user_id = {u}; delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); "
                  f"delete from user_companies where user_id = {u}; delete from users where id = {u}"))
    if st.get("role"):
        sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}")
    sql("update change_log_settings set retention_years = 0, updated_at = null, updated_by = null where id = 1")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('partners', 'voucher', 'change_log_settings')")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']}")
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from partners"), sql("select retention_years from change_log_settings"))
    if os.path.exists(SP):
        os.remove(SP)
