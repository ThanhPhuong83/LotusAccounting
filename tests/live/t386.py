import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông ĐỀ NGHỊ GIÁ tại điểm bán (migration 317): nhân viên nhập giá đề nghị + lý do trên dòng đơn → quá ngưỡng của đơn vị thì đơn nháp chờ duyệt (không mở, không sửa,
# không lập hoá đơn), trong ngưỡng thì mở luôn và ghi lại; người phụ trách khu vực duyệt (đơn mở, qua hạn mức nợ) / từ chối (huỷ đơn); không tự duyệt; nhân viên được báo;
# dòng đề nghị không cộng khuyến mại; bán trên xe, điểm bán của nhà phân phối, đơn vị tắt tính năng thì chặn. Chạy: python tests/live/t386.py run | clean. Đơn vị T386.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state386.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t386nv", "t386gs", "t386gs2", "t386x")
PW = "T386@pass1x"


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
    good = code in expect if isinstance(expect, tuple) else code == expect or (expect == 200 and code == 204)
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


def png():
    raw = b"\x00\xff\x00\x00"
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return base64.b64encode(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")).decode()


N = lambda v: round(float(v or 0), 3)
U = lambda: str(uuid.uuid4())
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T386", "name": "Đơn vị thử đề nghị giá", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    xe = call("POST", "/warehouses", {"code": "XE1", "name": "Xe 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", **k})["id"]
    ia, ib, ic, qua = I("A", "Sữa hộp A", sale_price=10000), I("B", "Bánh B", sale_price=20000), I("C", "Kẹo C chưa có giá"), I("QUA", "Quà tặng", sale_price=0)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2, kh3, np1 = P("KH1", "Tạp hoá Hồng"), P("KH2", "Tạp hoá Lan"), P("KH3", "Tạp hoá Hải"), P("NPP1", "Nhà phân phối Hải Phòng")
    call("POST", "/promotions", {"code": "M10T1", "name": "Mua 10 A tặng 1 quà", "valid_from": DD(-30), "valid_to": DD(30), "is_active": True, "min_qty": 0, "min_amount": 0,
                                 "kind": "gift", "item_id": ia, "gift_item_id": qua, "gift_qty": 1, "per_qty": 10})
    call("POST", "/promotions", {"code": "B10", "name": "Bánh B giảm 10%", "valid_from": DD(-30), "valid_to": DD(30), "is_active": True, "min_qty": 0, "min_amount": 0,
                                 "kind": "percent", "item_id": ib, "discount_rate": 10})
    roles = {}
    for code, perms in (("T386NV", ["dms.field"]), ("T386GS", ["dms.view"]), ("T386GS2", ["dms.view", "dms.field"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    for u, role, n in (("t386nv", "T386NV", "Nhân viên thị trường"), ("t386gs", "T386GS", "Giám sát Hà Nội"), ("t386gs2", "T386GS2", "Giám sát Hải Phòng"), ("t386x", "T386GS", "Người xem")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": n, "email": None, "password": PW, "role_id": roles[role],
                                         "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    GS, X = TK["t386gs"], TK["t386x"]
    F = lambda method, path, body=None, expect=200, who="t386nv": call(method, "/dms/field" + path, body, expect, tok=TK[who])
    SET = {"checkin_radius_m": 200, "radius_block": False, "photo_required": False, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111", "warehouse_id": k1,
           "delivery_days": 1, "retention_days": None}
    call("PUT", "/dms/settings", SET)
    s0 = call("GET", "/dms/settings")
    check(s0["price_request"] is True and N(s0["price_tolerance"]) == 0, "mặc định: cho đề nghị giá, ngưỡng 0%")
    call("PUT", "/dms/settings", {**SET, "price_tolerance": 101}, expect=400)
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})
    A = lambda c, n, sup=None: call("POST", "/dms/areas", {"code": c, "name": n, "parent_id": None, "supervisor_user_id": sup, "stat_code_id": None, "is_active": True})["id"]
    hn, hp = A("HN", "Hà Nội", uid["t386gs"]), A("HP", "Hải Phòng", uid["t386gs2"])
    for p, area in ((kh1, hn), (kh2, hn), (kh3, hp)):
        call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": tp, "channel_id": None, "area_id": area, "lat": 21.0285, "lng": 105.8542, "opening_hours": None, "status": "active"})
    wd = TODAY.isoweekday()
    call("POST", "/dms/routes", {"code": "T1", "name": "Tuyến 1", "area_id": hn, "user_id": uid["t386nv"], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                 "outlets": [{"partner_id": p, "weekday": wd, "freq": "w", "seq": n + 1} for n, p in enumerate((kh1, kh2, kh3))]})
    L = lambda item, qty, price=None, reason=None, uom=None: {"item_id": item, "quantity": qty, "uom": uom, "price": price, "reason": reason}

    def visit(p, who="t386nv"):
        c = U()
        F("POST", "/checkin", {"client_id": c, "partner_id": p, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None}, who=who)
        return c
    OUT = lambda c, who="t386nv": F("POST", f"/visits/{c}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None}, who=who)
    ORD = lambda c, lines, expect=200, cl=None, who="t386nv": F("POST", f"/visits/{c}/order", {"client_id": cl or U(), "lines": lines, "delivery_date": None, "note": None}, expect, who=who)

    # ---------------- tính đơn: giá quy định sau khuyến mại; dòng đề nghị không cộng khuyến mại, không tặng hàng
    check(F("GET", f"/outlets/{kh1}")["can_ask_price"] is True, "điểm bán của đơn vị: đề nghị giá được")
    F("POST", "/quote", {"partner_id": kh1, "lines": [L(ia, 12, 9500)]}, expect=400)
    F("POST", "/quote", {"partner_id": kh1, "lines": [L(ia, 12, 0, "x")]}, expect=400)
    F("POST", "/quote", {"partner_id": kh1, "lines": [L(ia, 12, 9500.123, "x")]}, expect=400)
    q = F("POST", "/quote", {"partner_id": kh1, "lines": [L(ia, 12, 9500, "Đối thủ bán 9.500"), L(ib, 2)]})
    la, lb = q["lines"][0], q["lines"][1]
    check(la["ask"] and N(la["ask"]["list_price"]) == 10000 and N(la["unit_price"]) == 9500 and N(la["discount"]) == 0 and N(la["amount"]) == 114000, f"A: đề nghị 9.500, quy định 10.000 ({la['ask']})")
    check(not any(l["gift"] for l in q["lines"]) and lb["ask"] is None and N(lb["discount"]) == 4000, "A giá đề nghị: không tặng quà; B vẫn giảm 10%")
    check(N(q["total"]) == 165000, f"tổng (114.000 + 36.000) × 1,1 = 165.000: {q['total']}")
    q = F("POST", "/quote", {"partner_id": kh1, "lines": [L(ib, 2, 18000, None)]})
    check(q["lines"][0]["ask"] is None and N(q["lines"][0]["discount"]) == 4000, "đề nghị đúng bằng giá quy định (đã trừ khuyến mại): bỏ đề nghị, giữ khuyến mại")

    # ---------------- quá ngưỡng 0%: đơn nháp chờ duyệt
    c1 = visit(kh1); o1 = U()
    r1 = ORD(c1, [L(ia, 12, 9500, "Đối thủ bán 9.500"), L(ib, 2)], cl=o1)
    check(r1["status"] == "draft" and "Giá đề nghị chờ duyệt" in (r1["hold"] or "") and N(r1["total"]) == 165000, f"đơn nháp chờ duyệt: {r1['hold']}")
    check(ORD(c1, [], cl=o1)["order_no"] == r1["order_no"] and sql(f"select count(*) from dms_price_requests where company_id = {cid}") == "1", "gửi lại: không trùng đơn, đề nghị")
    OUT(c1); oid = r1["order_id"]
    call("PUT", f"/orders/{oid}/status", {"status": "open"}, expect=(400, 409))
    OI = {"kind": "SO", "order_no": r1["order_no"], "order_date": DD(0), "delivery_date": None, "partner_id": kh1, "description": "sửa", "status": "draft",
          "lines": [{"item_id": ia, "description": None, "quantity": 1, "unit_price": 1, "discount_rate": None, "vat_rate": 10}]}
    call("PUT", f"/orders/{oid}", OI, expect=409)
    TV = lambda order, partner, lines, expect=200: call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": DD(0), "posting_date": DD(0),
        "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None, "description": "BH", "header_account": None, "invoice_series": None,
        "invoice_no": None, "invoice_date": DD(0), "due_date": None, "order_id": order, "attachments_count": 0, "post": False, "currency": "VND", "exchange_rate": 1, "cost_method": None,
        "costs": None, "lines": [{"warehouse_id": k1, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                                  "order_line_id": None, "vat_rate": 10, **l} for l in lines]}, expect)
    TV(oid, kh1, [{"item_id": ia, "quantity": 12, "unit_price": 9500}], expect=400)
    nt = lambda tok: [x for x in call("GET", "/notifications", tok=tok)["items"] if x["key"] == "dms-prices"]
    check(len(nt(GS)) == 1 and nt(X) == [] and nt(TK["t386gs2"]) == [], "chuông: chỉ người phụ trách khu vực thấy đề nghị chờ duyệt")

    # ---------------- duyệt
    pl = call("GET", "/dms/price-requests?status=pending", tok=GS)
    check(len(pl) == 1 and pl[0]["order_no"] == r1["order_no"] and N(pl[0]["worst_pct"]) == -5 and not pl[0]["mine"], f"danh sách chờ duyệt: lệch {pl[0]['worst_pct']}%")
    check(call("GET", "/dms/price-requests", tok=X) == [], "người ngoài khu vực không thấy")
    rid = pl[0]["id"]
    call("GET", f"/dms/price-requests/{rid}", expect=403, tok=X)
    call("POST", f"/dms/price-requests/{rid}/approve", {"note": None}, expect=403, tok=X)
    call("POST", f"/dms/price-requests/{rid}/approve", {"note": None}, expect=403, tok=TK["t386nv"])
    dt = call("GET", f"/dms/price-requests/{rid}", tok=GS)
    check(len(dt["lines"]) == 1 and dt["lines"][0]["reason"] == "Đối thủ bán 9.500" and len(dt["order_lines"]) == 2, "chi tiết: dòng đề nghị kèm lý do, dòng đơn")
    ap = call("POST", f"/dms/price-requests/{rid}/approve", {"note": "Đồng ý lần này"}, tok=GS)
    check(ap["hold"] is None and sql(f"select status from orders where id = {oid}") == "open", "duyệt: đơn mở")
    check(sql(f"select unit_price, quantity from order_lines where order_id = {oid} and item_id = {ia}").replace(".00", "").replace(".000", "").startswith("9500"), "đơn giữ giá đề nghị 9.500")
    call("POST", f"/dms/price-requests/{rid}/approve", {"note": None}, expect=409, tok=GS)
    check([(x["status"], x["decision_note"]) for x in F("GET", "/me")["price_news"]] == [("approved", "Đồng ý lần này")], "nhân viên được báo: đã duyệt")
    TV(oid, kh1, [{"item_id": ia, "quantity": 12, "unit_price": 9500}])

    # ---------------- từ chối → huỷ đơn
    c2 = visit(kh2)
    r2 = ORD(c2, [L(ib, 5, 15000, "Mua nhiều"), L(ic, 3, 5000, "Hàng mới")]); OUT(c2)
    check(r2["status"] == "draft" and "C 5.000" in r2["hold"], f"mặt hàng chưa có giá cũng chờ duyệt: {r2['hold']}")
    rid2 = call("GET", "/dms/price-requests?status=pending", tok=GS)[0]["id"]
    call("POST", f"/dms/price-requests/{rid2}/reject", {"note": " "}, expect=400, tok=GS)
    call("POST", f"/dms/price-requests/{rid2}/reject", {"note": "Dưới giá vốn"}, tok=GS)
    check(sql(f"select status from orders where id = {r2['order_id']}") == "cancelled" and "từ chối" in sql(f"select order_hold from dms_visits where client_id = '{c2}'"), "từ chối: huỷ đơn, lần ghé ghi lý do")
    hs = F("GET", "/history")["prices"]
    check(len(hs) == 2 and {h["status"] for h in hs} == {"approved", "rejected"}, "lịch sử điện thoại: 2 giá đề nghị")

    # ---------------- ngưỡng 5%: trong ngưỡng mở luôn, ghi lại; hạn mức nợ khi duyệt
    call("PUT", "/dms/settings", {**SET, "price_request": True, "price_tolerance": 5})
    call("PUT", "/dms/settings", SET)
    check(N(call("GET", "/dms/settings")["price_tolerance"]) == 5, "lưu tuỳ chọn không gửi ngưỡng: giữ 5%")
    c3 = visit(kh1); r3 = ORD(c3, [L(ia, 1, 9500, "Bớt lẻ")]); OUT(c3)
    check(r3["status"] == "open" and not r3["hold"], "lệch đúng 5%: đơn mở luôn")
    check([x["status"] for x in call("GET", "/dms/price-requests?status=auto", tok=GS)] == ["auto"], "ghi lại tình trạng trong ngưỡng")
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0})
    sql(f"update partners set credit_limit = 10000 where id = {kh2}")
    c4 = visit(kh2); r4 = ORD(c4, [L(ia, 10, 12000, "Giao xa")]); OUT(c4)
    rid4 = call("GET", "/dms/price-requests?status=pending", tok=GS)[0]["id"]
    ap4 = call("POST", f"/dms/price-requests/{rid4}/approve", {"note": None}, tok=GS)
    check("hạn mức" in (ap4["hold"] or "").lower() and sql(f"select status from orders where id = {r4['order_id']}") == "draft", f"giá cao hơn cũng phải duyệt; duyệt xong vượt hạn mức nợ: đơn vẫn nháp ({ap4['hold']})")

    # ---------------- văn phòng huỷ đơn → đề nghị huỷ theo
    sql(f"update partners set credit_limit = null where id = {kh2}")
    c5 = visit(kh2); r5 = ORD(c5, [L(ia, 10, 8000, "Cạnh tranh")]); OUT(c5)
    call("PUT", f"/orders/{r5['order_id']}/status", {"status": "cancelled"})
    check(sql(f"select status from dms_price_requests where order_id = {r5['order_id']}") == "cancelled", "huỷ đơn: đề nghị giá huỷ theo")

    # ---------------- người phụ trách khu vực tự đặt thì không tự duyệt
    call("POST", "/dms/routes", {"code": "T2", "name": "Tuyến 2", "area_id": hp, "user_id": uid["t386gs2"], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                 "outlets": [{"partner_id": kh3, "weekday": wd, "freq": "w", "seq": 1}]})
    c6 = visit(kh3, "t386gs2"); r6 = ORD(c6, [L(ia, 1, 5000, "Thử")], who="t386gs2"); OUT(c6, "t386gs2")
    p6 = call("GET", "/dms/price-requests?status=pending", tok=TK["t386gs2"])
    check(len(p6) == 1 and p6[0]["mine"], "người phụ trách thấy đề nghị của chính mình")
    call("POST", f"/dms/price-requests/{p6[0]['id']}/approve", {"note": None}, expect=403, tok=TK["t386gs2"])
    call("POST", f"/dms/price-requests/{p6[0]['id']}/approve", {"note": None})

    # ---------------- bán trên xe: giá chờ duyệt thì chặn, không để lại đơn
    call("POST", "/dms/vans", {"code": "X1", "name": "Xe 1", "warehouse_id": xe, "home_warehouse_id": k1, "user_id": uid["t386nv"], "plate_no": None, "einvoice_series_id": None, "is_active": True, "note": None})
    c7 = visit(kh1); n0 = sql(f"select count(*) from orders where company_id = {cid}")
    F("POST", f"/visits/{c7}/sale", {"client_id": U(), "lines": [L(ia, 1, 5000, "Thử")], "note": None}, expect=409)
    check(sql(f"select count(*) from orders where company_id = {cid}") == n0, "bán trên xe giá chờ duyệt: chặn, không để lại đơn")

    # ---------------- tắt tính năng; điểm bán của nhà phân phối
    call("PUT", "/dms/settings", {**SET, "price_request": False})
    check(F("GET", f"/outlets/{kh1}")["can_ask_price"] is False, "tắt: điện thoại không cho đề nghị")
    ORD(c7, [L(ia, 1, 5000, "Thử")], expect=400)
    call("PUT", "/dms/settings", {**SET, "price_request": True, "price_tolerance": 0})
    OUT_R = F("GET", "/me")["reasons"][0]["id"]
    F("POST", f"/visits/{c7}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": OUT_R, "note": None})
    call("POST", "/dms/distributors", {"partner_id": np1, "area_ids": [hp], "user_ids": [], "safety_days": 7, "sales_days": 30, "is_active": True, "note": None})
    check(F("GET", f"/outlets/{kh3}")["can_ask_price"] is False, "điểm bán của nhà phân phối: không đề nghị giá")
    c8 = visit(kh3)
    ORD(c8, [L(ia, 1, 5000, "Thử")], expect=400)
    F("POST", f"/visits/{c8}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": OUT_R, "note": None})
    # để lại một đề nghị chờ duyệt cho phần giao diện
    c9 = visit(kh1); ORD(c9, [L(ia, 20, 9000, "Đối thủ đang khuyến mại"), L(ib, 1)]); OUT(c9)
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T386'") or None
    if cid:
        pre = ("dms_npp_settlements", "dms_npp_stock", "dms_npp_receipts", "dms_npp_counts", "dms_display_rewards", "dms_display_checks", "dms_display_regs",
               "dms_display_programs", "einvoices", "dms_collections", "dms_photos", "attachments", "dms_visits", "dms_vans", "dms_npp_orders", "dms_distributor_users",
               "dms_outlet_requests", "dms_routes", "dms_outlets", "promotions", "dms_areas", "dms_outlet_types", "dms_reasons", "dms_settings", "approval_requests", "vouchers",
               "orders", "credit_settings")
        print(sql(f"delete from dms_distributor_areas where distributor_id in (select id from dms_distributors where company_id = {cid}); "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in pre) + f"delete from dms_distributors where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T386NV", "T386GS", "T386GS2"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T386'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
