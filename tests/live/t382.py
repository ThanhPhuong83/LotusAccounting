import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông BÁN HÀNG HIỆN TRƯỜNG đợt 2 phần giám sát (docs/DE_XUAT_DMS.md, migration 311): tiêu chí ghé cùng, hàng trọng điểm, mẫu khảo sát (loại điểm bán / khu vực con,
# một lần / mỗi lần ghé) → điện thoại: khảo sát áp cho điểm (câu bắt buộc, lựa chọn sai, giá lẻ, ảnh của lần ghé, gửi lại không trùng, đã trả lời thì không hiện),
# đề nghị trả hàng (lô, lý do) → văn phòng: bản đồ trong ngày (đã ghé / chưa ghé / ngoài tuyến / xa điểm), chỉ số theo nhân viên / tuyến / khu vực / ngày,
# chỉ tiêu tháng (điểm có mua, hàng trọng điểm, doanh số theo chỉ tiêu CRM), độ phủ, ghé cùng chấm điểm (phạm vi khu vực), kết quả khảo sát,
# đề nghị trả hàng → lập phiếu trả lại rồi gắn / từ chối; người không phụ trách khu vực không thấy.
# Chạy: python tests/live/t382.py run | clean. Đơn vị T382.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state382.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t382nv", "t382nv2", "t382gs", "t382x")
PW = "T382@pass1x"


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


def png():
    raw = b"\x00\xff\x00\x00"
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return base64.b64encode(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", 1, 1, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")).decode()


