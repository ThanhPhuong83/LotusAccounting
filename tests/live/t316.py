import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (257): tồn tối thiểu theo kho — khai từng mặt hàng, nhập Excel, mức cả đơn vị ở Gợi ý đặt hàng, báo cáo tồn theo kho, MRP; agent đề xuất chuyển kho từ kho thừa, lập phiếu chuyển nháp không trùng.
# Chạy: python tests/live/t316.py run | clean (run ui: đợi Enter — ui/erp-322-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state316.json")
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


import io, openpyxl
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


def xl(rows):
    wb = openpyxl.Workbook(); ws = wb.active; ws.append(["Mã hàng", "Mã kho", "Tồn tối thiểu", "Tồn tối đa"])
    for r in rows: ws.append(r)
    b = io.BytesIO(); wb.save(b); return b.getvalue()


def imp(rows, apply=True, replace=False, expect=200):
    return call("POST", f"/import/item-stock-levels?apply={str(apply).lower()}&replace={str(replace).lower()}", files=("muc.xlsx", xl(rows), "application/octet-stream"), expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T316", "name": "Don vi thu ton theo kho", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": day(-60), "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid); put()
    w1 = st["wh"] = next(w["id"] for w in call("GET", "/warehouses") if w["is_active"])
    W = lambda c, n: call("POST", "/warehouses", {"code": c, "name": n, "address": None, "is_active": True})["id"]
    w2, w3 = W("CH1", "Cua hang 1"), W("CH2", "Cua hang 2"); st["wh"] = w1; save()
    code1 = next(w["code"] for w in call("GET", "/warehouses") if w["id"] == w1)
    n1 = call("POST", "/partners", {"code": "N1", "name": "NCC mot", "tax_code": None, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    a = item("A", "Nuoc ngot", min_stock=20, supplier_id=n1); b = item("B", "Banh"); c_ = item("C", "Theo lo", track_lot=True); d = item("D", "Dich vu", item_type="service")
    tv("MH", day(-10), n1, [(a, 100, 1000), (a, 5, 1000, {"warehouse_id": w2}), (b, 30, 1000), (c_, 40, 1000, {"lot_no": "L1"}), (c_, 2, 1000, {"lot_no": "L2", "warehouse_id": w2})])

    # ---- Khai mức
    levels(a, [(w2, -1, 0)], 400); levels(a, [(w2, 10, 5)], 400); levels(a, [(w2, 1, 0), (w2, 2, 0)], 400); levels(a, [(999999, 1, 0)], 400); levels(d, [(w2, 1, 0)], 400)
    levels(a, [(w1, 30, 0), (w2, 20, 50), (w3, 10, 0)])
    g = call("GET", f"/items/{a}/stock-levels"); R = {r["warehouse_id"]: (float(r["on_hand"]), float(r["min_stock"]), float(r["max_stock"])) for r in g["rows"]}
    check(R == {w1: (100, 30, 0), w2: (5, 20, 50), w3: (0, 10, 0)}, f"lưu, đọc lại mức từng kho ({R})")
    r = imp([["B", "CH1", 8, 0], ["C", "CH1", 10, 0], ["X", "CH1", 1, 0], ["D", "CH1", 1, 0], ["B", "KHONG", 1, 0], ["B", "CH2", 9, 5], ["B", "CH1", 1, 0]])
    check(r["errors"] == 5 and not r["applied"], f"Excel: 5 dòng lỗi, không ghi dòng nào ({[x['message'] for x in r['rows'] if x['message']]})")
    r = imp([["B", "CH1", 8, 0], ["C", "CH1", 10, 0]]); check(r["applied"] and r["created"] == 2, "Excel: thêm 2 mức")
    check(imp([["B", "CH1", 0, 0]], apply=False)["updated"] == 1, "Excel: 0 và 0 là bỏ khai")

    # ---- Mức cả đơn vị = max(20, 30 + 20 + 10) = 60; khả dụng 105 → chưa mua
    ro = lambda: {x["item_code"]: (float(x["available"]), float(x["min_stock"]), float(x["max_stock"]), float(x["suggest_qty"])) for x in call("GET", "/purchase/reorder")}
    check(ro() == {}, "cả đơn vị còn đủ: không đề xuất mua dù cửa hàng thiếu")
    sb = {(x["item_code"], x["warehouse_code"]): (float(x["quantity"]), float(x["warehouse_min"]), float(x["min_stock"])) for x in call("GET", "/reports/stock-by-warehouse")}
    check(sb[("A", "CH2")] == (0, 10, 60) and sb[("A", "CH1")] == (5, 20, 60) and sb[("B", "CH1")] == (0, 8, 8), "báo cáo tồn theo kho: có cả kho hết hàng mà khai mức")
    ss = lambda w: {x["item_code"]: float(x["min_stock"]) for x in call("GET", f"/inventory/stock-summary?from={day(-30)}&to={day(0)}" + (f"&warehouseId={w}" if w else ""))}
    check((ss(None)["A"], ss(w2)["A"], ss(w3)["A"], ss(w3)["B"]) == (60, 20, 10, 0), "tổng hợp tồn kho: lọc kho nào so mức của kho đó")
    check(any(x["key"] == "warehouse-min" and x["count"] == 4 for x in call("GET", "/todo")["items"]), "Việc cần làm: 4 mặt hàng dưới mức của kho")

    # ---- Agent: kho 1 thừa 100 − 30 = 70. CH2 (0/10) lên 10, CH1 (5/20) lên 20, còn thừa 45 → CH1 lên tối đa 50 (thêm 30)
    run(); xs = items(); L = lambda w: [(l["code"], l["from_code"], float(l["quantity"]), l["by_lot"]) for l in xs[f"transfer:{w}"]["payload"]["lines"]]
    check(L(w2) == [("A", code1, 45, False), ("B", code1, 8, False), ("C", code1, 8, True)] and L(w3) == [("A", code1, 10, False)], f"chuyển từ kho thừa, giữ mức tối thiểu kho nguồn ({L(w2)}, {L(w3)})")
    check(xs[f"transfer:{w3}"]["level"] == "high" and xs[f"transfer:{w2}"]["level"] == "high" and not any(k.startswith("reorder") for k in xs), "kho hết hàng: gấp; không đề xuất mua")
    ap = lambda w, ls, expect=200: call("POST", f"/agents/items/{xs[f'transfer:{w}']['id']}/approve", {"input": {"lines": [{"item_id": i, "from_id": f, "quantity": q} for i, f, q in ls]}}, expect=expect)
    ap(w2, [], 400); ap(w2, [(a, w1, 71)], 409); ap(w2, [(c_, w1, 8)], 400); ap(w2, [(a, w2, 1)], 409); ap(w2, [(a, w1, 5), (a, w1, 5)], 400)
    m = ap(w2, [(a, w1, 45), (b, w1, 8)])
    v = sql(f"select v.voucher_type || '|' || v.status || '|' || count(*) || '|' || sum(t.quantity)::int || '|' || min(t.warehouse_id) || '|' || max(t.to_warehouse_id) from vouchers v join trade_lines t on t.voucher_id = v.id where v.id = {m['voucher_id']} group by v.id")
    check(v == f"CK|draft|2|53|{w1}|{w2}", f"một phiếu chuyển kho nháp ({v}; {m['result']})")
    run(); xs = items()
    check(L(w2) == [("C", code1, 8, True)] and L(w3) == [("A", code1, 10, False)], "lượt sau: trừ phiếu nháp, không đề xuất trùng")
    call("POST", f"/trade-vouchers/{m['voucher_id']}/post", {}, expect=(200, 204)); run(); xs = items()
    check(L(w3) == [("A", code1, 10, False)] and sql(f"select sum(qty_in - qty_out)::int from stock_entries where company_id = {cid} and item_id = {a} and warehouse_id = {w2}") == "50", "ghi sổ phiếu: cửa hàng 1 có 50")

    # ---- Cả đơn vị thiếu: kho 1 chỉ còn 35 (thừa 5) → chuyển 5, còn thiếu 5 phải mua; mua theo mức cả đơn vị
    call("POST", "/trade-vouchers", {"voucher_type": "XK", "voucher_no": None, "voucher_date": day(0), "posting_date": day(0), "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None, "description": "Xuat dung", "header_account": "6427",
        "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": a, "warehouse_id": w2, "quantity": 30, "unit_price": None, "vat_rate": None, "account": None},
                                                                                                                                                                                     {"item_id": a, "warehouse_id": w1, "quantity": 20, "unit_price": None, "vat_rate": None, "account": None}]})
    run(); xs = items()
    check(L(w3) == [("A", code1, 5, False), ("A", None, 5, False)] and f"reorder:{n1}" in xs, f"kho thừa không đủ: chuyển 5, phần thiếu 5 báo đặt mua ({L(w3)})")
    # khả dụng 55 < 60; tối đa cả đơn vị = max(0, 30 + 50 + 10) = 90 → đặt 35
    check(ro()["A"] == (55, 60, 90, 35), f"gợi ý đặt hàng theo mức cả đơn vị ({ro()})")
    mrp = lambda wh: float(next(x for x in call("POST", "/mrp/runs", {"bucket": "day", "use_safety_stock": True, "include_forecasts": False, "consume_forecasts": False, "include_requests": False, "warehouse_ids": wh})["items"] if x["item_id"] == a)["safety_stock"])
    check((mrp(None), mrp([w3]), mrp([w1, w3])) == (60, 10, 40), "MRP: tồn an toàn theo mức cả đơn vị, hoặc của các kho được chọn")
    levels(a, []); check(ro() == {} and float(call("GET", f"/items/{a}/stock-levels")["min_stock"]) == 20, "bỏ mức theo kho: trở lại mức chung 20")
    levels(a, [(w1, 30, 0), (w2, 20, 50), (w3, 10, 0)]); run()
    check(sql(f"select count(*) from vouchers where company_id = {cid} and status = 'draft'") == "0", "agent không tự lập phiếu")
    print("XONG", cid)
    if len(sys.argv) > 2:
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from agent_items where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from mrp_runs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
