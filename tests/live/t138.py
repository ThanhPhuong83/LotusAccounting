import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: mở rộng phê duyệt (104) — một cấp nhiều người (một người duyệt là xong cấp) + cấp theo vai trò, tự ghi sổ khi duyệt xong
# (ghi sổ lỗi → vẫn đã duyệt, báo lỗi), uỷ quyền khi vắng (người duyệt thay thấy trong "chờ tôi duyệt", nhật ký "thay cho", kiểm dữ liệu,
# huỷ uỷ quyền → hết quyền), duyệt / từ chối hàng loạt (lỗi từng mục). Tạo người dùng + vai trò thử (clean xoá).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state138.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, h=None):
    headers = dict(h or H)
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
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def role(code, perms):
    rid = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})["id"]
    st.setdefault("roles", []).append(rid); save()
    return rid


def user(code, rid, cid, email=None):
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": email, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st.setdefault("users", []).append(uid); save()
    return uid, {"X-Company-Id": str(cid), "Authorization": login(code.lower(), "Thu@123456")}


def pc(amount, post, h, vid=None, expect=200, date="2026-03-10"):  # noqa
    body = {"voucher_type": "PC", "voucher_date": date, "description": f"Chi phi {amount}", "currency": "VND", "exchange_rate": 1, "post": post,
            "header_account": "1111", "lines": [{"debit_account": "6422", "amount": amount, "description": "Chi phi quan ly"}]}
    return call("PUT", f"/vouchers/{vid}", body, expect=expect, h=h) if vid else call("POST", "/vouchers", body, expect=expect, h=h)


def doc(vid, h=None):
    return call("GET", f"/approvals/doc?voucherId={vid}", h=h)


import datetime
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()


def submit(vid, h):
    return call("POST", "/approvals/submit", {"voucher_id": vid, "note": None}, h=h)["id"]


