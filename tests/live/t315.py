import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: agent Tồn kho, đặt hàng — cần đặt theo nhà cung cấp, lập đơn mua nháp không trùng, hàng chưa khai tồn tối thiểu, tự sản xuất, đơn trễ giao, hạn dùng, tồn lâu, tồn âm, vượt tối đa. Ngày tính theo hôm nay.
# Chạy: python tests/live/t315.py run | clean (run ui: đợi Enter — ui/erp-321-shot.js).
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state315.json")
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
        "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": i, "warehouse_id": st["wh"], "quantity": q, "unit_price": p, "vat_rate": 10, **(x[0] if x else {})} for i, q, p, *x in lines]})["id"]


def order(kind, partner, lines, date, delivery=None, status="open"):
    return call("POST", "/orders", {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": status, "valid_until": None,
        "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "vat_rate": 10} for i, q, p in lines]})["id"]


def texts(i):
    return [d["text"] for d in i["payload"]["docs"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T315", "name": "Don vi thu agent ton kho", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": day(-200), "is_active": True})["id"]
    st["cid"] = cid; st["me"] = int(sql("select id from users where username = 'admin'")); save()
    H["X-Company-Id"] = str(cid)
    put(slow_days=5, expect=400); put(cover_days=0, expect=400); put()
    r = run(); check(r["found"] == 0 and "không có việc gì" in r["message"], "chưa có hàng: không có việc")
    st["wh"] = next(w["id"] for w in call("GET", "/warehouses") if w["is_active"]); save()
    P = lambda c, n, sale=False: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": sale, "is_supplier": not sale, "is_active": True})["id"]
    n1, n2, kh = P("N1", "NCC mot"), P("N2", "NCC hai"), P("K1", "Khach", True)
    a = item("A", "Ban chay", min_stock=20, max_stock=50, lead_time_days=7, order_multiple=12, supplier_id=n1)
    b = item("B", "Mua lan cuoi N1", min_stock=10); c_ = item("C", "Chua co NCC", min_stock=5); d = item("D", "Tu san xuat", min_stock=5, supply_type="make")
    e = item("E", "Chua khai toi thieu"); f = item("F", "Ton lau"); g = item("G", "Co han dung", track_expiry=True); h = item("H", "Vuot toi da", min_stock=5, max_stock=10)
    tv("MH", day(-60), n1, [(a, 100, 50000), (b, 5, 20000), (e, 60, 10000)])
    tv("MH", day(-60), n2, [(c_, 2, 1000), (d, 1, 1000), (f, 30, 70000), (h, 40, 1000)])
    sql(f"update vouchers set partner_id = null where company_id = {cid} and partner_id = {n2}")     # C chưa từng mua của ai
    tv("MH", day(-20), n2, [(g, 10, 5000, {"expiry_date": day(10)}), (g, 4, 5000, {"expiry_date": day(-3)})])
    sql(f"update vouchers set posting_date = '{day(-150)}', voucher_date = '{day(-150)}' where id = (select voucher_id from trade_lines where item_id = {f}); update stock_entries set posting_date = '{day(-150)}' where company_id = {cid} and item_id = {f}")
    for k in (50, 30, 10):
        tv("HD", day(-k), kh, [(a, 30, 80000), (e, 18, 15000)])
    r = run(); xs = items()
    print("    ", r["message"], sorted(xs))
    # A: tồn 10, xuất 90 trong 60 ngày = 1,5/ngày → đủ 6 ngày < 7 ngày mua; đặt bù lên 50 = 40, bội 12 → 48. B: 5 → 10.
    x = xs[f"reorder:{n1}"]; L = {l["code"]: l for l in x["payload"]["lines"]}
    check(x["level"] == "high" and set(L) == {"A", "B"} and (float(L["A"]["quantity"]), L["A"]["cover"], float(L["A"]["unit_price"])) == (48, 6, 50000) and float(L["B"]["quantity"]) == 5, f"NCC mot: A đặt 48, đủ 6 ngày; B đặt 5 ({x['title']})")
    check(x["payload"]["delivery_date"][:10] == day(7) and float(x["amount"]) == 48 * 50000 + 5 * 20000, "ngày giao theo thời gian mua, giá lần mua gần nhất")
    check("C Chua" in texts(xs["no-supplier"])[0] and "D Tu" in texts(xs["make"])[0] and xs["make"]["route"] == "inventory/production-orders", "thiếu nhà cung cấp; tự sản xuất thì không đặt mua")
    check(len(texts(xs["no-min"])) == 1 and "E Chua" in texts(xs["no-min"])[0] and "đủ 6 ngày" in texts(xs["no-min"])[0] and "tối thiểu 13 " in texts(xs["no-min"])[0], f"chưa khai tồn tối thiểu: {texts(xs['no-min'])}")
    check("F Ton" in " ".join(texts(xs["slow"])) and not any("A Ban" in z for z in texts(xs["slow"])) and "H Vuot" in texts(xs["over"])[0], f"tồn lâu, vượt tối đa ({texts(xs['slow'])})")
    check(xs["expired"]["level"] == "high" and "quá 3 ngày" in texts(xs["expired"])[0] and "còn 10 ngày" in texts(xs["expiring"])[0], "lô hết hạn, sắp hết hạn")
    s = call("GET", "/purchase/reorder"); check({q["item_code"]: float(q["suggest_qty"]) for q in s} == {"A": 48, "B": 5, "C": 3, "D": 4}, "màn Gợi ý đặt hàng: cùng số lượng")

    # ---- Lập đơn mua nháp: không đặt trùng
    ap = lambda i, body, expect=200: call("POST", f"/agents/items/{i['id']}/approve", {"input": body}, expect=expect)
    ap(x, None, 400); ap(x, {"lines": [{"item_id": a, "quantity": 0, "unit_price": 1}]}, 400); ap(x, {"lines": [{"item_id": f, "quantity": 5, "unit_price": 1}]}, 409)
    ap(x, {"delivery_date": day(-1), "lines": [{"item_id": a, "quantity": 48, "unit_price": 50000}]}, 400)
    m = ap(x, {"delivery_date": day(7), "lines": [{"item_id": a, "quantity": 48, "unit_price": 51000}]})["result"]
    o = sql(f"select o.kind || '|' || o.status || '|' || o.partner_id || '|' || sum(l.quantity)::int || '|' || sum(l.amount)::int from orders o join order_lines l on l.order_id = o.id where o.company_id = {cid} group by o.id")
    check(o == f"PO|draft|{n1}|48|2448000" and "nháp" in m, f"đơn mua nháp đúng số lượng, giá đã sửa ({m})")
    run(); xs = items(); x = xs[f"reorder:{n1}"]
    check([l["code"] for l in x["payload"]["lines"]] == ["B"] and len(texts(xs["draft-po"])) == 1, "lượt sau: chỉ còn B, nhắc đơn nháp chờ xử lý")
    check(float(next(q for q in call("GET", "/purchase/reorder") if q["item_code"] == "A")["pending"]) == 48, "màn Gợi ý đặt hàng: hiện lượng đang chờ ở đơn nháp")
    ap(x, {"lines": [{"item_id": a, "quantity": 48, "unit_price": 1}]}, 409)
    sql(f"update orders set status = 'open' where company_id = {cid}"); run(); xs = items()
    check("draft-po" not in xs and f"reorder:{n1}" in xs, "đơn chuyển Đang thực hiện: hết nhắc đơn nháp")

    # ---- Đơn trễ giao, tồn âm, đơn bán đã nhận đặt
    call("POST", "/warehouses", {"code": "K2", "name": "Kho hai", "address": None, "is_active": True})
    order("PO", n2, [(f, 10, 70000)], day(-20), day(-5)); order("SO", kh, [(h, 60, 2000)], day(-1))
    sql(f"insert into stock_entries(company_id, voucher_id, trade_line_id, item_id, warehouse_id, posting_date, voucher_type, voucher_no, qty_in, qty_out, value_in, value_out) select company_id, voucher_id, trade_line_id, {b}, (select id from warehouses where company_id = {cid} and id <> {st['wh']} limit 1), posting_date, voucher_type, voucher_no, 0, 3, 0, 0 "
        f"from stock_entries where company_id = {cid} and item_id = {b} and exists(select 1 from warehouses where company_id = {cid} and id <> {st['wh']}) limit 1")
    run(); xs = items()
    check("trễ 5 ngày" in texts(xs["late-po"])[0] and float(xs["late-po"]["amount"]) == 700000, f"đơn mua trễ giao ({texts(xs['late-po'])})")
    z = next(v for k, v in xs.items() if k in (f"reorder:{n2}", "no-supplier") and "H Vuot" in json.dumps(v["payload"], ensure_ascii=False) + " ".join(texts(v) if "docs" in v["payload"] else []))
    check("30" in json.dumps(z["payload"]), "đã nhận đặt bán 60 trên tồn 40: khả dụng −20, đặt bù lên 10 = 30")
    check("B Mua" in texts(xs["negative"])[0] and "kho K2: -3" in texts(xs["negative"])[0] and "over" not in xs, f"tồn âm theo kho; hàng đã có khách đặt hết không báo vượt tối đa ({texts(xs['negative'])})")
    n = sql(f"select count(*) from vouchers where company_id = {cid}"); run(); check(sql(f"select count(*) from vouchers where company_id = {cid}") == n, "agent không lập phiếu kho")
    print("XONG", cid)
    if len(sys.argv) > 2:
        print("CID", cid, "— Enter để kết thúc", flush=True); sys.stdin.readline()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from agent_items where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
