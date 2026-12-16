import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (TODO đợt 10): chi phí mua chịu Nợ 133 / Có 331 (PK, CP, NH) ở màn thanh toán không dùng tiền mặt; thuế GTGT của chi phí mua ở Mua hàng phân tích;
# tình hình thực hiện đơn theo phạm vi dữ liệu; gia công ngoài chọn lô NVL bằng tay (giao, nhận lại, tiêu hao, quyết toán).
# Chạy: python -I tests/live/t296.py run | clean (run để lại dữ liệu cho ui/erp-303-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state296.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vch(t, date, lines, partner=None, post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date,
                                      "currency": None, "exchange_rate": None, "bank_account_id": st.get("bank") if t in ("BC", "BN") else None, "header_account": None, "attachments_count": 0, "post": post,
                                      "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]})["id"]


def tv(t, date, lines, partner, acc="331", post=True, expect=200, inv=None, **kw):
    r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
             "partner_address": None, "contact_person": None, "description": t, "header_account": acc, "invoice_series": "C26TAA" if inv else None, "invoice_no": inv,
             "invoice_date": date if inv else None, "due_date": date, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
             "cost_method": "value", "lines": [{"warehouse_id": st["wh"], "vat_rate": 10, "account": None, **l} for l in lines], **kw}, expect=expect)
    return r["id"] if expect == 200 else None


def settle_debt(partner, pay, inv, amount):
    call("POST", "/debt-settlements", {"account": "331", "partner_id": partner, "items": [{"payment_voucher_id": pay, "invoice_voucher_id": inv, "opening_invoice_id": None, "amount": amount}]})


def nc(vid, no=None, threshold=5000000):
    rows = [r for r in call("GET", f"/tax/noncash-payments?from=2026-03-01&to=2026-03-31&threshold={threshold}")["rows"] if r["voucher_id"] == vid and (no is None or r["invoice_no"] == no)]
    return rows


def pay(acc, partner, amount):
    return vch("PC" if acc == "1111" else "BN", "2026-03-20", [{"debit_account": "331", "credit_account": acc, "amount": amount}], partner)


def lots_of(vid):
    """SL theo lô của phiếu: {số lô: SL}."""
    r = sql(f"select s.lot_no || '=' || sum(t.quantity)::numeric(18,3) from trade_lines t join trade_lines s on s.id = t.source_line_id where t.voucher_id = {vid} group by s.lot_no")
    return {x.split("=")[0]: float(x.split("=")[1]) for x in r.splitlines() if x}


