import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (106): đơn hàng / báo giá theo quy trình phê duyệt — quy trình loại "order" (SO / QT ≥ 1 tr, cấp 1 Giám đốc); báo giá chưa duyệt không lập
# đơn đặt hàng; đơn chưa duyệt không lập hoá đơn (trigger CSDL); gửi duyệt / duyệt / danh sách chờ tôi duyệt có đơn; sửa tăng tiền sau duyệt phải
# duyệt lại; đơn dưới ngưỡng / đơn mua không thuộc quy trình lập hoá đơn ngay; thu hồi; xoá đơn đang chờ duyệt. Tạo người dùng + vai trò thử (clean xoá).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state141.json")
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



def order(kind, partner, qty, h, expect=200, oid=None, **kw):
    b = {"kind": kind, "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": partner, "description": kw.pop("desc", f"{kind} thu 141"),
         "status": "open", "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": st["item"], "description": None, "quantity": qty, "unit_price": 1_000_000, "discount_rate": None, "discount_amount": None,
                    "vat_rate": 10}], **kw}
    r = call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect=expect, h=h)
    return r["id"] if r and expect == 200 else r


def invoice(t, partner, oid, h, expect=200):
    lines = call("GET", f"/orders/{oid}", h=h)["lines"]
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05",
                                            "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None, "description": t,
                                            "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": oid, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": l["item_id"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                                                       "quantity": l["quantity"], "unit_price": l["unit_price"], "order_line_id": l["id"]} for l in lines]},
                expect=expect, h=h)


def doc(oid, h=None):
    return call("GET", f"/approvals/doc?orderId={oid}", h=h)


