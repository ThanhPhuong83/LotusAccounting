import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông BÁN HÀNG HIỆN TRƯỜNG đợt 3 phần nhà phân phối (docs/DE_XUAT_DMS.md, migration 314): khai nhà phân phối (khu vực, người dùng, trùng), điểm bán theo khu vực
# gần nhất, đơn tại điểm bán → đơn thứ cấp (giá, khuyến mại, ngân sách, gửi lại), cổng nhà phân phối (chỉ dữ liệu mình, xác nhận, giao theo số thực, huỷ), nhận hàng từ hoá đơn /
# phiếu trả lại của đơn vị, tồn số lượng, kiểm kê, gợi ý đặt hàng → đơn bán nháp, thưởng trưng bày qua nhà phân phối, bảng đối chiếu hỗ trợ → trừ trên hoá đơn, huỷ.
# Chạy: python tests/live/t385.py run | clean. Đơn vị T385.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state385.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t385nv", "t385npp", "t385npp2", "t385kt")
PW = "T385@pass1x"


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
    cid = call("POST", "/companies", {"code": "T385", "name": "Đơn vị thử nhà phân phối", "tax_code": None, "address": "1 Đường Thử, Hà Nội", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                                  "purchase_price": 6000, **k})["id"]
    ia, ib = I("A", "Sữa hộp A", sale_price=10000), I("B", "Bánh B", sale_price=20000)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2, kh3 = P("KH1", "Tạp hoá Hồng"), P("KH2", "Tạp hoá Lan"), P("KH3", "Tạp hoá Hải")
    np1, np2 = P("NPP1", "Nhà phân phối Hà Nội"), P("NPP2", "Nhà phân phối Quận 1")
    ncc = P("NCC", "Nhà cung cấp", is_customer=False, is_supplier=True)
    TV = lambda t, lines, partner, date=DD(-3), post=True, **k: call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date,
        "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None, "description": t, "header_account": None, "invoice_series": None,
        "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "cost_method": None,
        "costs": None, "lines": [dict({"warehouse_id": k1, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                                       "order_line_id": None, "vat_rate": 10, "unit_price": 6000}, **l) for l in lines], **k})["id"]
    TV("MH", [{"item_id": ia, "quantity": 300}, {"item_id": ib, "quantity": 300}], ncc)
    roles = {}
    for code, perms in (("T385NV", ["dms.field"]), ("T385NPP", ["dms.npp"]), ("T385KT", ["dms.view", "dms.manage", "voucher.view", "voucher.edit", "voucher.post"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    for u, role, n in (("t385nv", "T385NV", "Nhân viên thị trường"), ("t385npp", "T385NPP", "Kế toán NPP Hà Nội"), ("t385npp2", "T385NPP", "Kế toán NPP Quận 1"),
                       ("t385kt", "T385KT", "Kế toán bán hàng")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": n, "email": None, "password": PW, "role_id": roles[role],
                                         "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    F = lambda method, path, body=None, expect=200, who="t385nv": call(method, "/dms/field" + path, body, expect, tok=TK[who])
    NP = lambda method, path, body=None, expect=200, who="t385npp2": call(method, "/dms/npp" + path, body, expect, tok=TK[who])
    KT = TK["t385kt"]
    call("PUT", "/dms/settings", {"checkin_radius_m": 200, "radius_block": False, "photo_required": False, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111",
                                  "warehouse_id": k1, "delivery_days": 1, "retention_days": None})
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    r_dong = call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})["id"]
    A = lambda c, n, parent=None: call("POST", "/dms/areas", {"code": c, "name": n, "parent_id": parent, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    hn = A("HN", "Hà Nội"); q1 = A("Q1", "Quận 1", hn); hp = A("HP", "Hải Phòng")
    for p, area in ((kh1, q1), (kh2, hn), (kh3, hp)):
        call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": tp, "channel_id": None, "area_id": area, "lat": 21.0285, "lng": 105.8542, "opening_hours": None, "status": "active"})
    wd = TODAY.isoweekday()
    call("POST", "/dms/routes", {"code": "T1", "name": "Tuyến 1", "area_id": hn, "user_id": uid["t385nv"], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                 "outlets": [{"partner_id": p, "weekday": wd, "freq": "w", "seq": k} for k, p in enumerate((kh1, kh2, kh3), 1)]})
    PR = lambda code, **k: {"code": code, "name": "KM " + code, "valid_from": DD(-60), "valid_to": DD(30), "partner_group_id": None, "item_id": None, "item_group_id": None,
                            "min_qty": 0, "min_amount": 0, "kind": "percent", "discount_rate": 10, "discount_amount": None, "gift_item_id": None, "gift_qty": None, "per_qty": None,
                            "note": None, "is_active": True, "channel_id": None, "area_id": None, "outlet_type_id": tp, "budget_amount": None, "budget_gift_qty": None,
                            "notice_no": None, "notice_date": None, **k}
    pa = call("POST", "/promotions", PR("KMA", item_id=ia, budget_amount=20000))["id"]
    pg = call("POST", "/promotions", PR("KMG", kind="gift", discount_rate=None, item_id=ia, gift_item_id=ib, gift_qty=1, per_qty=10))["id"]

    # ---------------- khai nhà phân phối
    D = lambda partner, areas, users, **k: {"partner_id": partner, "safety_days": 7, "sales_days": 30, "note": None, "is_active": True, "area_ids": areas,
                                            "user_ids": [uid[u] for u in users], **k}
    call("POST", "/dms/distributors", D(np1, [hn], ["t385npp"]), expect=403, tok=TK["t385nv"])
    call("POST", "/dms/distributors", D(kh1, [hn], []), expect=400)            # đang là điểm bán
    call("POST", "/dms/distributors", D(ncc, [hn], []), expect=400)            # không phải khách hàng
    d1 = call("POST", "/dms/distributors", D(np1, [hn], ["t385npp"]), tok=KT)["id"]
    call("POST", "/dms/distributors", D(np2, [hn], ["t385npp2"]), expect=409)   # khu vực đã giao
    call("POST", "/dms/distributors", D(np2, [q1], ["t385npp"]), expect=409)    # người dùng thuộc NPP1
    call("POST", "/dms/distributors", D(np1, [hp], []), expect=409)            # trùng nhà phân phối
    d2 = call("POST", "/dms/distributors", D(np2, [q1], ["t385npp2"]))["id"]
    lst = {x["code"]: x for x in call("GET", "/dms/distributors", tok=KT)}
    check([a["code"] for a in lst["NPP1"]["areas"]] == ["HN"] and [u["username"] for u in lst["NPP2"]["users"]] == ["t385npp2"], "danh sách nhà phân phối: khu vực, người dùng")
    check(NP("GET", "/me")["distributors"][0]["code"] == "NPP2" and NP("GET", "/me", who="t385npp")["distributors"][0]["code"] == "NPP1", "người của nhà phân phối thấy nhà phân phối mình")
    NP("GET", "/me", expect=403, who="t385nv")

    # ---------------- trưng bày: KH1 (thuộc NPP2) tháng trước đạt → thưởng qua nhà phân phối
    acc = sql(f"select a.code from accounts a where a.company_id = {cid} and a.code like '521%' and not exists(select 1 from accounts c where c.company_id = a.company_id and c.parent_code = a.code) order by 1 limit 1")
    first_prev = (TODAY.replace(day=1) - datetime.timedelta(days=1)).replace(day=1)
    pm, py = first_prev.month, first_prev.year
    dp = call("POST", "/dms/display-programs", {"code": "D1", "name": "Trưng bày D1", "valid_from": first_prev.isoformat(), "valid_to": DD(60), "outlet_type_id": tp, "area_id": None,
                                                 "reward_kind": "allowance", "allowance_account": acc, "min_passes": 1, "note": None, "is_active": True,
                                                 "levels": [{"id": None, "name": "Kệ chuẩn", "facings": 3, "position": None, "reward_amount": 50000, "gift_item_id": None,
                                                             "gift_qty": None, "items": []}]})["id"]
    lv = call("GET", f"/dms/display-programs/{dp}")[0]["id"]
    rg = call("POST", "/dms/display-regs", {"program_id": dp, "level_id": lv, "partner_id": kh1, "from_date": first_prev.isoformat(), "to_date": None, "note": None})["id"]
    c0 = U()
    F("POST", "/checkin", {"client_id": c0, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    F("POST", f"/visits/{c0}/photos", {"client_id": U(), "file_name": "ke.png", "data": png()})
    kc = F("POST", f"/visits/{c0}/display", {"client_id": U(), "reg_id": rg, "facings": 3, "missing": [], "note": None})["id"]
    F("POST", f"/visits/{c0}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    call("POST", f"/dms/display-checks/{kc}/review", {"result": "pass", "note": None})
    d10 = first_prev.replace(day=10).isoformat()
    sql(f"update dms_visits set visit_date = '{d10}', checkin_at = checkin_at - (date '{DD(0)}' - date '{d10}') * interval '1 day', "
        f"checkout_at = checkout_at - (date '{DD(0)}' - date '{d10}') * interval '1 day' where company_id = {cid}")
    rw = call("GET", f"/dms/display-rewards?programId={dp}&year={py}&month={pm}")
    check(rw[0]["distributor"] == "Nhà phân phối Quận 1", "thưởng trưng bày KH1: nhà phân phối Quận 1 trả")
    call("POST", "/dms/display-rewards/settle", {"program_id": dp, "year": py, "month": pm, "rows": [{"reg_id": rg, "invoice_id": None}]})
    rwd = sql(f"select distributor_id || ':' || trim_scale(amount) || ':' || (voucher_id is null) from dms_display_rewards where reg_id = {rg}")
    check(rwd == f"{d2}:50000:true", f"quyết toán thưởng: ghi qua nhà phân phối, không lập chứng từ ({rwd})")

    # ---------------- điện thoại: đơn của điểm bán thuộc nhà phân phối → đơn thứ cấp
    c1, o1 = U(), U()
    F("POST", "/checkin", {"client_id": c1, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    r1 = F("POST", f"/visits/{c1}/order", {"client_id": o1, "lines": [{"item_id": ia, "quantity": 12}], "delivery_date": None, "note": "giao sáng"})
    check(r1["order_no"].startswith("NPP") and r1["distributor"] == "Nhà phân phối Quận 1" and N(r1["total"]) == 118800,
          f"KH1 (Quận 1, khu vực con) → đơn thứ cấp của NPP Quận 1 (gần nhất): A 12 giảm 10%, tặng 1 B ({r1['order_no']}, {r1['total']})")
    check(F("POST", f"/visits/{c1}/order", {"client_id": o1, "lines": [{"item_id": ia, "quantity": 12}], "delivery_date": None, "note": None})["order_id"] == r1["order_id"],
          "gửi lại đơn: không lập trùng")
    F("POST", f"/visits/{c1}/order", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 1}], "delivery_date": None, "note": None}, expect=409)
    F("POST", f"/visits/{c1}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})
    check(sql(f"select count(*) from orders where company_id = {cid} and partner_id = {kh1}") == "0", "không lập đơn bán của đơn vị cho KH1")
    c2 = U()
    F("POST", "/checkin", {"client_id": c2, "partner_id": kh2, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    r2 = F("POST", f"/visits/{c2}/order", {"client_id": U(), "lines": [{"item_id": ia, "quantity": 15}, {"item_id": ib, "quantity": 3}], "delivery_date": None, "note": None})
    check(r2["distributor"] == "Nhà phân phối Hà Nội", "KH2 (Hà Nội) → NPP Hà Nội")
    d2l = sql(f"select string_agg(i.code || ':' || trim_scale(l.discount) || ':' || l.gift, ',' order by i.code, l.gift) from dms_npp_order_lines l join items i on i.id = l.item_id where l.order_id = {r2['order_id']}")
    check(d2l == "A:0:false,B:0:false,B:0:true" and r2["order_no"] > r1["order_no"], f"KH2: KMA còn 8.000 < 15.000 → không áp (hết ngân sách), vẫn tặng 1 B; số đơn tăng dần ({d2l})")
    F("POST", f"/visits/{c2}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})
    c3 = U()
    F("POST", "/checkin", {"client_id": c3, "partner_id": kh3, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    r3 = F("POST", f"/visits/{c3}/order", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 2}], "delivery_date": None, "note": None})
    check(not r3["order_no"].startswith("NPP") and "distributor" not in r3, "KH3 (Hải Phòng, không có nhà phân phối) → đơn bán của đơn vị")
    F("POST", f"/visits/{c3}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})
    today = F("GET", "/today")
    nos = sorted(v["order_no"] for r in today["rows"] for v in r["visits"] if v["order_no"])
    check(len(nos) == 3 and today["orders"] == 3, f"hôm nay trên điện thoại: 3 lần ghé có đơn (gồm đơn thứ cấp) ({nos})")
    vs = {v["partner_code"]: v for v in call("GET", f"/dms/visits?from={DD(0)}&to={DD(0)}", tok=KT)}
    check(vs["KH1"]["order_id"] == r1["order_id"] and vs["KH1"]["order_source"] == "NPP" and vs["KH1"]["distributor_id"] == d2 and vs["KH3"]["order_source"] == "SO",
          "màn Ghé thăm: lần ghé có đơn thứ cấp có số đơn, nguồn NPP, nhà phân phối (đếm vào số đơn)")

    # ---------------- cổng nhà phân phối: đơn
    o2 = NP("GET", f"/orders?from={DD(-1)}&to={DD(0)}")
    check([x["partner_code"] for x in o2] == ["KH1"] and o2[0]["status"] == "new", "NPP Quận 1 thấy đơn KH1 chờ xác nhận")
    NP("GET", f"/orders?distributorId={d1}&from={DD(-1)}&to={DD(0)}", expect=403)
    NP("POST", f"/orders/{r2['order_id']}/confirm", expect=403)
    check(len(call("GET", f"/dms/npp/orders?distributorId={d1}&from={DD(-1)}&to={DD(0)}", tok=KT)) == 1, "văn phòng xem đơn của NPP Hà Nội")
    lines = NP("GET", f"/orders/{r1['order_id']}")
    la = next(l for l in lines if not l["gift"]); lg = next(l for l in lines if l["gift"])
    check(N(la["discount"]) == 12000 and lg["code"] == "B" and N(lg["quantity"]) == 1, "dòng đơn: A giảm 12.000, tặng 1 B")
    NP("POST", f"/orders/{r1['order_id']}/confirm")
    NP("POST", f"/orders/{r1['order_id']}/confirm", expect=409)
    DL = lambda qa, qg, **k: {"date": DD(0), "invoice_no": "0000123", "lines": [{"line_id": la["id"], "delivered_qty": qa}, {"line_id": lg["id"], "delivered_qty": qg}], **k}
    NP("POST", f"/orders/{r1['order_id']}/deliver", DL(13, 1), expect=400)
    NP("POST", f"/orders/{r1['order_id']}/deliver", DL(10, 1, date=DD(1)), expect=400)
    dv = NP("POST", f"/orders/{r1['order_id']}/deliver", DL(10, 1))
    check(N(dv["delivered_total"]) == 99000, f"giao A 10 / 12: tiền theo số giao 99.000 ({dv['delivered_total']})")
    NP("POST", f"/orders/{r1['order_id']}/deliver", DL(10, 1), expect=409)
    NP("POST", f"/orders/{r2['order_id']}/cancel", {"reason": None}, expect=400, who="t385npp")
    NP("POST", f"/orders/{r2['order_id']}/cancel", {"reason": "Điểm bán đổi ý"}, who="t385npp")
    used = sql(f"select trim_scale(coalesce(sum(nl.discount), 0)) from dms_npp_order_lines nl join dms_npp_orders n on n.id = nl.order_id where nl.promotion_id = {pa} and n.status <> 'cancelled'")
    check(used == "12000", f"ngân sách KMA đã dùng: chỉ đơn chưa huỷ ({used})")

    # ---------------- nhận hàng từ hoá đơn của đơn vị
    hd = TV("HD", [{"item_id": ia, "quantity": 50, "unit_price": 8000}, {"item_id": ib, "quantity": 20, "unit_price": 16000}], np2, date=DD(0), header_account="131")
    tl = TV("TL", [{"item_id": ia, "quantity": 5, "unit_price": 8000}], np2, date=DD(0), header_account="131")
    rc = {x["voucher_no"]: x for x in NP("GET", "/receipts")}
    check(len(rc) == 2 and all(x["receipt_id"] is None for x in rc.values()), "nhà phân phối thấy hoá đơn bán và phiếu trả lại chờ xác nhận")
    NP("POST", "/receipts", {"voucher_id": hd, "received_date": DD(0)}, expect=403, who="t385npp")
    NP("POST", "/receipts", {"voucher_id": hd, "received_date": DD(-5)}, expect=400)
    NP("POST", "/receipts", {"voucher_id": hd, "received_date": DD(0)})
    NP("POST", "/receipts", {"voucher_id": hd, "received_date": DD(0)}, expect=409)
    NP("POST", "/receipts", {"voucher_id": tl, "received_date": DD(0)})
    call("DELETE", f"/trade-vouchers/{hd}", expect=(400, 409))
    stk = {x["code"]: N(x["quantity"]) for x in NP("GET", "/stock")}
    check(stk == {"A": 35, "B": 19}, f"tồn NPP Quận 1: A 50 − 5 trả − 10 bán = 35, B 20 − 1 tặng = 19 ({stk})")
    mv = NP("GET", f"/moves?itemId={ia}&from={DD(-1)}&to={DD(0)}")
    check(sorted(m["kind"] for m in mv) == ["receipt", "return", "sale"], "thẻ tồn A: nhận, trả, bán")

    # ---------------- báo cáo bán vào / bán ra
    RP = lambda by, **k: call("GET", f"/dms/npp-report?from={DD(-1)}&to={DD(0)}&by={by}" + "".join(f"&{a}={b}" for a, b in k.items()), tok=KT)
    rd = {x["code"]: x for x in RP("distributor")}
    check(N(rd["NPP2"]["sell_in"]) == 680000 and N(rd["NPP2"]["sell_out"]) == 90000 and rd["NPP2"]["orders"] == 1 and rd["NPP2"]["outlets"] == 1
          and rd["NPP1"]["cancelled"] == 1 and N(rd["NPP1"]["sell_out"]) == 0,
          f"báo cáo theo NPP: NPP2 bán vào 400.000 + 320.000 − 40.000, bán ra A 10/12 × 108.000 = 90.000; NPP1 1 đơn huỷ ({rd['NPP2']['sell_in']}, {rd['NPP2']['sell_out']})")
    ri = {x["code"]: x for x in RP("item", distributorId=d2)}
    a_, b_ = ri["A"], ri["B"]
    check((N(a_["sell_in_qty"]), N(a_["received"]), N(a_["returned"]), N(a_["sold"]), N(a_["closing"])) == (45, 50, 5, 10, 35)
          and (N(b_["gift"]), N(b_["closing"])) == (1, 19) and N(a_["per_day"]) == 5 and N(a_["days_cover"]) == 7,
          f"báo cáo theo mặt hàng NPP2: A bán vào 45, nhận 50, trả 5, bán 10, tồn 35, 5/ngày → đủ 7 ngày; B tặng 1, tồn 19 ({a_})")
    ro = RP("outlet")
    check([(x["code"], x["orders"], N(x["sell_out"])) for x in ro] == [("KH1", 1, 90000)], "báo cáo theo điểm bán: KH1 1 đơn 90.000")
    call("GET", f"/dms/npp-report?from={DD(-1)}&to={DD(0)}&by=x", expect=400, tok=KT)
    call("GET", f"/dms/npp-report?from={DD(-1)}&to={DD(0)}", expect=403, tok=TK["t385npp2"])

    # ---------------- kiểm kê
    NP("POST", "/counts", {"date": DD(1), "lines": [{"item_id": ia, "quantity": 33}], "note": None}, expect=400)
    k1c = NP("POST", "/counts", {"date": DD(0), "lines": [{"item_id": ia, "quantity": 33}, {"item_id": ib, "quantity": 19}], "note": "Kiểm cuối ngày"})
    check(k1c["diff"] == 1, "kiểm kê: 1 mặt hàng lệch")
    k2c = NP("POST", "/counts", {"date": DD(0), "lines": [{"item_id": ia, "quantity": 30}], "note": None})
    NP("DELETE", f"/counts/{k1c['id']}", expect=409)
    NP("DELETE", f"/counts/{k2c['id']}")
    stk = {x["code"]: N(x["quantity"]) for x in NP("GET", "/stock")}
    check(stk == {"A": 33, "B": 19}, f"sau kiểm kê (xoá lần sau cùng): A 33, B 19 ({stk})")

    # ---------------- gợi ý đặt hàng
    TV("HD", [{"item_id": ib, "quantity": 5, "unit_price": 16000}], np2, date=DD(0), header_account="131")    # chưa xác nhận → hàng đang về
    call("PUT", f"/dms/distributors/{d2}", D(np2, [q1], ["t385npp2"], safety_days=90, sales_days=7))
    sg = {x["code"]: x for x in NP("GET", "/suggest")["rows"]}
    check(N(sg["A"]["suggest"]) == 95.572 and N(sg["B"]["on_way"]) == 5 and N(sg["B"]["suggest"]) == 0,
          f"gợi ý: A bán 10 / 7 ngày × 90 − tồn 33 = 95,572; B đang về 5 → 0 ({sg['A']['suggest']}, {sg['B']['on_way']})")
    po = NP("POST", "/purchase-order", {"lines": [{"item_id": ia, "quantity": 96}], "delivery_date": None, "note": None})
    ost = sql(f"select status || ':' || partner_id from orders where id = {po['order_id']}")
    check(ost == f"draft:{np2}", f"nhà phân phối đặt hàng: đơn bán nháp của đơn vị cho NPP Quận 1 ({ost})")
    sg = {x["code"]: x for x in NP("GET", "/suggest")["rows"]}
    check(N(sg["A"]["on_way"]) == 96 and N(sg["A"]["suggest"]) == 0, "đơn đã đặt tính vào hàng đang về")

    # ---------------- quyết toán hỗ trợ
    sql(f"update dms_npp_orders set order_date = '{DD(-2)}', delivered_date = '{DD(-1)}' where id = {r1['order_id']}; update dms_npp_stock set move_date = '{DD(-1)}' where npp_order_id = {r1['order_id']}")
    SI = lambda **k: {"distributor_id": d2, "period_from": first_prev.isoformat(), "period_to": DD(-1), "note": None, **k}
    call("POST", "/dms/npp-settlements", SI(period_to=DD(0)), expect=400, tok=KT)
    s1 = call("POST", "/dms/npp-settlements", SI(), tok=KT)
    det = call("GET", f"/dms/npp-settlements/{s1['id']}", tok=KT)
    kinds = sorted((x["kind"], N(x["amount"])) for x in det)
    check(kinds == [("discount", 10000), ("display", 50000), ("gift", 20000)] and N(s1["total"]) == 80000,
          f"bảng đối chiếu: giảm giá theo số giao 10.000, hàng tặng 1 B × 20.000, thưởng trưng bày 50.000 ({kinds})")
    call("POST", "/dms/npp-settlements", SI(), expect=400, tok=KT)
    NP("POST", f"/orders/{r1['order_id']}/undeliver", expect=409)
    call("DELETE", f"/dms/display-rewards/{sql(f'select id from dms_display_rewards where reg_id = {rg}')}", expect=409)
    call("POST", f"/dms/npp-settlements/{s1['id']}/settle", {"invoice_id": hd, "account": acc}, expect=403, tok=TK["t385npp2"])
    hd1 = TV("HD", [{"item_id": ib, "quantity": 1, "unit_price": 16000}], np1, date=DD(0), header_account="131")
    call("POST", f"/dms/npp-settlements/{s1['id']}/settle", {"invoice_id": hd1, "account": acc}, expect=400, tok=KT)    # hoá đơn của NPP khác
    call("POST", f"/dms/npp-settlements/{s1['id']}/settle", {"invoice_id": hd, "account": "9999"}, expect=400, tok=KT)
    sd = call("POST", f"/dms/npp-settlements/{s1['id']}/settle", {"invoice_id": hd, "account": acc}, tok=KT)
    tlv = sql(f"select voucher_type || ':' || status || ':' || rebate_invoice_id || ':' || allowance_account || ':' || trim_scale((select sum(net_vnd) from trade_lines where voucher_id = v.id)) from vouchers v where id = {sd['voucher_id']}")
    check(tlv == f"TL:posted:{hd}:{acc}:80000", f"quyết toán: chứng từ giảm giá 80.000 trừ trên hoá đơn của NPP, Nợ {acc} ({tlv})")
    call("DELETE", f"/trade-vouchers/{sd['voucher_id']}", expect=400)
    call("DELETE", f"/dms/npp-settlements/{s1['id']}", expect=409, tok=KT)
    call("POST", f"/dms/npp-settlements/{s1['id']}/undo", tok=KT)
    check(sql(f"select count(*) from vouchers where id = {sd['voucher_id']}") == "0", "huỷ quyết toán: xoá chứng từ giảm giá")
    call("DELETE", f"/dms/npp-settlements/{s1['id']}", tok=KT)
    NP("POST", f"/orders/{r1['order_id']}/undeliver")
    check(sql(f"select count(*) from dms_npp_stock where npp_order_id = {r1['order_id']}") == "0", "huỷ giao: bỏ số bán khỏi tồn NPP")
    NP("DELETE", f"/receipts/{sql(f'select id from dms_npp_receipts where voucher_id = {hd}')}", expect=403, who="t385npp")
    NP("DELETE", f"/receipts/{sql(f'select id from dms_npp_receipts where voucher_id = {hd}')}")
    check(call("DELETE", f"/trade-vouchers/{hd}") is None, "huỷ xác nhận nhận hàng: xoá được hoá đơn")
    call("DELETE", f"/dms/distributors/{d2}", expect=409, tok=KT)
    lst = {x["code"]: x for x in call("GET", "/dms/distributors", tok=KT)}
    check(lst["NPP2"]["used"] and lst["NPP2"]["open_orders"] == 1, "nhà phân phối đã dùng không xoá được; 1 đơn chờ giao")
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T385'") or None
    if cid:
        pre = ("dms_npp_settlements", "dms_npp_stock", "dms_npp_receipts", "dms_npp_counts", "dms_display_rewards", "dms_display_checks", "dms_display_regs",
               "dms_display_programs", "einvoices", "dms_collections", "dms_photos", "attachments", "dms_visits", "dms_npp_orders", "dms_distributor_users",
               "dms_outlet_requests", "dms_routes", "dms_outlets", "promotions", "dms_areas", "dms_outlet_types", "dms_reasons", "dms_settings", "approval_requests", "vouchers",
               "orders", "credit_settings")
        print(sql(f"delete from dms_distributor_areas where distributor_id in (select id from dms_distributors where company_id = {cid}); "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in pre) + f"delete from dms_distributors where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T385NV", "T385NPP", "T385KT"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T385'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