if step == "run":
    cid = call("POST", "/companies", {"code": "T296", "name": "Don vi thu dot 10", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    sup = lambda code, tax: call("POST", "/partners", {"code": code, "name": "NCC " + code, "tax_code": tax, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    n1, n2, n3, n4 = sup("N1", "0101000001"), sup("N2", "0101000002"), sup("N3", "0101000003"), sup("N4", "0101000004")
    item = lambda code, **kw: call("POST", "/items", {"code": code, "name": "Hang " + code, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", **kw})["id"]
    A, B2 = item("A"), item("B")
    vch("PT", "2026-03-01", [{"debit_account": "1111", "credit_account": "4111", "amount": 500000000}])
    st["bank"] = call("POST", "/bank-accounts", {"code": "NH1", "account_no": "296001", "bank_name": "NH T296", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    vch("BC", "2026-03-01", [{"debit_account": "1121", "credit_account": "4111", "amount": 500000000}])

    # ---- 1. Không dùng tiền mặt: phiếu kế toán chi phí mua chịu
    pk = vch("PK", "2026-03-05", [{"debit_account": "6427", "credit_account": "331", "amount": 10000000},
                                  {"debit_account": "1331", "credit_account": "331", "amount": 1000000, "vat_rate": 10, "vat_base": 10000000,
                                   "invoice_series": "C26TAA", "invoice_no": "0000101", "invoice_date": "2026-03-05"}], n1)
    r = nc(pk)
    check(len(r) == 1 and (float(r[0]["total"]), float(r[0]["vat"]), float(r[0]["unpaid"]), r[0]["status"], r[0]["invoice_no"], r[0]["tax_code"]) == (11000000, 1000000, 11000000, "unpaid", "0000101", "0101000001"),
          f"PK Nợ 133 / Có 331 chưa trả: 11 tr, chưa thanh toán ({r})")
    settle_debt(n1, pay("1111", n1, 5500000), pk, 5500000)
    r = nc(pk)[0]
    check((float(r["paid_cash"]), float(r["unpaid"]), float(r["vat_at_risk"]), r["status"]) == (5500000, 5500000, 500000, "cash"), f"trả tiền mặt một nửa: thuế rủi ro 500.000 ({r['vat_at_risk']})")
    check(not nc(pk, threshold=12000000), "ngưỡng 12 tr: không kê")
    # Một phiếu nhiều hoá đơn, kèm khoản phải trả không thuế: số đã trả chia theo tỷ lệ
    inv = lambda no, p, name, tax: {"invoice_series": "C26TBB", "invoice_no": no, "invoice_date": "2026-03-06", "invoice_partner_name": name, "invoice_tax_code": tax, "partner_id": p}
    pk2 = vch("PK", "2026-03-06", [{"debit_account": "6427", "credit_account": "331", "amount": 20000000, "partner_id": n2},
                                   {"debit_account": "1331", "credit_account": "331", "amount": 2000000, "vat_rate": 10, "vat_base": 20000000, **inv("0000201", n2, "NCC N2", "0101000002")},
                                   {"debit_account": "6428", "credit_account": "331", "amount": 8000000, "partner_id": n2},
                                   {"debit_account": "6427", "credit_account": "331", "amount": 7000000, "partner_id": n3},
                                   {"debit_account": "1331", "credit_account": "331", "amount": 700000, "vat_rate": 10, "vat_base": 7000000, **inv("0000301", n3, "NCC N3", "0101000003")}])
    settle_debt(n2, pay("1121", n2, 15000000), pk2, 15000000)
    a, b = nc(pk2, "0000201"), nc(pk2, "0000301")
    check(len(a) == 1 and (float(a[0]["total"]), float(a[0]["paid_bank"]), float(a[0]["unpaid"])) == (22000000, 11000000, 11000000), f"trả 15 / 30 tr của N2: hoá đơn 22 tr nhận 11 tr chuyển khoản ({a})")
    check(len(b) == 1 and (float(b[0]["total"]), float(b[0]["paid_bank"]), float(b[0]["unpaid"])) == (7700000, 0, 7700000), "hoá đơn N3 cùng phiếu không nhận tiền trả cho N2")
    # Có thẳng 111; bút toán huỷ
    pk3 = vch("PK", "2026-03-07", [{"debit_account": "6427", "credit_account": "1111", "amount": 6000000},
                                   {"debit_account": "1331", "credit_account": "1111", "amount": 600000, "vat_rate": 10, "vat_base": 6000000}], n3)
    r = nc(pk3)[0]
    check((float(r["paid_cash"]), r["status"], float(r["vat_at_risk"])) == (6600000, "cash", 600000), "PK Có 111: trả tiền mặt toàn bộ")
    call("POST", f"/vouchers/{pk3}/reverse", {"date": "2026-03-21", "description": "Huy"})
    check(not nc(pk3), "phiếu đã huỷ: không kê")
    sg = [x for x in call("GET", "/tax/cit-adjustments/suggest?year=2026&quarter=1") if x["voucher_id"] == pk]
    check(len(sg) == 1 and float(sg[0]["amount"]) == 5000000, f"gợi ý loại chi phí TNDN: phần trả tiền mặt 5 tr ({[x['amount'] for x in sg]})")
    # Hàng về trước hoá đơn: NH thanh toán theo hoá đơn mua gốc
    mh = tv("MH", "2026-03-08", [{"item_id": A, "quantity": 10, "unit_price": 1000000}], n4, invoice_later=True)
    ir = call("POST", "/invoice-receipts", {"partner_id": n4, "date": "2026-03-15", "invoice_series": "C26TCC", "invoice_no": "0000401", "invoice_date": "2026-03-14",
                                            "description": None, "items": [{"purchase_id": mh, "rate": 10, "base": 10000000, "vat": 1000000}]})
    settle_debt(n4, pay("1111", n4, 11000000), mh, 11000000)
    r = nc(ir["voucher_id"])
    check(len(r) == 1 and (float(r[0]["total"]), float(r[0]["paid_cash"]), float(r[0]["unpaid"]), float(r[0]["vat_at_risk"])) == (11000000, 11000000, 0, 1000000), f"NH: trả tiền mặt đủ theo hoá đơn mua gốc ({r})")

    pa = [x["cells"] for x in call("GET", "/report-engine/purchase/purchase-analysis/run?from=2026-03-01&to=2026-03-31&group1=item")["rows"]]
    check(sorted(float(x["vat"]) for x in pa)[0] == 1000000 and float(pa[0]["goods"]) == 10000000, f"Mua hàng phân tích: thuế của hàng về trước lấy ở chứng từ nhận hoá đơn ({pa})")

    # Chi phí mua khai trên hoá đơn mua: tiền trả bên vận chuyển không tính là trả người bán hàng
    c1 = lambda amt, p, acc="331": {"description": "Van chuyen", "account": acc, "partner_id": p, "amount": amt, "vat_rate": None}
    nv = call("POST", "/partners", {"code": "NV", "name": "Nhan vien", "is_customer": False, "is_supplier": False, "is_employee": True, "is_active": True})["id"]
    by = lambda vid, t=5000000: {x["partner_name"]: tuple(float(x[k]) for k in ("total", "vat", "paid_bank", "paid_cash", "paid_advance", "unpaid")) + (x["status"],) for x in nc(vid, threshold=t)}
    m3 = tv("MH", "2026-03-10", [{"item_id": A, "quantity": 10, "unit_price": 2000000}], n1, inv="0000601", costs=[c1(6000000, n2)])
    settle_debt(n2, pay("1111", n2, 6000000), m3, 6000000); r = by(m3)
    check(r == {"NCC N1": (22000000, 2000000, 0, 0, 0, 22000000, "unpaid")}, f"trả tiền mặt bên vận chuyển: hoá đơn hàng vẫn chưa trả ({r})")
    m4 = tv("MH", "2026-03-11", [{"item_id": A, "quantity": 10, "unit_price": 2000000}], n3, inv="0000602", costs=[c1(10000000, n3)])
    settle_debt(n3, pay("1121", n3, 16000000), m4, 16000000); r = sorted((float(x["total"]), float(x["paid_bank"]), float(x["unpaid"])) for x in nc(m4))
    check(r == [(22000000, 11000000, 11000000)], f"cùng người bán: số đã trả chia theo tỷ lệ ({r})")
    qt = vch("PK", "2026-03-12", [{"debit_account": "6427", "credit_account": "141", "amount": 8000000}, {"debit_account": "1331", "credit_account": "141", "amount": 800000, "vat_rate": 10, "vat_base": 8000000, **inv("0000701", None, "Khach san X", "0101000009")}], nv)
    r = nc(qt); check(len(r) == 1 and (r[0]["status"], r[0]["partner_name"], float(r[0]["paid_advance"]), float(r[0]["vat_at_risk"])) == ("advance", "Khach san X", 8800000, 0), f"quyết toán tạm ứng: nhắc kiểm chứng từ ({r})")

    # Sổ chi tiết bán hàng: chứng từ ngoại tệ quy ra VND, cộng được với chứng từ VND
    kx = call("POST", "/partners", {"code": "KX", "name": "Khach USD", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    hd = tv("HD", "2026-03-25", [{"item_id": A, "quantity": 2, "unit_price": 10.5, "discount_amount": 1.25, "vat_rate": 0}], kx, acc="131", inv="0000801", currency="USD", exchange_rate=25000)
    l = [x for x in call("GET", "/trade-vouchers/lines?type=HD&from=2026-03-01&to=2026-03-31") if x["voucher_id"] == hd][0]
    check(tuple(float(l[k]) for k in ("unit_price", "amount", "discount_amount", "net_amount", "unit_price_fc", "net_fc")) == (262500, 525000, 31250, 493750, 10.5, 19.75), f"ngoại tệ: tiền hàng − chiết khấu = doanh số, đều VND ({l})")
    l = [x for x in call("GET", "/trade-vouchers/lines?type=MH&from=2026-03-01&to=2026-03-31") if x["voucher_id"] == m4][0]; check((float(l["amount"]), l["unit_price_fc"], l["net_fc"]) == (20000000, None, None), "VND: như cũ")

    # ---- 2. Thuế GTGT của chi phí mua ở Mua hàng phân tích
    m2 = tv("MH", "2026-02-02", [{"item_id": A, "quantity": 10, "unit_price": 100000}, {"item_id": B2, "quantity": 10, "unit_price": 200000}], n1, inv="0000501")
    src = [int(x) for x in sql(f"select id from trade_lines where voucher_id = {m2} order by line_no").splitlines()]
    cost = lambda amt, rate, **k: {"description": "Van chuyen", "account": None, "partner_id": None, "amount": amt, "vat_rate": rate, **k}
    cp = tv("CP", "2026-02-03", [{"item_id": i, "quantity": 10, "unit_price": None, "source_line_id": s} for i, s in zip((A, B2), src)], n2, inv="0000502", costs=[cost(100000, 10)])
    rep = lambda: {x["cells"]["item"] if "item" in x["cells"] else str(k): x["cells"] for k, x in enumerate(call("GET", "/report-engine/purchase/purchase-analysis/run?from=2026-02-01&to=2026-02-28&group1=item")["rows"])}
    v = sorted(float(x["vat"]) for x in rep().values())
    check(v == [103333, 206667] or v == [103333, 206667, 310000], f"thuế 100.000 + 200.000 của hàng, 10.000 của chi phí chia 3.333 / 6.667 ({v})")
    tv("CP", "2026-02-04", [{"item_id": A, "quantity": 10, "unit_price": None, "source_line_id": src[0]}], n1, inv="0000503", price_only=True, costs=[cost(20000, 10)])
    v = sorted(float(x["vat"]) for x in rep().values())
    check(v[:2] == [101333, 206667], f"giảm giá hàng mua: trừ 2.000 thuế ({v})")
    r = [x for x in call("GET", "/tax/noncash-payments?from=2026-02-01&to=2026-02-28&threshold=100000")["rows"] if x["voucher_id"] == cp]
    check(len(r) == 1 and (float(r[0]["total"]), r[0]["invoice_no"], r[0]["status"]) == (110000, "0000502", "unpaid"), f"CP mua chịu lên màn không dùng tiền mặt ({r})")

    # ---- 3. Tình hình thực hiện đơn theo phạm vi dữ liệu
    j1, j2 = (call("POST", "/jobs", {"code": c, "name": "Vu viec " + c, "is_active": True})["id"] for c in ("V1", "V2"))
    kh = call("POST", "/partners", {"code": "K1", "name": "Khach K1", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    so = []
    for j in (j1, j2):
        so.append(call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-03-12", "delivery_date": None, "partner_id": kh, "description": "SO", "status": "open",
                                           "currency": "VND", "exchange_rate": 1, "job_id": j, "lines": [{"item_id": A, "quantity": 1, "unit_price": 100000, "vat_rate": 10}]})["id"])
        sql(f"update orders set job_id = {j} where id = {so[-1]}")
    rid = call("POST", "/roles", {"code": "T296V", "name": "Vai tro T296V", "permissions": ["voucher.view", "report.view"]})["id"]
    st["role"] = rid; save()
    uid = call("POST", "/users", {"must_change_password": False, "username": "t296v", "full_name": "Nguoi dung T296V", "email": None, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["user"] = uid; save()
    # Đổi quyền của vai trò có hiệu lực ngay trên phiên đang mở
    adm, mine = H["Authorization"], "Bearer " + call("POST", "/auth/login", {"username": "t296v", "password": "Thu@123456"})["token"]
    def as_user(f):
        H["Authorization"] = mine
        try: return f()
        finally: H["Authorization"] = adm
    setp = lambda p: call("PUT", f"/roles/{rid}", {"code": "T296V", "name": "Vai tro T296V", "permissions": p})
    rp = "/tax/noncash-payments?from=2026-03-01&to=2026-03-31"
    as_user(lambda: call("GET", rp)); setp(["voucher.view"]); as_user(lambda: call("GET", rp, expect=403))
    check(as_user(lambda: call("GET", "/auth/me"))["user"]["permissions"] == ["voucher.view"], "thu quyền xem báo cáo: mất ngay, không cần đăng nhập lại"); setp(["voucher.view", "report.view"]); as_user(lambda: call("GET", rp))
    u = {"must_change_password": False, "username": "t296v", "full_name": "Nguoi dung T296V", "email": None, "password": None, "role_id": rid, "is_active": True, "company_ids": [cid]}
    call("PUT", f"/users/{uid}", {**u, "is_admin": True}); as_user(lambda: call("GET", "/roles")); call("PUT", f"/users/{uid}", {**u, "is_admin": False}); as_user(lambda: call("GET", "/roles", expect=403)); check(True, "bỏ quyền quản trị: mất ngay")
    admin = H["Authorization"]
    prog = lambda: sorted({x["order_id"] for x in call("GET", "/reports/order-progress?kind=SO&from=2026-03-01&to=2026-03-31")})
    check(prog() == sorted(so), "quản trị thấy cả hai đơn")
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t296v", "password": "Thu@123456"})["token"]
    check(prog() == sorted(so), "người không giới hạn thấy cả hai đơn")
    H["Authorization"] = admin
    call("PUT", f"/data-scope/users/{uid}", {"warehouse_ids": [], "stat_code_ids": [], "job_ids": [j1]})
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t296v", "password": "Thu@123456"})["token"]
    got = prog()
    check(got == [so[0]] and got == sorted(x["id"] for x in call("GET", "/orders?kind=SO&from=2026-03-01&to=2026-03-31")), f"giới hạn vụ việc V1: chỉ đơn V1, khớp danh sách đơn hàng ({got})")
    H["Authorization"] = admin

    # ---- 4. Gia công ngoài: chọn lô
    vai = item("VAI", item_type="material", track_lot=True)
    ao = item("AO", item_type="finished")
    for d, no in (("2026-03-01", "L1"), ("2026-03-02", "L2"), ("2026-03-03", "L3")):
        tv("MH", d, [{"item_id": vai, "quantity": 10, "unit_price": 1000, "lot_no": no}], n1)
    L = {no: int(sql(f"select t.id from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {cid} and t.item_id = {vai} and t.lot_no = '{no}'")) for no in ("L1", "L2", "L3")}
    kgc = call("POST", "/warehouses", {"code": "KGC", "name": "Kho tai ben GC", "address": None, "keeper": None, "inventory_account": None, "partner_id": n3, "is_active": True, "require_bin": False, "is_subcontract": True})["id"]
    o = call("POST", "/subcontract/orders", {"order_date": "2026-03-05", "due_date": "2026-03-31", "partner_id": n3, "warehouse_id": kgc, "finished_warehouse_id": wh, "fee_item_id": None,
                                             "wip_account": None, "job_id": None, "description": "GC", "lines": [{"id": None, "item_id": ao, "quantity": 10, "fee_price": 0, "note": None,
                                             "materials": [{"material_id": vai, "per_unit": 2}]}]})["id"]
    st["o"] = o; save()
    tr = lambda dr, dt, lines, expect=200: call("POST", f"/subcontract/orders/{o}/transfers", {"direction": dr, "date": dt, "warehouse_id": wh, "note": None, "post": True,
              "lines": [{"item_id": vai, "quantity": q, "source_line_id": L[n] if n else None} for n, q in lines]}, expect=expect)
    tr("out", "2026-03-06", [("L3", 11)], expect=400)
    t1 = tr("out", "2026-03-06", [("L3", 9), ("L2", 8), ("L1", 3)])["voucher_id"]
    check(lots_of(t1) == {"L3": 9, "L2": 8, "L1": 3}, f"giao NVL theo lô chọn tay ({lots_of(t1)})")
    t2 = tr("back", "2026-03-07", [("L2", 1)])["voucher_id"]
    check(lots_of(t2) == {"L2": 1}, "nhận lại đúng lô L2")
    ol = call("GET", f"/subcontract/orders/{o}")["lines"][0]["id"]
    rb = lambda mats: {"date": "2026-03-10", "warehouse_id": None, "note": None, "post": True, "lines": [{"order_line_id": ol, "quantity": 5, "fee_amount": 0, "lot_no": None, "expiry_date": None,
                       "serials": None, "bin_id": None, "materials": [{"material_id": vai, "quantity": q, "source_line_id": L[n] if n else None} for n, q in mats]}]}
    rc = call("POST", f"/subcontract/orders/{o}/receipts", rb([("L3", 6), ("L2", 4)]))
    check(lots_of(rc["out_voucher_id"]) == {"L3": 6, "L2": 4}, "tiêu hao theo lô chọn tay")
    dt = call("GET", f"/subcontract/receipts/{rc['id']}")["materials"]
    check({(m["source_line_id"], float(m["quantity"])) for m in dt} == {(L["L3"], 6), (L["L2"], 4)}, "chi tiết lần nhận trả lô đã chọn")
    rc = call("PUT", f"/subcontract/receipts/{rc['id']}", rb([("L3", 7), ("L2", 3)]))
    check(lots_of(rc["out_voucher_id"]) == {"L3": 7, "L2": 3}, "sửa lần nhận: đổi lô")
    # Còn ở bên gia công: L1 3, L2 4, L3 2 = 9
    sl = lambda t, q, lots=None: {"material_id": vai, "treatment": t, "quantity": q, "lots": [{"source_line_id": L[n], "quantity": x} for n, x in lots] if lots else None}
    settle = lambda lines, expect=200: call("POST", f"/subcontract/orders/{o}/settle", {"date": "2026-03-25", "note": None, "return_warehouse_id": wh, "post": True, "lines": lines}, expect=expect)
    settle([sl("return", 5, [("L2", 4)]), sl("claim", 4)], expect=400)
    settle([sl("return", 5, [("L3", 5)]), sl("claim", 4)], expect=400)
    settle([sl("return", 5, [("L2", 4), ("L1", 1)]), {"material_id": vai, "treatment": "claim", "quantity": 4, "lots": [{"quantity": 4}]}], expect=400)
    # Bắt bồi thường chọn L1; nhận lại để tự chọn → phải chừa L1
    s = settle([sl("return", 6), sl("claim", 3, [("L1", 3)])])
    check(lots_of(s["claim_voucher_id"]) == {"L1": 3} and lots_of(s["return_voucher_id"]) == {"L2": 4, "L3": 2}, f"quyết toán: bồi thường L1, nhận lại tự chọn chừa L1 ({lots_of(s['return_voucher_id'])})")
    call("DELETE", f"/subcontract/orders/{o}/settle")
    print("TẤT CẢ OK — cid", cid)

elif step == "clean":
    cid = st.get("cid")
    if st.get("user"):
        print(sql(f"delete from audit_log where user_id = {st['user']} or (entity = 'user' and entity_id = '{st['user']}'); delete from user_companies where user_id = {st['user']}; delete from users where id = {st['user']}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    if cid:
        for q in (f"delete from debt_settlements where company_id = {cid}; delete from invoice_receipts where company_id = {cid}; update vouchers set subcontract_order_id = null, reversal_of = null where company_id = {cid}",
                  f"delete from subcontract_settlements where order_id in (select id from subcontract_orders where company_id = {cid}); delete from subcontract_receipts where order_id in (select id from subcontract_orders where company_id = {cid}); "
                  f"delete from subcontract_transfers where order_id in (select id from subcontract_orders where company_id = {cid})",
                  f"delete from vouchers where company_id = {cid}; delete from bank_accounts where company_id = {cid}; delete from subcontract_orders where company_id = {cid}; delete from orders where company_id = {cid}",
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from jobs where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
