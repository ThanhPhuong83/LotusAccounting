import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông GIAO HÀNG ĐIỂM BÁN (migration 318): văn phòng phân phiếu giao hàng / hoá đơn bán cho người giao (quyền dms.deliver); chờ xác nhận thì chưa lập hoá đơn được; người giao xác nhận
# số khách nhận (theo đơn vị của dòng), lý do thiếu, người nhận, ảnh, gửi lại không trùng; hoá đơn theo số nhận; phần thiếu nhập lại kho (Nợ 156 / Có 157), đơn còn phải giao, tính lại giá
# xuất; lô, serial; hoá đơn bán giao thiếu → đề nghị trả hàng; huỷ nhập lại, huỷ xác nhận, khu vực phụ trách. Chạy: python tests/live/t387.py run | clean. Đơn vị T387.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state387.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t387nv", "t387gs", "t387gs2", "t387tx")
PW = "T387@pass1x"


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
    cid = call("POST", "/companies", {"code": "T387", "name": "Đơn vị thử giao hàng", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", **k})["id"]
    ia, ib, iss = I("A", "Sữa hộp A", sale_price=10000), I("B", "Bánh B", sale_price=20000, track_lot=True, track_expiry=True), I("S", "Nồi điện S", sale_price=500000, track_serial=True, warranty_months=12)
    call("PUT", f"/items/{ia}/units", {"units": [{"unit": "Thùng", "factor": 24}]})
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2, kh3, kh4 = P("KH1", "Tạp hoá Hồng", address="12 Hàng Bông", phone="0900 000 001"), P("KH2", "Tạp hoá Lan"), P("KH3", "Tạp hoá Hải"), P("KH4", "Khách không phải điểm bán")
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp", "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    roles = {}
    for code, perms in (("T387NV", ["dms.field"]), ("T387GS", ["dms.view", "voucher.view", "voucher.edit", "voucher.post"]), ("T387GS2", ["dms.view"]), ("T387TX", ["dms.deliver"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    for u, role, n in (("t387nv", "T387NV", "Nhân viên thị trường"), ("t387gs", "T387GS", "Giám sát Hà Nội"), ("t387gs2", "T387GS2", "Giám sát Hải Phòng"), ("t387tx", "T387TX", "Người giao hàng")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": n, "email": None, "password": PW, "role_id": roles[role],
                                         "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    NV, GS, GS2, TX = (TK[u] for u in USERS)
    SET = {"checkin_radius_m": 200, "radius_block": False, "photo_required": False, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111", "warehouse_id": k1,
           "delivery_days": 1, "retention_days": None}
    call("PUT", "/dms/settings", SET)
    check(call("GET", "/dms/settings")["delivery_photo"] is False, "mặc định: không bắt buộc ảnh giao hàng")
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})
    call("POST", "/dms/reasons", {"code": "X", "name": "Sai loại", "kind": "abc", "is_active": True}, expect=400)
    hong = call("POST", "/dms/reasons", {"code": "HONG", "name": "Hàng hỏng", "kind": "delivery", "is_active": True})["id"]
    du = call("POST", "/dms/reasons", {"code": "DU", "name": "Khách còn hàng", "kind": "delivery", "is_active": True})["id"]
    A = lambda c, n, sup=None: call("POST", "/dms/areas", {"code": c, "name": n, "parent_id": None, "supervisor_user_id": sup, "stat_code_id": None, "is_active": True})["id"]
    hn, hp = A("HN", "Hà Nội", uid["t387gs"]), A("HP", "Hải Phòng", uid["t387gs2"])
    for p, area in ((kh1, hn), (kh2, hn), (kh3, hp)):
        call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": tp, "channel_id": None, "area_id": area, "lat": 21.0285, "lng": 105.8542, "opening_hours": None, "status": "active"})
    me = call("GET", "/dms/field/me", tok=NV)
    check([r["code"] for r in me["reasons"]] == ["DONG"], "lý do giao thiếu không hiện khi ra điểm không đặt hàng")

    def V(t, partner, lines, expect=200, post=True, date=0, order=None, **k):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": DD(date), "posting_date": DD(date), "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": t, "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": DD(date), "due_date": None,
            "order_id": order, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "cost_method": None, "costs": None, **k,
            "lines": [{"warehouse_id": k1, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None,
                       "vat_rate": 10 if t in ("HD", "MH", "TL") else None, **l} for l in lines]}, expect)
    GET = lambda vid: call("GET", f"/trade-vouchers/{vid}")
    mh = V("MH", ncc, [{"item_id": ia, "quantity": 240, "unit_price": 6000}, {"item_id": ib, "quantity": 50, "unit_price": 12000, "lot_no": "L1", "expiry_date": DD(200)},
                       {"item_id": iss, "quantity": 3, "unit_price": 300000, "serials": ["S1", "S2", "S3"]}], date=-5)["id"]
    lot = int(sql(f"select id from trade_lines where voucher_id = {mh} and line_no = 2"))
    acc157 = lambda: N(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account = '157'"))
    stock = lambda i: N(sql(f"select coalesce(sum(qty_in - qty_out), 0) from stock_entries where company_id = {cid} and item_id = {i}"))
    D = lambda m, path, body=None, expect=200, tok=None: call(m, "/dms/deliveries" + path, body, expect, tok=tok or GS)
    T = lambda m, path, body=None, expect=200, tok=None: call(m, "/dms/deliver" + path, body, expect, tok=tok or TX)

    # ---------------- đơn bán → phiếu giao hàng → phân người giao
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": DD(0), "delivery_date": DD(0), "partner_id": kh1, "description": "đơn", "status": "open", "currency": "VND", "exchange_rate": 1,
              "lines": [{"item_id": ia, "description": None, "quantity": 48, "unit_price": 10000, "discount_rate": None, "discount_amount": None, "vat_rate": 10},
                        {"item_id": iss, "description": None, "quantity": 2, "unit_price": 500000, "discount_rate": None, "discount_amount": None, "vat_rate": 10}]})["id"]
    ol = [l["id"] for l in call("GET", f"/orders/{so}")["lines"]]
    xk = V("XK", kh1, [{"item_id": ia, "quantity": 48, "uom": "Thùng", "uom_quantity": 2, "uom_factor": 24, "order_line_id": ol[0]}, {"item_id": iss, "quantity": 2, "order_line_id": ol[1], "serials": ["S1", "S2"]}],
           order=so, delivery=True)["id"]
    hd = V("HD", kh2, [{"item_id": ib, "quantity": 10, "unit_price": 20000, "source_line_id": lot}, {"item_id": ia, "quantity": 5, "unit_price": 10000}])["id"]
    xk3 = V("XK", kh3, [{"item_id": ia, "quantity": 10}], delivery=True)["id"]
    V("XK", kh4, [{"item_id": ia, "quantity": 1}], delivery=True)
    nhap = V("XK", kh1, [{"item_id": ia, "quantity": 1}], delivery=True, post=False)["id"]
    check(acc157() == 48 * 6000 + 600000 + 11 * 6000, f"157 sau giao: {acc157()}")
    new = D("GET", "?view=new")
    check({r["voucher_id"] for r in new} == {xk, hd}, f"chờ phân: phiếu giao + hoá đơn của khu vực mình, đã ghi sổ, là điểm bán ({[r['voucher_no'] for r in new]})")
    check({r["voucher_id"] for r in D("GET", "?view=new", tok=GS2)} == {xk3}, "người phụ trách khu vực khác thấy điểm bán khu vực mình")
    xn = next(r for r in new if r["voucher_id"] == xk)
    check("Thùng" in xn["lines"] and xn["order_no"], f"dòng hàng theo đơn vị của phiếu: {xn['lines']}")
    ppl = [p["username"] for p in D("GET", "/people")]
    check("t387tx" in ppl and "t387nv" not in ppl, f"người giao: chỉ tài khoản có quyền dms.deliver ({ppl})")
    AS = lambda ids, u="t387tx", expect=200, tok=None: D("POST", "/assign", {"voucher_ids": ids, "user_id": uid[u], "plan_date": DD(0), "note": "Giao trước 11 giờ"}, expect, tok)
    AS([xk], "t387nv", 400); AS([xk3], expect=403); AS([nhap], expect=409)
    call("GET", "/dms/deliveries", tok=TX, expect=403); call("GET", "/dms/deliver", tok=NV, expect=403)
    AS([xk, hd]); AS([xk], expect=409)
    INV = lambda q, s=2, expect=200: V("HD", kh1, [{"item_id": ia, "quantity": q, "unit_price": 10000, "order_line_id": ol[0], "delivery_line_id": dl[0]},
                                                   *([{"item_id": iss, "quantity": s, "unit_price": 500000, "order_line_id": ol[1], "delivery_line_id": dl[1]}] if s else [])], expect, order=so)
    dl = [int(x) for x in sql(f"select id from trade_lines where voucher_id = {xk} order by line_no").split()]
    INV(48, expect=409)
    pend = call("GET", f"/deliveries/pending?partnerId={kh1}")
    check(all(p["pod_status"] == "assigned" for p in pend) and len(pend) == 2, "chờ xác nhận giao: chưa lập hoá đơn được")

    # ---------------- điện thoại
    ph = T("GET", "")
    rx = next(r for r in ph["rows"] if r["voucher_type"] == "XK"); rh = next(r for r in ph["rows"] if r["voucher_type"] == "HD")
    check(len(ph["rows"]) == 2 and rx["address"] == "12 Hàng Bông" and N(rx["lines"][0]["shipped"]) == 2 and rx["lines"][0]["unit"] == "Thùng" and rx["lines"][1]["serials"] == "S1, S2", "điện thoại: việc của mình, số theo đơn vị của dòng, serial")
    check(rx["total_amount"] is None and N(rh["total_amount"]) == 275000 and [r["code"] for r in ph["reasons"]] == ["DU", "HONG"], "hoá đơn hiện giá trị; lý do giao thiếu")
    did, hid = rx["id"], rh["id"]
    CF = lambda i, lines, expect=200, cl=None, recv="Chị Hồng", tok=None: T("POST", f"/{i}/confirm", {"client_id": cl or U(), "receiver": recv, "note": None, "at": None,
                                                                    "lines": [{"line_no": n, "received": q, "reason_id": r, "note": t} for n, q, r, t in lines]}, expect, tok)
    CF(did, [(1, 2, None, None), (2, 2, None, None)], expect=400, recv=" ")
    CF(did, [(1, 2, None, None), (2, 2, None, None)], expect=400, recv="a" * 101)
    CF(did, [(1, 2, None, None)], expect=409)
    CF(did, [(1, 2.5, None, None), (2, 2, None, None)], expect=400)
    CF(did, [(1, 1.5, None, None), (2, 2, None, None)], expect=400)
    CF(did, [(1, 1.5, me["reasons"][0]["id"], None), (2, 2, None, None)], expect=400)
    call("PUT", "/dms/settings", {**SET, "delivery_photo": True})
    OKL = [(1, 1.5, hong, "móp nửa thùng"), (2, 1, du, None)]
    CF(did, OKL, expect=409)
    PH = lambda i, c, expect=200, tok=None: T("POST", f"/{i}/photos", {"client_id": c, "file_name": "bien-nhan.png", "data": png()}, expect, tok)
    pc = U(); p1 = PH(did, pc)["id"]
    check(PH(did, pc)["id"] == p1, "gửi lại ảnh: không trùng")
    call("PUT", "/dms/settings", SET)
    check(call("GET", "/dms/settings")["delivery_photo"] is True, "không gửi tuỳ chọn ảnh: giữ nguyên")
    k = U()
    CF(did, OKL, cl=k); CF(did, OKL, cl=k); CF(did, OKL, expect=409)
    check(sql(f"select string_agg(trim_scale(received)::text, ',' order by line_no) from dms_delivery_lines where delivery_id = {did}") == "36,1", "1,5 thùng = 36 hộp")

    # ---------------- văn phòng: giao thiếu, hoá đơn theo số nhận, nhập lại kho
    df = D("GET", "?view=diff")
    check([r["id"] for r in df] == [did] and "Hàng hỏng, móp nửa thùng" in df[0]["diff"] and df[0]["receiver"] == "Chị Hồng" and df[0]["photos"] == 1, f"thẻ Giao thiếu: {df[0]['diff'] if df else None}")
    nt = lambda tok: [x["count"] for x in call("GET", "/notifications", tok=tok)["items"] if x["key"] == "dms-deliveries"]
    check(nt(GS) == [1] and nt(GS2) == [], "chuông: người phụ trách khu vực thấy lần giao thiếu chưa xử lý")
    D("GET", f"/{did}", expect=403, tok=GS2); call("GET", f"/dms/deliveries/{did}/attachments", expect=403, tok=GS2)
    check(len(call("GET", f"/dms/deliveries/{did}/attachments", tok=GS)["files"]) == 1, "văn phòng xem ảnh giao hàng")
    pend = {p["item_id"]: p for p in call("GET", f"/deliveries/pending?partnerId={kh1}")}
    check(N(pend[ia]["remaining_qty"]) == 36 and N(pend[iss]["remaining_qty"]) == 1, "còn lập hoá đơn: theo số khách nhận")
    INV(48, 1, expect=400)
    call("POST", f"/trade-vouchers/{xk}/unpost", {}, expect=409); call("DELETE", f"/trade-vouchers/{xk}", expect=409)
    D("POST", f"/{did}/return", {"date": DD(0), "lines": [{"line_no": 2, "serials": ["S3"]}]}, expect=400)
    D("POST", f"/{did}/return", {"date": DD(0), "lines": []}, expect=400)
    D("POST", f"/{did}/return", {"date": DD(-1), "lines": [{"line_no": 2, "serials": ["S2"]}]}, expect=400)
    s0, t0 = stock(ia), acc157()
    nk = D("POST", f"/{did}/return", {"date": DD(0), "lines": [{"line_no": 2, "serials": ["S2"]}]})["voucher_id"]
    check(stock(ia) == s0 + 12 and acc157() == t0 - 12 * 6000 - 300000, f"nhập lại 12 hộp + 1 nồi: kho tăng, 157 giảm đúng giá vốn ({t0} → {acc157()})")
    check(sql(f"select string_agg(distinct account || '/' || contra_account, ',') from ledger_entries where voucher_id = {nk} and debit > 0") in ("1561/157", "156/157"), "định khoản Nợ 156 / Có 157")
    ol_ = {l["item_id"]: l for l in call("GET", f"/orders/{so}")["lines"]}
    check(N(ol_[ia]["delivered_qty"]) == 36 and N(ol_[iss]["delivered_qty"]) == 1, "đơn: phần nhập lại còn phải giao")
    call("DELETE", f"/trade-vouchers/{nk}", expect=409); call("POST", f"/trade-vouchers/{nk}/unpost", {}, expect=409)
    D("POST", f"/{did}/return", {"date": DD(0), "lines": []}, expect=409)
    h1 = INV(36, 1)["id"]
    base157 = 11 * 6000
    check(acc157() == base157, f"lập hoá đơn theo số nhận: 157 của phiếu giao về 0 ({acc157()})")
    check(N(sql(f"select sum(debit) from ledger_entries where voucher_id = {h1} and account like '632%'")) == 36 * 6000 + 300000, "giá vốn hoá đơn = phần khách nhận")
    INV(1, 0, expect=400)
    call("POST", f"/dms/deliveries/{did}/unconfirm", {}, expect=409)
    r = next(x for x in D("GET", "?view=confirmed") if x["id"] == did)
    check(r["invoiced"] and r["return_voucher_no"] and not [x for x in D("GET", "?view=diff") if x["id"] == did] and nt(GS) == [], "đã nhập lại: hết khỏi Giao thiếu, hết chuông")
    sr = next(x for x in call("GET", "/serials?q=S2") if x["serial_no"] == "S2") if isinstance(call("GET", "/serials?q=S2"), list) else None
    check(sql(f"select count(*) from trade_line_serials m join trade_lines t on t.id = m.trade_line_id join serials s on s.id = m.serial_id where t.voucher_id = {nk} and s.serial_no = 'S2'") == "1", "serial S2 trên phiếu nhập lại")

    # ---------------- tính lại giá xuất: phiếu nhập lại, hoá đơn theo giá mới, 157 vẫn khớp
    V("MH", ncc, [{"item_id": ia, "quantity": 240, "unit_price": 9000}], date=-4)
    call("POST", "/inventory/recalc-cost", {"from": DD(-10), "to": DD(0)})
    cx, cn, ch = (N(sql(f"select sum(cost_amount) from trade_lines where voucher_id = {v} and item_id = {ia}")) for v in (xk, nk, h1))
    check(cx == 48 * 7500 and cn == 12 * 7500 and ch == 36 * 7500, f"tính lại giá xuất 7.500: phiếu giao {cx}, nhập lại {cn}, hoá đơn {ch}")
    check(acc157() == 11 * 7500, f"157 sau tính lại: {acc157()}")
    # giao tiếp phần còn phải giao: serial S2 xuất lại cùng ngày
    xk2 = V("XK", kh1, [{"item_id": ia, "quantity": 12, "order_line_id": ol[0]}, {"item_id": iss, "quantity": 1, "order_line_id": ol[1], "serials": ["S2"]}], order=so, delivery=True)["id"]
    call("DELETE", f"/trade-vouchers/{xk2}")

    # ---------------- huỷ nhập lại, huỷ xác nhận
    D("DELETE", f"/{did}/return")
    check(acc157() == 11 * 7500 + 12 * 7500 + 300000 and [x["id"] for x in D("GET", "?view=diff")] == [did], "huỷ nhập lại: phần thiếu trở lại 157, chờ xử lý")
    call("DELETE", f"/trade-vouchers/{h1}")
    D("POST", f"/{did}/unconfirm", {}, expect=403)
    call("POST", f"/dms/deliveries/{did}/unconfirm", {})
    check(T("GET", "")["rows"][0]["status"] == "assigned", "huỷ xác nhận: về đang giao")
    D("DELETE", f"/{did}", expect=403)
    CF(did, [(1, 0, du, None), (2, 0, du, None)])
    nk = D("POST", f"/{did}/return", {"date": DD(0), "lines": []})["voucher_id"]
    check(acc157() == 11 * 7500 and call("GET", f"/deliveries/pending?partnerId={kh1}") == [], "khách không nhận gì: nhập lại hết, không còn hàng lập hoá đơn")

    # ---------------- hoá đơn bán kiêm xuất kho: giao thiếu → đề nghị trả hàng
    call("PUT", "/dms/settings", {**SET, "delivery_photo": False})
    CF(hid, [(1, 8, hong, None), (2, 5, None, None)], recv="Cô Lan")
    rt = call("GET", "/dms/returns?status=pending", tok=GS)
    check(len(rt) == 1 and rt[0]["delivery_id"] == hid and rt[0]["visit_id"] is None and "B × 2 (lô L1)" in rt[0]["lines"], f"đề nghị trả hàng từ giao thiếu: {rt[0]['lines'] if rt else None}")
    check(call("GET", "/dms/returns?status=pending", tok=GS2) == [], "khu vực khác không thấy")
    D("POST", f"/{hid}/return", {"date": DD(0), "lines": []}, expect=400)
    rd = call("GET", f"/dms/returns/{rt[0]['id']}", tok=GS)
    check(N(rd["lines"][0]["quantity"]) == 2 and nt(GS) == [1], "chi tiết đề nghị, chuông còn 1")
    call("PUT", f"/dms/reasons/{hong}", {"code": "HONG", "name": "Hàng hỏng, vỡ", "is_active": True})
    check(sql(f"select kind from dms_reasons where id = {hong}") == "delivery", "sửa lý do không gửi loại: giữ loại")
    call("PUT", f"/dms/reasons/{hong}", {"code": "HONG", "name": "Hàng hỏng", "kind": "no_order", "is_active": True}, expect=409)
    hl = int(sql(f"select id from trade_lines where voucher_id = {hd} and line_no = 1"))
    tl = V("TL", kh2, [{"item_id": ib, "quantity": 2, "unit_price": 20000, "source_line_id": hl}])["id"]
    call("POST", f"/dms/returns/{rt[0]['id']}/link", {"voucher_id": tl, "note": None}, tok=GS)
    check(nt(GS) == [] and D("GET", "?view=diff") == [], "gắn phiếu trả lại: hết việc")
    call("POST", f"/dms/deliveries/{hid}/unconfirm", {}, expect=409)

    # ---------------- bỏ giao
    AS([xk3], tok=GS2); d3 = next(r["id"] for r in D("GET", "?view=assigned", tok=GS2))
    D("DELETE", f"/{d3}", expect=403); T("POST", f"/{d3}/confirm", {"client_id": U(), "receiver": "x", "note": None, "lines": []}, expect=409)
    D("DELETE", f"/{d3}", tok=GS2)
    check({r["voucher_id"] for r in D("GET", "?view=new", tok=GS2)} == {xk3}, "bỏ giao: trở lại chờ phân")
    h3 = V("HD", kh3, [{"item_id": ia, "quantity": 10, "unit_price": 10000, "delivery_line_id": int(sql(f"select id from trade_lines where voucher_id = {xk3}"))}])["id"]
    check(D("GET", "?view=new", tok=GS2) == [], "đã lập hoá đơn: không còn chờ phân")
    AS([xk3], expect=409, tok=GS2)
    # để lại cho phần giao diện: một phiếu đang giao, một phiếu giao thiếu có serial, một phiếu chờ phân
    g1 = V("XK", kh1, [{"item_id": ia, "quantity": 24, "uom": "Thùng", "uom_quantity": 1, "uom_factor": 24}, {"item_id": ib, "quantity": 5, "source_line_id": lot}], delivery=True)["id"]
    g2 = V("XK", kh2, [{"item_id": iss, "quantity": 2, "serials": ["S1", "S2"]}], delivery=True)["id"]
    V("XK", kh2, [{"item_id": ia, "quantity": 6}], delivery=True)
    AS([g1, g2])
    d2 = next(r["id"] for r in D("GET", "?view=assigned") if r["voucher_id"] == g2)
    PH(d2, U()); CF(d2, [(1, 1, du, "khách chỉ lấy một")], recv="Cô Lan")
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T387'") or None
    if cid:
        pre = ("dms_npp_settlements", "dms_npp_stock", "dms_npp_receipts", "dms_npp_counts", "dms_display_rewards", "dms_display_checks", "dms_display_regs",
               "dms_display_programs", "einvoices", "dms_collections", "dms_photos", "attachments", "dms_returns", "dms_deliveries", "dms_visits", "dms_vans", "dms_npp_orders", "dms_distributor_users",
               "dms_outlet_requests", "dms_routes", "dms_outlets", "promotions", "dms_areas", "dms_outlet_types", "dms_reasons", "dms_settings", "approval_requests", "vouchers",
               "orders", "credit_settings")
        print(sql(f"delete from dms_distributor_areas where distributor_id in (select id from dms_distributors where company_id = {cid}); "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in pre) + f"delete from dms_distributors where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T387NV", "T387GS", "T387GS2", "T387TX"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T387'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
