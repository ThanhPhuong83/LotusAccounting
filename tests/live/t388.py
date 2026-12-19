import datetime, json, os, subprocess, sys, threading, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Chặn vượt ngân sách khuyến mại khi lưu đơn bán, hoá đơn bán (kể cả sửa tay): không có quyền / có quyền promo.override (ghi nhật ký), chứng từ đã vượt sửa không
# dùng thêm, hoá đơn từ đơn (không tính hai lần, sửa tăng trên hoá đơn, đơn không khuyến mại), hàng tặng, mở lại đơn đã huỷ, hai đơn lưu cùng lúc, ngoại tệ.
# Chạy: python tests/live/t388.py run | clean. Đơn vị T388.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state388.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
DD = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
USERS = ("t388nv", "t388ql")
PW = "T388@pass1x"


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


N = lambda v: round(float(v or 0), 3)
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T388", "name": "Đơn vị thử ngân sách khuyến mại", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, price: call("POST", "/items", {"code": c, "name": n, "unit": "Hộp", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "sale_price": price})["id"]
    ia, ib = I("A", "Sữa hộp A", 10000), I("B", "Bánh B", 20000)
    kh = call("POST", "/partners", {"code": "KH1", "name": "Tạp hoá Hồng", "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})["id"]
    NV = ["voucher.view", "voucher.edit", "voucher.post", "cat.view"]
    for u, perms in (("t388nv", NV), ("t388ql", NV + ["promo.override"])):
        rid = call("POST", "/roles", {"code": u.upper(), "name": u.upper(), "permissions": perms})["id"]
        call("POST", "/users", {"must_change_password": False, "username": u, "full_name": "Người dùng " + u, "email": None, "password": PW, "role_id": rid,
                                "is_admin": False, "is_active": True, "company_ids": [cid]})
    nv, ql = (call("POST", "/auth/login", {"username": u, "password": PW})["token"] for u in USERS)
    PR = lambda code, **k: call("POST", "/promotions", {"code": code, "name": "KM " + code, "valid_from": DD(-1), "valid_to": DD(30), "partner_group_id": None, "item_id": None,
        "item_group_id": None, "min_qty": 0, "min_amount": 0, "kind": "percent", "discount_rate": 10, "discount_amount": None, "gift_item_id": None, "gift_qty": None, "per_qty": None,
        "note": None, "is_active": True, "channel_id": None, "area_id": None, "outlet_type_id": None, "budget_amount": None, "budget_gift_qty": None, "notice_no": None, "notice_date": None, **k})["id"]
    p1 = PR("K1", item_id=ia, budget_amount=10000)
    p2 = PR("K2", kind="gift", discount_rate=None, item_id=ib, gift_item_id=ib, gift_qty=1, per_qty=10, budget_gift_qty=2)
    p3 = PR("K3", item_id=ib)   # không có ngân sách
    used = lambda code: next((N(x["budget_used"]), N(x["gift_used"])) for x in call("GET", "/promotions") if x["code"] == code)
    OL = lambda item, q, price, rate=None, amt=None, promo=None: {"item_id": item, "description": None, "quantity": q, "unit_price": price, "uom": None, "discount_rate": rate,
        "discount_amount": amt, "vat_rate": 10, "promotion_id": promo, "stat_code_id": None, "request_line_id": None, "warehouse_id": None, "job_id": None, "expense_item_id": None}
    OD = lambda lines, status="open", cur="VND", rate=1, **k: {"kind": "SO", "order_no": None, "order_date": DD(0), "delivery_date": None, "partner_id": kh, "description": None, "status": status,
        "currency": cur, "exchange_rate": rate, "lines": lines, **k}
    TL = lambda item, q, price, rate=None, amt=None, promo=None, ol=None: {"item_id": item, "warehouse_id": k1, "quantity": q, "unit_price": price, "discount_rate": rate,
        "discount_amount": amt, "vat_rate": 10, "promotion_id": promo, "order_line_id": ol}
    HD = lambda lines, post=False, oid=None, **k: {"voucher_type": "HD", "voucher_date": DD(0), "posting_date": DD(0), "partner_id": kh, "order_id": oid, "post": post, "lines": lines, **k}
    call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_date": DD(0), "posting_date": DD(0), "header_account": "711", "post": True,
                                     "lines": [{"item_id": i, "warehouse_id": k1, "quantity": 1000, "unit_price": 5000} for i in (ia, ib)]})

    # ---------------- đơn bán: sửa tay tăng chiết khấu
    o1 = call("POST", "/orders", OD([OL(ia, 5, 10000, 10, promo=p1)]), tok=nv)["id"]
    check(used("K1")[0] == 5000, "đơn 1 dùng 5.000 / 10.000")
    r = call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 30, promo=p1)]), expect=409, tok=nv)
    check("Vượt ngân sách khuyến mại" in r["message"] and "K1" in r["message"] and "vượt 5.000" in r["message"] and used("K1")[0] == 5000, f"sửa tay 30% = 15.000: không lưu — {r['message']}")
    call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 30, promo=p1)], promo_override=True), expect=409, tok=nv)
    call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 30, promo=p1)], status="draft"), expect=409, tok=nv)
    call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 30, promo=p1)]), expect=409, tok=ql)
    call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 30, promo=p1)], promo_override=True), tok=ql)
    a = sql(f"select count(*) || '|' || min(detail) from audit_log where company_id = {cid} and action = 'promo-override' and entity = 'promotions' and entity_id = '{p1}'")
    check(used("K1")[0] == 15000 and a.startswith("1|") and "vượt 5.000" in a, f"người có quyền chọn duyệt vượt: lưu được, ghi nhật ký ({a})")
    call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 30, promo=p1)], description="sửa ghi chú"), tok=nv)
    check(True, "đơn đã vượt: sửa không dùng thêm thì lưu được")
    call("PUT", f"/orders/{o1}", OD([OL(ia, 5, 10000, 20, promo=p1)]), tok=nv)
    check(used("K1")[0] == 10000, "giảm ưu đãi về 10.000 (vừa đủ ngân sách)")
    call("POST", "/orders", OD([OL(ib, 5, 20000, 50, promo=p3)]), tok=nv)
    check(used("K3") == (0, 0), "chương trình không có ngân sách: không kiểm")

    # ---------------- hoá đơn từ đơn: không tính hai lần, sửa tăng trên hoá đơn thì chặn
    ol1 = call("GET", f"/orders/{o1}")["lines"][0]["id"]
    r = call("POST", "/promotions/apply", {"partner_id": kh, "date": DD(0), "lines": [{"item_id": ia, "quantity": 5, "unit_price": 10000}], "order_line_ids": [ol1]}, tok=nv)
    check([x["code"] for x in r["applied"]] == ["K1"], "áp khuyến mại trên hoá đơn lập từ đơn: phần của chính đơn không tính là đã dùng")
    r = call("POST", "/promotions/apply", {"partner_id": kh, "date": DD(0), "lines": [{"item_id": ia, "quantity": 5, "unit_price": 10000}]}, tok=nv)
    check([x["code"] for x in r["stopped"]] == ["K1"], "chứng từ khác: K1 hết ngân sách")
    h1 = call("POST", "/trade-vouchers", HD([TL(ia, 2, 10000, 20, promo=p1, ol=ol1)], oid=o1, post=True), tok=nv)["id"]
    check(used("K1")[0] == 10000, "hoá đơn 2 hộp theo đơn: số đã dùng giữ 10.000")
    r = call("POST", "/trade-vouchers", HD([TL(ia, 3, 10000, 40, promo=p1, ol=ol1)], oid=o1), expect=409, tok=nv)
    check("vượt 6.000" in r["message"], "hoá đơn từ đơn sửa tăng 40% (4.000 + 12.000 so đơn 10.000): chặn phần tăng 6.000")
    h2 = call("POST", "/trade-vouchers", HD([TL(ia, 3, 10000, 20, promo=p1, ol=ol1)], oid=o1), tok=nv)["id"]
    check(used("K1")[0] == 10000, "hoá đơn phần còn lại đúng ưu đãi đơn: lưu được")
    call("PUT", f"/trade-vouchers/{h2}", HD([TL(ia, 3, 10000, 40, promo=p1, ol=ol1)], oid=o1, promo_override=True), tok=ql)
    check(used("K1")[0] == 16000, "người có quyền lưu vượt trên hoá đơn: đã dùng 16.000")
    call("POST", f"/trade-vouchers/{h2}/post", tok=nv)
    check(sql(f"select status from vouchers where id = {h2}") == "posted", "ghi sổ hoá đơn đã duyệt vượt: không chặn lại")
    call("DELETE", f"/trade-vouchers/{h2}", tok=nv)

    # ---------------- hoá đơn lập thẳng; đơn không khuyến mại mà hoá đơn có
    call("PUT", f"/promotions/{p1}", {"code": "K1", "name": "KM K1", "valid_from": DD(-1), "valid_to": DD(30), "item_id": ia, "kind": "percent", "discount_rate": 10, "budget_amount": 12000, "is_active": True})
    call("POST", "/trade-vouchers", HD([TL(ia, 5, 10000, 10, promo=p1)]), expect=409, tok=nv)
    h3 = call("POST", "/trade-vouchers", HD([TL(ia, 1, 10000, 10, promo=p1)]), tok=nv)["id"]
    o2 = call("POST", "/orders", OD([OL(ia, 4, 10000)]), tok=nv)["id"]
    ol2 = call("GET", f"/orders/{o2}")["lines"][0]["id"]
    call("POST", "/trade-vouchers", HD([TL(ia, 4, 10000, 10, promo=p1, ol=ol2)], oid=o2), expect=409, tok=nv)
    h4 = call("POST", "/trade-vouchers", HD([TL(ia, 4, 10000, None, 1000, promo=p1, ol=ol2)], oid=o2), tok=nv)["id"]
    check(used("K1")[0] == 12000, "đơn không khuyến mại, hoá đơn có: tính phần của hoá đơn (12.000 / 12.000)")
    for h in (h3, h4): call("DELETE", f"/trade-vouchers/{h}", tok=nv)

    # ---------------- huỷ rồi mở lại đơn
    call("DELETE", f"/trade-vouchers/{h1}", tok=nv)
    call("PUT", f"/orders/{o1}/status", {"status": "cancelled"}, tok=nv)
    check(used("K1")[0] == 0, "huỷ đơn: trả lại ngân sách")
    o3 = call("POST", "/orders", OD([OL(ia, 5, 10000, 10, promo=p1)]), tok=nv)["id"]
    call("PUT", f"/orders/{o1}/status", {"status": "open"}, expect=409, tok=nv)
    call("PUT", f"/orders/{o1}/status", {"status": "open", "promo_override": True}, expect=409, tok=nv)
    call("PUT", f"/orders/{o1}/status", {"status": "open", "promo_override": True}, tok=ql)
    check(used("K1")[0] == 15000, "mở lại đơn đã huỷ: kiểm ngân sách, người có quyền mở được")
    call("PUT", f"/orders/{o1}/status", {"status": "cancelled"}, tok=nv)

    # ---------------- hàng tặng
    g1 = call("POST", "/orders", OD([OL(ib, 20, 20000), OL(ib, 2, 0, promo=p2)]), tok=nv)["id"]
    r = call("PUT", f"/orders/{g1}", OD([OL(ib, 20, 20000), OL(ib, 3, 0, promo=p2)]), expect=409, tok=nv)
    check("hàng tặng 2" in r["message"] and "vượt 1" in r["message"], "sửa tay tặng 3 > ngân sách 2: không lưu")
    gl = call("GET", f"/orders/{g1}")["lines"]
    call("POST", "/trade-vouchers", HD([TL(ib, 20, 20000, ol=gl[0]["id"]), TL(ib, 2, 0, promo=p2, ol=gl[1]["id"])], oid=g1, post=True), tok=nv)
    check(used("K2")[1] == 2, "hoá đơn tặng đúng đơn: đã tặng giữ 2")

    # ---------------- hai đơn cùng lúc (còn 7.000, mỗi đơn 5.000)
    res = []
    def one():
        req = urllib.request.Request(B + "/orders", method="POST", headers={**H, "Authorization": "Bearer " + nv, "Content-Type": "application/json"},
                                     data=json.dumps(OD([OL(ia, 5, 10000, 10, promo=p1)])).encode())
        try:
            with urllib.request.urlopen(req) as x: res.append(x.status)
        except urllib.error.HTTPError as ex: res.append(ex.code)
    ts = [threading.Thread(target=one) for _ in range(4)]
    for t in ts: t.start()
    for t in ts: t.join()
    check(sorted(res) == [200, 409, 409, 409] and used("K1")[0] == 10000, f"bốn đơn lưu cùng lúc: một đơn được, còn lại chặn ({sorted(res)})")

    # ---------------- ngoại tệ: giảm quy đổi theo tỷ giá
    r = call("POST", "/orders", OD([OL(ia, 1, 1, 10, promo=p1)], cur="USD", rate=25000), expect=409, tok=nv)
    check("sau khi lưu 12.500" in r["message"], "đơn USD giảm 0,1 USD = 2.500 đ: vượt 500")
    print("\nKẾT QUẢ:", "0 BAD" if not bad else f"{len(bad)} BAD: {bad}")
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T388'") or None
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "orders", "promotions", "items", "partners", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
        rid = sql(f"select id from roles where code = '{u.upper()}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T388'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
