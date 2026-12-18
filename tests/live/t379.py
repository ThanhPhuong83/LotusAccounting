import datetime, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông QUẢN LÝ KHO THEO VIỆC đợt 2 (docs/DE_XUAT_WMS.md, migration 308): vị trí chờ giao / cấp ra chuyền, chứng từ khi giao đơn bán → nguồn cần soạn (đơn bán theo ngày giao)
# → phiếu soạn (ô soạn lẻ trước, lô hạn dùng sớm trước, bỏ lô hết hạn khi bán) → máy cầm tay: thứ tự đi, quét vị trí / hàng / lô / serial, lấy một phần, báo thiếu → ô khác,
# gửi lại không ghi hai lần → đóng thùng → giao: hoá đơn bán nháp theo số thực soạn (vị trí chờ giao, lô, serial) → văn phòng ghi sổ → đơn xong
# → kho chọn phiếu giao hàng: đợt soạn hai phiếu, giao thiếu, phiếu xuất giao hàng ghi sổ, phần thiếu còn trên đơn → lô khách yêu cầu → huỷ việc đã lấy, huỷ phiếu
# → cấp vật tư lệnh sản xuất theo lời gọi của trạm (vị trí cấp ra chuyền, phiếu xuất 621, lời gọi xong) → lệnh điều chuyển giữa nhà máy (phiếu chuyển sang hàng đi đường).
# Chạy: python tests/live/t379.py run | clean. Đơn vị T379.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state379.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TOKEN = {"t": None}
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-At", "-q"], input=q, capture_output=True, text=True, encoding="utf-8",
                       env={**os.environ, "PGCLIENTENCODING": "UTF8"})
    return (r.stdout + r.stderr).strip()