def submit(oid, h):
    return call("POST", "/approvals/submit", {"order_id": oid, "note": "Xin duyet"}, h=h)["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T141", "name": "Don vi thu duyet don hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    r_kd = role("T141KD", ["voucher.view", "voucher.edit", "voucher.post", "cat.view"])
    r_gd = role("T141GD", ["voucher.view", "cat.view"])
    kd, HKD = user("T141KD", r_kd, cid)
    gd, HGD = user("T141GD", r_gd, cid)
    for code, name, cust in (("KH01", "Khach hang 01", True), ("NCC01", "Nha cung cap 01", False)):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": cust, "is_supplier": not cust, "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H141", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()

    # Quy trình đơn: sai loại → 400; SO + QT từ 1 tr, cấp 1 Giám đốc.
    rule = {"name": "Duyet don ban", "doc_kind": "order", "doc_types": ["SO", "HD"], "min_amount": 1_000_000, "is_active": True, "note": None,
            "auto_post": True, "steps": [{"name": "Giam doc", "user_ids": [gd]}]}
    call("POST", "/approval-rules", rule, expect=400)
    rid = call("POST", "/approval-rules", {**rule, "doc_types": ["SO", "QT"]})["id"]
    r = next(x for x in call("GET", "/approval-rules") if x["id"] == rid)
    check(r["doc_kind"] == "order" and r["auto_post"] is False, "quy trình đơn hàng lưu được; không có tự ghi sổ")

    # Mua hàng vào kho: đơn mua không thuộc quy trình → lập hoá đơn mua ngay.
    po = order("PO", pid["NCC01"], 20, HKD)
    check(doc(po, HKD)["rule"] is None, "đơn mua không thuộc quy trình")
    invoice("MH", pid["NCC01"], po, HKD)

    # Báo giá 2 tr → chưa duyệt không lập đơn đặt hàng.
    qt = order("QT", pid["KH01"], 2, HKD)
    d = doc(qt, HKD)
    check(d["rule"]["name"] == "Duyet don ban" and d["can_submit"] and not d["approved"] and d["doc"]["amount"] == 2_200_000,
          "báo giá 2,2 tr thuộc quy trình, gửi duyệt được")
    order("SO", pid["KH01"], 2, HKD, expect=400, source_order_id=qt)
    a1 = submit(qt, HKD)
    mine = call("GET", "/approvals?scope=mine", h=HGD)
    row = next((x for x in mine if x["id"] == a1), None)
    check(row is not None and row["doc_kind"] == "order" and row["order_id"] == qt and row["doc_type"] == "QT" and row["partner_name"] == "Khach hang 01"
          and row["current_amount"] == 2_200_000 and row["request_status"] == "open", "Giám đốc thấy báo giá trong Chờ tôi duyệt")
    call("POST", f"/approvals/{a1}/approve", {"note": "OK"}, h=HKD, expect=403)
    call("POST", f"/approvals/{a1}/approve", {"note": "OK"}, h=HGD)
    check(doc(qt, HKD)["approved"], "báo giá đã duyệt")
    so = order("SO", pid["KH01"], 2, HKD, source_order_id=qt)

    # Đơn đặt hàng 2,2 tr chưa duyệt → không lập hoá đơn (trigger).
    e = invoice("HD", pid["KH01"], so, HKD, expect=400)
    check(sql(f"select count(*) from vouchers where order_id = {so}") == "0", "đơn chưa duyệt: không lập được hoá đơn bán")
    a2 = submit(so, HKD)
    call("POST", f"/approvals/{a2}/approve", {"note": None}, h=HGD)
    hd = invoice("HD", pid["KH01"], so, HKD)["id"]
    check(sql(f"select status from vouchers where id = {hd}") == "posted", "đơn đã duyệt: lập + ghi sổ hoá đơn bán")
    # Sửa hoá đơn cũ đã gắn đơn: không bị chặn (chỉ chặn khi gắn đơn mới).
    v = call("GET", f"/trade-vouchers/{hd}", h=HKD)
    call("PUT", f"/trade-vouchers/{hd}", {**v["header"], "description": "Sua dien giai", "post": True, "lines": v["lines"]}, h=HKD)

    # Đơn dưới ngưỡng → lập hoá đơn ngay; đơn 3 tr đã duyệt rồi sửa thành 5 tr → phải duyệt lại.
    small = order("SO", pid["KH01"], 0.5, HKD)
    check(doc(small, HKD)["rule"] is None, "đơn 550 nghìn dưới ngưỡng: không thuộc quy trình")
    invoice("HD", pid["KH01"], small, HKD)
    big = order("SO", pid["KH01"], 3, HKD)
    a3 = submit(big, HKD)
    call("POST", f"/approvals/{a3}/approve", {"note": None}, h=HGD)
    order("SO", pid["KH01"], 5, HKD, oid=big)
    d = doc(big, HKD)
    check(not d["approved"] and d["can_submit"] and d["request"]["amount"] == 3_300_000, "sửa tăng 3,3 → 5,5 tr: hết hiệu lực duyệt, gửi duyệt lại được")
    invoice("HD", pid["KH01"], big, HKD, expect=400)
    a4 = submit(big, HKD)
    order("SO", pid["KH01"], 6, HKD, oid=big)
    call("POST", f"/approvals/{a4}/approve", {"note": None}, h=HGD, expect=400)   # sửa tăng khi đang chờ
    order("SO", pid["KH01"], 5, HKD, oid=big)
    call("POST", f"/approvals/{a4}/approve", {"note": None}, h=HGD)
    invoice("HD", pid["KH01"], big, HKD)

    # Thu hồi; xoá đơn đang chờ duyệt.
    q2 = order("QT", pid["KH01"], 4, HKD)
    a5 = submit(q2, HKD)
    call("POST", f"/approvals/{a5}/recall", {}, h=HKD)
    check(doc(q2, HKD)["request"]["status"] == "recalled" and doc(q2, HKD)["can_submit"], "thu hồi báo giá")
    q3 = order("QT", pid["KH01"], 4, HKD)
    a6 = submit(q3, HKD)
    call("DELETE", f"/orders/{q3}", h=HKD)
    check(sql(f"select count(*) from approval_requests where id = {a6}") == "0", "xoá báo giá đang chờ duyệt: xoá luôn lần gửi duyệt")
    # Cho ui/erp-141-shot.js: một báo giá chờ Giám đốc duyệt.
    q4 = order("QT", pid["KH01"], 7, HKD, desc="Bao gia cho UI 141")
    submit(q4, HKD)
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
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
