import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: phê duyệt nhiều cấp (101) — quy trình theo loại chứng từ + ngưỡng tiền (ngưỡng cao nhất thắng), cấp duyệt theo người / vai trò;
# chặn ghi sổ khi chưa duyệt (lập / sửa / ghi sổ riêng), gửi duyệt → duyệt lần lượt, không tự duyệt, không duyệt sai cấp, từ chối cần lý do,
# thu hồi, sửa tăng tiền sau khi gửi → không duyệt được, sửa tăng sau khi duyệt → phải duyệt lại; đề nghị chi theo quy trình 2 cấp → lập phiếu chi
# không bị duyệt lại; huỷ đề nghị đang chờ; việc cần làm. Tạo người dùng + vai trò thử (clean xoá).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state134.json")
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


def pc(amount, post, h, vid=None, expect=200, date="2026-03-10"):
    body = {"voucher_type": "PC", "voucher_date": date, "description": f"Chi phi {amount}", "currency": "VND", "exchange_rate": 1, "post": post,
            "header_account": "1111", "lines": [{"debit_account": "6422", "amount": amount, "description": "Chi phi quan ly"}]}
    return call("PUT", f"/vouchers/{vid}", body, expect=expect, h=h) if vid else call("POST", "/vouchers", body, expect=expect, h=h)


def doc(vid, h=None):
    return call("GET", f"/approvals/doc?voucherId={vid}", h=h)


