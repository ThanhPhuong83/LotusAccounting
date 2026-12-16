import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (258): kho nhận trên đơn mua, kho xuất trên đơn bán — ghi theo dòng, đổi được sau khi đã lập hoá đơn, tính vào mức tồn của kho, MRP theo kho, gợi ý đặt hàng và agent ghi kho nhận, tình hình đơn mua.
# Chạy: python tests/live/t317.py run | clean (run ui: đợi Enter — ui/erp-323-shot.js; run mrp: dừng ở phần hoạch định theo kho — ui/erp-324-shot.js). Hoá đơn mua từ hộp hoá đơn theo kho của đơn: t308.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state317.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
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


A = "stock-watch"


def put(expect=200, **cfg):
    return call("PUT", f"/agents/settings/{A}", {"enabled": True, "mode": "suggest", "run_as": st["me"], "interval_minutes": 1440, "config": cfg}, expect=expect)


def run():
    call("POST", f"/agents/settings/{A}/run", {})
    for _ in range(300):
        time.sleep(0.15)
        r = call("GET", f"/agents/runs?agent={A}")
        if r and r[0]["status"] != "running" and not next(x for x in call("GET", "/agents")["agents"] if x["code"] == A)["running"]:
            return r[0]
    check(False, "agent chạy quá lâu")


def items(status="open"):
    """Khoá mục (phần sau tháng) → việc, đọc qua CSDL để lấy khoá."""
    keys = dict(x.split("|") for x in sql(f"select id || '|' || item_key from agent_items where company_id = {st['cid']} and status = '{status}'").split("\n") if x)
    return {keys[str(i["id"])]: i for i in call("GET", f"/agents/items?agent={A}&status={status}") if str(i["id"]) in keys}


def day(n):
    return (datetime.date.today() + datetime.timedelta(days=n)).isoformat()


def item(code, name, **kw):
    return call("POST", "/items", {"code": code, "name": name, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", **kw})["id"]


def tv(t, date, partner, lines):
    """lines: (mặt hàng, số lượng, giá, thêm)."""
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
        "description": t, "header_account": "131" if t == "HD" else "331", "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
        "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": i, "warehouse_id": (x[0] if x else {}).get("warehouse_id", st["wh"]), "quantity": q, "unit_price": p, "vat_rate": 10, **(x[0] if x else {})} for i, q, p, *x in lines]})["id"]


