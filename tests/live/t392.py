import datetime, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Hành trình đơn mua hàng (21/12/2026): đề nghị mua → báo giá NCC → đơn mua thuộc quy trình duyệt, NCC giao trễ → hàng về trước hoá đơn sau (mặt hàng phải
# kiểm chất lượng: chờ kiểm → có hàng không đạt → trả NCC) → nhận hoá đơn → hoá đơn mua thường → trả tiền một phần đối trừ đích danh (quá hạn trả)
# → hoá đơn mua nháp. Kiểm các bước, số từng dòng, phần trả tiền, dòng thời gian, tìm đơn, đơn của đơn vị khác / đề nghị mua không xem được.
# Chạy: python tests/live/t392.py run | ui | clean. Đơn vị T392.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state392.json")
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


def tv(t, date, lines, partner, order=None, post=True, delivery=False, header=None, due=None, later=False, inv=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 392", "header_account": header, "invoice_series": "C26TAA" if inv else None,
         "invoice_no": inv, "invoice_date": date if inv else None, "due_date": due, "invoice_later": later, "order_id": order, "attachments_count": 0, "post": post,
         "currency": "VND", "exchange_rate": 1, "cost_method": None, "costs": None, "delivery": delivery,
         "lines": [dict({"warehouse_id": st.get("wh"), "to_warehouse_id": None, "description": None, "vat_rate": 10 if t in ("HD", "MH") and not later else None,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    return call("POST", "/trade-vouchers", b)["id"]


def journey(oid):
    return call("GET", f"/orders/{oid}/journey")


def stage(j, key):
    return next(s for s in j["stages"] if s["key"] == key)




def journey(oid):
    return call("GET", f"/orders/{oid}/journey")


def stage(j, key):
    return next(s for s in j["stages"] if s["key"] == key)


def line(j, code):
    return next(l for l in j["lines"] if l["item_code"] == code)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T392", "name": "Đơn vị thử hành trình đơn mua", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": TODAY.replace(month=1, day=1).isoformat(),
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = call("POST", "/warehouses", {"code": "K1", "name": "Kho vật tư", "address": None, "is_active": True})["id"]
    a = call("POST", "/items", {"code": "A", "name": "Nguyên liệu phải kiểm", "unit": "Kg", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                "cost_method": "average", "qc_required": True})["id"]
    b = call("POST", "/items", {"code": "B", "name": "Bao bì", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    nv = call("POST", "/partners", {"code": "NV01", "name": "Nhân viên đề nghị", "tax_code": None, "is_customer": False, "is_supplier": False, "is_employee": True, "is_active": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC01", "name": "Nhà cung cấp hành trình", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False,
                                     "is_active": True})["id"]
    st.update(a=a, b=b, ncc=ncc); save()

    def order(kind, no, partner, lines, date, **kw):
        return call("POST", "/orders", dict({"kind": kind, "order_no": no, "order_date": date, "delivery_date": None, "partner_id": partner, "description": f"{kind} 392",
                                             "status": "open", "currency": "VND", "exchange_rate": 1,
                                             "lines": [dict({"description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10,
                                                             "warehouse_id": st["wh"]}, **l) for l in lines]}, **kw))["id"]

    pr = order("PR", "DN392", nv, [{"item_id": a, "quantity": 100, "unit_price": 10_000, "vat_rate": None}, {"item_id": b, "quantity": 50, "unit_price": 20_000, "vat_rate": None}],
               D(-15), delivery_date=D(-3))
    rl = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{pr}")["lines"]}
    rq = order("RQ", "BGN392", ncc, [{"item_id": a, "quantity": 100, "unit_price": 10_000, "request_line_id": rl[a]},
                                     {"item_id": b, "quantity": 50, "unit_price": 20_000, "request_line_id": rl[b]}], D(-13), request_id=pr, valid_until=D(10))
    rid = call("POST", "/roles", {"code": "T392GD", "name": "Giám đốc duyệt đơn mua 392", "permissions": ["voucher.view", "cat.view"]})["id"]
    gd = call("POST", "/users", {"must_change_password": False, "username": "t392gd", "full_name": "Giám đốc 392", "email": None, "password": "T392@pass1x",
                                 "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    tgd = call("POST", "/auth/login", {"username": "t392gd", "password": "T392@pass1x"})["token"]
    call("POST", "/approval-rules", {"name": "Duyet don mua 392", "doc_kind": "order", "doc_types": ["PO"], "min_amount": 0, "is_active": True, "note": None,
                                     "auto_post": False, "steps": [{"name": "Giam doc", "user_ids": [gd]}]})
    po = order("PO", "DM392", ncc, [{"item_id": a, "quantity": 100, "unit_price": 10_000, "request_line_id": rl[a]},
                                    {"item_id": b, "quantity": 50, "unit_price": 20_000, "request_line_id": rl[b]}], D(-10),
               delivery_date=D(-3), request_id=pr, source_order_id=rq)
    st["po"] = po; save()
    j = journey(po)
    check(j["kind"] == "PO" and j["header"]["order_no"] == "DM392" and j["header"]["request_no"] == "DN392" and j["header"]["quote_no"] == "BGN392",
          "đầu đơn: đơn mua, đề nghị mua, báo giá NCC nguồn")
    check([s["key"] for s in j["stages"]] == ["request", "quote", "order", "approval", "receive", "qc", "invoice", "payment"], "đủ 8 bước theo thứ tự")
    check(stage(j, "request")["state"] == "done" and stage(j, "quote")["state"] == "done" and stage(j, "approval")["state"] == "todo", "đề nghị, báo giá xong; chưa gửi duyệt")
    check(j["current"]["key"] == "approval", f"đơn dừng ở bước duyệt: {j['current']['label']}")
    r = stage(j, "receive")
    check(r["state"] == "problem" and "giao trễ 3 ngày" in (r["issue"] or ""), f"chưa nhận, NCC trễ 3 ngày: {r['issue']}")
    check(stage(j, "qc")["state"] == "skip", "chưa có phiếu kiểm: không áp dụng")
    check(any(e["open"] == "order" and e["doc_type"] == "PR" and e["id"] == pr for e in j["events"])
          and any(e["open"] == "order" and e["doc_type"] == "RQ" and e["id"] == rq for e in j["events"]), "dòng thời gian có đề nghị mua, báo giá NCC")

    ap = call("POST", "/approvals/submit", {"order_id": po, "note": "Xin duyệt"})["id"]
    check(stage(journey(po), "approval")["state"] == "doing", "đã gửi: đang chờ duyệt")
    call("POST", f"/approvals/{ap}/approve", {"note": "OK"}, tok=tgd)
    check(stage(journey(po), "approval")["state"] == "done", "duyệt xong")

    # Hàng về trước, hoá đơn sau: A 60 kg (phải kiểm) → phiếu kiểm chờ kết luận.
    ol = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{po}")["lines"]}
    mh1 = tv("MH", D(-2), [{"item_id": a, "quantity": 60, "unit_price": 10_000, "order_line_id": ol[a]}], ncc, order=po, header="331", later=True)
    j = journey(po)
    la = line(j, "A")
    check(la["delivered_qty"] == 60 and la["await_invoice_qty"] == 60 and la["invoiced_qty"] == 0 and la["remaining_qty"] == 40,
          f"A: đã nhận 60, chờ hoá đơn 60, đã nhận HĐ 0, còn 40 ({la})")
    r = stage(j, "receive")
    check(r["state"] == "problem" and r["percent"] == 30, f"nhận 30% giá trị, vẫn trễ: {r['text']}")
    q = stage(j, "qc")
    check(q["state"] == "doing", f"phiếu kiểm chờ kết luận: {q['text']}")
    inv = stage(j, "invoice")
    check(inv["percent"] == 0 and "chờ hoá đơn" in inv["text"], f"hoá đơn 0%, có chứng từ chờ hoá đơn: {inv['text']}")
    check(any(e["stage"] == "qc" and e["status"] == "waiting" for e in j["events"]), "dòng thời gian có phiếu kiểm đang chờ")
    check(any(e["id"] == mh1 and e["open"] == "voucher" and "chờ hoá đơn" in e["title"] for e in j["events"]), "dòng thời gian: nhận hàng (chờ hoá đơn)")

    # Kết luận: đạt 55, không đạt 5 → có vướng; trả NCC 5 → xong.
    ins = int(sql(f"select id from qc_inspections where voucher_id = {mh1}"))
    call("POST", f"/qc/inspections/{ins}/decide", {"accepted_qty": 55, "rejected_qty": 5, "decided_date": D(-1), "reject_reason": "Ẩm", "rejected_serials": None})
    q = stage(journey(po), "qc")
    check(q["state"] == "problem" and "5" in (q["issue"] or ""), f"còn 5 không đạt chưa xử lý: {q['issue']}")
    call("POST", f"/qc/inspections/{ins}/dispositions", {"kind": "return", "date": D(-1), "quantity": 5, "from_warehouse_id": st["wh"], "from_bin_id": None,
                                                         "to_warehouse_id": None, "to_bin_id": None, "account": None, "amount": None, "vat_rate": None,
                                                         "invoice_series": None, "invoice_no": None, "invoice_date": None, "reason": "Trả NCC", "serials": None})
    j = journey(po)
    check(stage(j, "qc")["state"] == "done", f"đã xử lý hàng không đạt: {stage(j, 'qc')['text']}")
    check(any(e["stage"] == "qc" and e["status"] == "done" for e in j["events"]), "dòng thời gian: phiếu kiểm xong")

    # Nhận hoá đơn cho lô hàng về trước; hoá đơn mua B 50 (hạn trả hôm qua); trả 500.000 đối trừ đích danh hoá đơn B; hoá đơn nháp A 10.
    call("POST", "/invoice-receipts", {"partner_id": ncc, "date": D(-1), "invoice_series": "1C26TBB", "invoice_no": "0000392", "invoice_date": D(-1),
                                       "description": None, "items": [{"purchase_id": mh1, "rate": 10, "base": 600_000, "vat": 60_000}]})
    mh2 = tv("MH", D(-2), [{"item_id": b, "quantity": 50, "unit_price": 20_000, "order_line_id": ol[b]}], ncc, order=po, header="331", due=D(-1), inv="0000393")
    pay = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "partner_id": ncc, "partner_name": None,
                                     "partner_address": None, "contact_person": None, "description": "Trả tiền DM392", "currency": None, "exchange_rate": None,
                                     "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                     "lines": [{"debit_account": "331", "credit_account": "1111", "amount": 500_000, "description": "Trả", "partner_id": ncc,
                                                "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]
    call("POST", "/debt-settlements", {"account": "331", "partner_id": ncc, "items": [{"payment_voucher_id": pay, "invoice_voucher_id": mh2, "opening_invoice_id": None,
                                                                                     "amount": 500_000}]})
    tv("MH", D(0), [{"item_id": a, "quantity": 10, "unit_price": 10_000, "order_line_id": ol[a]}], ncc, order=po, header="331", post=False)
    st.update(mh1=mh1, mh2=mh2); save()
    if step == "ui":
        print(f"UI cid={cid} po={po}")
        sys.exit(0)

    j = journey(po)
    la, lb = line(j, "A"), line(j, "B")
    print("  A:", {k: la[k] for k in ("delivered_qty", "draft_delivered_qty", "invoiced_qty", "await_invoice_qty", "draft_invoiced_qty", "remaining_qty")})
    check(la["invoiced_qty"] == 60 and la["await_invoice_qty"] == 0 and la["draft_delivered_qty"] == 10, "A: đã nhận hoá đơn 60, hết chờ hoá đơn, nháp 10 ở cột nháp")
    check(lb["delivered_qty"] == 50 and lb["invoiced_qty"] == 50 and lb["remaining_qty"] == 0, "B: nhận đủ 50, đã nhận hoá đơn 50")
    r = stage(j, "receive")
    print("  nhận hàng:", r["percent"], r["text"])
    check(r["state"] == "problem" and "nháp" in r["text"], f"nhận chưa đủ, trễ, có chứng từ nháp: {r['text']}")
    inv = stage(j, "invoice")
    check(inv["state"] == "doing" and inv["percent"] == r["percent"], f"hoá đơn theo phần đã nhận: {inv['percent']}% {inv['text']}")
    p = j["payment"]
    print("  trả tiền:", p, stage(j, "payment")["issue"])
    # Hoá đơn: A 600.000 (hàng về trước) + thuế lần nhận hoá đơn 60.000 + B 1.100.000; đã trả: 500.000 đối trừ đích danh + 50.000 trả NCC hàng không đạt
    # (ghi giảm nợ 331, tự trừ hoá đơn sớm nhất — như màn theo dõi thanh toán hoá đơn mua).
    check(p["invoiced"] == 1_760_000 and p["paid"] == 550_000 and p["remaining"] == 1_210_000, f"hoá đơn 1.760.000, đã trả 550.000: {p}")
    pm = stage(j, "payment")
    check(pm["state"] == "problem" and p["overdue"] >= 600_000 and "Quá hạn trả" in (pm["issue"] or ""), f"quá hạn trả NCC: {pm['issue']}")
    check("Đã trả" in pm["text"], f"chữ phần trả tiền: {pm['text']}")
    ev = j["events"]
    check(any(e["open"] == "invoice-receipt" for e in ev), "dòng thời gian có lần nhận hoá đơn")
    check(any(e["stage"] == "payment" and e["id"] == pay for e in ev), "dòng thời gian có phiếu chi đối trừ đích danh")
    check(any(e["stage"] == "return" and e["doc_type"] == "TM" and "phiếu kiểm" in (e["text"] or "") for e in ev), "dòng thời gian có phiếu trả NCC hàng không đạt")
    check(any(e["title"] == "Đã trả (tự trừ theo hạn)" and "trả lại hàng" in e["text"] for e in ev), "khoản tự trừ ghi rõ gồm trả lại hàng")
    check([e["at"] for e in ev] == sorted(e["at"] for e in ev), "dòng thời gian theo ngày tăng dần")
    check(j["current"]["key"] == "receive", f"bước đang dừng: {j['current']['label']}")

    check([o["order_no"] for o in call("GET", "/orders/journey/search?kind=PO&q=DM392")] == ["DM392"], "tìm đơn mua theo số đơn")
    check("DM392" in [o["order_no"] for o in call("GET", "/orders/journey/search?kind=PO&q=" + urllib.parse.quote("hành trình"))], "tìm theo tên nhà cung cấp")
    check("DM392" not in [o["order_no"] for o in call("GET", "/orders/journey/search?q=DM392")], "danh sách đơn bán không có đơn mua")
    check("DN392" not in [o["order_no"] for o in call("GET", "/orders/journey/search?kind=PO")], "danh sách không có đề nghị mua")
    call("GET", f"/orders/{pr}/journey", expect=404)
    H["X-Company-Id"] = "1"
    call("GET", f"/orders/{po}/journey", expect=404)
elif step == "clean":
    cid = sql("select id from companies where code = 'T392'")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from approval_requests where company_id = {cid}; "
                  f"delete from qc_dispositions where inspection_id in (select id from qc_inspections where company_id = {cid}); "
                  f"delete from qc_inspections where company_id = {cid}; update vouchers set invoice_receipt_id = null where company_id = {cid}; "
                  f"delete from invoice_receipts where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"update orders set request_id = null, source_order_id = null where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from approval_rules where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("items", "partners", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    uid = sql("select id from users where username = 't392gd'")
    if uid:
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    rid = sql("select id from roles where code = 'T392GD'")
    if rid:
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T392'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
print(f"{len(bad)} không đạt"); sys.exit(1 if bad else 0)