N = lambda v: round(float(v or 0), 3)
U = lambda: str(uuid.uuid4())
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T382", "name": "Đơn vị thử giám sát bán hàng hiện trường", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, price: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                                    "sale_price": price})["id"]
    ia, ib = I("A", "Sữa hộp A", 10000), I("B", "Bánh B", 20000)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2, kh3 = P("KH1", "Tạp hoá Hồng"), P("KH2", "Tạp hoá Lan"), P("KH3", "Cửa hàng Mai")
    nv = P("NV01", "Trần Bán Hàng", is_customer=False, is_employee=True)

    roles = {}
    for code, perms in (("T382NV", ["dms.field"]), ("T382GS", ["dms.view"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    names = {"t382nv": "Nhân viên Bắc", "t382nv2": "Nhân viên Nam", "t382gs": "Giám sát Miền Bắc", "t382x": "Người xem"}
    for u, role in (("t382nv", "T382NV"), ("t382nv2", "T382NV"), ("t382gs", "T382GS"), ("t382x", "T382GS")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": names[u], "email": None, "password": PW, "role_id": roles[role],
                                         "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    F = lambda method, path, body=None, expect=200, who="t382nv": call(method, "/dms/field" + path, body, expect, tok=TK[who])
    GS, X = TK["t382gs"], TK["t382x"]

    SET = {"checkin_radius_m": 200, "radius_block": False, "photo_required": False, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111",
           "warehouse_id": k1, "delivery_days": 1, "retention_days": None}
    call("PUT", "/dms/settings", SET)
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    tp2 = call("POST", "/dms/outlet-types", {"code": "ST", "name": "Siêu thị mini", "is_active": True})["id"]
    r_dong = call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})["id"]
    mb = call("POST", "/dms/areas", {"code": "MB", "name": "Miền Bắc", "parent_id": None, "supervisor_user_id": uid["t382gs"], "stat_code_id": None, "is_active": True})["id"]
    hn = call("POST", "/dms/areas", {"code": "HN", "name": "Hà Nội", "parent_id": mb, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    mn = call("POST", "/dms/areas", {"code": "MN", "name": "Miền Nam", "parent_id": None, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    OUT = lambda p, area, t, lat, lng: call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": t, "channel_id": None, "area_id": area, "lat": lat, "lng": lng, "opening_hours": None, "status": "active"})
    OUT(kh1, hn, tp, 21.0285, 105.8542); OUT(kh2, hn, tp2, 21.0300, 105.8500); OUT(kh3, mn, tp, 10.7769, 106.7009)
    wd = TODAY.isoweekday()
    t1 = call("POST", "/dms/routes", {"code": "T1", "name": "Tuyến Hoàn Kiếm", "area_id": hn, "user_id": uid["t382nv"], "salesperson_id": nv, "warehouse_id": k1, "is_active": True,
                                      "outlets": [{"partner_id": kh1, "weekday": wd, "freq": "w", "seq": 1}, {"partner_id": kh2, "weekday": wd, "freq": "w", "seq": 2}]})["id"]
    t2 = call("POST", "/dms/routes", {"code": "T2", "name": "Tuyến Quận 1", "area_id": mn, "user_id": uid["t382nv2"], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                      "outlets": [{"partner_id": kh3, "weekday": wd, "freq": "w", "seq": 1}]})["id"]

    # ---------------- thiết lập đợt 2: tiêu chí ghé cùng, hàng trọng điểm
    call("POST", "/dms/coach-criteria", {"code": "X", "name": "Sai", "max_score": 0, "is_active": True}, expect=400)
    c_a = call("POST", "/dms/coach-criteria", {"code": "CHAO", "name": "Chào hỏi, giới thiệu", "max_score": 10, "is_active": True})["id"]
    c_b = call("POST", "/dms/coach-criteria", {"code": "KE", "name": "Kiểm kệ, trưng bày", "max_score": 5, "is_active": True})["id"]
    call("PUT", "/dms/focus-items", {"item_ids": [ia]}, expect=403, tok=GS)
    call("PUT", "/dms/focus-items", {"item_ids": [ia]})
    check([x["code"] for x in call("GET", "/dms/focus-items", tok=GS)] == ["A"], "hàng trọng điểm: A")

    # ---------------- mẫu khảo sát
    Q = lambda text, kind, options=None, required=False, id=None: {"id": id, "text": text, "kind": kind, "options": options, "required": required}
    SV = lambda **k: {"code": "S1", "name": "Trưng bày và giá đối thủ", "valid_from": DD(-1), "valid_to": DD(30), "outlet_type_id": tp, "area_id": mb, "once": True,
                      "is_active": True, "note": "Hỏi chủ điểm bán", "questions": [Q("Có trưng bày kệ A?", "choice", "Có\nKhông", True), Q("Giá bán lẻ sữa đối thủ X", "price", required=True),
                                                                                    Q("Ảnh kệ", "photo"), Q("Đối thủ đang khuyến mại gì?", "multi", "Giảm giá\nTặng hàng\nKhông có")], **k}
    call("POST", "/dms/surveys", SV(questions=[Q("Chọn", "choice", "Một lựa chọn", True)]), expect=400)
    call("POST", "/dms/surveys", SV(questions=[]), expect=400)
    call("POST", "/dms/surveys", SV(valid_to=DD(-5)), expect=400)
    call("POST", "/dms/surveys", SV(), expect=403, tok=GS)
    s1 = call("POST", "/dms/surveys", SV())["id"]
    call("POST", "/dms/surveys", SV(), expect=400)
    s2 = call("POST", "/dms/surveys", {"code": "S2", "name": "Khảo sát miền Nam", "valid_from": DD(-1), "valid_to": DD(30), "outlet_type_id": None, "area_id": mn, "once": False,
                                       "is_active": True, "note": None, "questions": [Q("Số mặt kệ", "number", required=True)]})["id"]
    qs1 = call("GET", f"/dms/surveys/{s1}")
    qid = {q["kind"]: q["id"] for q in qs1}

    # ---------------- điện thoại: khảo sát áp theo loại điểm bán + khu vực con
    sv = F("GET", "/surveys")
    check([(x["code"], x["outlets"]) for x in sv] == [("S1", [kh1])], f"nhân viên Bắc: S1 áp cho KH1 (tạp hoá, khu Hà Nội thuộc Miền Bắc), không cho KH2 (siêu thị mini), không có S2: {[(x['code'], x['outlets']) for x in sv]}")
    check([x["code"] for x in F("GET", "/surveys", who="t382nv2")] == ["S2"], "nhân viên Nam: chỉ S2")
    c1 = U()
    F("POST", "/checkin", {"client_id": c1, "partner_id": kh1, "lat": 21.0312, "lng": 105.8542, "accuracy": 10, "at": None})   # xa ~300 m
    pc = U()
    F("POST", f"/visits/{c1}/photos", {"client_id": pc, "file_name": "ke.png", "data": png()})
    A = lambda choice=("Có",), price=12000, photo=pc, multi=("Tặng hàng",): [
        {"question_id": qid["choice"], "text": None, "number": None, "choices": list(choice), "photo_client_id": None},
        {"question_id": qid["price"], "text": None, "number": price, "choices": None, "photo_client_id": None},
        {"question_id": qid["photo"], "text": None, "number": None, "choices": None, "photo_client_id": photo},
        {"question_id": qid["multi"], "text": None, "number": None, "choices": list(multi), "photo_client_id": None}]
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s1, "answers": A(choice=())}, expect=400)
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s1, "answers": A(choice=("Có", "Không"))}, expect=400)
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s1, "answers": A(multi=("Bốc thăm",))}, expect=400)
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s1, "answers": A(price=12000.5)}, expect=400)
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s1, "answers": A(photo=U())}, expect=409)
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s2, "answers": []}, expect=409)
    sc = U()
    r1 = F("POST", f"/visits/{c1}/survey", {"client_id": sc, "survey_id": s1, "answers": A(multi=("Tặng hàng", "Giảm giá"))})
    check(F("POST", f"/visits/{c1}/survey", {"client_id": sc, "survey_id": s1, "answers": []})["id"] == r1["id"], "gửi lại khảo sát: không ghi trùng")
    F("POST", f"/visits/{c1}/survey", {"client_id": U(), "survey_id": s1, "answers": A()}, expect=409)
    ans = sql(f"select string_agg(coalesce(value_text, '') || '|' || coalesce(trim_scale(value_num)::text, '') || '|' || (attachment_id is not null)::text, ';' order by question_id) "
              f"from dms_survey_answers where response_id = {r1['id']}")
    check(ans == "Có||false;|12000|false;||true;Giảm giá; Tặng hàng||false", f"câu trả lời: chọn, giá, ảnh của lần ghé, chọn nhiều theo thứ tự khai: {ans}")
    check([x["outlets"] for x in F("GET", "/surveys") if x["code"] == "S1"] == [[]], "khảo sát một lần: KH1 đã trả lời không hiện lại")

    # ---------------- đề nghị trả hàng
    F("POST", f"/visits/{c1}/return", {"client_id": U(), "note": None, "lines": []}, expect=400)
    F("POST", f"/visits/{c1}/return", {"client_id": U(), "note": None, "lines": [{"item_id": ia, "quantity": 0, "lot_no": None, "reason": None}]}, expect=400)
    rc = U()
    rt1 = F("POST", f"/visits/{c1}/return", {"client_id": rc, "note": "Khách đổi hàng", "lines": [{"item_id": ia, "quantity": 2, "lot_no": "L01", "reason": "Móp hộp"},
                                                                                              {"item_id": ib, "quantity": 1, "lot_no": None, "reason": "Hết hạn"}]})
    check(F("POST", f"/visits/{c1}/return", {"client_id": rc, "note": None, "lines": [{"item_id": ia, "quantity": 9, "lot_no": None, "reason": None}]})["id"] == rt1["id"], "gửi lại đề nghị trả: không ghi trùng")
    rt2 = F("POST", f"/visits/{c1}/return", {"client_id": U(), "note": None, "lines": [{"item_id": ib, "quantity": 3, "lot_no": None, "reason": "Khách không bán được"}]})
    od = F("POST", f"/visits/{c1}/order", {"client_id": U(), "lines": [{"item_id": ia, "quantity": 5, "uom": None}, {"item_id": ib, "quantity": 1, "uom": None}], "delivery_date": None, "note": None})
    F("POST", f"/visits/{c1}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})
    F("POST", f"/visits/{c1}/return", {"client_id": U(), "note": None, "lines": [{"item_id": ia, "quantity": 1, "lot_no": None, "reason": None}]}, expect=409)
    c2 = U()
    F("POST", "/checkin", {"client_id": c2, "partner_id": kh2, "lat": 21.0300, "lng": 105.8500, "accuracy": 10, "at": None})
    F("POST", f"/visits/{c2}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    c3 = U()
    F("POST", "/checkin", {"client_id": c3, "partner_id": kh3, "lat": 10.7769, "lng": 106.7009, "accuracy": 10, "at": None}, who="t382nv2")
    F("POST", f"/visits/{c3}/survey", {"client_id": U(), "survey_id": s2, "answers": [{"question_id": call("GET", f"/dms/surveys/{s2}")[0]["id"], "text": None, "number": 4, "choices": None, "photo_client_id": None}]}, who="t382nv2")
    F("POST", f"/visits/{c3}/order", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 2, "uom": None}], "delivery_date": None, "note": None}, who="t382nv2")
    F("POST", f"/visits/{c3}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None}, who="t382nv2")
    hs = F("GET", "/history")
    check(len(hs["returns"]) == 2 and all(r["status"] == "pending" for r in hs["returns"]) and hs["visits"][0]["surveys"] == 1, "lịch sử điện thoại: 2 đề nghị trả chờ xử lý, lần ghé KH1 có 1 khảo sát")

    # ---------------- bản đồ trong ngày
    m = call("GET", f"/dms/monitor?date={DD(0)}")
    us = {u["user_name"]: u for u in m["users"]}
    check(us["Nhân viên Bắc"]["planned"] == 2 and us["Nhân viên Bắc"]["visited"] == 2 and us["Nhân viên Bắc"]["off_site"] == 1 and us["Nhân viên Bắc"]["orders"] == 1
          and us["Nhân viên Nam"]["visited"] == 1, f"bản đồ: Nhân viên Bắc 2/2 điểm, 1 lần xa điểm, 1 đơn; Nhân viên Nam 1/1")
    p1 = next(p for p in m["points"] if p["code"] == "KH1")
    check(p1["status"] == "visited" and p1["off_site"] and p1["visits"][0]["checkin_lat"] is not None and m["tiles"] is None, "điểm KH1: đã ghé, xa điểm, có vị trí vào điểm; chưa cấu hình máy chủ bản đồ")
    mg = call("GET", f"/dms/monitor?date={DD(0)}", tok=GS)
    check([u["user_name"] for u in mg["users"]] == ["Nhân viên Bắc"] and call("GET", f"/dms/monitor?date={DD(0)}", tok=X)["users"] == [], "giám sát Miền Bắc chỉ thấy Nhân viên Bắc; người không phụ trách không thấy ai")
    check(call("GET", f"/dms/monitor?date={DD(1)}")["users"] == [], "ngày mai: không có lịch (tuyến chỉ ghé thứ hôm nay), chưa ghé")

    # ---------------- chỉ số
    total_kh1 = N(od["total"])
    k = call("GET", f"/dms/kpi?from={DD(0)}&to={DD(0)}&by=user")
    kr = {r["label"]: r for r in k["rows"]}
    b = kr["Nhân viên Bắc"]
    check(b["planned"] == 2 and b["planned_visited"] == 2 and b["visits"] == 2 and b["orders"] == 1 and N(b["amount"]) == total_kh1 and N(b["items_per_order"]) == 2
          and b["outlets"] == 2 and b["buyers"] == 1 and N(b["coverage"]) == 50 and b["new_buyers"] == 1 and N(b["success_rate"]) == 50,
          f"chỉ số Nhân viên Bắc: 2/2 điểm, 1 đơn {total_kh1}, 2 mặt hàng / đơn, độ phủ 1/2 = 50%, 1 điểm mua mới: {b}")
    check(k["total"]["planned"] == 3 and k["total"]["orders"] == 2 and k["total"]["buyers"] == 2 and k["total"]["outlets"] == 3, "cả kỳ: 3 điểm phải ghé, 2 đơn, 2/3 điểm có mua")
    ka = {r["label"]: r for r in call("GET", f"/dms/kpi?from={DD(0)}&to={DD(0)}&by=area")["rows"]}
    check(ka["HN · Hà Nội"]["outlets"] == 2 and ka["MN · Miền Nam"]["buyers"] == 1, f"theo khu vực: Hà Nội 2 điểm, Miền Nam 1 điểm có mua: {list(ka)}")
    kd = call("GET", f"/dms/kpi?from={DD(-6)}&to={DD(0)}&by=day")["rows"]
    check(len(kd) == 1 and kd[0]["label"] == DD(0) and kd[0]["visits"] == 3, f"theo ngày: chỉ ngày có lịch / lần ghé ({[r['label'] for r in kd]})")
    kr2 = call("GET", f"/dms/kpi?from={DD(0)}&to={DD(0)}&by=route")["rows"]
    check(sorted(r["label"] for r in kr2) == ["T1 · Tuyến Hoàn Kiếm", "T2 · Tuyến Quận 1"], "theo tuyến: T1, T2")
    check([r["label"] for r in call("GET", f"/dms/kpi?from={DD(0)}&to={DD(0)}&by=user", tok=GS)["rows"]] == ["Nhân viên Bắc"], "giám sát chỉ thấy chỉ số khu vực mình")
    call("GET", f"/dms/kpi?from={DD(-100)}&to={DD(0)}", expect=400)

    # ---------------- chỉ tiêu tháng (doanh số theo chỉ tiêu CRM của NV bán hàng trên tuyến)
    y, mth = TODAY.year, TODAY.month
    call("POST", "/crm/targets", {"year": y, "period_kind": "month", "period_no": mth, "scope": "salesperson", "subject_id": nv, "metric": "revenue", "amount": 1000000, "note": None})
    call("PUT", "/dms/targets", {"year": y, "month": mth, "rows": [{"user_id": uid["t382nv"], "outlets": 2, "focus_outlets": 2}]}, expect=403, tok=GS)
    call("PUT", "/dms/targets", {"year": y, "month": mth, "rows": [{"user_id": uid["t382nv"], "outlets": 0, "focus_outlets": None}]}, expect=400)
    call("PUT", "/dms/targets", {"year": y, "month": mth, "rows": [{"user_id": uid["t382nv"], "outlets": 2, "focus_outlets": 2}, {"user_id": uid["t382nv2"], "outlets": 1, "focus_outlets": None}]})
    tg = {r["user_name"]: r for r in call("GET", f"/dms/targets?year={y}&month={mth}")["rows"]}
    tb = tg["Nhân viên Bắc"]
    check(tb["outlets_target"] == 2 and tb["outlets_actual"] == 1 and N(tb["outlets_percent"]) == 50 and tb["focus_actual"] == 1 and N(tb["revenue_target"]) == 1000000
          and N(tb["revenue_actual"]) == 0 and N(tb["order_value"]) == total_kh1, f"chỉ tiêu Nhân viên Bắc: điểm có mua 1/2, hàng trọng điểm 1/2, CT doanh số 1.000.000 (chưa có hoá đơn): {tb}")
    check(tg["Nhân viên Nam"]["revenue_target"] is None and tg["Nhân viên Nam"]["salespeople"] == 0 and tg["Nhân viên Nam"]["focus_actual"] == 0, "Nhân viên Nam: tuyến chưa có NV bán hàng, không mua hàng trọng điểm")
    call("PUT", "/dms/targets", {"year": y, "month": mth, "rows": [{"user_id": uid["t382nv2"], "outlets": None, "focus_outlets": None}]})
    check(sql(f"select count(*) from dms_targets where company_id = {cid}") == "1", "để trống chỉ tiêu: bỏ giao")
    fc = call("GET", f"/dms/focus-coverage?from={DD(0)}&to={DD(0)}")
    check(fc["total"] == 3 and fc["rows"][0]["outlets"] == 1 and N(fc["rows"][0]["quantity"]) == 5, "độ phủ hàng trọng điểm A: 1/3 điểm, 5 hộp")

    # ---------------- ghé cùng, chấm điểm
    CO = lambda user, scores, **k: {"coach_date": DD(0), "user_id": uid[user], "route_id": t1, "outlets": 2, "note": "Cần giới thiệu hàng mới", "scores": scores, **k}
    call("POST", "/dms/coachings", CO("t382nv", [{"criterion_id": c_a, "score": 11, "note": None}]), expect=400, tok=GS)
    call("POST", "/dms/coachings", CO("t382nv", []), expect=400, tok=GS)
    call("POST", "/dms/coachings", CO("t382nv2", [{"criterion_id": c_a, "score": 5, "note": None}]), expect=403, tok=GS)
    call("POST", "/dms/coachings", CO("t382nv", [{"criterion_id": c_a, "score": 5, "note": None}], coach_date=DD(1)), expect=400, tok=GS)
    co = call("POST", "/dms/coachings", CO("t382nv", [{"criterion_id": c_a, "score": 8, "note": "tốt"}, {"criterion_id": c_b, "score": 5, "note": None}]), tok=GS)["id"]
    cl = call("GET", "/dms/coachings", tok=GS)
    check(len(cl) == 1 and cl[0]["total_score"] == 13 and cl[0]["max_total"] == 15 and N(cl[0]["percent"]) == 86.7, f"phiếu ghé cùng: 13/15 điểm (86,7%)")
    check(call("GET", "/dms/coachings", tok=X) == [], "người không phụ trách: không thấy phiếu ghé cùng")
    call("PUT", f"/dms/coachings/{co}", CO("t382nv", [{"criterion_id": c_a, "score": 9, "note": None}]), expect=403, tok=X)
    call("DELETE", f"/dms/coachings/{co}", expect=403, tok=X)
    call("PUT", f"/dms/coachings/{co}", CO("t382nv", [{"criterion_id": c_a, "score": 9, "note": None}]), tok=GS)
    check(sql(f"select total_score || '/' || max_total from dms_coachings where id = {co}") == "9/10" and len(call("GET", f"/dms/coachings/{co}", tok=GS)) == 1, "sửa phiếu: 9/10 (bỏ tiêu chí kệ)")

    # ---------------- kết quả khảo sát
    rs = call("GET", f"/dms/survey-results?surveyId={s1}&from={DD(-1)}&to={DD(0)}")
    sm = {x["kind"]: x for x in rs["summary"]}
    check(len(rs["rows"]) == 1 and rs["rows"][0][f"q{qid['price']}"] == 12000 and [o["count"] for o in sm["choice"]["detail"]] == [1, 0]
          and N(sm["price"]["detail"]["avg"]) == 12000 and [o["count"] for o in sm["multi"]["detail"]] == [1, 1, 0], "kết quả khảo sát: 1 trả lời, đếm lựa chọn, giá trung bình 12.000")
    check(len(call("GET", f"/dms/survey-results?surveyId={s1}", tok=GS)["rows"]) == 1 and call("GET", f"/dms/survey-results?surveyId={s1}", tok=X)["rows"] == [], "kết quả theo khu vực phụ trách")
    call("PUT", f"/dms/surveys/{s1}", SV(questions=[Q("Có trưng bày kệ A?", "choice", "Có\nKhông", True, qid["choice"])]), expect=400)
    call("PUT", f"/dms/surveys/{s1}", SV(questions=[Q("Có trưng bày kệ A?", "text", None, True, qid["choice"]), Q("Giá", "price", id=qid["price"]), Q("Ảnh", "photo", id=qid["photo"]),
                                                   Q("KM", "multi", "Giảm giá\nTặng hàng\nKhông có", id=qid["multi"])]), expect=400)
    call("PUT", f"/dms/surveys/{s1}", SV(questions=[Q("Có trưng bày kệ A đúng vị trí?", "choice", "Có\nKhông", True, qid["choice"]), Q("Giá", "price", id=qid["price"]), Q("Ảnh", "photo", id=qid["photo"]),
                                                   Q("KM", "multi", "Giảm giá\nTặng hàng\nKhông có", id=qid["multi"]), Q("Ghi chú thêm", "text")]))
    check(len(call("GET", f"/dms/surveys/{s1}")) == 5, "sửa khảo sát đã có trả lời: đổi nội dung, thêm câu (giữ câu đã trả lời)")
    call("DELETE", f"/dms/surveys/{s1}", expect=400)

    # ---------------- chi tiết lần ghé
    v1 = next(v for v in call("GET", f"/dms/visits?from={DD(0)}&to={DD(0)}", tok=GS) if v["partner_code"] == "KH1")
    vd = call("GET", f"/dms/visits/{v1['id']}", tok=GS)
    check(v1["surveys"] == 1 and v1["returns"] == 2 and len(vd["surveys"]) == 4 and len(vd["returns"]) == 3, "chi tiết lần ghé: 4 câu trả lời, 3 dòng đề nghị trả")

    # ---------------- đề nghị trả hàng → lập phiếu trả lại, gắn / từ chối
    rl = call("GET", "/dms/returns?status=pending", tok=GS)
    check(len(rl) == 2 and call("GET", "/dms/returns", tok=X) == [], "giám sát thấy 2 đề nghị trả; người không phụ trách không thấy")
    r1 = next(r for r in rl if r["id"] == rt1["id"])
    check("A × 2 (lô L01)" in r1["lines"] and r1["photos"] == 1, f"đề nghị: dòng hàng có lô, ảnh lần ghé ({r1['lines']})")
    rd = call("GET", f"/dms/returns/{rt1['id']}", tok=GS)
    check(len(rd["lines"]) == 2 and rd["vouchers"] == [], "chi tiết đề nghị: 2 dòng, chưa có phiếu trả lại")
    tl = call("POST", "/trade-vouchers", {"voucher_type": "TL", "voucher_no": None, "voucher_date": DD(0), "posting_date": DD(0), "partner_id": kh1, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": f"Hàng trả lại tại điểm bán — đề nghị #{rt1['id']}", "header_account": "131",
                                          "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": False,
                                          "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": ia, "warehouse_id": k1, "to_warehouse_id": None, "description": "lô L01", "vat_rate": 10,
                                          "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": 2, "unit_price": 10000, "order_line_id": None}]})["id"]
    hd = call("POST", "/trade-vouchers", {"voucher_type": "XK", "voucher_no": None, "voucher_date": DD(0), "posting_date": DD(0), "partner_id": kh1, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": "phiếu khác", "header_account": None, "invoice_series": None, "invoice_no": None,
                                          "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": False, "currency": "VND", "exchange_rate": 1,
                                          "lines": [{"item_id": ia, "warehouse_id": k1, "to_warehouse_id": None, "description": None, "vat_rate": None, "discount_rate": None, "discount_amount": None,
                                                     "account": "632", "job_id": None, "quantity": 1, "unit_price": None, "order_line_id": None}]}, expect=(200, 400))
    check([v["id"] for v in call("GET", f"/dms/returns/{rt1['id']}", tok=GS)["vouchers"]] == [tl], "phiếu trả lại của KH1 hiện để gắn")
    if hd and "id" in hd:
        call("POST", f"/dms/returns/{rt1['id']}/link", {"voucher_id": hd["id"], "note": None}, expect=400, tok=GS)
    call("POST", f"/dms/returns/{rt1['id']}/link", {"voucher_id": tl, "note": None}, expect=403, tok=X)
    call("POST", f"/dms/returns/{rt1['id']}/link", {"voucher_id": tl, "note": "Đã nhận hàng"}, tok=GS)
    call("POST", f"/dms/returns/{rt2['id']}/link", {"voucher_id": tl, "note": None}, expect=409, tok=GS)
    call("POST", f"/dms/returns/{rt1['id']}/reject", {"note": "x"}, expect=409, tok=GS)
    call("POST", f"/dms/returns/{rt2['id']}/reject", {"note": None}, expect=400, tok=GS)
    call("POST", f"/dms/returns/{rt2['id']}/reject", {"note": "Hàng còn hạn, không nhận"}, tok=GS)
    hr = {r["id"]: r for r in F("GET", "/history")["returns"]}
    check(hr[rt1["id"]]["status"] == "done" and hr[rt1["id"]]["voucher_no"] and hr[rt2["id"]]["status"] == "rejected", "nhân viên thấy: đã lập phiếu / từ chối")
    # Phiếu trả lại bị xoá → đề nghị gắn lại được.
    call("DELETE", f"/trade-vouchers/{tl}")
    rr = next(r for r in call("GET", "/dms/returns?status=done", tok=GS) if r["id"] == rt1["id"])
    check(rr["voucher_id"] is None, "xoá phiếu trả lại: đề nghị mất liên kết, gắn lại được")

    # ---------------- xoá bị chặn
    call("DELETE", f"/dms/surveys/{s2}", expect=400)
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T382'") or None
    if cid:
        pre = ("dms_returns", "dms_survey_responses", "dms_surveys", "dms_coachings", "dms_coach_criteria", "dms_focus_items", "dms_targets", "crm_targets",
               "dms_collections", "dms_photos", "attachments", "dms_visits", "dms_outlet_requests", "dms_routes", "dms_outlets", "dms_areas", "dms_outlet_types", "dms_reasons",
               "dms_settings", "approval_requests", "vouchers", "orders", "promotions", "price_lists", "credit_settings")
        post = ("stat_codes", "items", "partners", "warehouses", "audit_log")
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in pre) + "".join(f"delete from {t} where company_id = {cid}; " for t in post)
                  + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T382NV", "T382GS"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T382'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
