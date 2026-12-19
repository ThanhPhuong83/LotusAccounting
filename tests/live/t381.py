import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông BÁN HÀNG HIỆN TRƯỜNG đợt 1 (docs/DE_XUAT_DMS.md, migration 310): khu vực (người phụ trách, khu vực con), loại điểm bán, lý do, điểm bán từ khách hàng,
# tuyến (nhân viên, lịch theo thứ / tần suất, lịch sử đổi người) → điện thoại: hôm nay, vào điểm (xa điểm → cảnh báo / chặn, lần đầu ghi toạ độ, ngoài giờ làm không lấy vị trí),
# hàng trên kệ, ảnh, tính đơn theo bảng giá riêng + khuyến mại tặng hàng, đặt hàng (một đơn / lần ghé, gửi lại không trùng, vượt hạn mức → đơn nháp có lý do),
# thu tiền → phiếu thu nháp, ra điểm (bắt buộc ảnh, lý do không đặt), ghé ngoài tuyến, đề nghị đổi toạ độ, đề xuất điểm bán mới (cảnh báo trùng)
# → người phụ trách khu vực duyệt / từ chối (người không phụ trách không thấy, không duyệt được) → thủ quỹ ghi sổ phiếu thu → dọn vị trí, ảnh quá hạn lưu.
# Chạy: python tests/live/t381.py run | clean. Đơn vị T381.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state381.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t381nv", "t381gs", "t381x")
PW = "T381@pass1x"


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-At", "-q"], input=q, capture_output=True, text=True, encoding="utf-8",
                       env={**os.environ, "PGCLIENTENCODING": "UTF8"})
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, tok=None):
    data, hd = None, dict(H)
    if tok:
        hd["Authorization"] = "Bearer " + tok
    if body is not None:
        data = json.dumps(body).encode()
        hd["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=hd, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, b = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, b = e.code, e.read()
    txt = b.decode("utf-8", "replace")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


def raw(path, tok):
    req = urllib.request.Request(B + path, headers={"X-Company-Id": H["X-Company-Id"], "Authorization": "Bearer " + tok})
    try:
        with urllib.request.urlopen(req) as r:
            r.read(); return r.status, r.headers.get("Content-Type")
    except urllib.error.HTTPError as e:
        return e.code, None


def png():
    raw = b"\x00\xff\x00\x00"
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return base64.b64encode(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")).decode()


N = lambda v: round(float(v or 0), 3)
U = lambda: str(uuid.uuid4())
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T381", "name": "Đơn vị thử bán hàng hiện trường", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, price: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                                    "sale_price": price})["id"]
    ia, ib, qua = I("A", "Sữa hộp A", 10000), I("B", "Bánh B", 20000), I("QUA", "Quà tặng", 0)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2, kh3, kh4 = P("KH1", "Tạp hoá Hồng", phone="0912 345 678"), P("KH2", "Tạp hoá Lan"), P("KH3", "Cửa hàng Mai"), P("KH4", "Khách chưa là điểm bán")
    nv = P("NV01", "Trần Bán Hàng", is_customer=False, is_employee=True)
    call("POST", "/price-lists", {"code": "BG", "name": "Giá chung", "side": "sale", "partner_id": None, "currency": "VND", "valid_from": "2026-01-01", "valid_to": None,
                                  "note": None, "is_active": True, "items": [{"item_id": ia, "min_qty": 0, "price": 9000, "discount_rate": 0}]})
    call("POST", "/price-lists", {"code": "BG-KH1", "name": "Giá riêng KH1", "side": "sale", "partner_id": kh1, "currency": "VND", "valid_from": "2026-01-01", "valid_to": None,
                                  "note": None, "is_active": True, "items": [{"item_id": ia, "min_qty": 0, "price": 8500, "discount_rate": 0}]})
    call("POST", "/promotions", {"code": "M10T1", "name": "Mua 10 A tặng 1 quà", "valid_from": DD(-30), "valid_to": DD(30), "is_active": True, "min_qty": 0, "min_amount": 0,
                                 "kind": "gift", "item_id": ia, "gift_item_id": qua, "gift_qty": 1, "per_qty": 10})
    kenh = call("POST", "/stat-codes", {"code": "GT", "name": "Kênh truyền thống", "parent_id": None, "is_active": True})["id"]

    # ---------------- người dùng: nhân viên bán hàng (dms.field), giám sát (dms.view), người xem không phụ trách khu vực nào
    roles = {}
    for code, perms in (("T381NV", ["dms.field"]), ("T381GS", ["dms.view"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    for u, role in (("t381nv", "T381NV"), ("t381gs", "T381GS"), ("t381x", "T381GS")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": {"t381nv": "Nhân viên Bán", "t381gs": "Giám sát Miền Bắc", "t381x": "Người xem"}[u],
                                         "email": None, "password": PW, "role_id": roles[role], "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    F = lambda method, path, body=None, expect=200: call(method, "/dms/field" + path, body, expect, tok=TK["t381nv"])

    # ---------------- thiết lập
    vn = datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(hours=7)
    SET = {"check_in_radius_m": 200, "checkin_radius_m": 200, "radius_block": False, "photo_required": True, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111",
           "warehouse_id": k1, "delivery_days": 1, "retention_days": None}
    call("PUT", "/dms/settings", {**SET, "cash_account": "331"}, expect=400)
    call("PUT", "/dms/settings", {**SET, "checkin_radius_m": 5}, expect=400)
    call("PUT", "/dms/settings", {**SET, "work_from": "18:00", "work_to": "07:00"}, expect=400)
    call("PUT", "/dms/settings", SET)
    check(call("GET", "/dms/settings")["photo_required"] is True, "lưu tuỳ chọn: bắt buộc ảnh, giờ làm 00:00–23:59")
    call("PUT", "/dms/settings", SET, expect=403, tok=TK["t381gs"])
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    r_dong = call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})["id"]
    call("POST", "/dms/reasons", {"code": "CON", "name": "Còn hàng", "is_active": True})
    mb = call("POST", "/dms/areas", {"code": "MB", "name": "Miền Bắc", "parent_id": None, "supervisor_user_id": uid["t381gs"], "stat_code_id": None, "is_active": True})["id"]
    hn = call("POST", "/dms/areas", {"code": "HN", "name": "Hà Nội", "parent_id": mb, "supervisor_user_id": None, "stat_code_id": kenh, "is_active": True})["id"]
    mn = call("POST", "/dms/areas", {"code": "MN", "name": "Miền Nam", "parent_id": None, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    call("PUT", f"/dms/areas/{mb}", {"code": "MB", "name": "Miền Bắc", "parent_id": hn, "supervisor_user_id": uid["t381gs"], "stat_code_id": None, "is_active": True}, expect=400)
    call("POST", "/dms/areas", {"code": "HN", "name": "trùng", "parent_id": None, "supervisor_user_id": None, "stat_code_id": None, "is_active": True}, expect=400)
    OUT = lambda p, area, lat=None, lng=None, ch=None: call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": tp, "channel_id": ch, "area_id": area, "lat": lat, "lng": lng,
                                                                                       "opening_hours": "6h–21h", "status": "active"})
    OUT(kh1, hn, 21.0285, 105.8542, kenh); OUT(kh2, hn); OUT(kh3, mn, 10.7769, 106.7009)
    call("PUT", f"/dms/outlets/{kh4}", {"outlet_type_id": tp, "channel_id": None, "area_id": hn, "lat": 21.0, "lng": None, "opening_hours": None, "status": "active"}, expect=400)
    call("PUT", f"/dms/outlets/{nv}", {"outlet_type_id": tp, "channel_id": None, "area_id": hn, "lat": None, "lng": None, "opening_hours": None, "status": "active"}, expect=400)
    check([c["code"] for c in call("GET", "/dms/customers")] == ["KH4"], "khách hàng chưa là điểm bán: chỉ KH4")

    wd = TODAY.isoweekday(); other = wd % 7 + 1
    RT = lambda outlets, sp=nv, **k: {"code": "T1", "name": "Tuyến Hoàn Kiếm", "area_id": hn, "user_id": uid["t381nv"], "salesperson_id": sp, "warehouse_id": k1, "is_active": True,
                                      "outlets": outlets, **k}
    good = [{"partner_id": kh1, "weekday": wd, "freq": "w", "seq": 1}, {"partner_id": kh2, "weekday": wd, "freq": "w", "seq": 2}, {"partner_id": kh3, "weekday": other, "freq": "w", "seq": 1}]
    call("POST", "/dms/routes", RT(good + [{"partner_id": kh1, "weekday": wd, "freq": "w", "seq": 9}]), expect=400)
    call("POST", "/dms/routes", RT(good + [{"partner_id": kh4, "weekday": wd, "freq": "w", "seq": 9}]), expect=400)
    call("POST", "/dms/routes", RT([{"partner_id": kh1, "weekday": wd, "freq": "x", "seq": 1}]), expect=400)
    call("POST", "/dms/routes", RT(good, sp=kh1), expect=400)
    t1 = call("POST", "/dms/routes", RT(good, sp=None))["id"]
    call("PUT", f"/dms/routes/{t1}", RT(good))
    call("PUT", f"/dms/routes/{t1}", RT(good))
    rd = call("GET", f"/dms/routes/{t1}")
    check(sql(f"select count(*) from dms_route_history h join users u on u.id = h.changed_by where h.route_id = {t1} and u.username = 'admin'") == "2", "lịch sử giao tuyến ghi người sửa (không lẫn với nhân viên của tuyến)")
    check(len(rd["history"]) == 2 and len(rd["outlets"]) == 3, f"tuyến: 3 dòng lịch, lịch sử 2 lần (tạo, gán nhân viên bán hàng; lưu lại không đổi không ghi): {len(rd['history'])}")

    # ---------------- điện thoại: hôm nay
    me = F("GET", "/me")
    check([r["code"] for r in me["routes"]] == ["T1"] and len(me["reasons"]) == 2 and me["open_visit"] is None, "điện thoại: tuyến của mình, lý do, chưa ở điểm nào")
    call("GET", "/dms/field/me", expect=403, tok=TK["t381gs"])
    td = F("GET", "/today")
    check(td["planned"] == 2 and [r["outlet"]["code"] for r in td["rows"]] == ["KH1", "KH2"], f"hôm nay phải ghé KH1, KH2 theo thứ tự (KH3 thứ khác): {[r['outlet']['code'] for r in td['rows']]}")
    od = F("GET", f"/outlets/{kh1}")
    check(od["outlet"]["code"] == "KH1" and N(od["debt"]["balance"]) == 0, "chi tiết điểm bán: công nợ, đơn gần đây")
    F("GET", f"/outlets/{kh4}", expect=403)
    cat = F("GET", "/catalog")
    check(len(cat) == 3 and all(isinstance(c["units"], list) for c in cat), "danh mục hàng bán (đơn vị tính dạng danh sách)")

    # ---------------- ghé KH1: xa 300 m → cảnh báo, ghi lại
    c1 = U()
    ck = F("POST", "/checkin", {"client_id": c1, "partner_id": kh1, "lat": 21.0312, "lng": 105.8542, "accuracy": 15, "at": None})
    check(ck["off_site"] is True and 280 < ck["distance_m"] < 320 and ck["in_route"] is True, f"vào điểm cách ~300 m: cảnh báo, vẫn ghi ({ck['distance_m']} m)")
    check(F("POST", "/checkin", {"client_id": c1, "partner_id": kh1, "lat": 21.0312, "lng": 105.8542, "accuracy": 15, "at": None})["distance_m"] == ck["distance_m"], "gửi lại vào điểm: không ghi trùng")
    F("POST", "/checkin", {"client_id": U(), "partner_id": kh2, "lat": None, "lng": None, "accuracy": None, "at": None}, expect=409)
    q = F("POST", "/quote", {"partner_id": kh1, "lines": [{"item_id": ia, "quantity": 12, "uom": None}, {"item_id": ib, "quantity": 2, "uom": None}]})
    la = next(l for l in q["lines"] if l["item_id"] == ia)
    gifts = [l for l in q["lines"] if l["gift"]]
    check(N(la["unit_price"]) == 8500 and len(gifts) == 1 and gifts[0]["item_id"] == qua and N(gifts[0]["quantity"]) == 1 and N(gifts[0]["unit_price"]) == 0,
          f"tính đơn: giá riêng KH1 8.500, mua 12 A tặng 1 quà giá 0 ({[(l['code'], l['quantity'], l['unit_price']) for l in q['lines']]})")
    check(N(q["goods"]) == 142000 and N(q["vat"]) == 14200 and N(q["total"]) == 156200, f"tiền hàng 142.000, thuế 14.200, cộng 156.200: {q['goods']}/{q['vat']}/{q['total']}")
    F("POST", f"/visits/{c1}/stock", {"lines": [{"item_id": ia, "quantity": 3}, {"item_id": ib, "quantity": 0}]})
    o1 = U()
    od1 = F("POST", f"/visits/{c1}/order", {"client_id": o1, "lines": [{"item_id": ia, "quantity": 12, "uom": None}, {"item_id": ib, "quantity": 2, "uom": None}], "delivery_date": None, "note": "giao sáng"})
    check(od1["status"] == "open" and N(od1["total"]) == 156200 and not od1["hold"], f"đặt hàng: đơn {od1['order_no']} mở, 156.200")
    check(F("POST", f"/visits/{c1}/order", {"client_id": o1, "lines": [], "delivery_date": None, "note": None})["order_no"] == od1["order_no"], "gửi lại đơn: không ghi trùng")
    F("POST", f"/visits/{c1}/order", {"client_id": U(), "lines": [{"item_id": ia, "quantity": 1, "uom": None}], "delivery_date": None, "note": None}, expect=409)
    so = sql(f"select o.status, o.delivery_date = current_date + 1, o.salesperson_id = {nv}, (select count(*) from order_lines l where l.order_id = o.id), "
             f"(select count(*) from order_lines l where l.order_id = o.id and l.stat_code_id = {kenh}), (select count(*) from order_lines l where l.order_id = o.id and l.warehouse_id = {k1}) "
             f"from orders o where o.id = {od1['order_id']}")
    check(so == "open|t|t|3|3|3", f"đơn bán: giao ngày mai, nhân viên bán hàng của tuyến, 3 dòng (có quà), mã thống kê kênh của điểm bán, kho của tuyến: {so}")
    col = U()
    cr = F("POST", f"/visits/{c1}/collect", {"client_id": col, "amount": 50000, "note": None})
    F("POST", f"/visits/{c1}/collect", {"client_id": col, "amount": 50000, "note": None})
    F("POST", f"/visits/{c1}/collect", {"client_id": U(), "amount": 100.5, "note": None}, expect=400)
    pt = sql(f"select status, voucher_type, total_amount from vouchers where company_id = {cid} and voucher_no = '{cr['voucher_no']}'")
    check(pt.startswith("draft|PT|") and F("GET", "/me")["cash_holding"] == 50000, f"thu tiền: phiếu thu nháp {cr['voucher_no']} ({pt}), đang giữ 50.000")
    F("POST", f"/visits/{c1}/checkout", {"lat": 21.0285, "lng": 105.8542, "at": None, "reason_id": None, "note": None}, expect=409)
    ph = U()
    a1 = F("POST", f"/visits/{c1}/photos", {"client_id": ph, "file_name": "mat-tien.png", "data": "data:image/png;base64," + png()})["id"]
    check(F("POST", f"/visits/{c1}/photos", {"client_id": ph, "file_name": "mat-tien.png", "data": png()})["id"] == a1, "gửi lại ảnh: không lưu trùng")
    F("POST", f"/visits/{c1}/photos", {"client_id": U(), "file_name": "x.png", "data": base64.b64encode(b"khong phai anh").decode()}, expect=400)
    F("POST", f"/visits/{c1}/checkout", {"lat": 21.0285, "lng": 105.8542, "at": None, "reason_id": None, "note": "ok"})
    F("POST", f"/visits/{c1}/collect", {"client_id": U(), "amount": 1000, "note": None}, expect=409)

    # ---------------- KH2 chưa có toạ độ: lần đầu ghi toạ độ điểm bán; không đặt hàng phải có lý do
    c2 = U()
    ck2 = F("POST", "/checkin", {"client_id": c2, "partner_id": kh2, "lat": 21.0300, "lng": 105.8500, "accuracy": 10, "at": None})
    check(ck2["first_location"] is True and sql(f"select lat || ',' || lng from dms_outlets where partner_id = {kh2}") == "21.030000,105.850000", "lần đầu ghé: ghi toạ độ điểm bán")
    F("POST", f"/visits/{c2}/photos", {"client_id": U(), "file_name": "a.png", "data": png()})
    F("POST", f"/visits/{c2}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None}, expect=400)
    F("POST", f"/visits/{c2}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    co = U()
    F("POST", f"/visits/{c2}/coords", {"client_id": co, "lat": 21.0301, "lng": 105.8505, "note": "biển hiệu chuyển sang ngõ"})
    F("POST", f"/visits/{c2}/coords", {"client_id": U(), "lat": 21.0301, "lng": 105.8505, "note": None}, expect=409)

    # ---------------- ghé ngoài tuyến hôm nay (KH3 lịch thứ khác)
    c3 = U()
    check(F("POST", "/checkin", {"client_id": c3, "partner_id": kh3, "lat": 10.7769, "lng": 106.7009, "accuracy": 5, "at": None})["in_route"] is False, "ghé ngoài lịch hôm nay: ghi ngoài tuyến")
    F("POST", f"/visits/{c3}/photos", {"client_id": U(), "file_name": "a.png", "data": png()})
    F("POST", f"/visits/{c3}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    td = F("GET", "/today")
    check(td["planned"] == 2 and td["visited"] == 2 and td["orders"] == 1 and N(td["amount"]) == 156200 and [r["planned"] for r in td["rows"]] == [True, True, False],
          f"hôm nay: 2/2 điểm đã ghé, 1 đơn 156.200, KH3 ngoài tuyến ({td['planned']}, {td['visited']}, {td['orders']}, {td['amount']})")

    # ---------------- vượt hạn mức công nợ (chặn) → đơn nháp có lý do chờ
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0})
    sql(f"update partners set credit_limit = 100000 where id = {kh2}")
    c4 = U()
    F("POST", "/checkin", {"client_id": c4, "partner_id": kh2, "lat": 21.0300, "lng": 105.8500, "accuracy": 10, "at": None})
    od2 = F("POST", f"/visits/{c4}/order", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 10, "uom": None}], "delivery_date": DD(3), "note": None})
    check(od2["status"] == "draft" and od2["hold"] and "hạn mức" in od2["hold"].lower(), f"vượt hạn mức: đơn nháp, lý do chờ ({od2['hold']})")
    F("POST", f"/visits/{c4}/photos", {"client_id": U(), "file_name": "a.png", "data": png()})
    F("POST", f"/visits/{c4}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})

    # ---------------- chặn khi xa điểm; ngoài giờ làm không lấy vị trí
    call("PUT", "/dms/settings", {**SET, "radius_block": True})
    F("POST", "/checkin", {"client_id": U(), "partner_id": kh1, "lat": 21.0312, "lng": 105.8542, "accuracy": 15, "at": None}, expect=409)
    early = vn.hour < 12  # khung giờ làm không chứa giờ hiện tại
    call("PUT", "/dms/settings", {**SET, "work_from": "20:00" if early else "02:00", "work_to": "21:00" if early else "03:00"})
    c5 = U()
    ck5 = F("POST", "/checkin", {"client_id": c5, "partner_id": kh1, "lat": 21.0312, "lng": 105.8542, "accuracy": 15, "at": None})
    check(ck5["off_hours"] is True and sql(f"select coalesce(checkin_lat::text, 'null') from dms_visits where client_id = '{c5}'") == "null",
          "ngoài giờ làm: không lưu vị trí (cũng không chặn vì không có vị trí)")
    F("POST", f"/visits/{c5}/coords", {"client_id": U(), "lat": 21.03, "lng": 105.85, "note": None}, expect=400)
    F("POST", f"/visits/{c5}/photos", {"client_id": U(), "file_name": "a.png", "data": png()})
    F("POST", f"/visits/{c5}/checkout", {"lat": 21.0312, "lng": 105.8542, "at": None, "reason_id": r_dong, "note": None})
    call("PUT", "/dms/settings", SET)

    # ---------------- đề xuất điểm bán mới (trùng điện thoại với KH1, gần KH1)
    nr = U()
    F("POST", "/requests", {"client_id": nr, "name": "Tạp hoá Mới", "owner_name": "Chị Hoa", "phone": "0912345678", "address": "Số 1 Hàng Bạc", "tax_code": None, "outlet_type_id": tp,
                            "route_id": t1, "weekday": wd, "lat": 21.0286, "lng": 105.8543, "note": None})
    F("POST", f"/requests/{nr}/photos", {"client_id": U(), "file_name": "a.png", "data": png()})
    # Ảnh mặt tiền (315): chụp khi ở điểm → thuộc điểm bán, không tính ảnh lần ghé; gửi lại không trùng
    fp = U()
    f1 = F("POST", f"/visits/{c5}/outlet-photo", {"client_id": fp, "file_name": "mat-tien.png", "data": png()})["id"]
    check(F("POST", f"/visits/{c5}/outlet-photo", {"client_id": fp, "file_name": "mat-tien.png", "data": png()})["id"] == f1, "gửi lại ảnh mặt tiền: không lưu trùng")
    F("POST", f"/visits/{c5}/outlet-photo", {"client_id": U(), "file_name": "x.png", "data": base64.b64encode(b"khong phai anh").decode()}, expect=400)
    check([x["id"] for x in F("GET", f"/outlets/{kh1}")["photos"]] == [f1], "điện thoại: điểm bán KH1 có 1 ảnh mặt tiền")
    check(sql(f"select count(*) from attachments a join dms_visits v on v.id = a.dms_visit_id where v.client_id = '{c5}'") == "1", "ảnh mặt tiền không tính vào ảnh lần ghé")
    check(raw(f"/dms/field/outlets/{kh1}/photos/{f1}", TK["t381nv"]) == (200, "image/png"), "nhân viên mở ảnh mặt tiền điểm bán trong tuyến")
    check(raw(f"/dms/field/outlets/{kh2}/photos/{f1}", TK["t381nv"])[0] == 404, "ảnh không thuộc điểm bán: 404")
    check(raw(f"/dms/field/outlets/{kh4}/photos/{f1}", TK["t381nv"])[0] == 403, "điểm bán ngoài tuyến: 403")
    check(raw(f"/attachments/{f1}/content", TK["t381nv"])[0] == 403, "nhân viên không mở qua đường dẫn tệp của văn phòng")
    # Tồn chuẩn (316): theo loại điểm bán, riêng từng điểm (0 = không cần); ghi lại mức lúc đếm
    PAR = lambda body, **k: call("PUT", "/dms/par-levels", body, **k)
    PAR({"outlet_type_id": tp, "partner_id": None, "lines": [{"item_id": ia, "par_qty": 24}, {"item_id": ib, "par_qty": 10}]})
    PAR({"outlet_type_id": tp, "partner_id": None, "lines": [{"item_id": ia, "par_qty": 0}]}, expect=400)
    PAR({"outlet_type_id": tp, "partner_id": None, "lines": [{"item_id": ia, "par_qty": 1}, {"item_id": ia, "par_qty": 2}]}, expect=400)
    PAR({"outlet_type_id": tp, "partner_id": kh1, "lines": []}, expect=400)
    PAR({"outlet_type_id": None, "partner_id": kh4, "lines": []}, expect=404)
    PAR({"outlet_type_id": None, "partner_id": kh2, "lines": [{"item_id": ia, "par_qty": 15}, {"item_id": ib, "par_qty": 0}]})
    PAR({"outlet_type_id": tp, "partner_id": None, "lines": []}, expect=403, tok=TK["t381gs"])
    pr = {r["code"]: (N(r["type_par"]), r["own_par"] and N(r["own_par"])) for r in call("GET", f"/dms/par-levels?partnerId={kh2}", tok=TK["t381gs"])}
    check(pr == {"A": (24, 15), "B": (10, 0)}, f"tồn chuẩn KH2: theo loại và riêng {pr}")
    call("GET", f"/dms/par-levels?partnerId={kh3}", expect=403, tok=TK["t381gs"])
    fp1 = {x["code"]: N(x["qty"]) for x in F("GET", f"/outlets/{kh1}")["par"]}; fp2 = {x["code"]: N(x["qty"]) for x in F("GET", f"/outlets/{kh2}")["par"]}
    check(fp1 == {"A": 24, "B": 10} and fp2 == {"A": 15}, f"điện thoại: tồn chuẩn KH1 theo loại, KH2 riêng (B = 0 không cần): {fp1} {fp2}")
    F("POST", f"/visits/{c5}/stock", {"lines": [{"item_id": ia, "quantity": 4}, {"item_id": qua, "quantity": 1}]})
    PAR({"outlet_type_id": tp, "partner_id": None, "lines": [{"item_id": ia, "par_qty": 30}, {"item_id": ib, "par_qty": 10}]})
    v5 = sql(f"select id from dms_visits where client_id = '{c5}'")
    sk = {x["code"]: x["par_qty"] and N(x["par_qty"]) for x in call("GET", f"/dms/visits/{v5}", tok=TK["t381gs"])["stock"]}
    check(sk == {"A": 24, "QUA": None}, f"lần ghé giữ tồn chuẩn lúc đếm (24), đổi mức sau không đổi lần ghé cũ: {sk}")
    F("POST", "/requests", {"client_id": U(), "name": "x", "owner_name": None, "phone": None, "address": None, "tax_code": None, "outlet_type_id": None, "route_id": 999999,
                            "weekday": None, "lat": None, "lng": None, "note": None}, expect=400)
    rj = U()
    F("POST", "/requests", {"client_id": rj, "name": "Điểm sẽ từ chối", "owner_name": None, "phone": None, "address": None, "tax_code": None, "outlet_type_id": None, "route_id": t1,
                            "weekday": None, "lat": None, "lng": None, "note": None})
    hs = F("GET", "/history")
    check(len(hs["visits"]) == 5 and len(hs["holding"]) == 1 and len(hs["requests"]) == 3, f"lịch sử: 5 lần ghé, 1 khoản đang giữ, 3 đề xuất ({len(hs['visits'])}, {len(hs['requests'])})")

    # ---------------- văn phòng: giám sát khu vực
    GS, X = TK["t381gs"], TK["t381x"]
    rq = call("GET", "/dms/requests?status=pending", tok=GS)
    new = next(r for r in rq if r["kind"] == "new" and r["name"] == "Tạp hoá Mới")
    check(len(rq) == 3 and new["dups"] and "KH1" in new["dups"] and new["photos"] == 1, f"giám sát Miền Bắc thấy 3 đề xuất của Hà Nội (khu con); cảnh báo trùng KH1: {new['dups']}")
    check(call("GET", "/dms/requests", tok=X) == [] and call("GET", "/dms/visits", tok=X) == [], "người không phụ trách khu vực nào: không thấy đề xuất, lần ghé")
    call("POST", f"/dms/requests/{new['id']}/approve", {"code": "KH5"}, expect=403, tok=X)
    call("POST", f"/dms/requests/{new['id']}/approve", {"code": None}, expect=400, tok=GS)
    call("POST", f"/dms/requests/{new['id']}/approve", {"code": "KH1"}, expect=400, tok=GS)
    ap = call("POST", f"/dms/requests/{new['id']}/approve", {"code": "KH5", "freq": "w"}, tok=GS)
    nw = sql(f"select p.code, p.is_customer, o.area_id = {hn}, ro.weekday = {wd}, ro.seq from partners p join dms_outlets o on o.partner_id = p.id "
             f"join dms_route_outlets ro on ro.partner_id = p.id where p.id = {ap['partner_id']}")
    check(nw == "KH5|t|t|t|3", f"duyệt điểm bán mới: khách hàng KH5, khu vực Hà Nội, thêm vào tuyến cuối thứ tự: {nw}")
    call("POST", f"/dms/requests/{new['id']}/approve", {"code": "KH6"}, expect=409, tok=GS)
    op = call("GET", f"/dms/outlets/{ap['partner_id']}/attachments", tok=GS)
    check(len(op["files"]) == 1 and not op["can_add"], "duyệt điểm mới: ảnh đề xuất thành ảnh mặt tiền; giám sát chỉ xem")
    F("POST", f"/requests/{nr}/photos", {"client_id": U(), "file_name": "b.png", "data": png()})
    gl = {o["code"]: o["photos"] for o in call("GET", "/dms/outlets", tok=GS)}
    check(gl.get("KH5") == 2 and gl.get("KH1") == 1, f"ảnh tới sau khi duyệt vào thẳng điểm bán; danh sách điểm bán đếm ảnh: {gl}")
    check(next(x for x in call("GET", "/dms/requests", tok=GS) if x["id"] == new["id"])["photos"] == 2, "đề xuất đã duyệt vẫn đếm ảnh (của điểm bán)")
    call("GET", f"/dms/outlets/{kh1}/attachments", expect=403, tok=X)
    check(raw(f"/attachments/{f1}/content", X)[0] == 403 and raw(f"/attachments/{f1}/content", GS)[0] == 200, "ảnh mặt tiền theo khu vực phụ trách: ngoài khu vực 403")
    check(call("GET", f"/dms/outlets/{kh1}/attachments")["can_add"], "người thiết lập thêm được ảnh")
    call("GET", "/dms/outlets/999999999/attachments", expect=404)
    big = call("GET", "/attachments/usage")
    check(any(x["kind"] == "dms_outlet" for x in big["by_owner"]), "thống kê dung lượng tệp có nhóm điểm bán")
    cq = next(r for r in rq if r["kind"] == "coords")
    call("POST", f"/dms/requests/{cq['id']}/approve", {}, tok=GS)
    check(sql(f"select lat || ',' || lng from dms_outlets where partner_id = {kh2}") == "21.030100,105.850500", "duyệt đổi toạ độ KH2")
    rjq = next(r for r in rq if r["name"] == "Điểm sẽ từ chối")
    call("POST", f"/dms/requests/{rjq['id']}/reject", {"note": None}, expect=400, tok=GS)
    call("POST", f"/dms/requests/{rjq['id']}/reject", {"note": "Ngoài khu vực bán"}, tok=GS)
    check([r["status"] for r in F("GET", "/history")["requests"] if r["name"] == "Điểm sẽ từ chối"] == ["rejected"], "nhân viên thấy đề xuất bị từ chối")

    vs = call("GET", "/dms/visits", tok=GS)
    v1 = next(v for v in vs if v["order_no"] == od1["order_no"])
    check(len(vs) == 5 and v1["off_site"] and v1["photos"] == 1 and v1["stock_lines"] == 2 and N(v1["collected"]) == 50000,
          f"lần ghé: 5 (khu Hà Nội theo tuyến), KH1 xa điểm, 1 ảnh, 2 dòng trên kệ, thu 50.000")
    vd = call("GET", f"/dms/visits/{v1['id']}", tok=GS)
    check(len(vd["stock"]) == 2 and len(vd["order_lines"]) == 3 and len(vd["collections"]) == 1, "chi tiết lần ghé: hàng trên kệ, dòng đơn (có quà), tiền thu")
    at = call("GET", f"/dms/visits/{v1['id']}/attachments", tok=GS)
    check(len(at["files"]) == 1 and at["can_add"] is False, "ảnh lần ghé xem qua đính kèm (giám sát chỉ xem)")
    call("GET", f"/dms/visits/{v1['id']}/attachments", expect=403, tok=X)
    call("GET", f"/dms/requests/{new['id']}/attachments", expect=403, tok=X)
    ol = call("GET", f"/dms/outlets?areaId={hn}", tok=GS)
    check(sorted(o["code"] for o in ol) == ["KH1", "KH2", "KH5"] and next(o for o in ol if o["code"] == "KH1")["visits_30d"] == 2, "điểm bán khu Hà Nội: KH1, KH2, KH5")

    # ---------------- thủ quỹ ghi sổ phiếu thu
    cl = call("GET", "/dms/collections", tok=GS)
    check(len(cl) == 1 and N(cl[0]["amount"]) == 50000, "tiền thu chờ nộp: 1 khoản 50.000")
    call("POST", f"/dms/collections/{cl[0]['id']}/confirm", expect=403, tok=GS)
    call("POST", f"/dms/collections/{cl[0]['id']}/confirm")
    call("POST", f"/dms/collections/{cl[0]['id']}/confirm", expect=409)
    check(call("GET", "/dms/collections") == [] and F("GET", "/me")["cash_holding"] == 0 and len(call("GET", "/dms/collections?all=true")) == 1, "đã ghi sổ: hết tiền đang giữ")

    # ---------------- xoá bị chặn khi đã dùng
    call("DELETE", f"/dms/areas/{hn}", expect=400)
    call("DELETE", f"/dms/routes/{t1}", expect=400)
    call("DELETE", f"/dms/areas/{mn}", expect=400)

    # ---------------- thời hạn lưu: lần ghé cũ hơn hạn → bỏ toạ độ, ảnh
    sql(f"update dms_visits set visit_date = visit_date - 40 where client_id = '{c1}'")
    call("PUT", "/dms/settings", {**SET, "retention_days": 30})
    call("POST", "/admin/ops/jobs/dms-retention/run", expect=(200, 202, 204))
    import time; time.sleep(3)
    pg = sql(f"select coalesce(checkin_lat::text, 'null'), (select count(*) from attachments a where a.dms_visit_id = v.id) from dms_visits v where client_id = '{c1}'")
    check(pg == "null|0", f"dọn quá hạn lưu: lần ghé KH1 không còn toạ độ, ảnh ({pg})")
    check(sql(f"select count(*) from dms_visits where company_id = {cid} and checkin_lat is not null") == "3", "lần ghé trong hạn giữ nguyên toạ độ")
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T381'") or None
    if cid:
        pre = ("dms_collections", "dms_photos", "attachments", "dms_visits", "dms_outlet_requests", "dms_routes", "dms_outlets", "dms_areas", "dms_outlet_types", "dms_reasons",
               "dms_settings", "approval_requests", "vouchers", "orders", "promotions", "price_lists", "credit_settings")
        post = ("stat_codes", "items", "partners", "warehouses", "audit_log")
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in pre) + "".join(f"delete from {t} where company_id = {cid}; " for t in post)
                  + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T381NV", "T381GS"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T381'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