def status(vid):
    return sql(f"select status from vouchers where id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T138", "name": "Don vi thu phe duyet mo rong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_date": "2026-01-02", "description": "Rut tien ve quy", "currency": "VND", "exchange_rate": 1,
                               "post": True, "header_account": "1111", "lines": [{"credit_account": "3388", "amount": 900_000_000}]})
    r_kt = role("T138KT", ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "report.view"])
    r_tp = role("T138TP", ["voucher.view", "cat.view"])
    r_gd = role("T138GD", ["voucher.view", "cat.view"])
    kt, HKT = user("T138KT", r_kt, cid)
    a, HA = user("T138A", r_tp, cid)
    b, HB = user("T138B", r_tp, cid)
    c, HC = user("T138C", r_tp, cid)
    d, HD = user("T138D", r_gd, cid)

    # 1) Quy trình: cấp 1 hai người (A, B), cấp 2 vai trò Giám đốc; tự ghi sổ khi duyệt xong.
    call("POST", "/approval-rules", {"name": "x", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None,
                                     "steps": [{"name": "x"}]}, expect=400)
    rid = call("POST", "/approval-rules", {"name": "Chi tien", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None,
                                           "auto_post": True, "steps": [{"name": "Truong phong", "user_ids": [a, b]}, {"name": "Giam doc", "role_id": r_gd}]})["id"]
    rule = next(x for x in call("GET", "/approval-rules") if x["id"] == rid)
    check(rule["auto_post"] and sorted(rule["steps"][0]["user_ids"]) == sorted([a, b]) and "Nguoi dung T138A" in rule["steps"][0]["approver"]
          and "Nguoi dung T138B" in rule["steps"][0]["approver"] and rule["steps"][1]["approver"] == "Vai tro T138GD", "quy trình: cấp 1 hai người, cấp 2 vai trò, tự ghi sổ")

    # 2) Gửi duyệt: A và B đều duyệt được cấp 1, C không; B duyệt → cấp 2, A hết quyền.
    v1 = pc(5_000_000, False, HKT)["id"]
    q1 = submit(v1, HKT)
    check(doc(v1, HA)["can_act"] and doc(v1, HB)["can_act"] and not doc(v1, HC)["can_act"], "cấp 1: A, B duyệt được; C không")
    r = call("POST", f"/approvals/{q1}/approve", {"note": None}, h=HB)
    check(not r["final"] and not r["posted"], "B duyệt cấp 1 → chưa xong")
    call("POST", f"/approvals/{q1}/approve", {"note": None}, expect=403, h=HA)
    check(status(v1) == "draft", "chưa xong quy trình → chứng từ vẫn nháp")

    # 3) Uỷ quyền: D (giám đốc) vắng → C duyệt thay; kiểm dữ liệu.
    call("POST", "/approval-delegations", {"user_id": d, "delegate_id": c, "from_date": D(0), "to_date": D(3), "note": "x"}, expect=403, h=HC)
    call("POST", "/approval-delegations", {"delegate_id": d, "from_date": D(0), "to_date": D(3), "note": None}, expect=400, h=HD)
    call("POST", "/approval-delegations", {"delegate_id": c, "from_date": D(-10), "to_date": D(-5), "note": None}, expect=400, h=HD)
    call("POST", "/approval-delegations", {"delegate_id": c, "from_date": D(3), "to_date": D(0), "note": None}, expect=400, h=HD)
    dg = call("POST", "/approval-delegations", {"delegate_id": c, "from_date": D(0), "to_date": D(3), "note": "Nghi phep"}, h=HD)["id"]
    call("POST", "/approval-delegations", {"delegate_id": c, "from_date": D(2), "to_date": D(5), "note": None}, expect=400, h=HD)
    lst = call("GET", "/approval-delegations", h=HC)
    check(len(lst) == 1 and lst[0]["active"] and lst[0]["delegate_name"] == "Nguoi dung T138C", "người được uỷ quyền thấy uỷ quyền đang hiệu lực")
    check(len(call("GET", "/approval-delegations/users", h=HC)) >= 5, "danh sách người dùng của đơn vị (không cần quyền quản trị)")
    mine = call("GET", "/approvals?scope=mine", h=HC)
    check([x["id"] for x in mine] == [q1] and mine[0]["acting_for"] == "Nguoi dung T138D", "C thấy chứng từ chờ duyệt thay cho D")
    r = call("POST", f"/approvals/{q1}/approve", {"note": "Duyet thay"}, h=HC)
    check(r["final"] and r["posted"] and r["post_error"] is None, "C duyệt cấp cuối → xong, tự ghi sổ")
    check(status(v1) == "posted" and sql(f"select count(*) from ledger_entries where voucher_id = {v1}") == "2", "chứng từ đã ghi sổ, có sổ cái")
    check(sql(f"select on_behalf_of from approval_actions where request_id = {q1} and level = 2") == str(d), "nhật ký: C duyệt thay cho D")
    steps = doc(v1, HKT)["request"]["steps"]
    check("thay" not in json.dumps(steps[0]) and json.loads(steps[1]["decision"])["on_behalf_of"] == "Nguoi dung T138D", "thanh duyệt hiện người được duyệt thay")
    call("DELETE", f"/approval-delegations/{dg}", expect=403, h=HC)
    call("DELETE", f"/approval-delegations/{dg}", h=HD)
    v2 = pc(1_000_000, False, HKT)["id"]
    q2 = submit(v2, HKT)
    call("POST", f"/approvals/{q2}/approve", {"note": None}, h=HA)
    check(not doc(v2, HC)["can_act"] and doc(v2, HD)["can_act"], "huỷ uỷ quyền → C hết quyền, D duyệt được")

    # 4) Duyệt hàng loạt: A duyệt cấp 1 ba chứng từ; D duyệt cấp 2 (kèm id sai) → 3 xong, tự ghi sổ.
    vs = [pc(2_000_000 + k, False, HKT)["id"] for k in range(3)]
    qs = [submit(x, HKT) for x in vs]
    call("POST", "/approvals/batch", {"ids": qs, "approve": False, "note": None}, expect=400, h=HA)
    r = call("POST", "/approvals/batch", {"ids": qs, "approve": True, "note": None}, h=HA)
    check(all(x["ok"] and not x["final"] for x in r), "A duyệt hàng loạt cấp 1 ba chứng từ")
    r = call("POST", "/approvals/batch", {"ids": qs + [q2, 999999999], "approve": True, "note": None}, h=HD)
    res = {x["id"]: x for x in r}
    check(all(res[q]["ok"] and res[q]["posted"] for q in qs + [q2]) and not res[999999999]["ok"], "D duyệt hàng loạt: 4 xong + tự ghi sổ, id sai báo lỗi riêng")
    check(all(status(x) == "posted" for x in vs + [v2]), "các chứng từ đã ghi sổ")
    v3 = pc(3_000_000, False, HKT)["id"]
    q3 = submit(v3, HKT)
    r = call("POST", "/approvals/batch", {"ids": [q3], "approve": False, "note": "Sai noi dung"}, h=HB)
    check(r[0]["ok"] and sql(f"select status from approval_requests where id = {q3}") == "rejected", "từ chối hàng loạt có lý do")

    # 5) Tự ghi sổ lỗi (kỳ đã khoá) → vẫn đã duyệt, báo lỗi; chứng từ nháp.
    v4 = pc(4_000_000, False, HKT, date="2026-02-10")["id"]
    q4 = submit(v4, HKT)
    call("POST", f"/approvals/{q4}/approve", {"note": None}, h=HA)
    call("PUT", "/periods/2026/2", {"locked": True})
    r = call("POST", f"/approvals/{q4}/approve", {"note": None}, h=HD)
    check(r["final"] and not r["posted"] and "khoá sổ" in (r["post_error"] or ""), f"kỳ khoá → duyệt xong nhưng báo chưa ghi sổ được ({r['post_error']})")
    check(sql(f"select status from approval_requests where id = {q4}") == "approved" and status(v4) == "draft", "lần duyệt vẫn xong, chứng từ còn nháp")
    call("PUT", "/periods/2026/2", {"locked": False})
    call("POST", f"/vouchers/{v4}/post", h=HKT)
    check(status(v4) == "posted", "mở khoá → ghi sổ tay được (đã duyệt)")

    # 6) Quy trình không tự ghi sổ: duyệt xong vẫn nháp; danh sách đề nghị thu chi vẫn chạy.
    call("POST", "/approval-rules", {"id": rid, "name": "Chi tien", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None,
                                     "auto_post": False, "steps": [{"name": "Truong phong", "user_ids": [a]}]})
    rule = next(x for x in call("GET", "/approval-rules") if x["id"] == rid)
    check(rule["steps"][0]["user_ids"] == [a] and not rule["auto_post"] and sql(f"select user_id from approval_steps where rule_id = {rid}") == str(a),
          "một người: lưu như cũ (user_id)")
    v5 = pc(1_500_000, False, HKT)["id"]
    q5 = submit(v5, HKT)
    r = call("POST", f"/approvals/{q5}/approve", {"note": None}, h=HA)
    check(r["final"] and not r["posted"] and status(v5) == "draft", "không tự ghi sổ: duyệt xong chứng từ vẫn nháp")
    call("GET", "/cash-requests", h=HKT)
    print("XONG")
