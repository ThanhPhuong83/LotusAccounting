import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (258): kho nhận trên đơn mua — ghi theo dòng, đổi được sau khi đã lập hoá đơn, tính vào mức tồn của kho, MRP theo kho, gợi ý đặt hàng và agent ghi kho nhận, tình hình đơn mua.
# Chạy: python tests/live/t317.py run | clean (run ui: đợi Enter — ui/erp-323-shot.js). Hoá đơn mua từ hộp hoá đơn theo kho của đơn: t308.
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
    so = po(kh, [(a, 1, w2)], kind="SO")["id"]; check(whs(so) == [None], "đơn bán: bỏ qua kho nhận"); call("PUT", f"/orders/{so}/status", {"status": "cancelled"}, expect=(200, 204))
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
