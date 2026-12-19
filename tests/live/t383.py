import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông BÁN HÀNG HIỆN TRƯỜNG đợt 2 phần sau (docs/DE_XUAT_DMS.md, migration 312):
# khuyến mại theo kênh / khu vực (khu vực con) / loại điểm bán, mặt hàng không được khuyến mại (chặn khai, bỏ qua khi áp), ngân sách (hết thì không áp, áp lại trên chính
# đơn không tính phần của đơn), số / ngày thông báo; chương trình trưng bày: mức (mặt kệ, hàng bắt buộc, thưởng), đăng ký điểm bán (phạm vi khu vực, loại điểm bán, trùng),
# điện thoại chụp trưng bày (cần ảnh, hàng thiếu, gửi lại không trùng), chấm đạt / không đạt (không tự chấm, người không phụ trách), thưởng tháng (tháng chưa hết, đủ lần đạt)
# → trừ vào hoá đơn bán kế tiếp (chứng từ giảm giá chia theo thuế suất, gắn hoá đơn, chặn sửa / xoá, huỷ quyết toán) hoặc tặng hàng (đơn bán nháp hàng giá 0).
# Chạy: python tests/live/t383.py run | clean. Đơn vị T383.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state383.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t383nv", "t383nv2", "t383gs", "t383x")
PW = "T383@pass1x"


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
    cid = call("POST", "/companies", {"code": "T383", "name": "Đơn vị thử trưng bày, khuyến mại theo kênh", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, price, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                                         "sale_price": price, **k})["id"]
    ia, ib = I("A", "Sữa hộp A", 10000), I("B", "Bánh B", 20000)
    ic = I("C", "Rượu vang C", 50000, no_promotion=True)
    dv10 = I("DV10", "Dịch vụ trưng bày kệ", 1000000, item_type="service")
    dv8 = I("DV8", "Dịch vụ vận chuyển", 500000, item_type="service", vat_rate=8)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2, kh3, kh9 = P("KH1", "Tạp hoá Hồng"), P("KH2", "Siêu thị Lan"), P("KH3", "Cửa hàng Mai"), P("KH9", "Khách văn phòng")
    roles = {}
    for code, perms in (("T383NV", ["dms.field"]), ("T383GS", ["dms.view", "voucher.view"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    names = {"t383nv": "Nhân viên Bắc", "t383nv2": "Nhân viên Nam", "t383gs": "Giám sát Miền Bắc", "t383x": "Người xem"}
    for u, role in (("t383nv", "T383NV"), ("t383nv2", "T383NV"), ("t383gs", "T383GS"), ("t383x", "T383GS")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": names[u], "email": None, "password": PW, "role_id": roles[role],
                                         "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    F = lambda method, path, body=None, expect=200, who="t383nv": call(method, "/dms/field" + path, body, expect, tok=TK[who])
    GS, X = TK["t383gs"], TK["t383x"]
    call("PUT", "/dms/settings", {"checkin_radius_m": 200, "radius_block": False, "photo_required": False, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111",
                                  "warehouse_id": k1, "delivery_days": 1, "retention_days": None})
    gt = call("POST", "/stat-codes", {"code": "GT", "name": "Kênh truyền thống", "parent_id": None, "note": None, "is_active": True})["id"]
    mt = call("POST", "/stat-codes", {"code": "MT", "name": "Kênh hiện đại", "parent_id": None, "note": None, "is_active": True})["id"]
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    tp2 = call("POST", "/dms/outlet-types", {"code": "ST", "name": "Siêu thị mini", "is_active": True})["id"]
    r_dong = call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})["id"]
    mb = call("POST", "/dms/areas", {"code": "MB", "name": "Miền Bắc", "parent_id": None, "supervisor_user_id": uid["t383gs"], "stat_code_id": gt, "is_active": True})["id"]
    hn = call("POST", "/dms/areas", {"code": "HN", "name": "Hà Nội", "parent_id": mb, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    mn = call("POST", "/dms/areas", {"code": "MN", "name": "Miền Nam", "parent_id": None, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    OUT = lambda p, area, t, ch, lat, lng: call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": t, "channel_id": ch, "area_id": area, "lat": lat, "lng": lng, "opening_hours": None, "status": "active"})
    OUT(kh1, hn, tp, gt, 21.0285, 105.8542); OUT(kh2, hn, tp2, mt, 21.0300, 105.8500); OUT(kh3, mn, tp, gt, 10.7769, 106.7009)
    wd = TODAY.isoweekday()
    call("POST", "/dms/routes", {"code": "T1", "name": "Tuyến Hoàn Kiếm", "area_id": hn, "user_id": uid["t383nv"], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                 "outlets": [{"partner_id": kh1, "weekday": wd, "freq": "w", "seq": 1}, {"partner_id": kh2, "weekday": wd, "freq": "w", "seq": 2}]})
    call("POST", "/dms/routes", {"code": "T2", "name": "Tuyến Quận 1", "area_id": mn, "user_id": uid["t383nv2"], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                 "outlets": [{"partner_id": kh3, "weekday": wd, "freq": "w", "seq": 1}]})

    # ---------------- khuyến mại theo kênh / khu vực / loại điểm bán, hàng không được khuyến mại, ngân sách
    PR = lambda code, **k: {"code": code, "name": "KM " + code, "valid_from": DD(-1), "valid_to": DD(30), "partner_group_id": None, "item_id": None, "item_group_id": None,
                            "min_qty": 0, "min_amount": 0, "kind": "percent", "discount_rate": 10, "discount_amount": None, "gift_item_id": None, "gift_qty": None, "per_qty": None,
                            "note": None, "is_active": True, "channel_id": None, "area_id": None, "outlet_type_id": None, "budget_amount": None, "budget_gift_qty": None,
                            "notice_no": None, "notice_date": None, **k}
    call("POST", "/promotions", PR("X1", item_id=ic), expect=400)
    call("POST", "/promotions", PR("X2", kind="gift", discount_rate=None, gift_item_id=ic, gift_qty=1, per_qty=10), expect=400)
    call("POST", "/promotions", PR("X3", budget_amount=1000.5), expect=400)
    call("POST", "/promotions", PR("X4", notice_date=DD(5)), expect=400)
    p1 = call("POST", "/promotions", PR("P1", item_id=ia, channel_id=gt, area_id=mb, outlet_type_id=tp, notice_no="123/TB-SCT", notice_date=DD(-3)))["id"]
    call("PUT", f"/items/{ia}", {"code": "A", "name": "Sữa hộp A", "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                 "sale_price": 10000, "no_promotion": True}, expect=400)
    APPLY = lambda pid, lines, **k: call("POST", "/promotions/apply", {"partner_id": pid, "date": DD(0), "lines": lines, **k})
    LA = [{"item_id": ia, "quantity": 10, "unit_price": 10000}, {"item_id": ic, "quantity": 2, "unit_price": 50000}]
    r = APPLY(kh1, LA)
    check([a["code"] for a in r["applied"]] == ["P1"] and [d["index"] for d in r["discounts"]] == [0], "KH1 (kênh GT, Hà Nội thuộc Miền Bắc, tạp hoá): áp P1 cho sữa A")
    check(APPLY(kh2, LA)["applied"] == [] and APPLY(kh3, LA)["applied"] == [] and APPLY(kh9, LA)["applied"] == [],
          "KH2 (siêu thị, kênh MT), KH3 (Miền Nam), khách chưa là điểm bán: không áp P1")
    p2 = call("POST", "/promotions", PR("P2", discount_rate=5))["id"]
    r = APPLY(kh1, LA)
    check(sorted(a["code"] for a in r["applied"]) == ["P1"] and all(d["index"] != 1 for d in r["discounts"]), "rượu vang C không được khuyến mại: P2 (mọi hàng) không áp dòng C")
    call("PUT", f"/promotions/{p2}", PR("P2", discount_rate=5, is_active=False))
    # Ngân sách giảm tiền 8.000: đơn 1 giảm 5.000, đơn 2 chỉ còn 3.000 → không áp.
    p3 = call("POST", "/promotions", PR("P3", item_id=ib, kind="amount", discount_rate=None, discount_amount=5000, min_amount=100000, budget_amount=8000, outlet_type_id=tp))["id"]
    LB = [{"item_id": ib, "quantity": 5, "unit_price": 20000}]
    check([a["code"] for a in APPLY(kh1, LB)["applied"]] == ["P3"], "P3 còn ngân sách 8.000: áp giảm 5.000")
    q1 = F("POST", "/quote", {"partner_id": kh1, "lines": [{"item_id": ib, "quantity": 5}]})
    check([a["code"] for a in q1["applied"]] == ["P3"] and N(q1["discount"]) == 5000, "điện thoại tính đơn KH1: P3 giảm 5.000")
    c1 = U()
    F("POST", "/checkin", {"client_id": c1, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    o1 = F("POST", f"/visits/{c1}/order", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 5, "uom": None}], "delivery_date": None, "note": None})
    lst = {x["code"]: x for x in call("GET", "/promotions")}
    check(N(lst["P3"]["budget_used"]) == 5000 and lst["P1"]["notice_no"] == "123/TB-SCT", "danh mục: P3 đã dùng 5.000 / 8.000; số thông báo P1")
    r = APPLY(kh1, LB)
    check(r["applied"] == [] and [x["code"] for x in r["stopped"]] == ["P3"], "P3 còn 3.000 < 5.000: không áp, báo hết ngân sách")
    q2 = F("POST", "/quote", {"partner_id": kh1, "lines": [{"item_id": ib, "quantity": 5}]})
    check(q2["applied"] == [] and [x["code"] for x in q2["stopped"]] == ["P3"], "điện thoại: P3 hết ngân sách")
    check([a["code"] for a in APPLY(kh1, LB, order_id=o1["order_id"])["applied"]] == ["P3"], "áp lại trên chính đơn đã lưu: phần của đơn không tính vào đã dùng")
    # Tặng hàng có ngân sách số lượng.
    p4 = call("POST", "/promotions", PR("P4", kind="gift", discount_rate=None, item_id=ia, gift_item_id=ib, gift_qty=1, per_qty=10, budget_gift_qty=1, area_id=hn))["id"]
    r = APPLY(kh1, [{"item_id": ia, "quantity": 20, "unit_price": 10000}])
    check([x["code"] for x in r["stopped"]] == ["P4"] and r["gifts"] == [], "P4 tặng 2 > ngân sách 1: không tặng")
    check(len(APPLY(kh1, [{"item_id": ia, "quantity": 10, "unit_price": 10000}])["gifts"]) == 1, "P4 tặng 1 ≤ ngân sách 1: tặng")
    F("POST", f"/visits/{c1}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})

    # ---------------- bảng giá bán theo kênh / khu vực / loại điểm bán
    PL = lambda code, items, **k: {"code": code, "name": "Bảng giá " + code, "side": "sale", "partner_id": None, "currency": "VND", "valid_from": None, "valid_to": None,
                                   "note": None, "is_active": True, "items": [{"item_id": i, "min_qty": q, "price": pr, "discount_rate": 0} for i, q, pr in items], **k}
    call("POST", "/price-lists", PL("BX", [(ia, 0, 9000)], side="purchase", channel_id=gt), expect=400)
    call("POST", "/price-lists", PL("BX", [(ia, 0, 9000)], partner_id=kh1, channel_id=gt), expect=400)
    call("POST", "/price-lists", PL("BC", [(ia, 0, 10000), (ia, 10, 9000)]))
    call("POST", "/price-lists", PL("BGT", [(ia, 0, 9800)], channel_id=gt))
    bmb = call("POST", "/price-lists", PL("BMB", [(ia, 0, 9600)], channel_id=gt, area_id=mb))["id"]
    LK = lambda pid, q=1: call("POST", "/prices/lookup", {"side": "sale", "partner_id": pid, "date": DD(0), "currency": "VND", "lines": [{"item_id": ia, "quantity": q}]})[0]
    r1, r3, r2, r9 = LK(kh1), LK(kh3), LK(kh2), LK(kh9, 10)
    check((r1["price_list_code"], N(r1["price"])) == ("BMB", 9600) and (r3["price_list_code"], N(r3["price"])) == ("BGT", 9800)
          and (r2["price_list_code"], N(r2["price"])) == ("BC", 10000) and (r9["price_list_code"], N(r9["price"])) == ("BC", 9000),
          "bảng giá: KH1 (GT, Miền Bắc) 9.600; KH3 (GT, Miền Nam) 9.800; KH2 (kênh MT) và khách văn phòng theo bảng chung")
    q0 = F("POST", "/quote", {"partner_id": kh1, "lines": [{"item_id": ia, "quantity": 1}]})
    check(N(q0["lines"][0]["unit_price"]) == 9600, f"điện thoại: giá KH1 theo bảng giá kênh + khu vực ({q0['lines'][0].get('unit_price')})")
    check([x["code"] for x in call("GET", "/price-lists?side=sale") if x["area_name"] == "Miền Bắc"] == ["BMB"], "danh sách bảng giá: đối tượng khu vực")
    tn = call("POST", "/dms/areas", {"code": "TN", "name": "Tây Nguyên", "parent_id": None, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    pt = call("POST", "/promotions", PR("PTN", area_id=tn, is_active=False))["id"]
    call("DELETE", f"/dms/areas/{tn}", expect=409)
    call("DELETE", f"/promotions/{pt}")
    call("DELETE", f"/dms/areas/{tn}")
    # ---------------- chương trình trưng bày
    acc = sql(f"select a.code from accounts a where a.company_id = {cid} and a.code like '521%' and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) order by 1 limit 1")
    first_prev = (TODAY.replace(day=1) - datetime.timedelta(days=1)).replace(day=1)
    pm, py = first_prev.month, first_prev.year
    LV = lambda **k: {"id": None, "name": "Kệ chuẩn", "facings": 3, "position": "Ngang tầm mắt", "reward_amount": 100000, "gift_item_id": None, "gift_qty": None, "items": [ia], **k}
    DP = lambda code, **k: {"code": code, "name": "Trưng bày " + code, "valid_from": first_prev.isoformat(), "valid_to": DD(60), "outlet_type_id": tp, "area_id": None,
                            "reward_kind": "allowance", "allowance_account": acc, "min_passes": 1, "note": None, "is_active": True, "levels": [LV()], **k}
    call("POST", "/dms/display-programs", DP("D1"), expect=403, tok=GS)
    call("POST", "/dms/display-programs", DP("D1", allowance_account=None), expect=400)
    call("POST", "/dms/display-programs", DP("D1", levels=[LV(reward_amount=0)]), expect=400)
    call("POST", "/dms/display-programs", DP("D1", levels=[]), expect=400)
    d1 = call("POST", "/dms/display-programs", DP("D1", levels=[LV(), LV(name="Kệ lớn", facings=6, reward_amount=250000, items=[ia, ib])]))["id"]
    call("POST", "/dms/display-programs", DP("D1"), expect=400)
    lv = call("GET", f"/dms/display-programs/{d1}")
    l1, l2 = lv[0]["id"], lv[1]["id"]
    check(len(lv) == 2 and [i["code"] for i in lv[1]["items"]] == ["A", "B"], "chương trình D1: 2 mức, mức lớn bắt buộc A, B")
    d2 = call("POST", "/dms/display-programs", DP("D2", reward_kind="gift", allowance_account=None, levels=[LV(reward_amount=None, gift_item_id=ia, gift_qty=2, items=[])]))["id"]
    l3 = call("GET", f"/dms/display-programs/{d2}")[0]["id"]
    REG = lambda prog, lvl, p, **k: {"program_id": prog, "level_id": lvl, "partner_id": p, "from_date": first_prev.isoformat(), "to_date": None, "note": None, **k}
    call("POST", "/dms/display-regs", REG(d1, l1, kh3), expect=403, tok=GS)
    call("POST", "/dms/display-regs", REG(d1, l1, kh2), expect=400)
    call("POST", "/dms/display-regs", REG(d1, l3, kh1), expect=400)
    g1 = call("POST", "/dms/display-regs", REG(d1, l1, kh1), tok=GS)["id"]
    call("POST", "/dms/display-regs", REG(d1, l2, kh1, from_date=DD(0)), expect=409, tok=GS)
    g3 = call("POST", "/dms/display-regs", REG(d2, l3, kh3))["id"]
    check([r["partner_code"] for r in call("GET", "/dms/display-regs", tok=GS)] == ["KH1"] and call("GET", "/dms/display-regs", tok=X) == [], "đăng ký: giám sát thấy KH1, người không phụ trách không thấy")
    call("PUT", f"/dms/display-programs/{d1}", DP("D1", levels=[LV(id=l2, name="Kệ lớn", facings=6, reward_amount=250000, items=[ia, ib])]), expect=400)   # bỏ mức đã có điểm đăng ký

    # ---------------- điện thoại: chụp trưng bày
    ds = F("GET", "/displays")
    check([(d["reg_id"], d["facings"], [i["code"] for i in d["items"]]) for d in ds] == [(g1, 3, ["A"])], "điện thoại: KH1 có trưng bày D1 mức Kệ chuẩn (3 mặt kệ, hàng A)")
    c2 = U()
    F("POST", "/checkin", {"client_id": c2, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    DC = lambda **k: {"client_id": U(), "reg_id": g1, "facings": 2, "missing": [ia], "note": "Thiếu sữa A", **k}
    F("POST", f"/visits/{c2}/display", DC(), expect=409)
    F("POST", f"/visits/{c2}/photos", {"client_id": U(), "file_name": "ke.png", "data": png()})
    F("POST", f"/visits/{c2}/display", DC(missing=[ib]), expect=400)
    F("POST", f"/visits/{c2}/display", DC(reg_id=g3), expect=400)
    dcid = U()
    k1c = F("POST", f"/visits/{c2}/display", DC(client_id=dcid))["id"]
    check(F("POST", f"/visits/{c2}/display", DC(client_id=dcid))["id"] == k1c, "gửi lại trưng bày: không ghi trùng")
    F("POST", f"/visits/{c2}/display", DC(), expect=409)
    F("POST", f"/visits/{c2}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    c3 = U()
    F("POST", "/checkin", {"client_id": c3, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    F("POST", f"/visits/{c3}/photos", {"client_id": U(), "file_name": "ke2.png", "data": png()})
    k2c = F("POST", f"/visits/{c3}/display", DC(facings=4, missing=[], note=None))["id"]
    F("POST", f"/visits/{c3}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    c4 = U()
    F("POST", "/checkin", {"client_id": c4, "partner_id": kh3, "lat": 10.7769, "lng": 106.7009, "accuracy": 10, "at": None}, who="t383nv2")
    F("POST", f"/visits/{c4}/photos", {"client_id": U(), "file_name": "ke3.png", "data": png()}, who="t383nv2")
    k3c = F("POST", f"/visits/{c4}/display", {"client_id": U(), "reg_id": g3, "facings": 5, "missing": [], "note": None}, who="t383nv2")["id"]
    F("POST", f"/visits/{c4}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None}, who="t383nv2")

    # ---------------- chấm trưng bày
    ck = call("GET", "/dms/display-checks?status=pending", tok=GS)
    check(sorted(c["id"] for c in ck) == sorted([k1c, k2c]) and all(c["photos"] == 1 for c in ck) and next(c for c in ck if c["id"] == k1c)["missing_items"] == "A",
          "giám sát thấy 2 lần chụp KH1 chờ chấm (ảnh, thiếu A); không thấy KH3 (Miền Nam)")
    call("POST", f"/dms/display-checks/{k1c}/review", {"result": "fail", "note": None}, expect=400, tok=GS)
    call("POST", f"/dms/display-checks/{k1c}/review", {"result": "pass", "note": None}, expect=403, tok=X)
    call("POST", f"/dms/display-checks/{k1c}/review", {"result": "pass", "note": None}, expect=403, tok=TK["t383nv"])
    call("POST", f"/dms/display-checks/{k1c}/review", {"result": "fail", "note": "Thiếu mặt kệ, thiếu sữa A"}, tok=GS)
    call("POST", f"/dms/display-checks/{k2c}/review", {"result": "pass", "note": None}, tok=GS)
    call("POST", f"/dms/display-checks/{k3c}/review", {"result": "pass", "note": "Đẹp"})
    check(F("GET", "/displays")[0]["last_result"] == "pass", "điện thoại thấy kết quả lần chụp gần nhất")
    call("POST", "/dms/display-rewards/settle", {"program_id": d1, "year": TODAY.year, "month": TODAY.month, "rows": [{"reg_id": g1, "invoice_id": None}]}, expect=400)
    # Đưa các lần ghé về tháng trước để quyết toán tháng đã kết thúc.
    sql(f"update dms_visits set visit_date = '{first_prev.replace(day=10).isoformat()}', checkin_at = checkin_at - (date '{DD(0)}' - date '{first_prev.replace(day=10).isoformat()}') * interval '1 day', "
        f"checkout_at = checkout_at - (date '{DD(0)}' - date '{first_prev.replace(day=10).isoformat()}') * interval '1 day' where company_id = {cid}")
    rw = {r["partner_code"]: r for r in call("GET", f"/dms/display-rewards?programId={d1}&year={py}&month={pm}", tok=GS)}
    check(rw["KH1"]["passes"] == 1 and rw["KH1"]["fails"] == 1 and rw["KH1"]["outcome"] == "pass" and N(rw["KH1"]["reward_amount"]) == 100000, "tháng trước: KH1 1 đạt, 1 không đạt → được thưởng 100.000")

    # Hoá đơn bán kế tiếp của KH1 (hai thuế suất) — thưởng chia theo giá trị, gắn hoá đơn.
    HD = {"voucher_type": "HD", "voucher_no": None, "voucher_date": DD(0), "posting_date": DD(0), "partner_id": kh1, "partner_name": None, "partner_address": None, "contact_person": None,
          "description": "Bán dịch vụ", "header_account": "131", "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None,
          "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
          "lines": [{"item_id": dv10, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None, "discount_amount": None, "account": None,
                     "job_id": None, "quantity": 1, "unit_price": 1000000, "order_line_id": None},
                    {"item_id": dv8, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 8, "discount_rate": None, "discount_amount": None, "account": None,
                     "job_id": None, "quantity": 1, "unit_price": 1000000, "order_line_id": None}]}
    hd = call("POST", "/trade-vouchers", HD)["id"]
    hd_small = call("POST", "/trade-vouchers", {**HD, "lines": [{**HD["lines"][0], "unit_price": 50000}]})["id"]
    inv = call("GET", f"/dms/display-rewards/invoices?partnerId={kh1}&year={py}&month={pm}")
    check(sorted(i["id"] for i in inv) == sorted([hd, hd_small]) and N(next(i for i in inv if i["id"] == hd)["room"]) == 2000000, "hoá đơn trừ được: 2 hoá đơn của KH1, còn 2.000.000")
    S = lambda invoice, prog=d1, reg=g1: {"program_id": prog, "year": py, "month": pm, "rows": [{"reg_id": reg, "invoice_id": invoice}]}
    call("POST", "/dms/display-rewards/settle", S(hd), expect=403, tok=GS)
    call("POST", "/dms/display-rewards/settle", S(None), expect=400)
    call("POST", "/dms/display-rewards/settle", S(hd_small), expect=400)
    res = call("POST", "/dms/display-rewards/settle", S(hd))
    rw = {r["partner_code"]: r for r in call("GET", f"/dms/display-rewards?programId={d1}&year={py}&month={pm}")}
    tl = rw["KH1"]["voucher_id"]
    lines = sql(f"select string_agg(trim_scale(t.vat_rate)::text || ':' || trim_scale(t.unit_price)::text, ',' order by t.vat_rate) from trade_lines t where t.voucher_id = {tl}")
    meta = sql(f"select status || '|' || rebate_invoice_id || '|' || allowance_account || '|' || voucher_date from vouchers where id = {tl}")
    check(lines == "8:50000,10:50000" and meta == f"posted|{hd}|{acc}|{DD(0)}", f"chứng từ giảm giá: chia 50.000 / 50.000 theo thuế suất 8%, 10%, ghi sổ, gắn hoá đơn, Nợ {acc} ({lines}; {meta})")
    call("POST", "/dms/display-rewards/settle", S(hd), expect=409)
    call("DELETE", f"/trade-vouchers/{tl}", expect=400)
    call("DELETE", f"/trade-vouchers/{hd}", expect=409)
    call("POST", f"/dms/display-checks/{k1c}/review", {"result": "pass", "note": None}, expect=409, tok=GS)
    call("POST", f"/dms/display-regs/{g1}/end", {"to_date": first_prev.replace(day=5).isoformat()}, expect=400, tok=GS)
    call("DELETE", f"/dms/display-regs/{g1}", expect=400, tok=GS)
    call("DELETE", f"/dms/display-programs/{d1}", expect=400)
    # Huỷ quyết toán: chứng từ giảm giá bị xoá, quyết toán lại được.
    call("DELETE", f"/dms/display-rewards/{rw['KH1']['reward_id']}", expect=403, tok=GS)
    call("DELETE", f"/dms/display-rewards/{rw['KH1']['reward_id']}")
    check(sql(f"select count(*) from vouchers where id = {tl}") == "0", "huỷ quyết toán: xoá chứng từ giảm giá")
    call("POST", "/dms/display-rewards/settle", S(hd))
    # Tặng hàng: đơn bán nháp, hàng giá 0.
    call("POST", "/dms/display-rewards/settle", S(None, prog=d2, reg=g3))
    rg = call("GET", f"/dms/display-rewards?programId={d2}&year={py}&month={pm}")[0]
    od = sql(f"select o.status || '|' || trim_scale(l.quantity) || '|' || trim_scale(l.unit_price) from orders o join order_lines l on l.order_id = o.id where o.id = {rg['order_id']}")
    check(od == "draft|2|0", f"thưởng tặng hàng: đơn bán nháp {rg['order_no']} tặng 2 hộp A giá 0 ({od})")
    call("DELETE", f"/dms/display-rewards/{rg['reward_id']}", expect=409)
    call("DELETE", f"/orders/{rg['order_id']}")
    call("DELETE", f"/dms/display-rewards/{rg['reward_id']}")
    check(call("GET", f"/dms/display-rewards?programId={d2}&year={py}&month={pm}")[0]["reward_id"] is None, "xoá đơn tặng rồi huỷ quyết toán")
    check([d["reg_id"] for d in F("GET", "/displays", who="t383nv2")] == [g3], "điện thoại NV Nam thấy trưng bày D2 của KH3")
    call("POST", f"/dms/display-regs/{g3}/end", {"to_date": DD(-1)})
    check(F("GET", "/displays", who="t383nv2") == [], "kết thúc đăng ký từ hôm qua: điện thoại không còn trưng bày D2")
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T383'") or None
    if cid:
        pre = ("dms_display_rewards", "dms_display_checks", "dms_display_regs", "dms_display_programs",
               "dms_returns", "dms_survey_responses", "dms_surveys", "dms_coachings", "dms_coach_criteria", "dms_focus_items", "dms_targets", "crm_targets",
               "dms_collections", "dms_photos", "attachments", "dms_visits", "dms_outlet_requests", "dms_routes", "dms_outlets", "dms_areas", "dms_outlet_types", "dms_reasons",
               "dms_settings", "approval_requests", "vouchers", "orders", "promotions", "price_lists", "credit_settings")
        post = ("stat_codes", "items", "partners", "warehouses", "audit_log")
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in pre) + "".join(f"delete from {t} where company_id = {cid}; " for t in post)
                  + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T383NV", "T383GS"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T383'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
