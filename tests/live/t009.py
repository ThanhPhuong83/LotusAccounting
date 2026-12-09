import json, os, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state009.json")


def call(method, path, body=None, expect=200):
    req = urllib.request.Request(B + path, method=method, headers=H,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode()
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:240] if not ok or code >= 400 else ''}")
    if not ok:
        save()
        sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


st = json.load(open(SP)) if os.path.exists(SP) else {"vouchers": [], "items": [], "lists": [], "orders": []}


def save():
    json.dump(st, open(SP, "w"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def ln(item, qty, price=None, vat=None, wh=1, src=None, opening=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": src, "source_opening_id": opening}


def doc(t, date, partner, lines, header=None, costs=None, post=True, order=None, currency="VND", rate=1, inv=None):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu 009 {t}", "header_account": header,
            "invoice_series": None, "invoice_no": inv, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": post, "lines": lines, "currency": currency, "exchange_rate": rate, "cost_method": "value", "costs": costs}


def new(t, *a, **k):
    r = call("POST", "/trade-vouchers", doc(t, *a, **k))
    st["vouchers"].append(r["id"]); save()
    return call("GET", f"/trade-vouchers/{r['id']}")


def item(code, method):
    body = {"code": code, "name": f"Hang thu {method}", "unit": "Cai", "item_type": "goods", "group_id": None, "inventory_account": None,
            "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
            "min_stock": 0, "cost_method": method, "barcode": None, "note": None, "is_active": True}
    r = call("POST", "/items", body)
    st["items"].append(r["id"]); save()
    return r["id"]


if step == "run":
    # ---------------- bảng giá
    bad_item = {"code": "TX", "name": "x", "unit": "c", "item_type": "goods", "cost_method": "lifo"}
    call("POST", "/items", bad_item, 400)
    pl = call("POST", "/price-lists", {"code": "BG-T1", "name": "Bang gia chung", "side": "sale", "partner_id": None, "currency": "VND",
        "valid_from": "2026-01-01", "valid_to": None, "note": None, "is_active": True,
        "items": [{"item_id": 1, "min_qty": 0, "price": 2500000, "discount_rate": 0}, {"item_id": 1, "min_qty": 10, "price": 2300000, "discount_rate": 2}]})
    st["lists"].append(pl["id"]); save()
    pl2 = call("POST", "/price-lists", {"code": "BG-T2", "name": "Gia rieng KH001", "side": "sale", "partner_id": 1, "currency": "VND",
        "valid_from": None, "valid_to": None, "note": None, "is_active": True, "items": [{"item_id": 1, "min_qty": 0, "price": 2400000}]})
    st["lists"].append(pl2["id"]); save()
    call("POST", "/price-lists", {"code": "BG-T3", "name": "x", "side": "sale", "partner_id": 4, "currency": "VND", "items": [{"item_id": 1, "price": 1}]}, 400)
    call("POST", "/price-lists", {"code": "BG-T3", "name": "x", "side": "sale", "items": [{"item_id": 1, "price": 1}, {"item_id": 1, "price": 2}]}, 400)
    lk = call("POST", "/prices/lookup", {"side": "sale", "partner_id": 1, "date": "2026-04-10", "currency": "VND",
                                         "lines": [{"item_id": 1, "quantity": 5}, {"item_id": 2, "quantity": 1}]})
    print("  KH001:", lk)
    lk = call("POST", "/prices/lookup", {"side": "sale", "partner_id": 2, "date": "2026-04-10", "currency": "VND", "lines": [{"item_id": 1, "quantity": 12}]})
    print("  KH002 x12:", lk)
    lk = call("POST", "/prices/lookup", {"side": "sale", "partner_id": 2, "date": "2026-04-10", "currency": "USD", "lines": [{"item_id": 1, "quantity": 12}]})
    print("  USD:", lk)

    # ---------------- FIFO + chi phí mua về sau
    fifo = item("TFIFO", "fifo"); st["fifo"] = fifo
    m1 = new("MH", "2026-04-04", 4, [ln(fifo, 10, 100000)], header="331")
    m2 = new("MH", "2026-04-05", 4, [ln(fifo, 10, 130000)], header="331")
    h1 = new("HD", "2026-04-10", 1, [ln(fifo, 15, 200000, 10)], header="131")
    print("  HD1 gia von FIFO 15:", h1["lines"][0]["cost_amount"], "(ky vong 1.650.000)")
    cp = new("CP", "2026-04-12", 5, [ln(fifo, 1, src=m2["lines"][0]["id"])], header="331", inv="0000777",
             costs=[{"description": "Cuoc van chuyen", "account": None, "partner_id": None, "amount": 200000, "vat_rate": 10}])
    print("  CP:", [(l["item_code"], l["quantity"], l["extra_cost"], l["source_voucher_no"]) for l in cp["lines"]],
          [(p["debit_account"], p["credit_account"], p["amount"], p["partner_code"]) for p in cp["postings"]], cp["header"]["total_amount_vnd"])
    call("POST", "/trade-vouchers", doc("CP", "2026-04-12", 5, [ln(fifo, 1, src=h1["lines"][0]["id"])], header="331",
         costs=[{"description": "x", "amount": 1000}]), 400)
    call("POST", "/trade-vouchers", doc("CP", "2026-04-12", 5, [ln(fifo, 1, src=m2["lines"][0]["id"])], header="331", costs=[]), 400)
    h2 = new("HD", "2026-04-15", 1, [ln(fifo, 5, 200000, 10)], header="131")
    print("  HD2 gia von FIFO 5:", h2["lines"][0]["cost_amount"], "(ky vong 750.000)")
    rc = call("POST", "/inventory/recalc-cost", {"from": "2026-04-01", "to": "2026-04-30"})
    print("  recalc", rc)
    a = call("GET", f"/trade-vouchers/{h1['header']['id']}")["lines"][0]["cost_amount"]
    b = call("GET", f"/trade-vouchers/{h2['header']['id']}")["lines"][0]["cost_amount"]
    # CP 12/04 về sau HD1: 5/10 cái MH2 đã bán → 100.000 vào 632 ngay trên CP, HD1 giữ 1.650.000; 5 cái còn lại 150.000/cái cho HD2.
    print("  sau tinh lai: HD1", a, "(1.650.000) HD2", b, "(750.000)")
    assert float(a) == 1650000 and float(b) == 750000, (a, b)
    oh = [r for r in call("GET", "/inventory/on-hand?date=2026-04-30") if r["item_id"] == fifo]
    print("  ton FIFO cuoi thang:", oh)

    # ---------------- guard tham chiếu
    call("POST", f"/trade-vouchers/{m2['header']['id']}/unpost", {}, 400)
    call("DELETE", f"/trade-vouchers/{m2['header']['id']}", None, 400)

    # ---------------- hàng trả lại theo hoá đơn gốc
    srcs = call("GET", "/trade-vouchers/source-lines?type=TL&partnerId=1&from=2026-04-01&to=2026-04-30")
    print("  dong co the tra:", [(s["voucher_no"], s["item_code"], s["quantity"], s["remaining"]) for s in srcs])
    call("GET", "/trade-vouchers/source-lines?type=TL&from=2026-04-01&to=2026-04-30", None, 400)
    hl = h1["lines"][0]["id"]
    call("POST", "/trade-vouchers", doc("TL", "2026-04-20", 2, [ln(fifo, 3, 200000, 10, src=hl)], header="131"), 400)  # khác khách
    call("POST", "/trade-vouchers", doc("TL", "2026-04-20", 1, [ln(fifo, 16, 200000, 10, src=hl)], header="131"), 400)  # quá số lượng
    tl = new("TL", "2026-04-20", 1, [ln(fifo, 3, 200000, 10, src=hl)], header="131")
    unit = call("GET", f"/trade-vouchers/{h1['header']['id']}")["lines"][0]["unit_cost"]
    print("  TL gia von:", tl["lines"][0]["cost_amount"], "don gia HD1", unit, "nguon", tl["lines"][0]["source_voucher_no"])
    call("POST", "/trade-vouchers", doc("TL", "2026-04-21", 1, [ln(fifo, 13, 200000, 10, src=hl)], header="131"), 400)  # 3 + 13 > 15
    call("DELETE", f"/trade-vouchers/{h1['header']['id']}", None, 400)

    # ---------------- trả lại hàng mua nhập trước xuất trước (giá nhập thực tế)
    # HD1 (15) + HD2 (5) đã xuất hết MH1, MH2 theo hàng đợi: không trả lại theo dòng gốc được nữa — màn chọn báo "còn trả" 0.
    def tm_src(date):
        rows = call("GET", f"/trade-vouchers/source-lines?type=TM&partnerId=4&from=2026-04-01&to=2026-04-30&date={date}")
        return {s["voucher_no"]: (float(s["remaining"]), float(s["available"])) for s in rows if s["item_code"] == "TFIFO"}
    before, after = tm_src("2026-04-09"), tm_src("2026-04-22")
    print("  TM dong goc (con lai, con tra duoc) 09/04:", before, "22/04:", after)
    no1, no2 = m1["header"]["voucher_no"], m2["header"]["voucher_no"]
    assert before[no1] == (10, 10) and before[no2] == (10, 10), before
    assert after[no1] == (10, 0) and after[no2] == (10, 0), after
    e = call("POST", "/trade-vouchers", doc("TM", "2026-04-22", 4, [ln(fifo, 2, 100000, src=m1["lines"][0]["id"])], header="331"), 400)
    assert "bỏ dòng gốc" in e["message"], e
    call("POST", "/trade-vouchers", doc("TM", "2026-04-22", 5, [ln(fifo, 1, 100000, src=m1["lines"][0]["id"])], header="331"), 400)  # khác NCC
    # Không chỉ dòng gốc: xuất trả theo hàng đợi — lớp còn tồn là 3 hàng bán trả lại (TL) theo giá vốn HD1.
    tm = new("TM", "2026-04-22", 4, [ln(fifo, 2, 100000)], header="331")
    tl_unit = float(tl["lines"][0]["cost_amount"]) / 3
    print("  TM theo hang doi:", tm["lines"][0]["cost_amount"], "(2 x", round(tl_unit, 2), ")", tm["header"]["total_amount_vnd"],
          [(p["debit_account"], p["credit_account"], p["amount"]) for p in tm["postings"]])
    assert abs(float(tm["lines"][0]["cost_amount"]) - round(2 * tl_unit, 2)) <= 0.01, tm["lines"][0]
    assert float(tm["header"]["total_amount_vnd"]) == 200000, tm["header"]
    oh = [r for r in call("GET", "/inventory/on-hand?date=2026-04-30") if r["item_id"] == fifo]
    assert len(oh) == 1 and float(oh[0]["quantity"]) == 1, oh

    # ---------------- đích danh
    sp = item("TDD", "specific"); st["spec"] = sp
    a1 = new("MH", "2026-04-04", 4, [ln(sp, 2, 5000000)], header="331")
    a2 = new("MH", "2026-04-06", 4, [ln(sp, 2, 6000000)], header="331")
    call("POST", "/trade-vouchers", doc("HD", "2026-04-10", 1, [ln(sp, 1, 9000000, 10)], header="131"), 400)   # chưa chọn lô
    hs = new("HD", "2026-04-10", 1, [ln(sp, 1, 9000000, 10, src=a2["lines"][0]["id"])], header="131")
    print("  HD dich danh lo B:", hs["lines"][0]["cost_amount"], "(6.000.000)", hs["lines"][0]["source_voucher_no"])
    call("POST", "/trade-vouchers", doc("HD", "2026-04-11", 1, [ln(sp, 2, 9000000, 10, src=a2["lines"][0]["id"])], header="131"), 400)
    lots = call("GET", f"/inventory/lots?itemId={sp}&date=2026-04-30")
    print("  lo con:", [(l["voucher_no"], l["remaining"], l["value"]) for l in lots])
    xk = new("XK", "2026-04-12", None, [ln(sp, 2, src=a1["lines"][0]["id"])], header="621")
    print("  XK lo A 2:", xk["lines"][0]["cost_amount"], "(10.000.000)")

    # ---------------- bảng kê thuế: thuế của chi phí mua
    vl = call("GET", "/tax/vat-list?side=in&from=2026-04-01&to=2026-04-30")
    print("  bang ke vao:", [(r["voucher_no"], r["invoice_no"], r["vat_rate"], r["net"], r["vat"]) for r in vl["rows"] if r["voucher_type"] == "CP"])

    # ---------------- đơn hàng ngoại tệ
    o = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-04-02", "delivery_date": None, "partner_id": 1,
        "description": "Don USD", "status": "open", "currency": "USD", "exchange_rate": 25000,
        "lines": [{"item_id": 1, "description": None, "quantity": 2, "unit_price": 100.55, "discount_rate": None, "discount_amount": None, "vat_rate": 10}]})
    st["orders"].append(o["id"]); save()
    od = call("GET", f"/orders/{o['id']}")
    print("  don USD:", od["header"]["currency"], od["header"]["total_amount"], [(l["amount"], l["vat_amount"]) for l in od["lines"]])
    call("POST", "/trade-vouchers", doc("HD", "2026-04-25", 1, [ln(1, 1, 2500000, 10)], header="131", order=o["id"]), 400)
    save()
    print("DONE")

if step == "clean":
    for vid in reversed(st["vouchers"]):
        call("POST", f"/trade-vouchers/{vid}/unpost", {}, (200, 400, 404))
    for vid in reversed(st["vouchers"]):
        call("DELETE", f"/trade-vouchers/{vid}", None, (200, 404))
    for oid in st["orders"]:
        call("DELETE", f"/orders/{oid}", None, (200, 404))
    for lid in st["lists"]:
        call("DELETE", f"/price-lists/{lid}", None, (200, 404))
    for iid in st["items"]:
        call("DELETE", f"/items/{iid}", None, (200, 404))
    os.remove(SP)
