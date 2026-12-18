import datetime, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông QUẢN LÝ KHO THEO VIỆC đợt 3 (docs/DE_XUAT_WMS.md, migration 309): ô cố định có tối thiểu / tối đa → việc bổ sung tự lập (ô khu cất trữ, ô một mình đủ số trước)
# → máy cầm tay chuyển (quét ô lấy, hàng, lô, ô đích; chuyển một phần) → soạn hàng tránh hàng đã giữ cho bổ sung → báo thiếu ở ô cố định → bổ sung ngay → báo thiếu khi bổ sung
# → bỏ ô đó tới khi ô được đếm lại → đếm trên máy (biên bản kiểm kê theo vị trí, đếm mù, lô, serial, xong ô ghi 0, ô đã xong không quét thêm, đếm luân phiên chỉ mặt hàng của biên bản)
# → văn phòng cho đếm lại ô → huỷ đã chuyển / bỏ việc bổ sung → năng suất theo nhân viên, bảng điều hành kho.
# Chạy: python tests/live/t380.py run | clean. Đơn vị T380.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state380.json")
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
U = lambda: str(uuid.uuid4())
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T380", "name": "Đơn vị thử bổ sung, đếm kho", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    BIN = lambda code: call("POST", "/warehouse-bins", {"warehouse_id": k1, "code": code, "name": f"Ke {code}", "note": None, "is_active": True, "capacity": None, "capacity_block": False})["id"]
    nhan, s01, s02, a01, a02, b01, gh1 = BIN("NHAN"), BIN("S01"), BIN("S02"), BIN("A01"), BIN("A02"), BIN("B01"), BIN("GH1")
    I = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    oc, sua, may = I("OC", "Ốc vít"), I("SUA", "Sữa hộp", track_lot=True, track_expiry=True), I("MAY", "Máy khoan", track_serial=True)
    P = lambda c, n, cus, sup: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": cus, "is_supplier": sup, "is_employee": False, "is_active": True})["id"]
    ncc, kh = P("NCC", "Nhà cung cấp", False, True), P("KH", "Khách hàng Bình An", True, False)
    L = lambda **l: dict({"warehouse_id": k1, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                          "order_line_id": None, "vat_rate": 10, "unit_price": 10000}, **l)
    call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_no": None, "voucher_date": DD(-5), "posting_date": DD(-5), "partner_id": ncc, "partner_name": None,
                                     "partner_address": None, "contact_person": None, "description": "MH thử", "header_account": None, "invoice_series": None, "invoice_no": None,
                                     "invoice_date": DD(-5), "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                     "cost_method": None, "costs": None,
                                     "lines": [L(item_id=oc, quantity=6, bin_id=s01), L(item_id=oc, quantity=30, bin_id=a01), L(item_id=oc, quantity=100, bin_id=a02),
                                               L(item_id=sua, quantity=40, bin_id=a02, lot_no="L1", expiry_date="2027-06-30"),
                                               L(item_id=may, quantity=3, bin_id=a02, serials=["S1", "S2", "S3"])]})
    st.update(k1=k1); save()

    Z = lambda code, kind: call("POST", "/wms/zones", {"warehouse_id": k1, "code": code, "name": "Khu " + code, "kind": kind})["id"]
    znh, zsl, zct, zgh = Z("NH", "receiving"), Z("SL", "picking"), Z("CT", "storage"), Z("GH", "shipping")
    call("PUT", "/wms/bins", {"warehouse_id": k1, "bins": [{"id": nhan, "zone_id": znh, "walk_seq": 0}, {"id": s01, "zone_id": zsl, "walk_seq": 10}, {"id": s02, "zone_id": zsl, "walk_seq": 20},
                                                       {"id": a01, "zone_id": zct, "walk_seq": 30}, {"id": a02, "zone_id": zct, "walk_seq": 40}, {"id": b01, "zone_id": zct, "walk_seq": 50},
                                                       {"id": gh1, "zone_id": zgh, "walk_seq": 90}]})
    call("GET", f"/wms/replenishments?warehouseId={k1}", expect=400)      # kho chưa bật
    call("PUT", f"/wms/warehouses/{k1}", {"wms": True, "receiving_bin_id": nhan, "putaway_rules": None, "shipping_bin_id": gh1, "line_bin_id": None, "ship_doc": "delivery"})
    call("PUT", "/wms/fixed-bins", {"warehouse_id": k1, "item_id": oc, "bin_id": s01, "min_qty": 10, "max_qty": 50})
    call("PUT", "/wms/fixed-bins", {"warehouse_id": k1, "item_id": sua, "bin_id": s02, "min_qty": 5, "max_qty": 20})
    call("PUT", "/wms/fixed-bins", {"warehouse_id": k1, "item_id": may, "bin_id": s02, "min_qty": None, "max_qty": None})   # không khai mức: không bổ sung
    dev = call("POST", "/wms/devices", {"code": "M1", "name": "Máy quét 1", "warehouse_id": k1, "is_active": True}); TOKEN["t"] = dev["token"]
    call("POST", "/wms/workers", {"code": "NV01", "name": "Lê Thủ Kho", "team": "Kho", "pin": "1234", "is_active": True, "badge_no": None, "is_leader": False})

    # ---------------- bổ sung ô cố định
    fs = {r["item_code"]: r for r in call("GET", f"/wms/fixed-status?warehouseId={k1}")}
    check(N(fs["OC"]["stock"]) == 6 and fs["OC"]["below_min"] and N(fs["OC"]["storage"]) == 130 and not fs["MAY"]["below_min"],
          f"tình trạng ô cố định: OC ở S01 còn 6 < tối thiểu 10, khu cất trữ 130; MAY không khai mức")
    rp = call("GET", f"/wms/replenishments?warehouseId={k1}")
    got = sorted((r["item_code"], r["from_bin_code"], r["to_bin_code"], N(r["quantity"]), r["reason"]) for r in rp)
    check(got == [("OC", "A02", "S01", 44, "min"), ("SUA", "A02", "S02", 20, "min")], f"tự lập việc bổ sung tới mức tối đa, lấy ở ô một mình đủ số: {got}")
    check(len(call("GET", f"/wms/replenishments?warehouseId={k1}")) == 2 and call("POST", "/wms/replenishments/run", {"warehouse_id": k1})["created"] == 0,
          "xem lại / tính lại không lập trùng (tính cả việc bổ sung đang mở)")
    D("GET", "/replenishments", expect=200)
    D("POST", f"/repl-tasks/{rp[0]['id']}/confirm", {"client_id": U(), "from_bin": "LOC:A02", "code": "OC", "lot_no": None, "quantity": 1, "to_bin": "LOC:S01"}, expect=403)  # chưa đăng nhập
    D("POST", "/login", {"code": "NV01", "pin": "1234"})
    me = D("GET", "/me"); check(me["open_repl"] == 2, "máy thấy 2 việc bổ sung")
    R = {r["item_code"]: r for r in D("GET", "/replenishments")}
    RC = lambda tid, frm, code, q, to, lot=None, expect=200, cl=None: D("POST", f"/repl-tasks/{tid}/confirm", {"client_id": cl or U(), "from_bin": frm, "code": code, "lot_no": lot,
                                                                                                         "quantity": q, "to_bin": to}, expect=expect)
    RC(R["OC"]["id"], "LOC:A02", "OC", 44, "LOC:S02", expect=400)     # sai ô đích
    RC(R["OC"]["id"], "LOC:S02", "OC", 44, "LOC:S01", expect=400)     # lấy ở khu soạn lẻ
    RC(R["OC"]["id"], "LOC:A02", "SUA", 44, "LOC:S01", expect=400)    # sai hàng
    RC(R["OC"]["id"], "LOC:A02", "OC", 45, "LOC:S01", expect=400)     # vượt số của việc
    cl = U(); r = RC(R["OC"]["id"], "LOC:A02", "OC", 30, "LOC:S01", cl=cl); r2 = RC(R["OC"]["id"], "LOC:A02", "OC", 30, "LOC:S01", cl=cl)
    check(r["move_no"] and r2.get("repeated"), f"chuyển 30 OC A02 → S01: phiếu điều chuyển vị trí {r['move_no']}; gửi lại không ghi hai lần")
    rest = [x for x in D("GET", "/replenishments") if x["item_code"] == "OC"]
    check([(x["from_bin_code"], N(x["quantity"])) for x in rest] == [("A02", 14)], "chuyển một phần: phần còn lại (14) thành việc mới cùng ô")
    RC(rest[0]["id"], "LOC:A02", "ITEM:OC", 14, "LOC:S01")
    RC(R["SUA"]["id"], "LOC:A02", "SUA", 20, "LOC:S02", expect=400)                   # chưa ghi lô
    RC(R["SUA"]["id"], "LOC:A02", "LOT:SUA|L1|2027-06-30", 20, "LOC:S02")
    mv = sql(f"select id from bin_moves where company_id = {cid} and description = 'Bổ sung ô S02'")
    call("PUT", f"/bin-moves/{mv}", {"move_no": None, "move_date": DD(0), "warehouse_id": k1, "description": "sửa", "lines": [{"item_id": sua, "from_bin_id": a02, "to_bin_id": s02,
                                                                                                                             "quantity": 1, "note": None}]}, expect=409)
    check(sql(f"select note from bin_move_lines l join bin_moves m on m.id = l.move_id where m.id = {mv}") == "Lô L1", "phiếu bổ sung ghi lô đang chuyển")

    # ---------------- soạn hàng ↔ bổ sung: báo thiếu ở ô cố định → bổ sung ngay
    so = call("POST", "/orders", {"kind": "SO", "order_no": "DB01", "order_date": DD(0), "delivery_date": DD(1), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
                                  "lines": [{"item_id": oc, "quantity": 30, "unit_price": 50000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": k1}]})["id"]
    pk = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": so})
    t = call("GET", f"/wms/picks/{pk['id']}")["tasks"]
    check([(x["from_bin_code"], N(x["quantity"])) for x in t] == [("S01", 30)], "soạn 30 OC: lấy ở ô soạn lẻ S01")
    s = D("POST", f"/pick-tasks/{t[0]['id']}/short", {"client_id": U(), "note": "Ô chỉ còn ít"})
    t = [x for x in call("GET", f"/wms/picks/{pk['id']}")["tasks"] if x["status"] == "open"]
    check(N(s["short_qty"]) == 0 and [(x["from_bin_code"], N(x["quantity"])) for x in t] == [("A01", 30)], f"báo thiếu ở S01 → soạn từ A01: {[(x['from_bin_code'], x['quantity']) for x in t]}")
    rp = [x for x in call("GET", f"/wms/replenishments?warehouseId={k1}") if x["item_code"] == "OC"]
    check([(x["from_bin_code"], N(x["quantity"]), x["reason"]) for x in rp] == [("A02", 30, "short")],
          f"báo thiếu ở ô cố định → việc bổ sung ngay (50 − 30 thiếu = 20 ≥ tối thiểu vẫn bổ sung tới 50), không lấy phần A01 đã giữ cho soạn: {[(x['from_bin_code'], x['quantity'], x['reason']) for x in rp]}")
    D("POST", f"/pick-tasks/{t[0]['id']}/confirm", {"client_id": U(), "bin": "LOC:A01", "code": "OC", "lot_no": None, "quantity": 30, "serials": None})
    # Báo thiếu khi bổ sung: A02 bỏ qua, A01 hết → không còn ô
    sh = D("POST", f"/repl-tasks/{rp[0]['id']}/short", {"client_id": U(), "note": None})
    check(sh["no_stock"] and N(sh["reallocated"]) == 0, "báo thiếu khi bổ sung: bỏ A02, khu cất trữ không còn ô có hàng")
    check(not [x for x in call("GET", f"/wms/replenishments?warehouseId={k1}") if x["item_code"] == "OC"], "ô đã báo thiếu không gợi ý lại cho tới khi đếm lại")
    pk2 = call("POST", "/wms/picks", {"warehouse_id": k1, "kind": "sale", "source_id": call("POST", "/orders", {
        "kind": "SO", "order_no": "DB02", "order_date": DD(0), "delivery_date": DD(2), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
        "lines": [{"item_id": oc, "quantity": 5, "unit_price": 50000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": k1}]})["id"]})
    t2 = call("GET", f"/wms/picks/{pk2['id']}")["tasks"]
    check([x["from_bin_code"] for x in t2] == ["S01"], "soạn đơn sau vẫn lấy ở ô cố định (sổ sách còn 50)")
    call("POST", f"/wms/picks/{pk2['id']}/cancel")

    # ---------------- văn phòng: huỷ đã chuyển, bỏ việc
    done = call("GET", f"/wms/replenishments?warehouseId={k1}&status=done&from={DD(-1)}&to={DD(0)}")
    sua_task = next(x for x in done if x["item_code"] == "SUA")
    call("POST", f"/wms/replenishments/{sua_task['id']}/undo")
    check(sql(f"select count(*) from bin_moves where company_id = {cid} and description = 'Bổ sung ô S02'") == "0"
          and sql(f"select status from wms_replenishments where id = {sua_task['id']}") == "open", "huỷ đã chuyển: xoá phiếu điều chuyển vị trí, việc mở lại")
    call("POST", f"/wms/replenishments/{sua_task['id']}/cancel", {"note": "Để tuần sau"})
    call("POST", f"/wms/replenishments/{sua_task['id']}/cancel", {"note": None}, expect=409)
    check(call("GET", f"/wms/replenishments?warehouseId={k1}&status=cancelled&from={DD(-1)}&to={DD(0)}")[0]["note"] == "Để tuần sau", "bỏ việc bổ sung có lý do")

    # ---------------- đếm trên máy: kiểm kê theo vị trí
    POLICY = {"basis": "value", "months": 12, "a_pct": 80, "b_pct": 95, "counts_a": 12, "counts_b": 4, "counts_c": 1, "tol_a": 0, "tol_b": 2, "tol_c": 5, "tol_value": 0,
              "start_date": "2026-11-01", "blind": True}
    call("PUT", "/cycle-count/policy", POLICY)
    cc = call("POST", "/cycle-count/counts", {"warehouse_id": k1, "date": DD(0), "item_ids": [may], "by_bin": True, "blind": True, "description": None, "members": None})["id"]
    D("POST", f"/counts/{cc}/scan", {"client_id": U(), "bin": "LOC:A02", "code": "OC", "lot_no": None, "serial": None, "quantity": 5}, expect=400)   # không thuộc đếm luân phiên
    D("POST", f"/counts/{cc}/scan", {"client_id": U(), "bin": "LOC:A02", "code": "MAY", "lot_no": None, "serial": None, "quantity": 1}, expect=400)  # thiếu serial
    D("POST", f"/counts/{cc}/scan", {"client_id": U(), "bin": "LOC:A02", "code": "MAY", "lot_no": None, "serial": "S1", "quantity": 2}, expect=400)  # serial: mỗi lần 1
    for sn in ("S1", "S2", "S3"):
        D("POST", f"/counts/{cc}/scan", {"client_id": U(), "bin": "LOC:A02", "code": "MAY", "lot_no": None, "serial": sn, "quantity": None})
    D("POST", f"/counts/{cc}/scan", {"client_id": U(), "bin": "LOC:B01", "code": "MAY", "lot_no": None, "serial": "s2", "quantity": None}, expect=400)  # serial đã đếm
    cb = D("GET", f"/counts/{cc}")
    check([b["bin_code"] for b in cb["bins"]] == ["A02"], f"đếm luân phiên: chỉ ô có mặt hàng của biên bản ({[b['bin_code'] for b in cb['bins']]})")
    D("POST", f"/counts/{cc}/bin-done", {"bin": "LOC:A02"})
    check(sql(f"select actual_qty from stocktake_lines where stocktake_id = {cc} and bin_id = {a02}") == "3.000", "đếm luân phiên: MAY ở A02 = 3 (tổng lần quét)")
    call("POST", f"/stocktakes/{cc}/finish", {"surplus_account": None, "shortage_account": None, "post": True})
    D("POST", f"/counts/{cc}/scan", {"client_id": U(), "bin": "LOC:A02", "code": "MAY", "lot_no": None, "serial": "S9", "quantity": None}, expect=409)   # đã xử lý chênh lệch

    kk = call("POST", "/stocktakes", {"date": DD(0), "warehouse_id": k1, "description": "Kiểm kê cuối tháng", "members": "Thủ kho", "group_id": None, "by_bin": True})["id"]
    lst = D("GET", "/counts")
    check([x["id"] for x in lst] == [kk] and D("GET", "/me")["open_counts"] == 1, "máy thấy biên bản kiểm kê theo vị trí đang kiểm (biên bản đã xử lý không hiện)")
    cb = D("GET", f"/counts/{kk}")
    check([b["bin_code"] for b in cb["bins"]] == ["NHAN", "S01", "S02", "A01", "A02", "B01", "GH1"] and "system_qty" not in json.dumps(cb),
          "kiểm kê toàn kho: mọi vị trí theo thứ tự đi, không có số sổ sách (đếm mù)")
    SC = lambda bin, code, q=None, lot=None, ser=None, expect=200, cl=None: D("POST", f"/counts/{kk}/scan", {"client_id": cl or U(), "bin": bin, "code": code, "lot_no": lot,
                                                                                                          "serial": ser, "quantity": q}, expect=expect)
    SC("LOC:A02", "SUA", 40, expect=400)                                     # lô
    SC("LOC:A02", "LOT:SUA|L1|2027-06-30", 40)
    cl = U(); SC("LOC:A02", "OC", 40, cl=cl); r = SC("LOC:A02", "OC", 40, cl=cl)
    r = SC("LOC:A02", "OC", 2)
    check(N(r["total"]) == 42, "quét OC ở A02 hai lần (40 + 2), gửi lại không cộng hai lần → 42")
    wrong = SC("LOC:A02", "OC", 5)
    D("POST", f"/counts/{kk}/scans/{wrong['id']}/remove")
    for sn in ("S1", "S2", "S3"):
        SC("LOC:A02", "MAY", ser=sn)
    D("POST", f"/counts/{kk}/bin-done", {"bin": "LOC:A02"})
    SC("LOC:A02", "OC", 1, expect=409)                                       # ô đã đếm xong
    SC("LOC:B01", "OC", 5)                                                   # hàng sổ sách không có ở B01
    d = D("POST", f"/counts/{kk}/bin-done", {"bin": "LOC:S01"})              # ô trống: OC sổ sách 50 → 0
    check(d["zeroed"] == 1, "xong ô S01 không quét gì: dòng OC (sổ sách 50) ghi 0")
    lines = dict((r.split("|")[0], r.split("|")[1]) for r in sql(f"""
        select b.code || '-' || i.code || '|' || l.system_qty || '/' || coalesce(l.actual_qty::text, '-') from stocktake_lines l join items i on i.id = l.item_id
        join warehouse_bins b on b.id = l.bin_id where l.stocktake_id = {kk}""").splitlines())
    check(lines.get("A02-OC") == "56.000/42.000" and lines.get("A02-SUA") == "40.000/40.000" and lines.get("A02-MAY") == "3.000/3.000"
          and lines.get("B01-OC") == "0.000/5.000" and lines.get("S01-OC") == "50.000/0.000" and lines.get("GH1-OC") == "30.000/-",
          f"dòng biên bản: số đếm = tổng lần quét, thêm dòng B01, ô trống ghi 0: {lines}")
    oc_ = call("GET", f"/wms/counts/{kk}")
    check(sum(1 for b in oc_["bins"] if b["done_at"]) == 2 and len(oc_["scans"]) == 7 and oc_["scans"][0]["worker_name"] == "Lê Thủ Kho",
          "văn phòng: 2 ô đã đếm xong, 7 lần quét có người đếm")
    call("POST", f"/wms/counts/{kk}/bins/{b01}/recount")
    check(sql(f"select count(*) from stocktake_lines where stocktake_id = {kk} and bin_id = {b01}") == "0", "đếm lại ô B01: bỏ lần quét, bỏ dòng chỉ do máy thêm")
    pg = call("GET", f"/wms/counts?warehouseId={k1}")[0]
    check(pg["bins_done"] == 2 and pg["scans"] == 6, f"tiến độ đếm: {pg['bins_done']} ô xong, {pg['scans']} lần quét")
    SC("LOC:GH1", "OC", 30); D("POST", f"/counts/{kk}/bin-done", {"bin": "LOC:GH1"})
    fin = call("POST", f"/stocktakes/{kk}/finish", {"surplus_account": None, "shortage_account": None, "post": True})
    check(fin["shortage_voucher_no"] and fin["shortage_lines"] == 2 and not fin["surplus_voucher_no"], f"văn phòng xử lý chênh lệch theo số đếm trên máy: thiếu S01 50, A02 14 ({fin})")
    # Tồn sổ sách S01 về 0; A02 đã được đếm sau lần báo thiếu khi bổ sung → bổ sung S01 lấy lại ở A02 (còn 42)
    rp = [x for x in call("GET", f"/wms/replenishments?warehouseId={k1}") if x["item_code"] == "OC"]
    check([(x["from_bin_code"], N(x["quantity"]), x["reason"]) for x in rp] == [("A02", 42, "min")], f"sau kiểm kê: bổ sung S01 lấy ở A02: {[(x['from_bin_code'], x['quantity']) for x in rp]}")
    call("PUT", f"/wms/replenishments/{rp[0]['id']}/assign", {"worker_id": int(sql(f"select id from shopfloor_workers where company_id = {cid}"))})
    check(D("GET", "/replenishments")[0]["assigned_worker_name"] == "Lê Thủ Kho", "giao việc bổ sung cho NV01")

    # ---------------- năng suất, điều hành
    pr = call("GET", f"/wms/productivity?warehouseId={k1}&from={DD(0)}&to={DD(0)}")
    p0 = pr[0] if pr else {}
    check(len(pr) == 1 and p0["worker_code"] == "NV01" and p0["replenish_tasks"] == 2 and p0["pick_tasks"] == 1 and p0["short_tasks"] == 2 and p0["count_scans"] == 10,
          f"năng suất NV01 hôm nay: {({k: p0.get(k) for k in ('replenish_tasks', 'pick_tasks', 'short_tasks', 'count_scans', 'actions')})}")
    bd = call("GET", f"/wms/board?warehouseId={k1}&lateHours=1")
    sm = bd["summary"]
    check(sm["replenish_open"] == 2 and sm["counts_open"] == 0 and sm["workers_on"] == 1 and sm["picks_ready"] == 1 and bd["workers"][0]["actions_today"] == p0.get("actions"),
          f"bảng điều hành: {sm}")
    check(any(z["kind"] == "replenish" and z["zone_code"] == "CT" for z in bd["zones"]), "việc chờ theo khu: bổ sung ở khu cất trữ")
    call("GET", f"/wms/board?warehouseId={k1}&lateHours=0", expect=400)
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T380'") or None
    if cid:
        pre = ("wms_replenishments", "wms_count_scans", "stocktakes", "wms_picks", "wms_waves", "wms_tasks", "wms_receipts", "wms_devices", "wms_fixed_bins", "bin_moves", "vouchers",
               "orders", "abc_runs", "item_abc", "cycle_count_policies")
        post = ("wms_zones", "warehouse_bins", "shopfloor_workers", "serials", "items", "partners", "warehouses", "audit_log")
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in pre)
                  + f"update warehouses set wms_receiving_bin_id = null, wms_shipping_bin_id = null, wms_line_bin_id = null where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in post)
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T380'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