def order(kind, partner, lines, date, delivery=None, status="open"):
    return call("POST", "/orders", {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": status, "valid_until": None,
        "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "vat_rate": 10} for i, q, p in lines]})["id"]


def texts(i):
    return [d["text"] for d in i["payload"]["docs"]]


def levels(item_id, rows, expect=200):
    return call("PUT", f"/items/{item_id}/stock-levels", {"levels": [{"warehouse_id": w, "min_stock": a, "max_stock": b} for w, a, b in rows]}, expect=expect)


def po(partner, lines, kind="PO", expect=200, oid=None, status="open"):
    """lines: (mặt hàng, số lượng, kho nhận)."""
    body = {"kind": kind, "order_no": None, "order_date": day(-1), "delivery_date": day(5), "partner_id": partner, "description": None, "status": status, "valid_until": None,
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": 1000, "discount_rate": None, "vat_rate": 10, "warehouse_id": w} for i, q, w in lines]}
    return call("POST" if oid is None else "PUT", "/orders" if oid is None else f"/orders/{oid}", body, expect=expect)


def whs(oid):
    return [l["warehouse_code"] for l in call("GET", f"/orders/{oid}")["lines"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T317", "name": "Don vi thu kho nhan", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": day(-60), "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid); put()
    w1 = st["wh"] = next(w["id"] for w in call("GET", "/warehouses") if w["is_active"])
    W = lambda c, n, **k: call("POST", "/warehouses", {"code": c, "name": n, "address": None, "is_active": True, **k})["id"]
    w2, w3 = W("CH1", "Cua hang 1"), W("CH2", "Cua hang 2")
    code1 = next(w["code"] for w in call("GET", "/warehouses") if w["id"] == w1)
    P = lambda c, n, sale=False: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": sale, "is_supplier": not sale, "is_active": True})["id"]
    n1, kh = P("N1", "NCC mot"), P("K1", "Khach", True)
    a = item("A", "Nuoc ngot", supplier_id=n1, min_stock=10); b = item("B", "Banh"); d = item("D", "Van chuyen", item_type="service", expense_account="6427")
    tv("MH", day(-10), n1, [(a, 60, 1000)])

    # ---- Ghi kho nhận theo dòng
    po(n1, [(a, 1, 999999)], expect=400)
    o1 = po(n1, [(a, 20, w2), (b, 5, None), (d, 1, w2)])["id"]
    check(whs(o1) == ["CH1", None, None], f"lưu kho nhận theo dòng; dịch vụ không có kho ({whs(o1)})")
    qt = po(kh, [(a, 1, w2)], kind="QT")["id"]; check(whs(qt) == [None], "báo giá: không ghi kho"); po(kh, [(a, 1, 999999)], kind="SO", expect=400)
    so = po(kh, [(a, 1, w2), (d, 1, w2)], kind="SO")["id"]; check(whs(so) == ["CH1", None], "đơn bán: ghi kho xuất theo dòng"); call("PUT", f"/orders/{so}/status", {"status": "cancelled"}, expect=(200, 204))
    pr = {(x["order_no"], x["item_code"]): x["warehouse_code"] for x in call("GET", f"/reports/order-progress?kind=PO&from={day(-30)}&to={day(0)}")}
    check(sorted(map(str, pr.values())) == ["CH1", "None", "None"], "tình hình đơn mua: có kho nhận")

    # ---- Mức của kho: đơn mua sắp về kho đó thì không đề xuất chuyển
    levels(a, [(w1, 30, 0), (w2, 20, 0), (w3, 10, 0)]); run(); xs = items()
    check(f"transfer:{w2}" not in xs and f"transfer:{w3}" in xs, f"cửa hàng 1 có 20 đang đặt về: đủ mức; cửa hàng 2 vẫn thiếu ({sorted(xs)})")
    ol = {l["item_code"]: l["id"] for l in call("GET", f"/orders/{o1}")["lines"]}
    po(n1, [(a, 20, None), (b, 5, None), (d, 1, None)], oid=o1); run(); check(f"transfer:{w2}" in items(), "đơn mua không ghi kho: không tính cho kho nào")
    po(n1, [(a, 20, w2), (b, 5, None), (d, 1, None)], oid=o1)

    # ---- MRP theo kho; lập đơn từ lần chạy một kho
    mrp = lambda wh: call("POST", "/mrp/runs", {"bucket": "day", "use_safety_stock": True, "include_forecasts": False, "consume_forecasts": False, "include_requests": False, "warehouse_ids": wh})
    sup = lambda r: float(next((x["supply"] for x in r["items"] if x["item_id"] == a), 0))
    check((sup(mrp(None)), sup(mrp([w2])), sup(mrp([w3]))) == (20, 20, 0), "MRP theo kho: đơn mua về kho khác không tính")
    r = mrp([w3]); pl = [x for x in call("GET", f"/mrp/runs/{r['id']}")["orders"] if x["item_id"] == a] if "orders" in r or True else []
    c = call("POST", f"/mrp/runs/{r['id']}/convert", {"kind": "PO", "lines": [{"id": pl[0]["id"], "quantity": None, "supplier_id": n1, "unit_price": 1000}]})
    check(whs(c[0]["id"]) == ["CH2"], "hoạch định cho một kho: đơn mua nhận về kho đó"); call("DELETE", f"/orders/{c[0]['id']}", expect=(200, 204))
    # Đề nghị mua có kho nhận: lần chạy sau của kho đó tính là nguồn, không đề xuất lại; đơn mua theo đề nghị lấy kho này
    nv = call("POST", "/partners", {"code": "NV", "name": "Nhan vien", "is_customer": False, "is_supplier": False, "is_employee": True, "is_active": True})["id"]
    mrq = lambda wh: call("POST", "/mrp/runs", {"bucket": "day", "use_safety_stock": True, "include_forecasts": False, "consume_forecasts": False, "include_requests": True, "warehouse_ids": wh})
    plan = lambda r: sum(float(x["quantity"]) for x in call("GET", f"/mrp/runs/{r['id']}")["orders"] if x["item_id"] == a)
    r = mrq([w3]); pl = [x["id"] for x in call("GET", f"/mrp/runs/{r['id']}")["orders"] if x["item_id"] == a]
    pr = call("POST", f"/mrp/runs/{r['id']}/convert", {"kind": "PR", "requester_id": nv, "lines": [{"id": i} for i in pl]})[0]["id"]
    check(whs(pr) == ["CH2"] and plan(r) == 10 and plan(mrq([w3])) == 0, "đề nghị mua từ hoạch định một kho: nhận về kho đó, chạy lại không đề xuất nữa")
    o2 = mrq([w2]); check(sup(o2) == 20 and not any("đề nghị mua" in w for w in o2["warnings"]), "kho khác: không tính đề nghị này")
    po(nv, [(a, 1, 999999)], kind="PR", expect=400); p2 = po(nv, [(a, 1, w2), (d, 1, w2)], kind="PR")["id"]; check(whs(p2) == ["CH1", None], "đề nghị mua: kho theo dòng, dịch vụ không có kho"); call("DELETE", f"/orders/{p2}", expect=(200, 204))
    L0 = call("GET", f"/orders/{pr}")["lines"][0]["id"]
    rq = call("POST", "/orders", {"kind": "RQ", "order_no": None, "order_date": day(0), "delivery_date": None, "partner_id": n1, "description": None, "status": "open", "valid_until": day(9), "request_id": pr,
                                  "lines": [{"item_id": a, "description": None, "quantity": 10, "unit_price": 900, "discount_rate": None, "vat_rate": 10, "request_line_id": L0}]})["id"]
    po(nv, [(a, 10, w2)], kind="PR", oid=pr); check(whs(pr) == ["CH1"], "đề nghị đã có báo giá: vẫn đổi được kho nhận")
    np = call("POST", f"/purchase-requests/{pr}/purchase-orders", {"order_date": day(0), "picks": [{"request_line_id": L0, "quote_line_id": call("GET", f"/orders/{rq}")["lines"][0]["id"], "quantity": 10}]})[0]["id"]
    check(whs(np) == ["CH1"] and sup(mrq([w2])) == 30, "đơn mua từ so sánh báo giá: lấy kho nhận của đề nghị, không tính hai lần")
    for x in (np, rq, pr): call("DELETE", f"/orders/{x}", expect=(200, 204))

    # ---- Đã lập hoá đơn: vẫn đổi được kho nhận, không đổi được số lượng
    ol = {l["item_code"]: l["id"] for l in call("GET", f"/orders/{o1}")["lines"]}
    tv("MH", day(0), n1, [(a, 8, 1000, {"order_line_id": ol["A"], "warehouse_id": w2})])
    po(n1, [(a, 21, w2), (b, 5, None), (d, 1, None)], oid=o1, expect=400); po(n1, [(a, 20, w3), (b, 5, w3), (d, 1, None)], oid=o1)
    check(whs(o1) == ["CH2", "CH2", None], "đơn đã có hoá đơn: đổi được kho nhận của phần chưa về")
    run(); xs = items(); L = lambda w: [(l["code"], l["from_code"], float(l["quantity"]), float(l["have"])) for l in xs[f"transfer:{w}"]["payload"]["lines"]]
    check(f"transfer:{w3}" not in xs and L(w2) == [("A", code1, 12, 8)], f"còn 12 chưa về chuyển sang cửa hàng 2; cửa hàng 1 có 8, thiếu 12 ({L(w2)})")

    # ---- Gợi ý đặt hàng, agent: ghi kho nhận
    m = call("POST", "/purchase/reorder/orders", {"order_date": day(0), "delivery_date": None, "description": None, "warehouse_id": w2, "items": [{"item_id": b, "supplier_id": n1, "quantity": 3, "unit_price": 1}]})
    check(whs(m[0]["order_id"]) == ["CH1"], "Gợi ý đặt hàng: đơn lập ra có kho nhận")
    levels(a, [(w1, 100, 0), (w2, 20, 0)]); run(); x = items()[f"reorder:{n1}"]
    call("POST", f"/agents/items/{x['id']}/approve", {"input": {"delivery_date": day(3), "warehouse_id": w1, "lines": [{"item_id": a, "quantity": 40, "unit_price": 1000}]}})
    oid = int(sql(f"select max(id) from orders where company_id = {cid} and kind = 'PO'")); check(whs(oid) == [code1], "agent: đơn mua nháp có kho nhận")

    # ---- Kho xuất trên đơn bán: phần khách đặt giữ ở kho đó
    sql(f"update orders set status = 'cancelled' where company_id = {cid}"); levels(a, [(w1, 30, 0), (w2, 5, 0)]); run(); xs = items()
    check(not any(k.startswith("transfer") for k in xs), f"chưa có đơn: kho 1 có 60, cửa hàng 1 có 8, đủ mức ({sorted(xs)})")
    s1 = po(kh, [(a, 15, w2)], kind="SO")["id"]; s2 = po(kh, [(b, 4, w3)], kind="SO")["id"]; run(); xs = items()
    L = lambda w: [(l["code"], l["from_code"], float(l["quantity"]), float(l["have"]), float(l["reserved"])) for l in xs[f"transfer:{w}"]["payload"]["lines"]]
    check(L(w2) == [("A", code1, 12, -7, 15)], f"khách đặt 15 ở cửa hàng 1 chỉ có 8: chuyển 12 để giao đủ và còn 5 ({L(w2)})")
    check(L(w3) == [("B", None, 4, -4, 4)], f"mặt hàng không khai mức, kho không đủ giao: báo đặt mua ({L(w3)})")
    check(any(x["key"] == "warehouse-min" and x["count"] == 2 for x in call("GET", "/todo")["items"]), "Việc cần làm: 2 mặt hàng cần bổ sung")
    # ---- Khả năng đáp ứng: hai mức, cả đơn vị (68) và kho xuất (cửa hàng 1 có 8)
    ck = lambda ls, oid=None, d=5: {x["item_code"]: (x["ok"], float(x["available"]), [(w["warehouse_code"], float(w["available"]), w["earliest_date"] and w["earliest_date"][:10]) for w in x["warehouses"]])
                              for x in call("POST", "/atp/check", {"date": day(d), "order_id": oid, "lines": [{"item_id": i, "quantity": q, "uom": None, "warehouse_id": w, "line_id": l} for i, q, w, l in ls]})["items"]}
    check(ck([(a, 10, None, None)]) == {"A": (True, 53, [])}, "không ghi kho: chỉ xét cả đơn vị (68 − 15 đã hứa)")
    check(ck([(a, 10, w2, None)]) == {"A": (True, 53, [("CH1", 0, None)])}, "cả đơn vị đủ, kho xuất đã hứa hết: báo thiếu ở kho")
    check(ck([(a, 10, w1, None), (a, 60, w2, None)]) == {"A": (False, 53, [("CH1", 0, None)])}, "hai dòng cùng mặt hàng: cộng chung cả đơn vị, xét riêng từng kho")
    L1 = call("GET", f"/orders/{s1}")["lines"][0]["id"]
    check(ck([(a, 15, w2, L1)], s1) == {"A": (True, 15, [("CH1", 8, None)])}, "mở lại đơn 15 ở cửa hàng 1: kho chỉ giao được 8")
    p1 = po(n1, [(a, 7, w2)])["id"]; check(ck([(a, 15, w2, L1)], s1) == {"A": (True, 15, [])} and ck([(a, 15, w2, L1)], s1, d=1)["A"][2] == [("CH1", 8, day(5))], "đơn mua 7 về cửa hàng 1 ngày thứ 5: đủ từ ngày đó")
    po(n1, [(a, 7, None)], oid=p1); check(ck([(a, 15, w2, L1)], s1)["A"][2] == [("CH1", 8, None)], "đơn mua chưa ghi kho: không tính cho kho xuất"); call("DELETE", f"/orders/{p1}", expect=(200, 204))
    # Lệnh sản xuất, gia công: thành phẩm về kho thành phẩm, vật tư lấy ở kho vật tư
    end = lambda i, w: float(call("GET", f"/atp/items/{i}?warehouseId={w}")["ending"])
    call("PUT", f"/boms/{a}", {"lines": [{"material_id": b, "quantity": 2, "loss_rate": 0, "note": None}]})
    mo = call("POST", "/production-orders", {"code": None, "order_date": day(0), "due_date": day(3), "job_id": None, "warehouse_id": w3, "finished_warehouse_id": w2, "description": None, "lines": [{"item_id": a, "quantity": 7, "note": None}]})["id"]
    check(ck([(a, 15, w2, L1)], s1)["A"][2] == [] and ck([(a, 15, w2, L1)], s1, d=1)["A"][2] == [("CH1", 8, day(3))] and (end(b, w3), end(b, w2)) == (-18, 0), "lệnh sản xuất 7: tính vào kho thành phẩm, vật tư 14 trừ ở kho vật tư")
    call("POST", f"/production-orders/{mo}/completions", {"date": day(0), "lines": [{"line_id": call("GET", f"/production-orders/{mo}")["lines"][0]["id"], "quantity": 7, "note": None}]})
    check(ck([(a, 15, w2, L1)], s1, d=0)["A"][2] == [], "đã báo hoàn thành, chưa nhập kho: tính vào kho thành phẩm"); sql(f"delete from production_orders where id = {mo}"); sql(f"delete from boms where product_id = {a}")
    sql(f"with o as (insert into subcontract_orders(company_id, order_no, order_date, due_date, partner_id, warehouse_id, finished_warehouse_id, wip_account) values ({cid}, 'GC1', '{day(0)}', '{day(4)}', {n1}, {w3}, {w2}, '154') returning id), "
        f"l as (insert into subcontract_order_lines(order_id, line_no, item_id, quantity) select id, 1, {a}, 7 from o returning id) insert into subcontract_order_materials(line_id, line_no, material_id, per_unit) select id, 1, {b}, 2 from l")
    check(ck([(a, 15, w2, L1)], s1, d=1)["A"][2] == [("CH1", 8, day(4))] and end(b, w3) == -18, "lệnh gia công: như lệnh sản xuất"); sql(f"delete from subcontract_orders where company_id = {cid}")
    sr = {x["order_id"]: (x["state"], x["warehouse_code"], float(x["short"]), float(x["warehouse_short"])) for x in call("GET", "/atp/sales-orders?onlyShort=true")["rows"]}
    check(sr == {s1: ("transfer", "CH1", 0, 7), s2: ("none", "CH2", 4, 4)}, f"màn Khả năng đáp ứng: cần chuyển kho, chưa có nguồn ({sr})")
    tl = call("GET", f"/atp/items/{a}?warehouseId={w2}"); check((float(tl["on_hand"]), tl["warehouse_code"], float(tl["ending"])) == (8, "CH1", -7), "diễn biến tồn riêng của kho")
    check(any(x["key"] == "sales-shortage" and x["count"] == 2 and "chuyển kho" in x["detail"] for x in call("GET", "/todo")["items"]), "Việc cần làm: có dòng cần chuyển kho")
    s3 = po(kh, [(a, 25, w1)], kind="SO")["id"]; run(); xs = items()
    check(L(w2) == [("A", code1, 5, -7, 15), ("A", None, 7, -7, 15)], f"kho 1 đã hứa giao 25: chỉ chuyển đi được 60 − 25 − 30 = 5 ({L(w2)})")
    dem = lambda r: float(next((x["demand"] for x in r["items"] if x["item_id"] == a), 0))
    check((dem(mrp(None)), dem(mrp([w2])), dem(mrp([w1]))) == (40, 15, 25), "MRP theo kho: đơn bán xuất kho khác không tính")
    # Lệnh sản xuất theo kho của lệnh; khoản chưa ghi kho chỉ tính khi chạy mọi kho, kết quả nêu ra
    full = lambda wh, **k: call("POST", "/mrp/runs", {"bucket": "day", "use_safety_stock": True, "include_forecasts": True, "consume_forecasts": False, "include_requests": True, "warehouse_ids": wh, **k})
    fig = lambda r, i: next(((float(x["demand"]), float(x["supply"])) for x in r["items"] if x["item_id"] == i), (0, 0))
    call("PUT", f"/boms/{a}", {"lines": [{"material_id": b, "quantity": 2, "loss_rate": 0, "note": None}]})
    mk = lambda wo, wi, q: call("POST", "/production-orders", {"code": None, "order_date": day(0), "due_date": day(3), "job_id": None, "warehouse_id": wo, "finished_warehouse_id": wi, "description": None, "lines": [{"item_id": a, "quantity": q, "note": None}]})["id"]
    m1 = mk(w3, w2, 7); rs = [full(x) for x in (None, [w1], [w2], [w3])]
    check([fig(x, a)[1] for x in rs] == [7, 0, 7, 0], f"thành phẩm của lệnh: chỉ kho thành phẩm ({[fig(x, a) for x in rs]})")
    check([fig(x, b)[0] for x in rs] == [4 + 14, 0, 2 * 5, 4 + 14], f"vật tư của lệnh: chỉ kho vật tư; cửa hàng 1 chỉ có vật tư cho 5 A dự kiến làm thêm (tồn an toàn) ({[fig(x, b) for x in rs]})")
    check(all(not any("Chưa ghi kho" in w for w in x["warnings"]) for x in rs), "mọi đơn, lệnh có kho: không cảnh báo")
    m2 = mk(None, None, 3); n0 = po(kh, [(a, 2, None)], kind="SO")["id"]; q0 = po(n1, [(a, 6, None)])["id"]; po(nv, [(a, 9, None)], kind="PR")
    sql(f"insert into mrp_forecasts(company_id, item_id, need_date, quantity) values ({cid}, {a}, '{day(4)}', 5)")
    r0, r2 = full(None), full([w2]); msg = next((w for w in r2["warnings"] if "Chưa ghi kho" in w), "")
    check(fig(r2, a) == fig(rs[2], a) and fig(r0, a)[0] == fig(rs[0], a)[0] + 2 + 5 and fig(r0, a)[1] == 7 + 3 + 6 + 9, f"chưa ghi kho: không tính vào kho, vẫn tính khi chạy mọi kho ({fig(r2, a)}, {fig(r0, a)})")
    check(all(t in msg for t in ("1 đơn bán", "1 đơn mua", "1 đề nghị mua", "1 mặt hàng có dự báo", "1 lệnh sản xuất chưa ghi kho vật tư", "1 lệnh sản xuất chưa ghi kho thành phẩm")) and not any("Chưa ghi kho" in w for w in r0["warnings"]), f"nêu khoản bị bỏ ra ({msg})")
    if len(sys.argv) <= 2 or sys.argv[2] != "mrp":
        sql(f"delete from production_orders where id in ({m1}, {m2}); delete from mrp_forecasts where company_id = {cid}; delete from orders where company_id = {cid} and id in ({n0}, {q0}) or company_id = {cid} and kind = 'PR'"); sql(f"delete from boms where product_id = {a}")
    else:
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline(); sys.exit()
    ol = {l["item_code"]: l["id"] for l in call("GET", f"/orders/{s1}")["lines"]}
    tv("HD", day(0), kh, [(a, 8, 2000, {"order_line_id": ol["A"], "warehouse_id": w2})]); run(); xs = items()
    check(L(w2)[0][3:] == (-7, 7) and sum(x[2] for x in L(w2)) == 12, "giao 8: còn giữ 7 cho khách")
    check(ck([(a, 15, w2, ol["A"])], s1)["A"][2] == [("CH1", 0, None)] and call("POST", "/atp/check", {"date": day(5), "order_id": s1, "lines": [{"item_id": a, "quantity": 15, "warehouse_id": w2, "line_id": ol["A"]}]})["items"][0]["warehouses"][0]["quantity"] == 7, "đã giao 8: kho chỉ xét 7 còn phải giao")
    po(kh, [(a, 15, w1)], kind="SO", oid=s1); run(); check(f"transfer:{w2}" in items() and float(items()[f"transfer:{w2}"]["payload"]["lines"][0]["reserved"]) == 0, "đơn đã giao một phần: đổi được kho xuất của phần còn lại")

    # ---- Người bị giới hạn kho: không ghi được kho ngoài phạm vi
    role = call("POST", "/roles", {"code": "T317R", "name": "Vai tro T317", "permissions": ["voucher.view", "voucher.edit"]})["id"]; st["role"] = role; save()
    st["uid"] = call("POST", "/users", {"must_change_password": False, "username": "t317u", "full_name": "Nguoi dung T317", "email": None, "password": "Thu@123456", "role_id": role, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]; save()
    call("PUT", f"/data-scope/users/{st['uid']}", {"warehouse_ids": [w2], "stat_code_ids": [], "job_ids": []}, expect=(200, 204))
    adm = H["Authorization"]; H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t317u", "password": "Thu@123456"})["token"]
    check("kho xuất ngoài" in po(n1, [(a, 1, w1)], expect=403)["message"] and "kho xuất ngoài" in po(kh, [(a, 1, w3)], kind="SO", expect=403)["message"], "kho ngoài phạm vi: chặn cả đơn mua, đơn bán")
    check("kho xuất ngoài" not in po(n1, [(a, 1, w2)], expect=403)["message"], "kho trong phạm vi: qua bước kiểm kho (đơn vẫn phân quyền theo bộ phận, dự án)")
    check([len(ck([(a, 999, w, None)])["A"][2]) for w in (w2, w3)] == [1, 0], "khả năng đáp ứng: không lộ tồn của kho ngoài phạm vi"); H["Authorization"] = adm
    print("XONG", cid)
    if len(sys.argv) > 2:
        sql(f"update orders set status = 'open' where company_id = {cid} and kind = 'PO'")
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()

elif step == "clean":
    if st.get("uid"): print(sql(f"delete from users where id = {st['uid']}"))
    if st.get("role"): print(sql(f"delete from roles where id = {st['role']}"))
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from agent_items where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from mrp_runs where company_id = {cid}; delete from mrp_forecasts where company_id = {cid}; delete from production_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
