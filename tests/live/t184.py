# Thử live (142): đề nghị mua hàng → báo giá nhà cung cấp → so sánh → đơn mua — người đề nghị là nhân viên, báo giá NCC theo dòng đề nghị (VND / USD,
# hết hiệu lực), so sánh đơn giá VND sau chiết khấu, khoá dòng đề nghị đã có báo giá, quy trình duyệt đề nghị trước khi lập đơn mua, lập đơn mua theo báo giá
# đã chọn (mỗi báo giá một đơn), đề nghị tự hoàn thành / mở lại theo số đã đặt. Chạy: python -I tests/live/t184.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state184.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False, h=None):
    data, headers = None, dict(h or H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]



def role(code, perms):
    rid = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})["id"]
    st.setdefault("roles", []).append(rid); save()
    return rid


def user(code, rid, cid):
    uid = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st.setdefault("users", []).append(uid); save()
    tok = call("POST", "/auth/login", {"username": code.lower(), "password": "Thu@123456"})["token"]
    return uid, {"X-Company-Id": str(cid), "Authorization": "Bearer " + tok}


def order(kind, partner, lines, expect=200, oid=None, **kw):
    b = {"kind": kind, "order_no": None, "order_date": kw.pop("date", "2026-03-02"), "delivery_date": kw.pop("delivery", None), "partner_id": partner,
         "description": kw.pop("desc", f"{kind} thu 184"), "status": kw.pop("status", "open"), "currency": kw.pop("currency", "VND"),
         "exchange_rate": kw.pop("rate", 1),
         "lines": [dict({"description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10}, **l) for l in lines], **kw}
    r = call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect)
    return r["id"] if isinstance(r, dict) and "id" in r else None


def lines_of(oid):
    return {l["item_id"]: l for l in call("GET", f"/orders/{oid}")["lines"]}


def status(oid):
    return sql(f"select status from orders where id = {oid}")


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T184", "name": "Don vi thu de nghi mua hang", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for code, name, sup, emp in (("NV01", "Nhan vien de nghi", False, True), ("NCC01", "Nha cung cap mot", True, False),
                                 ("NCC02", "Nha cung cap hai", True, False)):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": False, "is_supplier": sup, "is_employee": emp, "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["pid"] = pid
    it = {}
    for code in ("VTA", "VTB"):
        it[code] = call("POST", "/items", {"code": code, "name": f"Vat tu {code[-1]}", "unit": "Cái", "item_type": "material", "vat_rate": 10,
                                           "is_active": True, "cost_method": "average"})["id"]
    st["it"] = it; save()
    A, Bi = it["VTA"], it["VTB"]

    # 1) Đề nghị mua hàng: người đề nghị là nhân viên, VND.
    order("PR", pid["NCC01"], [{"item_id": A, "quantity": 100, "unit_price": 10_000}], expect=400)
    order("PR", pid["NV01"], [{"item_id": A, "quantity": 100, "unit_price": 10_000}], expect=400, currency="USD", rate=25_000)
    pr = order("PR", pid["NV01"], [{"item_id": A, "quantity": 100, "unit_price": 10_000, "vat_rate": None},
                                   {"item_id": Bi, "quantity": 50, "unit_price": 20_000, "vat_rate": None}], delivery="2026-03-20", desc="De nghi mua vat tu")
    st["pr"] = pr; save()
    rl = lines_of(pr)
    check(sql(f"select kind || order_no from orders where id = {pr}").startswith("PRPR"), "đề nghị mua hàng: số PR…")

    # 2) Báo giá NCC theo đề nghị: NCC01 VND (B chiết khấu 10%), NCC02 USD, NCC02 hết hạn rẻ hơn.
    q = lambda item, qty, price, **k: dict({"item_id": item, "quantity": qty, "unit_price": price, "request_line_id": rl[item]["id"]}, **k)
    order("RQ", pid["NV01"], [q(A, 100, 9_500)], expect=400, request_id=pr)                                      # không phải NCC
    order("RQ", pid["NCC01"], [q(A, 100, 9_500)], expect=400)                                                    # dòng theo đề nghị, chưa chọn đề nghị
    order("RQ", pid["NCC01"], [dict(q(A, 100, 9_500), item_id=Bi)], expect=400, request_id=pr)                  # khác mặt hàng
    rq1 = order("RQ", pid["NCC01"], [q(A, 100, 9_500), q(Bi, 50, 20_000, discount_rate=10)], request_id=pr, valid_until="2026-04-30",
                delivery="2026-03-15")
    rq2 = order("RQ", pid["NCC02"], [q(A, 100, 0.36), q(Bi, 50, 0.8)], request_id=pr, currency="USD", rate=25_000, valid_until="2026-04-30",
                delivery="2026-03-18")
    rq3 = order("RQ", pid["NCC02"], [q(A, 100, 8_000)], request_id=pr, date="2026-02-20", valid_until="2026-03-01")
    st["rq"] = [rq1, rq2, rq3]; save()

    # 3) So sánh tại 10/03: A rẻ nhất NCC02 (9.000 VND quy đổi), B rẻ nhất NCC01 (18.000 sau CK); báo giá hết hạn không chọn.
    cmp = call("GET", f"/purchase-requests/{pr}/comparison?asOf=2026-03-10")
    la = next(l for l in cmp["lines"] if l["item_id"] == A)
    lb = next(l for l in cmp["lines"] if l["item_id"] == Bi)
    off = {(o["quote_id"], l["item_id"]): o for l in cmp["lines"] for o in l["offers"]}
    check(len(cmp["quotes"]) == 3 and len(la["offers"]) == 3 and len(lb["offers"]) == 2, "so sánh: 3 báo giá, A 3 giá, B 2 giá")
    check(float(off[(rq2, A)]["net_unit_price_vnd"]) == 9_000 and float(off[(rq1, Bi)]["net_unit_price_vnd"]) == 18_000
          and float(off[(rq2, Bi)]["net_unit_price_vnd"]) == 20_000, "đơn giá VND sau CK, quy đổi USD")
    check(off[(rq3, A)]["usable"] is False and float(off[(rq3, A)]["net_unit_price_vnd"]) == 8_000, "báo giá hết hiệu lực không chọn được")
    check(la["best_quote_line_id"] == off[(rq2, A)]["quote_line_id"] and lb["best_quote_line_id"] == off[(rq1, Bi)]["quote_line_id"],
          "tốt nhất: A — NCC02, B — NCC01")
    check(cmp["request"]["approved"] is True, "chưa có quy trình duyệt: coi như đã duyệt")
    lst = {x["id"]: x for x in call("GET", "/orders?kind=PR&from=2026-01-01&to=2026-12-31")}
    check(lst[pr]["quote_count"] == 3 and float(lst[pr]["purchased_qty"]) == 0, "danh sách đề nghị: 3 báo giá, chưa đặt mua")
    if step == "ui":
        print("cid", cid, "pr", pr)
        sys.exit(0)

    # 4) Đề nghị đã có báo giá: không sửa dòng, sửa diễn giải được; không xoá.
    base = [{"item_id": A, "quantity": 100, "unit_price": 10_000, "vat_rate": None}, {"item_id": Bi, "quantity": 50, "unit_price": 20_000, "vat_rate": None}]
    order("PR", pid["NV01"], [dict(base[0], quantity=120), base[1]], oid=pr, expect=400, delivery="2026-03-20")
    order("PR", pid["NV01"], base, oid=pr, delivery="2026-03-20", desc="De nghi mua vat tu (sua)")
    check(lines_of(pr)[A]["id"] == rl[A]["id"], "sửa đề nghị giữ dòng (liên kết báo giá)")
    call("DELETE", f"/orders/{pr}", expect=409)

    # 5) Quy trình duyệt đề nghị mua: chưa duyệt → không lập đơn mua.
    gd, HGD = user("T184GD", role("T184GD", ["voucher.view", "cat.view"]), cid)
    rule = call("POST", "/approval-rules", {"name": "Duyet de nghi mua", "doc_kind": "order", "doc_types": ["PR"], "min_amount": 0, "is_active": True,
                                            "note": None, "auto_post": False, "steps": [{"name": "Truong phong", "user_ids": [gd]}]})["id"]
    st["rule"] = rule; save()
    pick = lambda rq, item, qty: {"request_line_id": rl[item]["id"], "quote_line_id": off[(rq, item)]["quote_line_id"], "quantity": qty}
    call("POST", f"/purchase-requests/{pr}/purchase-orders", {"order_date": "2026-03-10", "picks": [pick(rq2, A, 100)]}, expect=400)
    order("PO", pid["NCC02"], [q(A, 100, 0.36)], expect=400, request_id=pr, currency="USD", rate=25_000, source_order_id=rq2)
    a = call("POST", "/approvals/submit", {"order_id": pr, "note": "Xin duyet"})["id"]
    call("POST", f"/approvals/{a}/approve", {"note": "OK"}, h=HGD)
    check(call("GET", f"/purchase-requests/{pr}/comparison?asOf=2026-03-10")["request"]["approved"] is True, "đề nghị đã duyệt")

    # 6) Lập đơn mua theo lựa chọn: A 100 từ NCC02 (USD), B 30 từ NCC01 → 2 đơn mua; báo giá hết hạn / chọn sai → 400.
    call("POST", f"/purchase-requests/{pr}/purchase-orders", {"order_date": "2026-03-10", "picks": [pick(rq3, A, 100)]}, expect=400)
    call("POST", f"/purchase-requests/{pr}/purchase-orders", {"order_date": "2026-03-10",
                                                              "picks": [dict(pick(rq1, Bi, 10), request_line_id=rl[A]["id"])]}, expect=400)
    pos = call("POST", f"/purchase-requests/{pr}/purchase-orders", {"order_date": "2026-03-10", "picks": [pick(rq2, A, 100), pick(rq1, Bi, 30)]})
    check(len(pos) == 2, f"lập 2 đơn mua ({', '.join(p['order_no'] for p in pos)})")
    po2 = next(p["id"] for p in pos if p["currency"] == "USD")
    po1 = next(p["id"] for p in pos if p["currency"] == "VND")
    st["po"] = [po1, po2]; save()
    check(float(next(p for p in pos if p["id"] == po2)["total_amount"]) == 39.6, "đơn mua NCC02: 100 × 0,36 USD + 10% = 39,6 USD")
    l1 = lines_of(po1)[Bi]
    check(float(l1["quantity"]) == 30 and float(l1["discount_rate"]) == 10 and l1["request_line_id"] == rl[Bi]["id"]
          and sql(f"select source_order_id from orders where id = {po1}") == str(rq1), "đơn mua NCC01: B 30, CK 10%, theo dòng đề nghị và báo giá")
    check(status(rq1) == "done" and status(rq2) == "done" and status(pr) == "open", "báo giá đã chọn → hoàn thành; đề nghị còn B 20")
    pl = lines_of(pr)
    check(float(pl[A]["purchased_qty"]) == 100 and float(pl[Bi]["purchased_qty"]) == 30, "đề nghị: đã đặt A 100, B 30")
    call("POST", f"/purchase-requests/{pr}/purchase-orders", {"order_date": "2026-03-10", "picks": [pick(rq1, Bi, 20)]}, expect=400)   # báo giá đã lập đơn

    # 7) Đơn mua tay theo đề nghị phần còn lại → đề nghị hoàn thành; huỷ đơn → mở lại.
    po3 = order("PO", pid["NCC01"], [{"item_id": Bi, "quantity": 20, "unit_price": 18_000, "request_line_id": rl[Bi]["id"]}], request_id=pr, date="2026-03-11")
    st["po"].append(po3); save()
    check(status(pr) == "done", "đặt mua đủ → đề nghị hoàn thành")
    call("PUT", f"/orders/{po3}/status", {"status": "cancelled"})
    check(status(pr) == "open", "huỷ đơn mua → đề nghị mở lại")
    call("DELETE", f"/orders/{po3}")
    call("DELETE", f"/orders/{rq1}", expect=409)
    po0 = order("PO", pid["NCC02"], [{"item_id": A, "quantity": 1, "unit_price": 8_000, "request_line_id": rl[A]["id"]}], request_id=pr, date="2026-02-25",
                source_order_id=rq3)
    check(status(rq3) == "done", "báo giá hết hạn ngày 01/03 — đơn mua ngày 25/02 lập được")
    call("DELETE", f"/orders/{po0}")
    check(status(rq3) == "open", "xoá đơn mua → báo giá NCC mở lại")
    lst = {x["id"]: x for x in call("GET", "/orders?kind=PR&from=2026-01-01&to=2026-12-31")}
    check(float(lst[pr]["purchased_qty"]) == 130 and set(lst[pr]["purchase_orders"].split(", ")) == {p["order_no"] for p in pos},
          "danh sách đề nghị: đã đặt 130, các đơn mua")
    # 8) Hoá đơn mua không gắn được đề nghị / báo giá NCC; lập theo đơn mua bình thường.
    mh = {"voucher_type": "MH", "voucher_no": None, "voucher_date": "2026-03-12", "posting_date": "2026-03-12", "partner_id": pid["NCC01"],
          "partner_name": None, "partner_address": None, "contact_person": None, "description": "MH", "header_account": None, "invoice_series": None,
          "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": pr, "attachments_count": 0, "post": True, "currency": "VND",
          "exchange_rate": 1, "lines": [{"item_id": Bi, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 30,
                                         "unit_price": 18_000, "vat_rate": 10, "discount_rate": None, "discount_amount": None, "account": None,
                                         "job_id": None, "order_line_id": None}]}
    call("POST", "/trade-vouchers", mh, expect=400)
    mh["order_id"] = po1
    mh["lines"][0]["order_line_id"] = l1["id"]
    call("POST", "/trade-vouchers", mh)
    check(float(lines_of(po1)[Bi]["invoiced_qty"]) == 30, "hoá đơn mua theo đơn mua")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from approval_requests where company_id = {cid}; "
                  f"delete from approval_rules where company_id = {cid}; update orders set request_id = null, source_order_id = null where company_id = {cid}; "
                  f"delete from orders where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from roles where id = {rid}"))
    ids = st.get("users", []) + st.get("roles", [])
    if ids:
        print(sql("delete from audit_log where entity in ('user', 'role') and entity_id in (" + ",".join(f"'{i}'" for i in ids) + ")"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
