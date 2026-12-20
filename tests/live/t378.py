import datetime, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông QUẢN LÝ KHO THEO VIỆC đợt 1 (docs/DE_XUAT_WMS.md, migration 307): thiết lập kho (khu, vị trí, thứ tự đi, ô cố định, vị trí nhận hàng), máy cầm tay (mã máy,
# nhân viên đăng nhập mã + PIN) → nhận hàng theo đơn mua (mã vạch, mã vạch thùng, nhãn GS1 có lô / hạn dùng, serial, chặn vượt đơn / hàng ngoài đơn, gửi lại không ghi hai lần)
# → Xong: hoá đơn mua nhận trước hoá đơn sau, ghi vào vị trí nhận, ghi sổ → việc cất có gợi ý (ô cố định → ô cùng hàng → ô trống) → cất một phần / sai khu / gửi lại
# → hàng phải kiểm chờ kiểm, kết luận rồi mới cất → đơn ngoại tệ để nháp → văn phòng: giao người, bỏ việc, huỷ cất, khoá sửa phiếu điều chuyển do máy lập, in nhãn.
# Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t378.py run | clean. Đơn vị T378.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state378.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TOKEN = {"t": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    # Gửi câu lệnh qua stdin: tham số dòng lệnh trên Windows bị đổi sang bảng mã ANSI, hỏng chữ có dấu.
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
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


def call(method, path, body=None, expect=200, dev=False):
    code, b = raw(method, path, body, {"X-Wms-Token": TOKEN["t"] or ""} if dev else None)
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


def gtin(body12):
    s = sum(int(c) * (3 if i % 2 == 0 else 1) for i, c in enumerate(reversed(body12)))
    return body12 + str((10 - s % 10) % 10)


N = lambda v: round(float(v or 0), 3)
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T378", "name": "Đơn vị thử kho theo việc", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    k2 = call("POST", "/warehouses", {"code": "K2", "name": "Kho 2", "address": None, "is_active": True})["id"]
    BIN = lambda wh, code, cap=None, block=False: call("POST", "/warehouse-bins", {"warehouse_id": wh, "code": code, "name": f"Ke {code}", "note": None, "is_active": True, "capacity": cap, "capacity_block": block})["id"]
    nhan, a01, a02, b01, qc1, gh1 = BIN(k1, "NHAN"), BIN(k1, "A01", 100, True), BIN(k1, "A02", 100, True), BIN(k1, "B01"), BIN(k1, "QC1"), BIN(k1, "GH1")
    G_OC, G_THUNG, G_SUA = gtin("893456700001"), gtin("893456700002"), gtin("893456700003")
    ITEM = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    oc = ITEM("OC", "Ốc vít", barcode=G_OC)
    sua = ITEM("SUA", "Sữa hộp", barcode=G_SUA, track_lot=True, track_expiry=True)
    may = ITEM("MAY", "Máy khoan", track_serial=True)
    kiem = ITEM("KIEM", "Linh kiện phải kiểm", qc_required=True)
    khac = ITEM("KHAC", "Hàng ngoài đơn")
    sql(f"insert into item_units(company_id, item_id, unit, factor, barcode) values ({cid}, {oc}, 'Thùng', 10, '{G_THUNG}')")
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp Ốc", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    L = lambda item, q, price=5000, wh=k1: {"item_id": item, "quantity": q, "unit_price": price, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": wh}
    po1 = call("POST", "/orders", {"kind": "PO", "order_no": "DM01", "order_date": "2026-12-01", "delivery_date": "2026-12-18", "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                   "lines": [L(oc, 60), L(oc, 40), L(sua, 50, 20000), L(may, 2, 3000000), L(kiem, 20, 1000)]})["id"]
    po2 = call("POST", "/orders", {"kind": "PO", "order_no": "DM02", "order_date": "2026-12-01", "delivery_date": "2026-12-18", "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                   "currency": "USD", "exchange_rate": 25000, "lines": [L(oc, 10, 2)]})["id"]
    st.update(po1=po1, po2=po2); save()

    # ---------------- thiết lập kho
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": None, "putaway_rules": "fixed,same,empty"}, expect=400)
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": BIN(k2, "X1"), "putaway_rules": None}, expect=400)
    Z = lambda code, kind: call("POST", "/wms/zones", {"warehouse_id": k1, "code": code, "name": "Khu " + code, "kind": kind})["id"]
    znh, zct, zqc, zgh = Z("NH", "receiving"), Z("CT", "storage"), Z("QC", "qc"), Z("GH", "shipping")
    call("POST", "/wms/zones", {"warehouse_id": k1, "code": "nh", "name": "Trùng", "kind": "storage"}, expect=409)
    call("POST", "/wms/zones", {"warehouse_id": k1, "code": "X", "name": "Sai loại", "kind": "abc"}, expect=400)
    call("PUT", "/wms/bins", {"warehouse_id": k1, "bins": [{"id": nhan, "zone_id": znh, "walk_seq": 0}, {"id": a01, "zone_id": zct, "walk_seq": 10}, {"id": a02, "zone_id": zct, "walk_seq": 20},
                                                       {"id": b01, "zone_id": zct, "walk_seq": 30}, {"id": qc1, "zone_id": zqc, "walk_seq": 40}, {"id": gh1, "zone_id": zgh, "walk_seq": 50}]})
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": a01, "putaway_rules": None}, expect=400)   # A01 ở khu cất trữ
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": nhan, "putaway_rules": "same, fixed ,empty"})
    w = next(x for x in call("GET", "/wms/warehouses") if x["id"] == k1)
    check(w["wms"] and w["receiving_bin_code"] == "NHAN" and w["putaway_rules"] == "same,fixed,empty", f"bật kho K1, vị trí nhận NHAN, quy tắc {w['putaway_rules']}")
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": nhan, "putaway_rules": "fixed,same,empty"})
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": nhan, "putaway_rules": "fixed,abc"}, expect=400)
    call("PUT", f"/wms/zones/{znh}", {"warehouse_id": k1, "code": "NH", "name": "Khu NH", "kind": "storage"}, expect=400)  # khu chứa vị trí nhận
    call("PUT", "/wms/bins", {"warehouse_id": k1, "bins": [{"id": nhan, "zone_id": zct, "walk_seq": 0}]}, expect=400)
    call("PUT", "/wms/fixed-bins", {"warehouse_id": k1, "item_id": oc, "bin_id": qc1, "min_qty": None, "max_qty": None}, expect=400)
    call("PUT", "/wms/fixed-bins", {"warehouse_id": k1, "item_id": oc, "bin_id": a02, "min_qty": 50, "max_qty": 10}, expect=400)
    call("PUT", "/wms/fixed-bins", {"warehouse_id": k1, "item_id": oc, "bin_id": a02, "min_qty": 10, "max_qty": 100})
    check(len(call("GET", f"/wms/fixed-bins?warehouseId={k1}")) == 1, "ô cố định OC → A02")

    dev = call("POST", "/wms/devices", {"code": "M1", "name": "Máy quét 1", "warehouse_id": k1, "is_active": True})
    TOKEN["t"] = dev["token"]; check(bool(dev["token"]), "cấp mã máy M1")
    wk = call("POST", "/wms/workers", {"code": "NV01", "name": "Lê Thủ Kho", "team": "Kho", "pin": "1234", "is_active": True, "badge_no": None, "is_leader": False})

    # ---------------- máy cầm tay: đăng nhập
    TOKEN["t"] = "sai"; D("GET", "/me", expect=401); TOKEN["t"] = dev["token"]
    me = D("GET", "/me"); check(me["warehouse"]["code"] == "K1" and me["worker"] is None and me["receiving_bin"] == "NHAN", "máy gắn kho K1, chưa ai đăng nhập")
    D("POST", "/receipts", {"client_id": str(uuid.uuid4()), "order_id": po1}, expect=403)
    D("POST", "/login", {"code": "NV01", "pin": "9999"}, expect=401)
    D("POST", "/login", {"code": "NV01", "pin": "1234"})
    check(D("GET", "/me")["worker"]["code"] == "NV01", "nhân viên NV01 đăng nhập máy")
    orders = {o["order_no"]: o for o in D("GET", "/orders")}
    check(set(orders) == {"DM01", "DM02"} and N(orders["DM01"]["remaining"]) == 172 and orders["DM01"]["blocked"] is None, f"đơn còn phải nhận: {sorted(orders)}")

    # ---------------- nhận hàng theo đơn DM01
    cid1 = str(uuid.uuid4())
    rid = D("POST", "/receipts", {"client_id": cid1, "order_id": po1})["id"]
    check(D("POST", "/receipts", {"client_id": str(uuid.uuid4()), "order_id": po1})["id"] == rid, "bắt đầu lại đơn đang nhận: dùng phiếu đang mở")
    RL = lambda code, q=None, lot=None, exp=None, ser=None, expect=200, cl=None: D("POST", f"/receipts/{rid}/lines", {"client_id": cl or str(uuid.uuid4()), "code": code, "quantity": q, "lot_no": lot,
                                                                                                                       "expiry_date": exp, "serials": ser}, expect=expect)
    RL(G_OC, 30)
    dup = str(uuid.uuid4()); RL(G_THUNG, 3, cl=dup); r = RL(G_THUNG, 3, cl=dup)
    here = {x["item_code"]: x for x in r["items"]}
    check(N(here["OC"]["here"]) == 60 and any(l["uom"] == "Thùng" and N(l["uom_qty"]) == 3 and N(l["quantity"]) == 30 for l in r["lines"]), "quét mã thùng 3 thùng = 30 cái; gửi lại cùng client_id không ghi hai lần")
    RL("(01)" + G_SUA.zfill(14) + "(17)271231(10)L01", 50)
    r = D("GET", f"/receipts/{rid}")
    l = next(x for x in r["lines"] if x["item_code"] == "SUA")
    check(l["lot_no"] == "L01" and l["expiry_date"][:10] == "2027-12-31", "nhãn GS1 điền lô L01, hạn dùng 31/12/2027")
    RL("SUA", 1, expect=400)                                       # thiếu hạn dùng
    RL("MAY", 2, ser=["S1"], expect=400)                           # thiếu serial
    RL("MAY", 2, ser=["S1", "s1"], expect=400)                     # trùng serial
    RL("MAY", 2, ser=["S1", "S2"])
    RL("KHAC", 1, expect=400)                                      # không có trên đơn
    RL(G_OC, 41, expect=400)                                       # 60 + 41 > 100
    RL("ITEM:KIEM", 20)
    RL("LOC:A01", 1, expect=400)                                   # mã vị trí
    RL(G_OC, 5); r = D("GET", f"/receipts/{rid}")
    last = next(x for x in r["lines"] if x["item_code"] == "OC" and N(x["quantity"]) == 5)
    r = D("POST", f"/receipts/{rid}/remove", {"line_id": last["id"]})
    check(N({x["item_code"]: x for x in r["items"]}["OC"]["here"]) == 60, "xoá dòng quét thừa")
    sc = D("POST", "/scan", {"code": "LOC:A02"}); check(sc["kind"] == "bin" and sc["zone_kind"] == "storage", "tra mã vị trí A02")
    sc = D("POST", "/scan", {"code": G_THUNG}); check(sc["kind"] == "item" and sc["uom"] == "Thùng" and N(sc["factor"]) == 10, "tra mã vạch thùng")

    fin = D("POST", f"/receipts/{rid}/finish", {"client_id": str(uuid.uuid4())})
    check(fin["posted"] and fin["post_error"] is None, f"xong phiếu {fin['receipt_no']}: chứng từ {fin['voucher_no']} đã ghi sổ")
    vid = fin["voucher_id"]; st["vid"] = vid; save()
    check(sql(f"select voucher_type || '|' || invoice_later || '|' || status from vouchers where id = {vid}") == "MH|true|posted", "hoá đơn mua hàng nhận trước, hoá đơn sau")
    rows = sql(f"select string_agg(i.code || ':' || t.quantity::numeric(18,0) || ':' || coalesce(t.lot_no, '') || ':' || b.code || ':' || t.order_line_id::text, ',' order by t.line_no) from trade_lines t join items i on i.id = t.item_id join warehouse_bins b on b.id = t.bin_id where t.voucher_id = {vid}")
    check(rows.count("NHAN") == 4 and ":L01:" in rows, f"4 dòng chứng từ (2 lần quét OC gộp), ghi vị trí NHAN, gắn dòng đơn: {rows}")
    oc_split = sql(f"select string_agg(t.quantity::numeric(18,0)::text, ',' order by t.line_no) from trade_lines t where t.voucher_id = {vid} and t.item_id = {oc}")
    check(oc_split == "60", f"OC 60 vào dòng đơn đầu (60): {oc_split}")
    check(sql(f"select string_agg(s.serial_no, ',' order by s.serial_no) from trade_line_serials x join serials s on s.id = x.serial_id join trade_lines t on t.id = x.trade_line_id where t.voucher_id = {vid}") == "S1,S2", "serial S1, S2 theo chứng từ")
    D("POST", f"/receipts/{rid}/finish", {"client_id": str(uuid.uuid4())})
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "1", "bấm Xong lần nữa không lập thêm chứng từ")
    check(N(next(o for o in D("GET", "/orders") if o["order_no"] == "DM01")["remaining"]) == 40, "đơn DM01 còn 40 (OC dòng 2)")

    # ---------------- việc cất
    tasks = {t["item_code"]: t for t in D("GET", "/tasks")}
    check(set(tasks) == {"OC", "SUA", "MAY", "KIEM"}, f"việc cất: {sorted(tasks)}")
    check(tasks["OC"]["suggested_bin_code"] == "A02" and N(tasks["OC"]["quantity"]) == 60, "OC gợi ý ô cố định A02")
    check(tasks["KIEM"]["status"] == "waiting_qc" and tasks["KIEM"]["suggested_bin_code"] is None, "KIEM chờ kiểm, chưa gợi ý")
    check(tasks["SUA"]["suggested_bin_code"] == "A01", f"SUA gợi ý ô trống đầu tiên theo thứ tự đi: {tasks['SUA']['suggested_bin_code']}")
    check(tasks["MAY"]["suggested_bin_code"] == "B01", f"MAY: A01 đã gợi ý cho SUA (còn 50 chỗ nhưng ô trống) → B01: {tasks['MAY']['suggested_bin_code']}")
    T = lambda t, binc, q, expect=200, cl=None: D("POST", f"/tasks/{t['id']}/done", {"client_id": cl or str(uuid.uuid4()), "bin": binc, "quantity": q, "suggested_bin_id": t["suggested_bin_id"]}, expect=expect)
    T(tasks["OC"], "LOC:GH1", 10, expect=400)                      # khu giao hàng
    T(tasks["OC"], "NHAN", 10, expect=400)                         # cùng vị trí
    T(tasks["OC"], "A02", 61, expect=400)                          # quá số
    T(tasks["KIEM"], "B01", 5, expect=409)                         # chờ kiểm
    pc = str(uuid.uuid4())
    p1 = T(tasks["OC"], "LOC:A02", 40, cl=pc); p1b = T(tasks["OC"], "LOC:A02", 40, cl=pc)
    check(p1["move_no"] and p1b.get("repeated") and not p1["off_suggestion"], f"cất 40 OC vào A02, phiếu {p1['move_no']}; gửi lại không ghi hai lần")
    stock = lambda item, b: N(sql(f"select coalesce(sum(case when l.to_bin_id = {b} then l.quantity else 0 end) - sum(case when l.from_bin_id = {b} then l.quantity else 0 end), 0) from bin_move_lines l join bin_moves m on m.id = l.move_id where m.company_id = {cid} and l.item_id = {item}"))
    check(stock(oc, a02) == 40 and stock(oc, nhan) == -40, "phiếu điều chuyển: NHAN → A02 40")
    tasks = {t["item_code"]: t for t in D("GET", "/tasks")}
    check(N(tasks["OC"]["quantity"]) == 20 and tasks["OC"]["suggested_bin_code"] == "A02", "còn việc cất 20 OC, vẫn gợi ý A02 (còn 60 chỗ)")
    T(tasks["SUA"], "A01", 50)
    p3 = T(tasks["MAY"], "A02", 2); check(p3["off_suggestion"], "MAY cất khác gợi ý (A02) được ghi nhận")
    T(tasks["OC"], "A02", 20)
    tasks = {t["item_code"]: t for t in D("GET", "/tasks")}
    check(set(tasks) == {"KIEM"}, f"còn việc chờ kiểm: {sorted(tasks)}")
    # A01 chặn sức chứa: chỉ còn 50 chỗ
    move = sql(f"select bin_move_id from wms_tasks where company_id = {cid} and status = 'done' and item_id = {oc} order by id limit 1")
    call("PUT", f"/bin-moves/{move}", {"move_no": None, "move_date": "2026-12-18", "warehouse_id": k1, "description": "sửa", "lines": []}, expect=409)
    call("DELETE", f"/bin-moves/{move}", expect=409)

    # ---------------- kiểm chất lượng → việc cất
    insp = call("GET", "/qc/inspections?status=pending")
    insp = next(x for x in insp if x["item_code"] == "KIEM")
    call("POST", f"/qc/inspections/{insp['id']}/decide", {"accepted_qty": 15, "rejected_qty": 5, "decided_date": datetime.date.today().isoformat(), "reject_reason": "Xước", "rejected_serials": None})
    tasks = {t["item_code"]: t for t in D("GET", "/tasks")}
    check(tasks.get("KIEM", {}).get("status") == "open" and N(tasks["KIEM"]["quantity"]) == 15, "kết luận kiểm: 15 đạt thành việc cất")

    # ---------------- văn phòng: giao người, bỏ việc, huỷ cất
    t_k = tasks["KIEM"]
    call("PUT", f"/wms/tasks/{t_k['id']}/assign", {"worker_id": int(sql(f"select id from shopfloor_workers where company_id = {cid} and code = 'NV01'"))})
    check("KIEM" in {t["item_code"] for t in D("GET", "/tasks")}, "việc giao NV01: máy của NV01 thấy")
    call("POST", "/wms/workers", {"code": "NV02", "name": "Người khác", "team": "Kho", "pin": "5678", "is_active": True, "badge_no": None, "is_leader": False})
    call("PUT", f"/wms/tasks/{t_k['id']}/assign", {"worker_id": int(sql(f"select id from shopfloor_workers where company_id = {cid} and code = 'NV02'"))})
    check("KIEM" not in {t["item_code"] for t in D("GET", "/tasks")}, "việc giao người khác: máy của NV01 không thấy")
    call("POST", f"/wms/tasks/{t_k['id']}/skip", {"note": None}, expect=400)
    call("POST", f"/wms/tasks/{t_k['id']}/skip", {"note": "Để lại khu nhận, chờ trả NCC"})
    off = call("GET", f"/wms/tasks?warehouseId={k1}")
    check(not off, f"không còn việc mở: {len(off)}")
    hist = call("GET", f"/wms/tasks?warehouseId={k1}&status=done&from=2026-01-01&to=2027-12-31")
    check(len(hist) == 4, f"lịch sử đã cất: {len(hist)} việc")
    first = next(x for x in hist if x["item_code"] == "OC" and N(x["quantity"]) == 40)
    call("POST", f"/wms/tasks/{first['id']}/undo")
    check(stock(oc, a02) == 20 and stock(oc, nhan) == -20, "huỷ cất 40 OC: xoá phiếu điều chuyển, A02 còn 20")
    tasks = {t["item_code"]: t for t in D("GET", "/tasks")}
    check(N(tasks.get("OC", {}).get("quantity")) == 40 and tasks["OC"]["status"] == "open", "việc cất 40 OC mở lại")
    T(tasks["OC"], "B01", 40)
    sk = call("GET", f"/wms/tasks?warehouseId={k1}&status=cancelled&from=2026-01-01&to=2027-12-31")
    call("POST", f"/wms/tasks/{sk[0]['id']}/undo")
    check(any(t["item_code"] == "KIEM" for t in call("GET", f"/wms/tasks?warehouseId={k1}")), "mở lại việc đã bỏ")
    call("PUT", f"/wms/tasks/{t_k['id']}/assign", {"worker_id": None})
    check("KIEM" in {t["item_code"] for t in D("GET", "/tasks")}, "bỏ giao người: máy nào trong kho cũng thấy")
    call("PUT", f"/wms/warehouses/{k1}", {"wms": False, "receiving_bin_id": nhan, "putaway_rules": None}, expect=409)

    # ---------------- đơn ngoại tệ: chứng từ nháp, chưa sinh việc cất
    rid2 = D("POST", "/receipts", {"client_id": str(uuid.uuid4()), "order_id": po2})["id"]
    D("POST", f"/receipts/{rid2}/lines", {"client_id": str(uuid.uuid4()), "code": "OC", "quantity": 10, "lot_no": None, "expiry_date": None, "serials": None})
    fin2 = D("POST", f"/receipts/{rid2}/finish", {"client_id": str(uuid.uuid4())})
    check(not fin2["posted"] and "USD" in (fin2["post_error"] or ""), f"đơn USD: chứng từ nháp {fin2['voucher_no']} — {fin2['post_error']}")
    check(sql(f"select status || '|' || currency from vouchers where id = {fin2['voucher_id']}") == "draft|USD", "chứng từ nháp theo USD của đơn")
    check(not any(t["receipt_no"] == fin2["receipt_no"] for t in D("GET", "/tasks")), "nháp chưa ghi sổ: chưa có việc cất")
    rec = {x["receipt_no"]: x for x in call("GET", "/wms/receipts?from=2026-01-01&to=2027-12-31")}
    check(rec[fin2["receipt_no"]]["voucher_status"] == "draft" and rec[fin["receipt_no"]]["voucher_status"] == "posted", "màn phiếu nhận: trạng thái chứng từ")
    check(len(call("GET", f"/wms/receipts/{rid}")["lines"]) == 5, "chi tiết phiếu nhận: 5 dòng quét (dòng thừa đã xoá)")

    # ---------------- huỷ phiếu đang mở, đổi kho / tắt máy
    rid3 = D("POST", "/receipts", {"client_id": str(uuid.uuid4()), "order_id": po1})["id"]
    call("POST", f"/wms/receipts/{rid3}/cancel"); call("POST", f"/wms/receipts/{rid3}/cancel", expect=409)

    # ---------------- nhãn
    for q, name in ((f"kind=bin&warehouseId={k1}", "vị trí"), (f"kind=item&ids={oc},{may}&format=roll", "mặt hàng (cuộn)"), (f"kind=lot&receiptId={rid}", "lô GS1-128")):
        code, b = raw("GET", "/wms/labels.pdf?" + q)
        check(code == 200 and b[:4] == b"%PDF", f"in nhãn {name}: {code}, {len(b)} byte")
    code, _ = raw("GET", f"/wms/labels.pdf?kind=lot&receiptId={rid2}")
    check(code == 400, "phiếu không có lô: không có nhãn để in")

    # ---------------- máy: cấp lại mã, ngừng dùng
    D("POST", "/logout", {})
    check(D("GET", "/me")["worker"] is None, "đăng xuất")
    old = TOKEN["t"]; TOKEN["t"] = call("POST", f"/wms/devices/{dev['id']}/token")["token"]
    D("GET", "/me"); TOKEN["t"] = old; D("GET", "/me", expect=401)
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: " + " | ".join(bad))

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("wms_tasks", "wms_receipts", "wms_devices", "wms_fixed_bins", "qc_inspections", "bin_moves", "vouchers", "orders"))
                  + f"update warehouses set wms_receiving_bin_id = null where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("wms_zones", "warehouse_bins", "shopfloor_workers", "serials", "item_units", "items", "partners", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T378'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