def raw(method, path, body=None, headers=None):
    data, hd = None, dict(headers or H)
    if body is not None:
        data = json.dumps(body).encode()
        hd["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=hd, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), r.headers.get("Content-Type")
    except urllib.error.HTTPError as e:
        return e.code, e.read(), None


def call(method, path, body=None, expect=200, dev=False):
    code, b, _ = raw(method, path, body, {"X-Wms-Token": TOKEN["t"] or ""} if dev else None)
    txt = b.decode("utf-8", "replace")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


D = lambda method, path, body=None, expect=200: call(method, "/wms-device" + path, body, expect, dev=True)


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


N = lambda v: round(float(v or 0), 3)
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T379", "name": "Đơn vị thử soạn hàng", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    WH = lambda c, n: call("POST", "/warehouses", {"code": c, "name": n, "address": None, "is_active": True})["id"]
    k1, k2, t1 = WH("K1", "Kho chính"), WH("K2", "Kho nhà máy 2"), WH("T1", "Kho thành phẩm")
    BIN = lambda code: call("POST", "/warehouse-bins", {"warehouse_id": k1, "code": code, "name": f"Ke {code}", "note": None, "is_active": True, "capacity": None, "capacity_block": False})["id"]
    nhan, a01, a02, b01, gh1, line1 = BIN("NHAN"), BIN("A01"), BIN("A02"), BIN("B01"), BIN("GH1"), BIN("LINE1")
    I = lambda c, n, t="goods", **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    oc, sua, may = I("OC", "Ốc vít"), I("SUA", "Sữa hộp", track_lot=True, track_expiry=True), I("MAY", "Máy khoan", track_serial=True)
    thep, ban = I("THEP", "Thép tấm", "material"), I("BAN", "Bàn", "finished")
    P = lambda c, n, cus, sup: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": cus, "is_supplier": sup, "is_employee": False, "is_active": True})["id"]
    ncc, kh = P("NCC", "Nhà cung cấp", False, True), P("KH", "Khách hàng An Phú", True, False)

    def tv(t, lines, partner, post=True, header=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": DD(-5), "posting_date": DD(-5), "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} thử", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": DD(-5), "due_date": None,
             "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "cost_method": None, "costs": None,
             "lines": [dict({"warehouse_id": k1, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                             "order_line_id": None, "vat_rate": 10, "unit_price": 10000}, **l) for l in lines]}
        return call("POST", "/trade-vouchers", b)["id"]

    # Tồn có vị trí: OC 20 ở A01 (soạn lẻ), 100 ở A02, 5 ở B01; SUA lô L1 (hạn xa) 30 + L2 (hạn gần) 20 ở A02, L0 đã hết hạn 10 ở B01; MAY 3 serial ở A02; THEP 50 ở A02.
    tv("MH", [{"item_id": oc, "quantity": 20, "bin_id": a01}, {"item_id": oc, "quantity": 100, "bin_id": a02}, {"item_id": oc, "quantity": 5, "bin_id": b01},
              {"item_id": sua, "quantity": 30, "bin_id": a02, "lot_no": "L1", "expiry_date": "2027-06-30"},
              {"item_id": sua, "quantity": 20, "bin_id": a02, "lot_no": "L2", "expiry_date": "2027-01-31"},
              {"item_id": sua, "quantity": 10, "bin_id": b01, "lot_no": "L0", "expiry_date": "2026-12-01"},
              {"item_id": may, "quantity": 3, "bin_id": a02, "serials": ["S1", "S2", "S3"]}, {"item_id": thep, "quantity": 50, "bin_id": a02}], ncc)
    SOL = lambda item, q, price=50000: {"item_id": item, "quantity": q, "unit_price": price, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": k1}
    SO = lambda no, n, *lines: call("POST", "/orders", {"kind": "SO", "order_no": no, "order_date": DD(0), "delivery_date": DD(n), "partner_id": kh, "description": None, "status": "open",
                                                        "valid_until": None, "lines": list(lines)})["id"]
    so2 = SO("DB02", 3, SOL(oc, 15))
    so1 = SO("DB01", 1, SOL(oc, 30), SOL(sua, 25, 30000), SOL(may, 2, 2000000))
    st.update(k1=k1); save()

    # ---------------- thiết lập kho: khu, vị trí chờ giao / cấp ra chuyền
    Z = lambda code, kind: call("POST", "/wms/zones", {"warehouse_id": k1, "code": code, "name": "Khu " + code, "kind": kind})["id"]
    znh, zsl, zct, zgh = Z("NH", "receiving"), Z("SL", "picking"), Z("CT", "storage"), Z("GH", "shipping")
    call("PUT", "/wms/bins", {"warehouse_id": k1, "bins": [{"id": nhan, "zone_id": znh, "walk_seq": 0}, {"id": a01, "zone_id": zsl, "walk_seq": 30}, {"id": a02, "zone_id": zct, "walk_seq": 10},
                                                       {"id": b01, "zone_id": zct, "walk_seq": 20}, {"id": gh1, "zone_id": zgh, "walk_seq": 50}, {"id": line1, "zone_id": zgh, "walk_seq": 60}]})
    WS = lambda e=200, **k: call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": nhan, "putaway_rules": None, **k}, expect=e)
    WS(400, shipping_bin_id=a02)                  # khu cất trữ
    WS(400, shipping_bin_id=nhan)                 # trùng vị trí nhận
    WS(400, shipping_bin_id=gh1, ship_doc="abc")
    WS()
    call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so1}, expect=400)   # chưa có vị trí chờ giao
    WS(shipping_bin_id=gh1, line_bin_id=line1, ship_doc="invoice")
    w = next(x for x in call("GET", "/wms/warehouses") if x["id"] == k1)
    check((w["shipping_bin_code"], w["line_bin_code"], w["ship_doc"]) == ("GH1", "LINE1", "invoice"), "kho K1: chờ giao GH1, cấp ra chuyền LINE1, giao đơn bán lập hoá đơn")

    # ---------------- nguồn cần soạn
    src = call("GET", f"/wms/pick-sources?warehouseId={k1}")
    check([s["no"] for s in src["sales"]] == ["DB01", "DB02"] and N(src["sales"][0]["remaining"]) == 57, f"đơn bán còn phải soạn theo ngày giao: {[s['no'] for s in src['sales']]}")
    lines = call("GET", f"/wms/pick-sources/lines?warehouseId={k1}&kind=sale&sourceId={so1}")
    ol = {l["item_code"]: l["order_line_id"] for l in lines}
    call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so1, "lines": [{"order_line_id": ol["OC"], "quantity": 31}]}, expect=400)   # vượt đơn
    call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "transfer", "source_id": so1}, expect=404)

    # ---------------- phiếu soạn đơn DB01
    p1 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so1})
    d1 = call("GET", f"/wms/picks/{p1['id']}")
    tk = sorted((t["item_code"], t["from_bin_code"], t["suggested_lot"], N(t["quantity"])) for t in d1["tasks"])
    check(tk == [("MAY", "A02", None, 2), ("OC", "A01", None, 20), ("OC", "A02", None, 10), ("SUA", "A02", "L1", 5), ("SUA", "A02", "L2", 20)],
          f"việc soạn: ô soạn lẻ trước, lô hạn gần trước, bỏ lô hết hạn: {tk}")
    check(d1["pick"]["due_date"][:10] == DD(1) and d1["pick"]["status"] == "open", "phiếu soạn theo ngày giao của đơn")
    call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so1}, expect=400)   # đã soạn hết
    check([s["no"] for s in call("GET", f"/wms/pick-sources?warehouseId={k1}")["sales"]] == ["DB02"], "đơn đã lập phiếu soạn hết: không còn trong nguồn")

    dev = call("POST", "/wms/devices", {"code": "M1", "name": "Máy quét 1", "warehouse_id": k1, "is_active": True}); TOKEN["t"] = dev["token"]
    call("POST", "/wms/workers", {"code": "NV01", "name": "Lê Thủ Kho", "team": "Kho", "pin": "1234", "is_active": True, "badge_no": None, "is_leader": False})
    D("POST", "/login", {"code": "NV01", "pin": "1234"})
    lst = D("GET", "/picks"); check([p["pick_no"] for p in lst["picks"]] == [p1["pick_no"]] and D("GET", "/me")["open_picks"] == 1, "máy thấy phiếu soạn của kho")
    route = D("GET", f"/pick-route?pickId={p1['id']}")
    check([(r["from_bin_code"], r["item_code"]) for r in route][-1] == ("A01", "OC") and route[0]["from_bin_code"] == "A02" and route[0]["destination"] == "Khách hàng An Phú",
          f"thứ tự đi theo vị trí: {[(r['from_bin_code'], r['item_code']) for r in route]}")
    T = {(r["item_code"], r["from_bin_code"], r["suggested_lot"]): r["id"] for r in route}
    C = lambda tid, bin, code, q, lot=None, ser=None, expect=200, cl=None: D("POST", f"/pick-tasks/{tid}/confirm", {"client_id": cl or str(uuid.uuid4()), "bin": bin, "code": code,
                                                                                                                  "lot_no": lot, "quantity": q, "serials": ser}, expect=expect)
    C(T["OC", "A01", None], "LOC:A01", "SUA", 20, expect=400)        # sai hàng
    C(T["OC", "A01", None], "LOC:GH1", "OC", 20, expect=400)         # khu giao hàng
    C(T["OC", "A01", None], "LOC:A01", "OC", 21, expect=400)         # vượt số của việc
    cl = str(uuid.uuid4()); r = C(T["OC", "A01", None], "LOC:A01", "ITEM:OC", 20, cl=cl); r2 = C(T["OC", "A01", None], "LOC:A01", "ITEM:OC", 20, cl=cl)
    check(r["move_no"] and r2.get("repeated") and not r["off_bin"], "lấy 20 OC ở A01 → phiếu điều chuyển vị trí; gửi lại không ghi hai lần")
    r = C(T["OC", "A02", None], "LOC:A02", "OC", 6)
    rest = [t for t in D("GET", f"/pick-route?pickId={p1['id']}") if t["item_code"] == "OC"]
    check([(t["from_bin_code"], N(t["quantity"])) for t in rest] == [("A02", 4)], "lấy một phần: phần còn lại thành việc mới cùng vị trí")
    s = D("POST", f"/pick-tasks/{rest[0]['id']}/short", {"client_id": str(uuid.uuid4()), "note": "Kệ trống"})
    rest = [t for t in D("GET", f"/pick-route?pickId={p1['id']}") if t["item_code"] == "OC"]
    check(N(s["short_qty"]) == 0 and [(t["from_bin_code"], N(t["quantity"])) for t in rest] == [("B01", 4)], "báo thiếu ở A02 → tìm ô khác B01")
    C(rest[0]["id"], "LOC:B01", "OC", 4)
    C(T["SUA", "A02", "L2"], "LOC:A02", "SUA", 20, lot="L0", expect=400)      # lô hết hạn
    C(T["SUA", "A02", "L2"], "LOC:A02", "SUA", 20, expect=400)                # chưa nhập lô
    C(T["SUA", "A02", "L2"], "LOC:A02", "LOT:SUA|L2|2027-01-31", 20)
    r = C(T["SUA", "A02", "L1"], "LOC:A02", "SUA", 5, lot="l1"); check(r["lot_no"] == "L1" and not r["off_lot"], "quét lô (không phân biệt hoa thường) → lô L1")
    C(T["MAY", "A02", None], "LOC:A02", "MAY", 2, ser=["S1"], expect=400)
    C(T["MAY", "A02", None], "LOC:A02", "MAY", 2, ser=["S1", "S9"], expect=400)
    C(T["MAY", "A02", None], "LOC:A02", "MAY", 2, ser=["S1", "S2"])
    d1 = D("GET", f"/picks/{p1['id']}")
    check(d1["pick"]["status"] == "picked" and N(d1["pick"]["picked"]) == 57, "hết việc: phiếu soạn xong, đã lấy 57")
    bins = dict((r.split("|")[0], float(r.split("|")[1])) for r in sql(f"""
        with f as (select bin_id, item_id, qty_in - qty_out q from stock_entries where company_id = {cid} and bin_id is not null
                   union all select l.from_bin_id, l.item_id, -l.quantity from bin_move_lines l join bin_moves m on m.id = l.move_id where m.company_id = {cid} and l.from_bin_id is not null
                   union all select l.to_bin_id, l.item_id, l.quantity from bin_move_lines l join bin_moves m on m.id = l.move_id where m.company_id = {cid} and l.to_bin_id is not null)
        select b.code || '-' || i.code || '|' || sum(q) from f join warehouse_bins b on b.id = f.bin_id join items i on i.id = f.item_id group by b.code, i.code""").splitlines())
    check(bins.get("GH1-OC") == 30 and bins.get("GH1-SUA") == 25 and bins.get("A01-OC") == 0 and bins.get("B01-OC") == 1, f"hàng về vị trí chờ giao GH1: {bins}")

    # ---------------- đóng thùng
    k_1 = D("POST", f"/picks/{p1['id']}/packages", {"client_id": str(uuid.uuid4())}); k_2 = D("POST", f"/picks/{p1['id']}/packages", {"client_id": str(uuid.uuid4())})
    PK = lambda kid, code, q, lot=None, expect=200: D("POST", f"/packages/{kid}/lines", {"client_id": str(uuid.uuid4()), "code": code, "lot_no": lot, "quantity": q}, expect=expect)
    PK(k_1["id"], "OC", 30); PK(k_1["id"], "SUA", 20, "L2"); PK(k_2["id"], "SUA", 6, "L1", expect=400); PK(k_2["id"], "SUA", 5, "L1"); PK(k_2["id"], "MAY", 2); PK(k_2["id"], "OC", 1, expect=400)
    check([k["package_no"] for k in D("GET", f"/picks/{p1['id']}")["packages"]] == [1, 2], "đóng 2 thùng, không đóng quá số đã soạn")
    code, body, ctype = raw("GET", f"/wms/picks/{p1['id']}/packing.pdf"); check(code == 200 and body[:4] == b"%PDF", "in phiếu đóng gói")
    code, body, ctype = raw("GET", f"/wms/picks/{p1['id']}/box-labels.pdf?format=roll"); check(code == 200 and body[:4] == b"%PDF", "in nhãn thùng (cuộn)")

    # ---------------- giao: hoá đơn bán nháp theo số thực soạn
    cl = str(uuid.uuid4()); sh = D("POST", f"/picks/{p1['id']}/ship", {"client_id": cl}); sh2 = D("POST", f"/picks/{p1['id']}/ship", {"client_id": cl})
    check(sh["voucher_type"] == "HD" and not sh["posted"] and "nháp" in (sh["post_error"] or "") and sh2["repeated"] and sh2["voucher_id"] == sh["voucher_id"],
          f"giao → hoá đơn bán nháp {sh['voucher_no']}; gửi lại không lập hai lần")
    hd = sh["voucher_id"]
    rows = sql(f"""select i.code || '|' || t.quantity::float || '|' || coalesce(b.code, '') || '|' || coalesce(s.lot_no, o.lot_no, '') || '|' || t.unit_price::float || '|' || coalesce(t.order_line_id::text, '')
                   || '|' || (select count(*) from trade_line_serials x where x.trade_line_id = t.id)
                   from trade_lines t join items i on i.id = t.item_id left join warehouse_bins b on b.id = t.bin_id left join trade_lines s on s.id = t.source_line_id
                   left join item_openings o on o.id = t.source_opening_id where t.voucher_id = {hd} order by 1""").splitlines()
    check(rows == [f"MAY|2|GH1||2000000|{ol['MAY']}|2", f"OC|30|GH1||50000|{ol['OC']}|0", f"SUA|20|GH1|L2|30000|{ol['SUA']}|0", f"SUA|5|GH1|L1|30000|{ol['SUA']}|0"],
          f"hoá đơn: số thực soạn, vị trí GH1, lô, giá đơn, serial: {rows}")
    check(call("GET", f"/wms/picks/{p1['id']}")["pick"]["status"] == "shipped" and not any(s["no"] == "DB01" for s in call("GET", f"/wms/pick-sources?warehouseId={k1}")["sales"]),
          "phiếu đã giao; hoá đơn nháp vẫn giữ số của đơn")
    call("POST", f"/trade-vouchers/{hd}/post")
    check(sql(f"select status from orders where id = {so1}") == "done", "văn phòng ghi sổ hoá đơn → đơn DB01 xong")

    # ---------------- phiếu giao hàng, đợt soạn, giao thiếu
    WS(shipping_bin_id=gh1, line_bin_id=line1, ship_doc="delivery")
    so3 = SO("DB03", 2, SOL(sua, 5, 30000))
    ol3 = call("GET", f"/wms/pick-sources/lines?warehouseId={k1}&kind=sale&sourceId={so3}")[0]["order_line_id"]
    p3 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so3, "lines": [{"order_line_id": ol3, "quantity": 5, "lot_no": "L1"}]})
    t3 = call("GET", f"/wms/picks/{p3['id']}")["tasks"]; check([(t["suggested_lot"], N(t["quantity"])) for t in t3] == [("L1", 5)], "lô khách yêu cầu: chỉ gợi ý lô L1")
    C(t3[0]["id"], "LOC:A02", "SUA", 5, lot="L2", expect=400)
    p2 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so2})
    wv = call("POST", "/wms/waves", {"warehouse_id": k1, "pick_ids": [p2["id"], p3["id"]], "note": "Chuyến sáng", "worker_id": None})
    call("POST", "/wms/waves", {"warehouse_id": k1, "pick_ids": [p2["id"]], "note": None, "worker_id": None}, expect=400)
    route = D("GET", f"/pick-route?waveId={wv['id']}")
    check(sorted((r["pick_no"], r["item_code"], r["from_bin_code"], N(r["quantity"])) for r in route) == sorted([(p2["pick_no"], "OC", "A02", 15), (p3["pick_no"], "SUA", "A02", 5)]),
          f"đợt soạn {wv['wave_no']}: việc của hai phiếu theo thứ tự đi")
    C(t3[0]["id"], "LOC:A02", "SUA", 5, lot="L1")
    oc2 = next(r for r in route if r["item_code"] == "OC")
    C(oc2["id"], "LOC:A02", "OC", 12)
    rest = [t for t in D("GET", f"/pick-route?waveId={wv['id']}")]
    # Báo thiếu 3 còn lại: ô khác của OC chỉ còn B01 (1) → 1 sang B01, 2 giao thiếu.
    s = D("POST", f"/pick-tasks/{rest[0]['id']}/short", {"client_id": str(uuid.uuid4()), "note": None})
    check(N(s["short_qty"]) == 2 and N(s["reallocated"]) == 1, f"báo thiếu 3: 1 tìm được ở B01, 2 giao thiếu ({s})")
    rest = D("GET", f"/pick-route?waveId={wv['id']}"); C(rest[0]["id"], "LOC:B01", "OC", 1)
    sh = call("POST", f"/wms/picks/{p2['id']}/ship")
    check(sh["voucher_type"] == "XK" and sh["posted"], f"giao từ văn phòng → phiếu xuất giao hàng {sh['voucher_no']} đã ghi sổ")
    check(sql(f"select is_delivery || '|' || header_account from vouchers where id = {sh['voucher_id']}") == "true|157", "phiếu giao hàng Nợ 157")
    check(sql(f"select status from orders where id = {so2}") == "open", "giao thiếu: đơn DB02 còn mở")
    rem = call("GET", f"/wms/pick-sources/lines?warehouseId={k1}&kind=sale&sourceId={so2}")
    check(N(rem[0]["remaining"]) == 2, "phần giao thiếu (2) còn trên đơn để soạn sau")
    check(sql(f"select status from wms_waves where id = {wv['id']}") == "open", "đợt còn phiếu chưa giao: còn mở")
    D("POST", f"/picks/{p3['id']}/ship", {"client_id": str(uuid.uuid4())})
    check(sql(f"select status from wms_waves where id = {wv['id']}") == "done", "giao hết phiếu của đợt → đợt xong")

    # ---------------- huỷ việc đã lấy, huỷ phiếu
    p4 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so2})
    t4 = call("GET", f"/wms/picks/{p4['id']}")["tasks"]
    C(t4[0]["id"], t4[0]["from_bin_code"] and "LOC:" + t4[0]["from_bin_code"], "OC", N(t4[0]["quantity"]))
    call("POST", f"/wms/picks/{p4['id']}/cancel", expect=409)
    call("POST", f"/wms/pick-tasks/{t4[0]['id']}/undo")
    check(sql(f"select count(*) from bin_moves where company_id = {cid} and description like '%{p4['pick_no']}%'") == "0", "huỷ việc đã lấy: xoá phiếu điều chuyển vị trí")
    call("POST", f"/wms/picks/{p4['id']}/cancel")
    check(call("GET", f"/wms/picks/{p4['id']}")["pick"]["status"] == "cancelled", "huỷ phiếu soạn chưa lấy")

    # ---------------- cấp vật tư lệnh sản xuất theo lời gọi của trạm
    call("PUT", f"/boms/{ban}", {"lines": [{"material_id": thep, "quantity": 2, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1})
    mo = call("POST", "/production-orders", {"code": None, "order_date": DD(0), "due_date": DD(5), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": t1, "description": "Lô bàn",
                                             "lines": [{"id": None, "item_id": ban, "quantity": 10, "note": None}]})["id"]
    wc = call("POST", "/work-centers", {"code": "HAN", "name": "Tổ hàn", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0,
                                        "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    stn = sql(f"insert into shopfloor_stations(company_id, code, name, work_center_id, token_hash, token_hint, created_by) values ({cid}, 'TR1', 'Trạm hàn', {wc}, md5(random()::text), 'x', 1) returning id").splitlines()[0]
    an = sql(f"insert into shopfloor_andon(company_id, client_id, station_id, kind, note, called_at) values ({cid}, gen_random_uuid(), {stn}, 'material', 'Hết thép', now()) returning id").splitlines()[0]
    src = call("GET", f"/wms/pick-sources?warehouseId={k1}")
    check([(p["no"], N(p["remaining"])) for p in src["production"]] == [(sql(f"select code from production_orders where id = {mo}"), 20)] and [a["station_code"] for a in src["andon"]] == ["TR1"],
          f"nguồn: lệnh sản xuất còn 20 thép, lời gọi vật tư của trạm TR1 ({src['production']}, {src['andon']})")
    call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so2, "andon_id": int(an)}, expect=400)
    p5 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "production", "source_id": mo, "andon_id": int(an)})
    d5 = call("GET", f"/wms/picks/{p5['id']}")
    check(d5["pick"]["staging_bin_code"] == "LINE1" and d5["pick"]["station_code"] == "TR1" and sql(f"select accepted_at is not null from shopfloor_andon where id = {an}") == "t",
          "phiếu cấp vật tư: về vị trí cấp ra chuyền LINE1, nhận lời gọi của trạm")
    C(d5["tasks"][0]["id"], "LOC:A02", "THEP", 20)
    sh = D("POST", f"/picks/{p5['id']}/ship", {"client_id": str(uuid.uuid4())})
    check(sh["voucher_type"] == "XK" and sh["posted"] and sql(f"select header_account || '|' || production_order_id from vouchers where id = {sh['voucher_id']}") == f"621|{mo}",
          f"giao → phiếu xuất kho 621 theo lệnh {sh['voucher_no']} đã ghi sổ")
    check(sql(f"select done_at is not null from shopfloor_andon where id = {an}") == "t", "lời gọi vật tư của trạm xong")
    check(not call("GET", f"/wms/pick-sources?warehouseId={k1}")["production"], "lệnh đã cấp đủ: không còn trong nguồn")

    # ---------------- lệnh điều chuyển giữa nhà máy
    call("PUT", "/plants/settings", {"enabled": True, "costing": True})
    call("POST", "/plants", {"code": "NM2", "name": "Nhà máy 2", "address": None, "is_default": False, "is_active": True, "job_id": None, "material_warehouse_id": k2,
                             "finished_warehouse_id": None, "note": None, "warehouse_ids": [k2], "work_center_ids": []})
    tr = call("POST", "/plant-transfers", {"transfer_no": None, "order_date": DD(0), "ship_date": DD(0), "due_date": DD(2), "from_warehouse_id": k1, "to_warehouse_id": k2, "note": None,
                                           "lines": [{"item_id": oc, "quantity": 7}]})["id"]
    p6 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "transfer", "source_id": tr})
    t6 = call("GET", f"/wms/picks/{p6['id']}")["tasks"]; C(t6[0]["id"], "LOC:" + t6[0]["from_bin_code"], "OC", 7)
    sh = call("POST", f"/wms/picks/{p6['id']}/ship")
    h = call("GET", f"/plant-transfers/{tr}")
    check(sh["voucher_type"] == "CK" and sh["posted"] and [m["kind"] for m in h["moves"]] == ["ship"], f"giao → phiếu chuyển sang hàng đi đường {sh['voucher_no']}, một lần xuất của lệnh")
    check(not call("GET", f"/wms/pick-sources?warehouseId={k1}")["transfers"], "lệnh điều chuyển đã xuất đủ: không còn trong nguồn")
    hist = call("GET", f"/wms/picks?warehouseId={k1}&status=shipped")
    check(len(hist) == 5, f"danh sách phiếu đã giao: {len(hist)}")

    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T379'") or None
    if cid:
        pre = ("wms_picks", "wms_waves", "wms_tasks", "wms_receipts", "wms_devices", "wms_fixed_bins", "shopfloor_andon", "shopfloor_stations", "plant_transfers", "bin_moves", "vouchers",
               "production_orders", "orders", "boms", "work_centers")
        post = ("wms_zones", "warehouse_bins", "shopfloor_workers", "serials", "item_units", "items", "partners", "plants", "jobs", "warehouses", "audit_log")
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in pre)
                  + f"update warehouses set wms_receiving_bin_id = null, wms_shipping_bin_id = null, wms_line_bin_id = null, plant_id = null where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in post)
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T379'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
