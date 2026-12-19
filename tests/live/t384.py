import base64, datetime, json, os, struct, subprocess, sys, urllib.request, urllib.error, uuid, zlib
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông BÁN HÀNG HIỆN TRƯỜNG đợt 3 phần bán trên xe (docs/DE_XUAT_DMS.md, migration 313): xe (kho xe, kho nguồn, nhân viên giữ xe, ký hiệu hoá đơn điện tử),
# xuất lên xe (phiếu chuyển kho, lô bán được hạn gần trước, serial chưa hỗ trợ), điện thoại bán tại điểm (đơn + hoá đơn ghi sổ từ kho xe, lô, hàng tặng, gửi lại không trùng,
# hết hàng trên xe, hạn mức nợ, phát hành hoá đơn điện tử thử nghiệm), thu tiền, quyết toán cuối ngày (đếm đủ, tiền), văn phòng xác nhận (trả về kho, chênh lệch → biên bản
# kiểm kê), huỷ xác nhận, chặn bán sau quyết toán.
# Chạy: python tests/live/t384.py run | clean. Đơn vị T384.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state384.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t384nv", "t384nv2", "t384kt")
PW = "T384@pass1x"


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
    cid = call("POST", "/companies", {"code": "T384", "name": "Đơn vị thử bán trên xe", "tax_code": "0101112224", "address": "1 Đường Thử, Hà Nội", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    WH = lambda c, n: call("POST", "/warehouses", {"code": c, "name": n, "address": None, "is_active": True})["id"]
    k1, xe1, xe2 = WH("K1", "Kho chính"), WH("XE1", "Xe tải 29C-12345"), WH("XE2", "Xe tải 2")
    I = lambda c, n, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                                  "purchase_price": 6000, **k})["id"]
    ia = I("A", "Sữa hộp A", sale_price=10000, track_lot=True, track_expiry=True)
    ib, isr = I("B", "Bánh B", sale_price=20000), I("S", "Máy xay S", sale_price=500000, track_serial=True)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh1, kh2 = P("KH1", "Tạp hoá Hồng"), P("KH2", "Tạp hoá Lan")
    ncc = P("NCC", "Nhà cung cấp", is_customer=False, is_supplier=True)
    TV = lambda t, lines, partner, wh=k1, **k: call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": DD(-3), "posting_date": DD(-3), "partner_id": partner,
        "partner_name": None, "partner_address": None, "contact_person": None, "description": t, "header_account": None, "invoice_series": None, "invoice_no": None,
        "invoice_date": DD(-3), "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": None, "costs": None,
        "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                        "order_line_id": None, "vat_rate": 10, "unit_price": 6000}, **l) for l in lines], **k})["id"]
    TV("MH", [{"item_id": ia, "quantity": 30, "lot_no": "L1", "expiry_date": DD(300)}, {"item_id": ia, "quantity": 20, "lot_no": "L2", "expiry_date": DD(60)},
              {"item_id": ia, "quantity": 10, "lot_no": "L0", "expiry_date": DD(-1)}, {"item_id": ib, "quantity": 100},
              {"item_id": isr, "quantity": 2, "serials": ["S1", "S2"]}], ncc)
    roles = {}
    for code, perms in (("T384NV", ["dms.field"]), ("T384KT", ["dms.view", "voucher.view", "voucher.edit", "voucher.post"])):
        roles[code] = call("POST", "/roles", {"code": code, "name": code, "permissions": perms})["id"]
    st["roles"] = list(roles.values()); save()
    uid = {}
    for u, role, n in (("t384nv", "T384NV", "Nhân viên xe 1"), ("t384nv2", "T384NV", "Nhân viên đặt hàng"), ("t384kt", "T384KT", "Thủ kho")):
        uid[u] = call("POST", "/users", {"must_change_password": False, "username": u, "full_name": n, "email": None, "password": PW, "role_id": roles[role],
                                         "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = list(uid.values()); save()
    TK = {u: call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS}
    F = lambda method, path, body=None, expect=200, who="t384nv": call(method, "/dms/field" + path, body, expect, tok=TK[who])
    KT = TK["t384kt"]
    call("PUT", "/dms/settings", {"checkin_radius_m": 200, "radius_block": False, "photo_required": False, "work_from": "00:00", "work_to": "23:59", "cash_account": "1111",
                                  "warehouse_id": k1, "delivery_days": 1, "retention_days": None})
    tp = call("POST", "/dms/outlet-types", {"code": "TH", "name": "Tạp hoá", "is_active": True})["id"]
    r_dong = call("POST", "/dms/reasons", {"code": "DONG", "name": "Đóng cửa", "is_active": True})["id"]
    hn = call("POST", "/dms/areas", {"code": "HN", "name": "Hà Nội", "parent_id": None, "supervisor_user_id": None, "stat_code_id": None, "is_active": True})["id"]
    for p, lat in ((kh1, 21.0285), (kh2, 21.0300)):
        call("PUT", f"/dms/outlets/{p}", {"outlet_type_id": tp, "channel_id": None, "area_id": hn, "lat": lat, "lng": 105.8542, "opening_hours": None, "status": "active"})
    wd = TODAY.isoweekday()
    for code, u in (("T1", "t384nv"), ("T2", "t384nv2")):
        call("POST", "/dms/routes", {"code": code, "name": "Tuyến " + code, "area_id": hn, "user_id": uid[u], "salesperson_id": None, "warehouse_id": k1, "is_active": True,
                                     "outlets": [{"partner_id": kh1, "weekday": wd, "freq": "w", "seq": 1}, {"partner_id": kh2, "weekday": wd, "freq": "w", "seq": 2}]})
    # Khuyến mại tặng hàng: mua 10 A tặng 1 B.
    call("POST", "/promotions", {"code": "KM", "name": "Mua 10 A tặng 1 B", "valid_from": DD(-1), "valid_to": DD(30), "partner_group_id": None, "item_id": ia, "item_group_id": None,
                                 "min_qty": 0, "min_amount": 0, "kind": "gift", "discount_rate": None, "discount_amount": None, "gift_item_id": ib, "gift_qty": 1, "per_qty": 10,
                                 "note": None, "is_active": True})

    # ---------------- xe
    VAN = lambda code, wh, **k: {"code": code, "name": "Xe " + code, "plate_no": "29C-12345", "warehouse_id": wh, "home_warehouse_id": k1, "user_id": uid["t384nv"],
                                 "einvoice_series_id": None, "note": None, "is_active": True, **k}
    call("POST", "/dms/vans", VAN("X1", xe1), expect=403, tok=KT)
    call("POST", "/dms/vans", VAN("X1", k1), expect=400)
    v1 = call("POST", "/dms/vans", VAN("X1", xe1))["id"]
    call("POST", "/dms/vans", VAN("X2", xe2), expect=400)          # nhân viên đã giữ xe X1
    call("POST", "/dms/vans", VAN("X2", xe1, user_id=None), expect=400)   # kho xe đang dùng
    v2 = call("POST", "/dms/vans", VAN("X2", xe2, user_id=None))["id"]
    LD = lambda lines, **k: {"date": DD(0), "lines": [{"item_id": i, "quantity": q} for i, q in lines], "note": None, **k}
    call("POST", f"/dms/vans/{v1}/load", LD([(ia, 25)]), expect=403, tok=TK["t384nv"])
    call("POST", f"/dms/vans/{v1}/load", LD([(isr, 1)]), expect=400, tok=KT)
    call("POST", f"/dms/vans/{v1}/load", LD([(ia, 51)]), expect=409, tok=KT)   # lô L0 hết hạn không chở
    ld = call("POST", f"/dms/vans/{v1}/load", LD([(ia, 25), (ib, 40)]), tok=KT)
    lots = sql(f"select string_agg(t.lot_no || ':' || trim_scale(t.quantity), ',' order by t.lot_no) from trade_lines t where t.voucher_id = {ld['voucher_id']} and t.item_id = {ia}")
    lots = lots if ":" in lots else sql(f"select string_agg(coalesce(s.lot_no, '?') || ':' || trim_scale(t.quantity), ',' order by s.lot_no) from trade_lines t left join trade_lines s on s.id = t.source_line_id where t.voucher_id = {ld['voucher_id']} and t.item_id = {ia}")
    check(lots == "L1:5,L2:20", f"xuất lên xe: phiếu chuyển kho, A lấy lô hạn gần L2 trước rồi L1, bỏ lô hết hạn ({lots})")
    stock = {x["code"]: N(x["quantity"]) for x in call("GET", f"/dms/vans/{v1}/stock", tok=KT)}
    check(stock == {"A": 25, "B": 40}, f"tồn trên xe X1: A 25, B 40 ({stock})")
    vl = {x["code"]: x for x in call("GET", "/dms/vans", tok=KT)}
    check(N(vl["X1"]["stock_qty"]) == 65 and vl["X1"]["user_name"] and not vl["X1"]["used"] and N(vl["X2"]["stock_qty"]) == 0, "danh sách xe: X1 có 65 trên xe, nhân viên giữ xe")

    # ---------------- điện thoại: bán trên xe
    van = F("GET", "/van")
    check(van["van"]["code"] == "X1" and {x["code"]: N(x["quantity"]) for x in van["stock"]} == {"A": 25, "B": 40}, "điện thoại: xe X1 và hàng trên xe")
    check(F("GET", "/van", who="t384nv2")["van"] is None, "nhân viên không giữ xe: không có xe")
    c1 = U()
    F("POST", "/checkin", {"client_id": c1, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    F("POST", f"/visits/{c1}/sale", {"client_id": U(), "lines": [{"item_id": isr, "quantity": 1}], "note": None}, expect=400)
    F("POST", f"/visits/{c1}/sale", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 41}], "note": None}, expect=(400, 409))
    sid1 = U()
    s1 = F("POST", f"/visits/{c1}/sale", {"client_id": sid1, "lines": [{"item_id": ia, "quantity": 22}, {"item_id": ib, "quantity": 5}], "note": None})
    check(F("POST", f"/visits/{c1}/sale", {"client_id": sid1, "lines": [{"item_id": ia, "quantity": 22}], "note": None})["invoice_id"] == s1["invoice_id"], "gửi lại bán: không lập trùng")
    F("POST", f"/visits/{c1}/sale", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 1}], "note": None}, expect=409)
    hd = s1["invoice_id"]
    meta = sql(f"select v.status || '|' || v.voucher_type || '|' || o.status from vouchers v join orders o on o.id = {s1['order_id']} where v.id = {hd}")
    rows = sql(f"""select string_agg(i.code || ':' || coalesce(s.lot_no, '-') || ':' || trim_scale(t.quantity) || ':' || trim_scale(t.unit_price), ',' order by i.code, s.lot_no, t.unit_price)
                   from trade_lines t join items i on i.id = t.item_id left join trade_lines s on s.id = t.source_line_id where t.voucher_id = {hd} and t.warehouse_id = {xe1}""")
    check(meta == "posted|HD|done", f"bán trên xe: hoá đơn bán ghi sổ, đơn tự hoàn thành ({meta})")
    check(rows == "A:L1:2:10000,A:L2:20:10000,B:-:2:0,B:-:5:20000", f"dòng hoá đơn xuất kho xe: A lô L2 20 + L1 2, B 5, tặng 2 B giá 0 ({rows})")
    F("POST", f"/visits/{c1}/collect", {"client_id": U(), "amount": 100000, "note": None})
    F("POST", f"/visits/{c1}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})
    F("POST", "/checkin", {"client_id": U(), "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None}, who="t384nv2")
    c9 = sql(f"select client_id from dms_visits where company_id = {cid} and user_id = {uid['t384nv2']} and checkout_at is null")
    F("POST", f"/visits/{c9}/sale", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 1}], "note": None}, expect=403, who="t384nv2")
    F("POST", f"/visits/{c9}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None}, who="t384nv2")
    # Hạn mức nợ chặn: không bán chịu trên xe.
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0})
    sql(f"update partners set credit_limit = 10000 where id = {kh2}")
    c2 = U()
    F("POST", "/checkin", {"client_id": c2, "partner_id": kh2, "lat": 21.0300, "lng": 105.8542, "accuracy": 10, "at": None})
    F("POST", f"/visits/{c2}/sale", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 3}], "note": None}, expect=409)
    check(sql(f"select count(*) from orders where company_id = {cid} and partner_id = {kh2}") == "0", "vượt hạn mức nợ: không lập đơn, không hoá đơn")
    sql(f"update partners set credit_limit = null where id = {kh2}")
    # Hoá đơn điện tử: ký hiệu của xe → phát hành ngay (nhà cung cấp thử nghiệm).
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA", "api_url": None, "username": None,
                                       "secret_env": None, "payment_method": "TM/CK"})
    ser = next(x["id"] for x in call("GET", "/einvoice/series") if x["serial"] == "C26TAA")
    call("PUT", f"/dms/vans/{v1}", VAN("X1", xe1, einvoice_series_id=ser))
    s2 = F("POST", f"/visits/{c2}/sale", {"client_id": U(), "lines": [{"item_id": ib, "quantity": 3}], "note": None})
    check(s2["einvoice_no"] is not None and s2["einvoice_error"] is None, f"bán KH2: phát hành hoá đơn điện tử ngay ({s2.get('einvoice_status')} số {s2.get('einvoice_no')}; {s2.get('einvoice_error')})")
    F("POST", f"/visits/{c2}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": None, "note": None})
    moves = call("GET", f"/dms/vans/{v1}/moves?from={DD(-1)}&to={DD(0)}", tok=KT)
    check(sorted(m["kind"] for m in moves) == ["load", "sale", "sale"], "chứng từ của xe: 1 lên xe, 2 hoá đơn bán")

    # ---------------- quyết toán cuối ngày
    van = F("GET", "/van")
    left = {x["code"]: N(x["quantity"]) for x in van["stock"]}
    check(left == {"A": 3, "B": 30} and N(van["sales"]) > 0 and N(van["collected"]) == 100000, f"cuối ngày trên xe: A 3, B 30 (bán 8, tặng 2), thu 100.000 ({left})")
    F("POST", "/van/settle", {"cash": 100000, "lines": [{"item_id": ia, "quantity": 2}], "note": None}, expect=400)   # chưa đếm B
    F("POST", "/van/settle", {"cash": 100000, "lines": [{"item_id": ia, "quantity": 3}, {"item_id": ib, "quantity": 30}], "note": None})
    stl = F("POST", "/van/settle", {"cash": 90000, "lines": [{"item_id": ia, "quantity": 2}, {"item_id": ib, "quantity": 30}], "note": "Mất 1 hộp A"})
    check(stl["diff"] == 1, "nộp lại quyết toán: A đếm 2 / sổ 3")
    lst = call("GET", f"/dms/van-settlements?from={DD(0)}&to={DD(0)}", tok=KT)
    check(len(lst) == 1 and lst[0]["status"] == "submitted" and N(lst[0]["cash_counted"]) == 90000 and N(lst[0]["collected"]) == 100000 and lst[0]["diff_lines"] == 1,
          "văn phòng: quyết toán đã nộp, tiền đếm 90.000 / thu 100.000, 1 dòng chênh")
    sid = lst[0]["id"]
    CF = lambda rets, **k: {"returns": [{"item_id": i, "quantity": q} for i, q in rets], "note": None, **k}
    call("POST", f"/dms/van-settlements/{sid}/confirm", CF([(ia, 3)]), expect=400, tok=KT)
    call("POST", f"/dms/van-settlements/{sid}/confirm", CF([(ib, 31)]), expect=400, tok=KT)
    call("POST", f"/dms/van-settlements/{sid}/confirm", CF([(ia, 2), (ib, 30)]), expect=403, tok=TK["t384nv"])
    r = call("POST", f"/dms/van-settlements/{sid}/confirm", CF([(ia, 2), (ib, 30)]), tok=KT)
    stk = {x["code"]: N(x["quantity"]) for x in call("GET", f"/dms/vans/{v1}/stock", tok=KT)}
    kk = sql(f"select string_agg(i.code || ':' || trim_scale(l.system_qty) || ':' || trim_scale(l.actual_qty), ',') from stocktake_lines l join items i on i.id = l.item_id where l.stocktake_id = {r['stocktake_id']}")
    check(stk == {"A": 1} and kk == "A:1:0", f"xác nhận: trả A 2, B 30 về kho; xe còn A 1 sổ sách → biên bản kiểm kê A sổ 1 thực 0 ({stk}; {kk})")
    c3 = U()
    F("POST", "/checkin", {"client_id": c3, "partner_id": kh1, "lat": 21.0285, "lng": 105.8542, "accuracy": 10, "at": None})
    F("POST", f"/visits/{c3}/sale", {"client_id": U(), "lines": [{"item_id": ia, "quantity": 1}], "note": None}, expect=409)
    F("POST", "/van/settle", {"cash": 90000, "lines": [{"item_id": ia, "quantity": 1}], "note": None}, expect=409)   # đang ở điểm
    F("POST", f"/visits/{c3}/checkout", {"lat": None, "lng": None, "at": None, "reason_id": r_dong, "note": None})
    F("POST", "/van/settle", {"cash": 90000, "lines": [{"item_id": ia, "quantity": 1}], "note": None}, expect=409)   # đã xác nhận
    call("DELETE", f"/trade-vouchers/{r['return_voucher_id']}", expect=400, tok=KT)
    call("POST", f"/dms/van-settlements/{sid}/undo", tok=KT)
    check(sql(f"select count(*) from vouchers where id = {r['return_voucher_id']}") == "0" and sql(f"select count(*) from stocktakes where id = {r['stocktake_id']}") == "0",
          "huỷ xác nhận: xoá phiếu trả về kho, biên bản kiểm kê")
    r2 = call("POST", f"/dms/van-settlements/{sid}/confirm", CF([(ib, 30)]), tok=KT)
    stk = {x["code"]: N(x["quantity"]) for x in call("GET", f"/dms/vans/{v1}/stock", tok=KT)}
    check(stk == {"A": 3}, f"xác nhận lại chỉ trả B: A ở lại xe ({stk})")
    det = call("GET", f"/dms/van-settlements/{sid}", tok=KT)
    check(len(det["sales"]) == 2 and len(det["collections"]) == 1, "chi tiết quyết toán: 2 hoá đơn bán, 1 khoản thu")
    call("DELETE", f"/dms/vans/{v1}", expect=400)
    call("DELETE", f"/dms/vans/{v2}")
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T384'") or None
    if cid:
        pre = ("dms_van_settlements", "stocktakes", "einvoices", "dms_collections", "dms_photos", "attachments", "dms_visits", "dms_vans", "dms_outlet_requests", "dms_routes",
               "dms_outlets", "dms_areas", "dms_outlet_types", "dms_reasons", "dms_settings", "approval_requests", "vouchers", "orders", "promotions", "credit_settings",
               "einvoice_series", "einvoice_settings")
        post = ("items", "partners", "warehouses", "audit_log")
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in pre + post) + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
    for r in ("T384NV", "T384KT"):
        rid = sql(f"select id from roles where code = '{r}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T384'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