if step == "run":
    cid = call("POST", "/companies", {"code": "T134", "name": "Don vi thu phe duyet nhieu cap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/partners", {"code": "NCC01", "name": "Nha cung cap 134", "is_supplier": True, "is_customer": False, "is_employee": False})
    pid = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    # Tồn quỹ đầu kỳ để chi tiền mặt.
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_date": "2026-03-01", "description": "Rut tien ve quy", "currency": "VND", "exchange_rate": 1,
                               "post": True, "header_account": "1111", "lines": [{"credit_account": "3388", "amount": 900_000_000}]})

    r_kt = role("T134KT", ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "report.view"])
    r_tp = role("T134TP", ["voucher.view", "cat.view"])
    r_gd = role("T134GD", ["voucher.view", "cat.view"])
    kt, HKT = user("T134KT", r_kt, cid)
    tp, HTP = user("T134TP", r_tp, cid)
    gd, HGD = user("T134GD", r_gd, cid)
    gd2, HGD2 = user("T134GD2", r_gd, cid)

    # 1) Khai quy trình: kiểm dữ liệu; quy trình chi tiền ≥ 10 tr (TP → vai trò GD), quy trình chi lớn ≥ 100 tr (chỉ GD).
    bad = {"name": "Sai", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": True, "note": None,
           "steps": [{"name": "Cap 1"}]}  # cấp không có người duyệt / vai trò (104: một cấp được có cả người lẫn vai trò)
    call("POST", "/approval-rules", bad, expect=400)
    call("POST", "/approval-rules", {**bad, "steps": []}, expect=400)
    call("POST", "/approval-rules", {**bad, "doc_types": []}, expect=400)
    call("POST", "/approval-rules", {**bad, "steps": [{"name": "x", "user_id": tp}]}, expect=403, h=HKT)
    rule1 = call("POST", "/approval-rules", {"name": "Chi tien tu 10 trieu", "doc_kind": "voucher", "doc_types": ["PC", "BN"], "min_amount": 10_000_000,
                                             "is_active": True, "note": None,
                                             "steps": [{"name": "Truong phong", "user_id": tp}, {"name": "Giam doc", "role_id": r_gd}]})["id"]
    rule2 = call("POST", "/approval-rules", {"name": "Chi lon tu 100 trieu", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 100_000_000,
                                             "is_active": True, "note": None, "steps": [{"name": "Giam doc", "role_id": r_gd}]})["id"]
    rules = call("GET", "/approval-rules")
    check(len(rules) == 2 and [s["name"] for s in next(r for r in rules if r["id"] == rule1)["steps"]] == ["Truong phong", "Giam doc"], "2 quy trình, quy trình 1 có 2 cấp")

    # 2) Dưới ngưỡng → ghi sổ thẳng. Trên ngưỡng → chặn ghi sổ; lưu nháp được.
    small = pc(5_000_000, True, HKT)["id"]
    check(sql(f"select status from vouchers where id = {small}") == "posted", "PC 5 tr dưới ngưỡng → ghi sổ ngay")
    pc(20_000_000, True, HKT, expect=400)
    check(sql(f"select count(*) from vouchers where company_id = {cid} and total_amount_vnd = 20000000") == "0", "PC 20 tr chưa duyệt → không lưu được khi ghi sổ")
    v = pc(20_000_000, False, HKT)["id"]
    d = doc(v, HKT)
    check(d["rule"]["name"] == "Chi tien tu 10 trieu" and d["can_submit"] and d["request"] is None and not d["approved"], "chứng từ nháp: khớp quy trình 1, gửi duyệt được")
    call("POST", f"/vouchers/{v}/post", expect=400, h=HKT)
    check(sql(f"select count(*) from ledger_entries where voucher_id = {v}") == "0", "ghi sổ riêng → chặn, không có dòng sổ cái")
    check(doc(pc(150_000_000, False, HKT)["id"], HKT)["rule"]["name"] == "Chi lon tu 100 trieu", "PC 150 tr → quy trình ngưỡng cao nhất")

    # 3) Gửi duyệt → TP cấp 1 → GD2 (cùng vai trò GD) cấp 2 → ghi sổ được.
    a = call("POST", "/approvals/submit", {"voucher_id": v, "note": "Xin duyet"}, h=HKT)["id"]
    call("POST", "/approvals/submit", {"voucher_id": v}, expect=400, h=HKT)
    call("POST", f"/approvals/{a}/approve", {"note": None}, expect=403, h=HKT)
    call("POST", f"/approvals/{a}/approve", {"note": None}, expect=403, h=HGD)
    check([x["id"] for x in call("GET", "/approvals?scope=mine", h=HTP)] == [a] and call("GET", "/approvals?scope=mine", h=HGD) == [],
          "chờ tôi duyệt: TP thấy, GD chưa thấy (đang cấp 1)")
    todo = {i["key"]: i for i in call("GET", "/todo")["items"]}
    check("approvals" in todo and todo["approvals"]["count"] == 1 and todo["approvals"]["route"] == "overview/approvals", "việc cần làm: 1 chứng từ chờ duyệt")
    call("POST", f"/approvals/{a}/approve", {"note": "OK cap 1"}, h=HTP)
    d = doc(v, HGD)
    check(d["request"]["current_level"] == 2 and d["can_act"] and not d["approved"], "sau cấp 1: chờ cấp 2, GD duyệt được")
    pc(20_000_000, True, HKT, vid=v, expect=400)
    call("POST", f"/approvals/{a}/approve", {"note": None}, h=HGD2)
    d = doc(v, HKT)
    check(d["approved"] and d["request"]["status"] == "approved" and not d["can_submit"], "duyệt đủ 2 cấp")
    check([s["approver"] for s in d["request"]["steps"]] == ["Nguoi dung T134TP", "Vai tro T134GD"] and
          json.loads(d["request"]["steps"][1]["decision"])["by"] == "Nguoi dung T134GD2", "các cấp + người đã duyệt cấp 2")
    call("POST", f"/vouchers/{v}/post", h=HKT)
    check(sql(f"select status||'/'||count(l.*) from vouchers v join ledger_entries l on l.voucher_id = v.id where v.id = {v} group by status") == "posted/2",
          "đã duyệt → ghi sổ được")

    # 4) Sửa sau khi duyệt: giảm tiền → vẫn ghi sổ; tăng quá số đã duyệt → phải duyệt lại.
    pc(15_000_000, True, HKT, vid=v)
    pc(25_000_000, True, HKT, vid=v, expect=400)
    check(sql(f"select total_amount_vnd::bigint from vouchers where id = {v}") == "15000000", "sửa tăng 25 tr → chặn, giữ 15 tr")

    # 5) Từ chối cần lý do → gửi lại → thu hồi.
    v2 = pc(30_000_000, False, HKT)["id"]
    a2 = call("POST", "/approvals/submit", {"voucher_id": v2}, h=HKT)["id"]
    call("POST", f"/approvals/{a2}/reject", {"note": " "}, expect=400, h=HTP)
    call("POST", f"/approvals/{a2}/reject", {"note": "Thieu hoa don"}, h=HTP)
    d = doc(v2, HKT)
    check(d["request"]["status"] == "rejected" and d["can_submit"], "từ chối → gửi lại được")
    a3 = call("POST", "/approvals/submit", {"voucher_id": v2}, h=HKT)["id"]
    call("POST", f"/approvals/{a3}/recall", h=HTP, expect=403)
    call("POST", f"/approvals/{a3}/recall", h=HKT)
    check(sql(f"select string_agg(status, ',' order by id) from approval_requests where voucher_id = {v2}") == "rejected,recalled", "lịch sử: từ chối, thu hồi")

    # 6) Sửa tăng tiền sau khi gửi → người duyệt không duyệt được.
    a4 = call("POST", "/approvals/submit", {"voucher_id": v2}, h=HKT)["id"]
    pc(35_000_000, False, HKT, vid=v2)
    call("POST", f"/approvals/{a4}/approve", {"note": None}, expect=400, h=HTP)
    call("POST", f"/approvals/{a4}/recall", h=HKT)

    # 7) Đề nghị chi: quy trình 2 cấp → duyệt xong mới lập phiếu chi; phiếu chi 12 tr không bị quy trình chi tiền chặn lại.
    call("POST", "/approval-rules", {"name": "De nghi chi", "doc_kind": "cash_request", "doc_types": ["payment"], "min_amount": 0, "is_active": True,
                                     "note": None, "steps": [{"name": "Truong phong", "user_id": tp}, {"name": "Giam doc", "role_id": r_gd}]})
    q = call("POST", "/cash-requests", {"id": None, "kind": "payment", "request_date": "2026-03-12", "due_date": None, "partner_id": pid,
                                        "requester": "Nguyen Van A", "account": "331", "amount": 12_000_000, "reason": "Tra tien hang"}, h=HKT)["id"]
    call("POST", f"/cash-requests/{q}/submit", h=HKT)
    row = lambda: next(r for r in call("GET", "/cash-requests", h=HTP) if r["id"] == q)
    r = row()
    check(r["status"] == "submitted" and r["approval_level"] == 1 and r["approval_levels"] == 2 and r["approval_can_act"], "đề nghị chờ cấp 1/2, TP duyệt được")
    call("POST", f"/cash-requests/{q}/approve", {"note": None}, expect=403, h=HKT)
    call("POST", f"/cash-requests/{q}/approve", {"note": None}, h=HTP)
    check(row()["status"] == "submitted" and row()["approval_level"] == 2, "sau cấp 1 vẫn chờ duyệt (cấp 2)")
    call("POST", f"/cash-requests/{q}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-03-13"}, expect=400, h=HKT)
    call("POST", f"/cash-requests/{q}/approve", {"note": "Dong y"}, h=HGD)
    r = row()
    check(r["status"] == "approved" and r["decided_by_name"] == "Nguoi dung T134GD" and r["approval_id"] is None, "đề nghị đã duyệt đủ 2 cấp")
    pv = call("POST", f"/cash-requests/{q}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-03-13"}, h=HKT)
    check(sql(f"select status from vouchers where id = {pv['voucher_id']}") == "posted", "phiếu chi 12 tr lập từ đề nghị đã duyệt → ghi sổ, không duyệt lại")
    q2 = call("POST", "/cash-requests", {"id": None, "kind": "payment", "request_date": "2026-03-12", "due_date": None, "partner_id": pid,
                                         "requester": "Nguyen Van B", "account": "331", "amount": 3_000_000, "reason": "Huy thu"}, h=HKT)["id"]
    call("POST", f"/cash-requests/{q2}/submit", h=HKT)
    call("POST", f"/cash-requests/{q2}/cancel", h=HKT)
    check(sql(f"select c.status||'/'||a.status from cash_requests c join approval_requests a on a.cash_request_id = c.id where c.id = {q2}") == "cancelled/recalled",
          "huỷ đề nghị đang chờ → thu hồi lần duyệt")
    # Đề nghị thu không có quy trình → duyệt một cấp như cũ (admin có cash.approve).
    q3 = call("POST", "/cash-requests", {"id": None, "kind": "receipt", "request_date": "2026-03-12", "due_date": None, "partner_id": pid,
                                         "requester": "Nguyen Van C", "account": "331", "amount": 1_000_000, "reason": "Thu hoan"}, h=HKT)["id"]
    call("POST", f"/cash-requests/{q3}/submit", h=HKT)
    call("POST", f"/cash-requests/{q3}/approve", {"note": None}, expect=403, h=HTP)
    call("POST", f"/cash-requests/{q3}/approve", {"note": None})
    check(sql(f"select status from cash_requests where id = {q3}") == "approved", "đề nghị thu không có quy trình → duyệt một cấp như cũ")

    # 8) Tắt quy trình → ghi sổ thẳng; xoá quy trình đang dùng.
    call("POST", "/approval-rules", {"id": rule1, "name": "Chi tien tu 10 trieu", "doc_kind": "voucher", "doc_types": ["PC", "BN"], "min_amount": 10_000_000,
                                     "is_active": False, "note": None, "steps": [{"name": "Truong phong", "user_id": tp}]})
    call("PUT", f"/vouchers/{v2}", {"voucher_type": "PC", "voucher_date": "2026-03-10", "description": "x", "currency": "VND", "exchange_rate": 1, "post": True,
                                    "header_account": "1111", "lines": [{"debit_account": "6422", "amount": 35_000_000}]}, h=HKT)
    call("DELETE", f"/approval-rules/{rule2}")
    check(sql(f"select count(*) from approval_requests where company_id = {cid}") == "6", "6 lần gửi duyệt còn lưu (quy trình xoá không mất lịch sử)")
    print("DONE")