elif step == "ui":
    # Chuẩn bị cho ui/erp-138-shot.js: quy trình lại hai người + vai trò, tự ghi sổ; D uỷ quyền cho admin; 2 chứng từ đã qua cấp 1 chờ cấp 2.
    cid = st["cid"]
    H["X-Company-Id"] = str(cid)
    ids = {r.split("|")[0]: int(r.split("|")[1]) for r in sql("select username||'|'||id from users where username like 't138%'").splitlines()}
    a, d = ids["t138a"], ids["t138d"]
    r_gd = int(sql("select id from roles where code = 'T138GD'"))
    rid = int(sql(f"select id from approval_rules where company_id = {cid}"))
    call("POST", "/approval-rules", {"id": rid, "name": "Chi tien", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None,
                                     "auto_post": True, "steps": [{"name": "Truong phong", "user_ids": [a, ids["t138b"]]}, {"name": "Giam doc", "role_id": r_gd}]})
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-delegations", {"user_id": d, "delegate_id": admin, "from_date": D(0), "to_date": D(7), "note": "Di cong tac"})
    HKT = {"X-Company-Id": str(cid), "Authorization": login("t138kt", "Thu@123456")}
    HA = {"X-Company-Id": str(cid), "Authorization": login("t138a", "Thu@123456")}
    for k in range(2):
        q = submit(pc(6_000_000 + k, False, HKT)["id"], HKT)
        call("POST", f"/approvals/{q}/approve", {"note": None}, h=HA)
    print("UI OK")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from approval_delegations where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    ids = st.get("users", []) + st.get("roles", [])
    if ids:
        print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (" + ",".join(f"'{i}'" for i in ids) + ")"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
