import datetime, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Hành trình đơn đặt hàng bán (21/12/2026): báo giá → đơn thuộc quy trình duyệt → lệnh sản xuất theo vụ việc của đơn (trễ hạn) → giao một phần (trễ hạn giao)
# → hoá đơn từ phiếu giao (quá hạn thanh toán) → thu một phần đối trừ đích danh → hoá đơn nháp. Kiểm các bước, số từng dòng, dòng thời gian, tìm đơn,
# đơn của đơn vị khác / đơn mua không xem được. Chạy: python tests/live/t391.py run | ui | clean. Đơn vị T391.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state391.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-At", "-q"], input=q, capture_output=True, text=True, encoding="utf-8",
                       env={**os.environ, "PGCLIENTENCODING": "UTF8"})
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, tok=None):
    data, hd = None, dict(H)
    if tok:
        hd["Authorization"] = "Bearer " + tok
    if body is not None:
        data = json.dumps(body).encode()
        hd["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=hd, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, b = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, b = e.code, e.read()
    txt = b.decode("utf-8", "replace")
    good = code == expect or (expect == 200 and code == 204)
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


def tv(t, date, lines, partner, order=None, post=True, delivery=False, header=None, due=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 391", "header_account": header, "invoice_series": None,
         "invoice_no": None, "invoice_date": date if t == "HD" else None, "due_date": due, "order_id": order, "attachments_count": 0, "post": post,
         "currency": "VND", "exchange_rate": 1, "cost_method": None, "costs": None, "delivery": delivery,
         "lines": [dict({"warehouse_id": st.get("wh"), "to_warehouse_id": None, "description": None, "vat_rate": 10 if t in ("HD", "MH") else None,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    return call("POST", "/trade-vouchers", b)["id"]


def journey(oid):
    return call("GET", f"/orders/{oid}/journey")


def stage(j, key):
    return next(s for s in j["stages"] if s["key"] == key)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T391", "name": "Đơn vị thử hành trình đơn hàng", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": TODAY.replace(month=1, day=1).isoformat(),
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = call("POST", "/warehouses", {"code": "K1", "name": "Kho hàng", "address": None, "is_active": True})["id"]
    h1 = call("POST", "/items", {"code": "H1", "name": "Hàng thương mại", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    tp = call("POST", "/items", {"code": "TP1", "name": "Thành phẩm", "unit": "Bộ", "item_type": "finished", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    kh = call("POST", "/partners", {"code": "KH01", "name": "Khách hàng hành trình", "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC01", "name": "Nhà cung cấp", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    st.update(item=h1, tp=tp, kh=kh); save()
    tv("MH", D(-20), [{"item_id": h1, "quantity": 100, "unit_price": 50_000}], ncc)

    # Báo giá → đơn (hẹn giao đã qua 2 ngày); đơn bán thuộc quy trình duyệt.
    lines = [{"item_id": h1, "description": None, "quantity": 10, "unit_price": 100_000, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "warehouse_id": st["wh"]},
             {"item_id": tp, "description": None, "quantity": 5, "unit_price": 200_000, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "warehouse_id": st["wh"]}]
    qt = call("POST", "/orders", {"kind": "QT", "order_no": "BG391", "order_date": D(-10), "delivery_date": None, "partner_id": kh, "description": "Báo giá 391",
                                  "status": "open", "currency": "VND", "exchange_rate": 1, "valid_until": D(20), "lines": lines})["id"]
    rid = call("POST", "/roles", {"code": "T391GD", "name": "Giám đốc duyệt đơn 391", "permissions": ["voucher.view", "cat.view"]})["id"]
    gd = call("POST", "/users", {"must_change_password": False, "username": "t391gd", "full_name": "Giám đốc 391", "email": None, "password": "T391@pass1x",
                                 "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    tgd = call("POST", "/auth/login", {"username": "t391gd", "password": "T391@pass1x"})["token"]
    call("POST", "/approval-rules", {"name": "Duyet don ban 391", "doc_kind": "order", "doc_types": ["SO"], "min_amount": 0, "is_active": True, "note": None,
                                     "auto_post": False, "steps": [{"name": "Giam doc", "user_ids": [gd]}]})
    so = call("POST", "/orders", {"kind": "SO", "order_no": "DH391", "order_date": D(-8), "delivery_date": D(-2), "partner_id": kh, "description": "Đơn hành trình",
                                  "status": "open", "currency": "VND", "exchange_rate": 1, "source_order_id": qt, "lines": lines})["id"]
    st["so"] = so; save()
    j = journey(so)
    check(j["header"]["order_no"] == "DH391" and j["header"]["quote_no"] == "BG391", "đầu đơn: số đơn, báo giá nguồn")
    check([s["key"] for s in j["stages"]] == ["quote", "order", "approval", "production", "pick", "delivery", "invoice", "payment"], "đủ 8 bước theo thứ tự")
    check(stage(j, "quote")["state"] == "done" and stage(j, "approval")["state"] == "todo", "báo giá xong; chưa gửi duyệt")
    check(j["current"]["key"] == "approval", f"đơn dừng ở bước duyệt: {j['current']['label']}")
    check(stage(j, "production")["state"] == "skip" and stage(j, "pick")["state"] == "skip", "chưa có lệnh sản xuất / phiếu soạn: không áp dụng")
    check(stage(j, "delivery")["state"] == "problem" and "Trễ hạn giao 2 ngày" in (stage(j, "delivery")["issue"] or ""), "chưa giao, quá hẹn 2 ngày: có vướng")

    a = call("POST", "/approvals/submit", {"order_id": so, "note": "Xin duyệt"})["id"]
    check(stage(journey(so), "approval")["state"] == "doing", "đã gửi: đang chờ duyệt")
    call("POST", f"/approvals/{a}/approve", {"note": "OK"}, tok=tgd)
    j = journey(so)
    check(stage(j, "approval")["state"] == "done", "duyệt xong")
    check(any(e["stage"] == "approval" and e["status"] == "approved" for e in j["events"]), "dòng thời gian có mốc duyệt xong")

    # Sản xuất theo vụ việc của đơn: lệnh 5 bộ, hạn hôm qua, mới hoàn thành 2.
    job = call("POST", f"/orders/{so}/job", {"job_id": None})["id"]
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-6), "due_date": D(-1), "job_id": job, "warehouse_id": st["wh"], "finished_warehouse_id": st["wh"],
                                             "description": "Sản xuất theo đơn DH391", "lines": [{"item_id": tp, "quantity": 5, "note": None}]})["id"]
    ml = call("GET", f"/production-orders/{mo}")["lines"][0]["id"]
    call("POST", f"/production-orders/{mo}/completions", {"date": D(-1), "lines": [{"line_id": ml, "quantity": 2, "note": None}]})
    j = journey(so)
    p = stage(j, "production")
    check(p["state"] == "problem" and p["percent"] == 40 and "quá ngày hoàn thành" in (p["issue"] or ""), f"sản xuất 2/5, lệnh trễ: {p['state']} {p['percent']}% {p['issue']}")
    ltp = next(l for l in j["lines"] if l["item_code"] == "TP1")
    check(ltp["production_qty"] == 5 and ltp["produced_qty"] == 2, "dòng TP1: đưa vào SX 5, đã SX 2")
    lh = next(l for l in j["lines"] if l["item_code"] == "H1")
    check(lh["production_qty"] is None, "dòng hàng thương mại không có số sản xuất")
    check(any(e["open"] == "production" and e["id"] == mo for e in j["events"]), "dòng thời gian có lệnh sản xuất")

    # Giao 4/10 hàng H1 bằng phiếu giao, lập hoá đơn từ phiếu giao (hạn thanh toán hôm qua), thu 100.000 đối trừ đích danh.
    ol = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{so}")["lines"]}
    gh = tv("XK", D(-3), [{"item_id": h1, "quantity": 4, "order_line_id": ol[h1]}], kh, order=so, delivery=True)
    dl = int(sql(f"select id from trade_lines where voucher_id = {gh}"))
    hd = tv("HD", D(-3), [{"item_id": h1, "quantity": 4, "unit_price": 100_000, "delivery_line_id": dl, "order_line_id": ol[h1]}], kh, order=so, due=D(-1))
    pay = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "partner_id": kh, "partner_name": None,
                                     "partner_address": None, "contact_person": None, "description": "Thu tiền DH391", "currency": None, "exchange_rate": None,
                                     "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                     "lines": [{"debit_account": "1111", "credit_account": "131", "amount": 100_000, "description": "Thu", "partner_id": kh,
                                                "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]
    call("POST", "/debt-settlements", {"account": "131", "partner_id": kh, "items": [{"payment_voucher_id": pay, "invoice_voucher_id": hd, "opening_invoice_id": None, "amount": 100_000}]})
    # Hoá đơn nháp 1 bộ TP1 (chưa tính đã giao / đã lập hoá đơn).
    tv("HD", D(0), [{"item_id": tp, "quantity": 1, "unit_price": 200_000, "order_line_id": ol[tp]}], kh, order=so, post=False)
    st["hd"] = hd; save()
    if step == "ui":
        print(f"UI cid={cid} so={so}")
        sys.exit(0)

    j = journey(so)
    lh = next(l for l in j["lines"] if l["item_code"] == "H1")
    ltp = next(l for l in j["lines"] if l["item_code"] == "TP1")
    check(lh["delivered_qty"] == 4 and lh["invoiced_qty"] == 4 and lh["remaining_qty"] == 6, "H1: đã giao 4, đã lập HĐ 4 (HĐ từ phiếu giao không tính giao hai lần), còn 6")
    check(ltp["draft_delivered_qty"] == 1 and ltp["draft_invoiced_qty"] == 1 and ltp["delivered_qty"] == 0, "TP1: hoá đơn nháp 1 chỉ ở cột nháp")
    d = stage(j, "delivery")
    # Giá trị: H1 1.000.000, TP1 1.000.000 → giao 4/10 của H1 = 20% giá trị.
    check(d["state"] == "problem" and d["percent"] == 20 and "nháp" in d["text"], f"giao hàng 20% giá trị, trễ hạn, có chứng từ nháp: {d['text']}")
    inv = stage(j, "invoice")
    check(inv["state"] == "doing" and inv["percent"] == 20, f"hoá đơn 20%: {inv['text']}")
    pm = stage(j, "payment")
    check(j["payment"]["invoiced"] == 440_000 and j["payment"]["paid"] == 100_000 and j["payment"]["remaining"] == 340_000, f"thu tiền: {j['payment']}")
    check(pm["state"] == "problem" and j["payment"]["overdue"] == 340_000 and j["payment"]["max_days_overdue"] == 1, f"quá hạn 340.000, 1 ngày: {pm['issue']}")
    ev = j["events"]
    check(any(e["open"] == "voucher" and e["id"] == gh for e in ev) and any(e["open"] == "voucher" and e["id"] == hd for e in ev),
          "dòng thời gian có phiếu giao, hoá đơn")
    check(any(e["stage"] == "payment" and e["id"] == pay for e in ev), "dòng thời gian có phiếu thu đối trừ đích danh")
    check([e["at"] for e in ev] == sorted(e["at"] for e in ev), "dòng thời gian theo ngày tăng dần")
    check(j["current"]["key"] == "production", f"bước đang dừng: {j['current']['label']}")

    # Tìm đơn: theo số đơn, theo tên khách (không dấu không khớp có dấu — tìm theo chữ gõ), chỉ đơn bán.
    check([o["order_no"] for o in call("GET", "/orders/journey/search?q=DH391")] == ["DH391"], "tìm theo số đơn")
    check("DH391" in [o["order_no"] for o in call("GET", "/orders/journey/search?q=" + urllib.parse.quote("hành trình"))], "tìm theo tên khách")
    check("BG391" not in [o["order_no"] for o in call("GET", "/orders/journey/search")], "danh sách không có báo giá")
    call("GET", f"/orders/{qt}/journey", expect=404)
    H["X-Company-Id"] = "1"
    call("GET", f"/orders/{so}/journey", expect=404)
    check("DH391" not in [o["order_no"] for o in call("GET", "/orders/journey/search?q=DH391")], "đơn vị khác không tìm thấy đơn")
elif step == "clean":
    cid = sql("select id from companies where code = 'T391'")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from approval_requests where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from production_orders where company_id = {cid}; "
                  f"update orders set job_id = null where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from approval_rules where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("items", "partners", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    uid = sql("select id from users where username = 't391gd'")
    if uid:
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    rid = sql("select id from roles where code = 'T391GD'")
    if rid:
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T391'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
print(f"{len(bad)} không đạt"); sys.exit(1 if bad else 0)