elif step == "ui":
    # Dựng trạng thái cho ảnh giao diện (ui/erp-134-shot.js): bật lại quy trình 2 cấp, PC 45 tr đã qua cấp 1, đang chờ GD.
    cid = st["cid"]
    H["X-Company-Id"] = str(cid)
    rules = call("GET", "/approval-rules")
    r1 = next(r for r in rules if r["name"] == "Chi tien tu 10 trieu")
    tp = int(sql("select id from users where username = 't134tp'"))
    r_gd = int(sql("select id from roles where code = 'T134GD'"))
    call("POST", "/approval-rules", {"id": r1["id"], "name": r1["name"], "doc_kind": "voucher", "doc_types": ["PC", "BN"], "min_amount": 10_000_000,
                                     "is_active": True, "note": None, "steps": [{"name": "Truong phong", "user_id": tp}, {"name": "Giam doc", "role_id": r_gd}]})
    hk = {"X-Company-Id": str(cid), "Authorization": login("t134kt", "Thu@123456")}
    ht = {"X-Company-Id": str(cid), "Authorization": login("t134tp", "Thu@123456")}
    v = pc(45_000_000, False, hk, date="2026-03-20")["id"]
    a = call("POST", "/approvals/submit", {"voucher_id": v, "note": "Thanh toan thiet bi"}, h=hk)["id"]
    call("POST", f"/approvals/{a}/approve", {"note": "Dong y"}, h=ht)
    st["ui_voucher"] = v; save()
    print("UI", cid, v)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from cash_requests where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    ids = st.get("users", []) + st.get("roles", [])
    if ids:
        print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (" + ",".join(f"'{i}'" for i in ids) + ")"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from users"), sql("select count(*) from roles"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
