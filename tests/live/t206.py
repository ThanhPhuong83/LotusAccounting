# Thử live (159): truy xuất lô + thu hồi — mẫu số lô (tuỳ chọn đơn vị), mặt hàng theo dõi lô (nhập ghi / tự sinh số lô, xuất phải chọn lô, giá xuất
# kho vẫn theo bình quân / nhập trước xuất trước, khoá đổi cờ khi đã phát sinh), lô thành phẩm theo lần báo hoàn thành → tính giá thành tách dòng theo lô,
# lắp ráp (lô thành phẩm, linh kiện), hàng bán trả lại mang số lô đã bán, tồn đầu kỳ tự sinh số lô, truy xuôi / truy ngược, hồ sơ thu hồi (chụp lô,
# khách, chặn bán / đưa vào sản xuất từ ngày lập, trả NCC vẫn được, khoá chứng từ nhập, bỏ lô dẫn xuất, cập nhật theo truy xuất, trạng thái khách,
# đóng / mở lại / xoá), khả năng đáp ứng trừ lô bị chặn, việc cần làm, nhập Excel cột Theo dõi lô.
# Chạy: python -I tests/live/t206.py run | clean (run để lại dữ liệu cho ui/erp-206-shot.js).
import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state206.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def err(r):
    return json.dumps(r, ensure_ascii=False) if r is not None else ""


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def tv(t, d, partner, lines, expect=200, vid=None, header=None, order=None):
    """lines: dict(item, qty, price, vat, src, opening, lot, expiry, wh, account)."""
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {d}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
         "lines": [{"item_id": l["item"], "warehouse_id": l.get("wh", st["wh"]), "to_warehouse_id": None, "description": None,
                    "vat_rate": l.get("vat", 10), "discount_rate": None, "discount_amount": None, "account": l.get("account"), "job_id": None,
                    "quantity": l["qty"], "unit_price": l.get("price"), "order_line_id": None, "source_line_id": l.get("src"),
                    "source_opening_id": l.get("opening"), "lot_no": l.get("lot"), "expiry_date": l.get("expiry")} for l in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return (r or {}).get("id", vid) if expect == 200 else r


def line(vid, n=1):
    return int(sql(f"select id from trade_lines where voucher_id = {vid} and line_no = {n}"))


def lot_of(vid, n=1):
    return sql(f"select coalesce(lot_no, '') from trade_lines where voucher_id = {vid} and line_no = {n}")


def settings(**kw):
    s = call("GET", "/system/settings")
    s.update(kw)
    return call("PUT", "/system/settings", s)


def cogs(vid):
    return float(sql(f"select coalesce(sum(value_out), 0) from stock_entries where voucher_id = {vid}"))


def trace(item, lot, direction="forward"):
    return call("GET", f"/lots/trace?itemId={item}&lot={urllib.parse.quote(lot)}&direction={direction}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T206", "name": "Don vi thu truy xuat lo", "tax_code": "0109999206", "address": "1 Duong Lo", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    P = {}
    for code, name, cus in (("KH01", "Khach hang 1", True), ("KH02", "Khach hang 2", True), ("NCC01", "Nha cung cap 1", False)):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_customer": cus, "is_supplier": not cus, "is_active": True, "tax_code": None,
                                             "address": "2 Duong Mua"})["id"]

    # ---- mẫu số lô
    s = call("GET", "/system/settings")
    check((s["lot_no_prefix"], s["lot_no_date"], s["lot_no_digits"]) == ("L", "yyMM", 4), "mẫu số lô mặc định L + yyMM + 4 số")
    for bad in (dict(lot_no_prefix="L 1"), dict(lot_no_date="MMyy"), dict(lot_no_digits=1), dict(lot_no_digits=9), dict(lot_no_prefix="ABCDEFGHIJK")):
        call("PUT", "/system/settings", dict(s, **bad), expect=400)
    settings(lot_no_prefix="LO", lot_no_date="yyMM", lot_no_digits=3)

    # ---- mặt hàng
    base = {"unit": "Kg", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average", "track_lot": True}
    M = call("POST", "/items", dict(base, code="M", name="Bot mi"))["id"]
    F = call("POST", "/items", dict(base, code="F", name="Duong FIFO", item_type="goods", cost_method="fifo"))["id"]
    TP = call("POST", "/items", dict(base, code="TP", name="Banh quy", item_type="finished", unit="Hộp"))["id"]
    LK = call("POST", "/items", dict(base, code="LK", name="Hop qua"))["id"]
    BO = call("POST", "/items", dict(base, code="BO", name="Bo qua tet", item_type="finished", unit="Bộ"))["id"]
    N = call("POST", "/items", dict(base, code="N", name="Bao bi thuong", track_lot=False))["id"]
    SV = call("POST", "/items", dict(base, code="SV", name="Dich vu van chuyen", item_type="service"))["id"]
    check(sql(f"select string_agg(code || ':' || track_lot, ',' order by code) from items where company_id = {cid}") ==
          "BO:true,F:true,LK:true,M:true,N:false,SV:false,TP:true", "cờ theo dõi lô (dịch vụ luôn tắt)")
    st.update(P=P, M=M, F=F, TP=TP, LK=LK, BO=BO, N=N); save()

    # ---- nhập: số lô ghi tay / tự sinh theo mẫu
    mh1 = tv("MH", "2026-02-02", P["NCC01"], [dict(item=M, qty=100, price=10000), dict(item=M, qty=100, price=12000, lot="NCC-A1"),
                                               dict(item=N, qty=50, price=1000)])
    check((lot_of(mh1, 1), lot_of(mh1, 2), lot_of(mh1, 3)) == ("LO2602001", "NCC-A1", ""), f"số lô tự sinh LO2602001 / ghi tay / hàng thường không lô ({lot_of(mh1, 1)})")
    st["mh1"] = mh1; save()
    r = call("PUT", f"/items/{M}", dict(base, code="M", name="Bot mi", track_lot=False), expect=400)
    check("phát sinh" in err(r) or "tồn" in err(r), f"đã phát sinh kho: không tắt theo dõi lô ({err(r)[:120]})")
    L1, L2 = line(mh1, 1), line(mh1, 2)
    st.update(L1=L1, L2=L2); save()

    # ---- xuất phải chọn lô, giá xuất kho vẫn bình quân
    r = tv("HD", "2026-02-10", P["KH01"], [dict(item=M, qty=10, price=20000)], expect=400)
    check("lô" in err(r), f"bán mặt hàng theo dõi lô phải chọn lô ({err(r)[:120]})")
    hd1 = tv("HD", "2026-02-10", P["KH01"], [dict(item=M, qty=10, price=20000, src=L1)])
    check(cogs(hd1) == 110000, f"giá vốn bình quân 11.000 × 10 (không theo giá lô 10.000): {cogs(hd1)}")
    tv("HD", "2026-02-11", P["KH01"], [dict(item=M, qty=200, price=20000, src=L1)], expect=400)   # vượt tồn lô
    st["hd1"] = hd1; save()
    # FIFO + theo dõi lô: giá theo hàng đợi nhập trước, không theo lô đã chọn.
    f1 = tv("MH", "2026-02-03", P["NCC01"], [dict(item=F, qty=10, price=100)])
    f2 = tv("MH", "2026-02-04", P["NCC01"], [dict(item=F, qty=10, price=200)])
    hf = tv("HD", "2026-02-12", P["KH01"], [dict(item=F, qty=5, price=500, src=line(f2))])
    check(cogs(hf) == 500, f"FIFO: chọn lô nhập sau vẫn tính giá lô nhập trước 5 × 100 = {cogs(hf)}")
    tm = tv("TM", "2026-02-13", P["NCC01"], [dict(item=F, qty=2, price=100, src=line(f1))])
    check(cogs(tm) == 200, f"trả lại NCC FIFO theo hàng đợi: {cogs(tm)}")

    # ---- sản xuất: lô thành phẩm theo lần báo hoàn thành
    o = call("POST", "/production-orders", {"code": None, "order_date": "2026-03-01", "due_date": "2026-03-31", "job_id": None, "warehouse_id": None,
                                            "finished_warehouse_id": st["wh"], "description": "Lenh banh", "lines": [{"item_id": TP, "quantity": 50, "note": None}]})
    oid = o["id"]
    pol = call("GET", f"/production-orders/{oid}")["lines"][0]["id"]
    xk = tv("XK", "2026-03-02", None, [dict(item=M, qty=30, src=L1), dict(item=N, qty=10)], header="621", order=oid)
    call("POST", f"/production-orders/{oid}/completions", {"date": "2026-03-20", "lines": [{"line_id": pol, "quantity": 20, "note": None}]})
    call("POST", f"/production-orders/{oid}/completions", {"date": "2026-03-25", "lines": [{"line_id": pol, "quantity": 30, "note": None, "lot_no": "TP-B",
                                                                                          "expiry_date": "2026-03-01"}]}, expect=400)   # hạn dùng trước ngày
    call("POST", f"/production-orders/{oid}/completions", {"date": "2026-03-25", "lines": [{"line_id": pol, "quantity": 30, "note": None, "lot_no": "TP-B",
                                                                                          "expiry_date": "2026-09-30"}]})
    comps = call("GET", f"/production-orders/{oid}")["completions"]
    check([(c["quantity"], c["lot_no"]) for c in comps] == [(20, "LO2603001"), (30, "TP-B")], f"lô thành phẩm: tự sinh LO2603001, ghi tay TP-B {[(c['quantity'], c['lot_no']) for c in comps]}")
    cm = call("GET", "/production-orders/completions?year=2026&month=3")
    check(sorted((c["quantity"], c["lot_no"], c["completion_id"] is not None) for c in cm) == [(20, "LO2603001", True), (30, "TP-B", True)],
          "SL hoàn thành cho tính giá thành: mỗi lần hoàn thành một dòng (lô)")
    prods = [{"item_id": c["item_id"], "warehouse_id": c["warehouse_id"], "quantity": c["quantity"], "coefficient": 1, "norm_cost": None,
              "completion_id": c["completion_id"], "lot_no": None, "expiry_date": None} for c in cm]
    run = {"year": 2026, "month": 3, "wip_closing": 0, "mode": "simple", "alloc_method": "coefficient", "wip_method": "manual", "shared_basis": "direct",
           "products": [dict(prods[0], quantity=19)] + prods[1:]}
    r = call("POST", "/costing/run", run, expect=400)
    check("lần báo hoàn thành" in err(r), f"SL khác lần báo hoàn thành → chặn ({err(r)[:120]})")
    run["products"] = prods
    cr = call("POST", "/costing/run", run)
    nk = cr["nk_voucher_id"]
    rows = sql(f"select string_agg(quantity::int || ':' || coalesce(lot_no, '-') || ':' || (completion_id is not null) || ':' || coalesce(expiry_date::text, '-'), ',' order by line_no) from trade_lines where voucher_id = {nk}")
    check(rows == "20:LO2603001:true:-,30:TP-B:true:2026-09-30", f"nhập thành phẩm tách dòng theo lô, gắn lần hoàn thành ({rows})")
    call("DELETE", f"/production-orders/completions/{comps[0]['id']}", expect=(400, 409))
    TA, TB = line(nk, 1), line(nk, 2)
    st.update(oid=oid, nk=nk, TA=TA, TB=TB, xk=xk); save()

    # ---- bán thành phẩm, hàng trả lại mang số lô đã bán
    hd2 = tv("HD", "2026-04-02", P["KH01"], [dict(item=TP, qty=5, price=50000, src=TA)])
    hd3 = tv("HD", "2026-04-03", P["KH02"], [dict(item=TP, qty=10, price=50000, src=TB)])
    tl = tv("TL", "2026-04-05", P["KH01"], [dict(item=TP, qty=2, price=50000, src=line(hd2))])
    check(lot_of(tl) == "LO2603001", f"hàng bán trả lại mang số lô đã bán ({lot_of(tl)})")
    st.update(hd2=hd2, hd3=hd3, tl=tl); save()

    # ---- lắp ráp: lô thành phẩm, linh kiện tự chọn lô
    mlk = tv("MH", "2026-03-05", P["NCC01"], [dict(item=LK, qty=10, price=5000, lot="LK-1")])
    ao = call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-16", "product_id": BO, "quantity": 2, "warehouse_id": st["wh"],
                                           "description": None, "lot_no": "BO-1", "expiry_date": None,
                                           "lines": [{"item_id": LK, "quantity": 4, "warehouse_id": st["wh"]}]})["id"]
    call("POST", f"/assembly-orders/{ao}/execute", {"date": None, "post": True})
    a = call("GET", f"/assembly-orders/{ao}")
    inv = sql(f"select in_voucher_id from assembly_orders where id = {ao}")
    check(lot_of(int(inv)) == "BO-1", f"thành phẩm lắp ráp nhập lô BO-1 ({lot_of(int(inv))})")
    tb = trace(BO, "BO-1", "backward")
    check([l["lot"] for l in tb["lots"] if l["relation"] == "source"] == ["LK-1"] and tb["suppliers"][0]["partner_code"] == "NCC01",
          "truy ngược lô lắp ráp BO-1 → linh kiện LK-1 → NCC01")
    tf = trace(LK, "LK-1")
    check([l["lot"] for l in tf["lots"] if l["relation"] == "derived"] == ["BO-1"], "truy xuôi LK-1 → BO-1")
    st["ao"] = ao; save()

    # ---- truy xuôi / truy ngược
    t = trace(M, "LO2602001")
    lots = {(l["item_code"], l["lot"]): l for l in t["lots"]}
    check(set(lots) == {("M", "LO2602001"), ("TP", "LO2603001"), ("TP", "TP-B")} and lots[("TP", "TP-B")]["relation"] == "derived",
          f"truy xuôi M LO2602001: lô gốc + 2 lô thành phẩm {sorted(lots)}")
    check(lots[("M", "LO2602001")]["stock"] == 60 and lots[("TP", "LO2603001")]["stock"] == 17 and lots[("TP", "TP-B")]["stock"] == 20,
          "tồn từng lô: M 100 − 10 − 30 = 60; TP A 20 − 5 + 2 = 17; TP-B 30 − 10 = 20")
    cus = sorted((c["partner_code"], c["item_code"], c["quantity"], c["returned"]) for c in t["customers"])
    check(cus == [("KH01", "M", 10, 0), ("KH01", "TP", 5, 2), ("KH02", "TP", 10, 0)], f"khách đã nhận hàng của lô (kể cả qua thành phẩm), số trả lại {cus}")
    check(any(k["kind"] == "production" and k["via"] == o["code"] for k in t["links"]), "mối nối lô NVL → lô thành phẩm qua lệnh sản xuất")
    tb = trace(TP, "LO2603001", "backward")
    check([(l["item_code"], l["lot"]) for l in tb["lots"] if l["relation"] == "source"] == [("M", "LO2602001")]
          and [s["partner_code"] for s in tb["suppliers"]] == ["NCC01"], "truy ngược lô thành phẩm → lô NVL → NCC")
    check([u["item_code"] for u in tb["unlinked"]] == ["N"], "NVL không theo dõi lô của lệnh: liệt kê, không truy tiếp được")
    call("GET", f"/lots/trace?itemId={M}&lot=KHONGCO", expect=404)
    srch = call("GET", f"/lots/search?itemId={TP}")
    check(sorted(x["lot"] for x in srch) == ["LO2603001", "TP-B"], "danh sách lô của mặt hàng (lô trả lại gộp cùng số lô)")

    # ---- tồn đầu kỳ: tự sinh số lô
    op = call("POST", "/item-openings", {"item_id": LK, "warehouse_id": st["wh"], "quantity": 5, "value": 25000})
    check(sql(f"select lot_no from item_openings where id = {op['id']}") == "LO2601001", "tồn đầu kỳ theo dõi lô: tự sinh LO2601001 (theo ngày bắt đầu)")

    # ---- hồ sơ thu hồi
    rc = {"item_id": M, "lot": "LO2602001", "recall_date": "2026-04-20", "reason": "Nhiem khuan", "description": "NCC thong bao", "block_lots": True}
    call("POST", "/lots/recalls", dict(rc, reason=""), expect=400)
    call("POST", "/lots/recalls", dict(rc, lot="KHONGCO"), expect=404)
    r = call("POST", "/lots/recalls", rc)
    rid = r["id"]
    check(r["recall_no"] == "TH2604-0001" and r["lots"] == 3 and r["customers"] == 3, f"lập hồ sơ TH2604-0001: 3 lô, 3 lần bán ({r})")
    call("POST", "/lots/recalls", rc, expect=409)                                   # lô đang có hồ sơ mở
    st["rid"] = rid; save()
    # chặn từ ngày lập: bán, đưa vào sản xuất; trước ngày lập vẫn được; trả NCC vẫn được
    r = tv("HD", "2026-04-21", P["KH01"], [dict(item=M, qty=1, price=20000, src=L1)], expect=409)
    check("thu hồi" in err(r) and "TH2604-0001" in err(r), f"bán lô đang thu hồi → chặn ({err(r)[:140]})")
    tv("HD", "2026-04-21", P["KH02"], [dict(item=TP, qty=1, price=50000, src=TB)], expect=409)       # lô thành phẩm dẫn xuất cũng chặn
    tv("XK", "2026-04-21", None, [dict(item=M, qty=1, src=L1)], header="621", expect=409)              # đưa vào sản xuất
    hd4 = tv("HD", "2026-04-10", P["KH02"], [dict(item=M, qty=3, price=20000, src=L1)])                 # trước ngày lập
    tm2 = tv("TM", "2026-04-22", P["NCC01"], [dict(item=M, qty=5, price=10000, src=L1)])                # trả NCC được
    tv("MH", "2026-02-02", P["NCC01"], [dict(item=M, qty=90, price=10000), dict(item=M, qty=100, price=12000, lot="NCC-A1"),
                                         dict(item=N, qty=50, price=1000)], vid=mh1, expect=409)        # khoá phiếu nhập của lô
    atp = call("GET", f"/atp/items/{TP}")
    check(atp["on_hand"] == 0, f"khả năng đáp ứng: trừ tồn lô thành phẩm bị chặn (37 − 37 = {atp['on_hand']})")
    # cập nhật theo truy xuất: thêm lần bán trước ngày lập
    rf = call("POST", f"/lots/recalls/{rid}/refresh")
    check(rf == {"lots": 0, "customers": 1}, f"cập nhật theo truy xuất: thêm 1 lần bán ({rf})")
    d = call("GET", f"/lots/recalls/{rid}")
    lt = {(l["item_code"], l["lot"]): l for l in d["lots"]}
    check(lt[("M", "LO2602001")]["stock"] == 52 and lt[("TP", "LO2603001")]["stock"] == 17, f"tồn lô thu hồi M 60 − 3 − 5 = 52 ({lt[('M', 'LO2602001')]['stock']})")
    root, lb = lt[("M", "LO2602001")]["id"], lt[("TP", "TP-B")]["id"]
    call("PUT", f"/lots/recalls/{rid}/lots/{root}", {"included": False}, expect=400)
    call("PUT", f"/lots/recalls/{rid}/lots/{lb}", {"included": False})
    hd5 = tv("HD", "2026-04-23", P["KH02"], [dict(item=TP, qty=1, price=50000, src=TB)])                  # bỏ lô TP-B khỏi phạm vi → bán được
    st["hd5"] = hd5; save()
    cu = {(c["partner_code"], c["item_code"], c["quantity"]): c for c in d["customers"]}
    c1 = cu[("KH01", "TP", 5)]
    check(c1["returned"] == 2 and c1["return_nos"], "khách: số đã trả lại từ phiếu hàng bán trả lại")
    call("PUT", f"/lots/recalls/{rid}/customers/{c1['id']}", {"status": "notified", "notified_date": None, "contact": None, "note": None}, expect=400)
    call("PUT", f"/lots/recalls/{rid}/customers/{c1['id']}", {"status": "notified", "notified_date": "2026-04-19", "contact": None, "note": None}, expect=400)
    call("PUT", f"/lots/recalls/{rid}/customers/{c1['id']}", {"status": "closed", "notified_date": None, "contact": None, "note": None}, expect=400)
    call("PUT", f"/lots/recalls/{rid}/customers/{c1['id']}", {"status": "notified", "notified_date": "2026-04-21", "contact": "Anh A 0909", "note": None})
    todo = call("GET", "/todo")
    keys = {x["key"] for x in (todo["items"] if isinstance(todo, dict) else todo)}
    check("lot-recalls" in keys, "việc cần làm: hồ sơ thu hồi còn khách chưa xong")
    r = call("POST", f"/lots/recalls/{rid}/close", {"closed_date": "2026-04-30", "note": "Xong", "release": False}, expect=400)
    check("khách hàng" in err(r), "đóng hồ sơ khi còn khách chưa xong → chặn")
    for c in d["customers"]:
        if c["partner_code"] == "KH02":
            call("PUT", f"/lots/recalls/{rid}/customers/{c['id']}", {"status": "closed", "notified_date": None, "contact": None, "note": "Khach da dung het"})
        else:
            call("PUT", f"/lots/recalls/{rid}/customers/{c['id']}", {"status": "returned", "notified_date": "2026-04-21", "contact": None, "note": None})
    lst = call("GET", "/lots/recalls")
    check(lst[0]["progress"] == 100 and lst[0]["stock_left"] == 69, f"danh sách: tiến độ 100%, tồn lô còn trong phạm vi 52 + 17 = {lst[0]['stock_left']}")
    r = call("POST", f"/lots/recalls/{rid}/close", {"closed_date": "2026-04-30", "note": "Xong", "release": False}, expect=400)
    check("tồn kho" in err(r), f"còn tồn lô thu hồi, không chọn giải phóng → chặn ({err(r)[:100]})")
    call("POST", f"/lots/recalls/{rid}/close", {"closed_date": "2026-04-19", "note": "Xong", "release": True}, expect=400)
    call("DELETE", f"/lots/recalls/{rid}", expect=409)
    call("POST", f"/lots/recalls/{rid}/close", {"closed_date": "2026-04-30", "note": "Danh gia lai dat, giai phong", "release": True})
    tv("HD", "2026-05-02", P["KH01"], [dict(item=M, qty=1, price=20000, src=L1)])                       # đóng hồ sơ → hết chặn
    call("PUT", f"/lots/recalls/{rid}/customers/{c1['id']}", {"status": "pending", "notified_date": None, "contact": None, "note": None}, expect=409)
    call("POST", f"/lots/recalls/{rid}/reopen")
    tv("HD", "2026-05-03", P["KH01"], [dict(item=M, qty=1, price=20000, src=L1)], expect=409)
    call("POST", f"/lots/recalls/{rid}/close", {"closed_date": "2026-05-04", "note": "Dong lai", "release": True})
    # hồ sơ không chặn lô; xoá hồ sơ chưa ghi nhận tiến độ
    r2 = call("POST", "/lots/recalls", dict(rc, item_id=LK, lot="LK-1", recall_date="2026-05-05", block_lots=False))
    tv("XK", "2026-05-06", None, [dict(item=LK, qty=1, src=line(mlk))], header="621")
    call("DELETE", f"/lots/recalls/{r2['id']}", expect=204)
    # hồ sơ mở để màn hình xem
    r3 = call("POST", "/lots/recalls", dict(rc, item_id=TP, lot="TP-B", recall_date="2026-05-10", reason="Bao bi loi"))
    st["rid3"] = r3["id"]; save()

    # ---- nhập Excel: cột Theo dõi lô
    res = call("POST", "/import/items?apply=true&replace=false",
               files=("items.xlsx", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Theo dõi lô"], [["XL1", "Hang Excel", "Cái", "hàng hoá", "x"]]),
                      "application/octet-stream"))
    check(sql(f"select track_lot from items where company_id = {cid} and code = 'XL1'") == "t", f"nhập Excel cột Theo dõi lô ({err(res)[:160]})")
    res = call("POST", "/import/items?apply=true&replace=false",
               files=("items.xlsx", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Theo dõi lô"], [["N", "Bao bi thuong", "Kg", "nguyên vật liệu", "x"]]),
                      "application/octet-stream"))
    check(sql(f"select track_lot from items where company_id = {cid} and code = 'N'") == "f", "nhập Excel: bật theo dõi lô cho hàng đã phát sinh → lỗi dòng")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from lot_recalls where company_id = {cid}; delete from lot_no_counters where company_id = {cid}; "
                  f"delete from period_jobs where company_id = {cid}; delete from costing_elements where company_id = {cid}; "
                  f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from production_orders where company_id = {cid}; delete from item_openings where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
