import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (đơn bán lấy hàng từ kho khác): gợi ý chia phần thiếu sang các kho khác; chia dòng đơn bán theo kho (dòng mới ngay sau dòng gốc, tiền tính lại,
# tổng đơn giữ nguyên), đổi kho xuất cả dòng; phần đã lập hoá đơn ở lại dòng gốc; kho không hợp lệ / trùng / vượt số; đơn không đang thực hiện; sửa đơn sau khi chia.
# Chạy: python tests/live/t346.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-356-shot.js). Đơn vị T346. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state346.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T346", "name": "Đơn vị thử chia kho đơn bán", "tax_code": "0109998346", "address": "1 Đường Thử", "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    WH = lambda c: call("POST", "/warehouses", {"code": c, "name": "Kho " + c, "address": None, "keeper": None, "is_active": True})["id"]
    k1, k2, k3, kgb, kng = WH("K1"), WH("K2"), WH("K3"), WH("KGB"), WH("KNG")
    sql(f"update warehouses set inventory_account = '1571' where id = {kgb}; update warehouses set is_active = false where id = {kng}")
    IT = lambda c, n: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 100000})["id"]
    ghe, ban = IT("GHE", "Ghế xoay"), IT("BAN", "Bàn họp")
    for i, w, q in ((ghe, k1, 6), (ghe, k2, 6), (ghe, k3, 12), (ghe, kgb, 50), (ban, k1, 10)):
        sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {i}, {w}, {q}, {q * 100000})")
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách mua ghế", "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})["id"]
    L = lambda i, q, w, p=150000, dr=5: {"item_id": i, "quantity": q, "unit_price": p, "description": None, "discount_rate": dr, "vat_rate": 10, "warehouse_id": w}
    SO = lambda no, lines, status="open": call("POST", "/orders", {"kind": "SO", "order_no": no, "order_date": D(0), "delivery_date": D(5), "partner_id": kh, "description": None,
                                                                   "status": status, "valid_until": None, "lines": lines})["id"]
    so1 = SO("DB01", [L(ghe, 20, k1), L(ban, 2, k1, 2000000, 0)])
    o = call("GET", f"/orders/{so1}")
    tot0 = tuple(N(o["header"][k]) for k in ("total_goods", "total_discount", "total_vat", "total_amount"))
    line = [l for l in o["lines"] if l["item_code"] == "GHE"][0]["id"]
    rows = lambda: {(r["order_no"], r["warehouse_code"]): r for r in call("GET", "/atp/sales-orders?onlyShort=false")["rows"] if r["item_code"] == "GHE"}
    r = rows()[("DB01", "K1")]
    check(r["state"] == "transfer" and N(r["warehouse_short"]) == 14, "DB01 20 ghế ở K1 (có 6): thiếu 14 ở kho xuất")

    # ---- Gợi ý chia
    s = call("GET", f"/atp/lines/{line}/sources")
    src = {x["warehouse_code"]: x for x in s["sources"]}
    check([x["warehouse_code"] for x in s["sources"]] == ["K3", "K2"], f"nguồn: K3 (12) trước K2 (6); không có kho 157 / ngừng dùng ({list(src)})")
    check((N(src["K3"]["suggest"]), N(src["K2"]["suggest"])) == (12, 2), "gợi ý chia 14: K3 lấy hết 12, K2 thêm 2")

    # ---- Kiểm lỗi
    P = lambda *xs: {"parts": [{"warehouse_id": w, "quantity": q} for w, q in xs]}
    for body, why in ((P((k1, 5)), "trùng kho xuất hiện tại"), (P((k3, 0)), "lớn hơn 0"), (P((k3, 15), (k2, 6)), "vượt số lượng"), (P((k3, 5), (k3, 5)), "một lần"),
                      (P((kgb, 5)), "hàng gửi bán"), (P((kng, 5)), "đang dùng"), (P((999999, 5)), "không hợp lệ"), (P((k3, 1.0001)), "3 số lẻ"), ({"parts": []}, "Chưa nhập")):
        x = call("POST", f"/atp/lines/{line}/split", body, expect=400)
        check(why in x["message"], f"chặn: {why}")
    call("POST", "/atp/lines/999999999/split", P((k3, 1)), expect=404)

    # ---- Chia theo gợi ý
    res = call("POST", f"/atp/lines/{line}/split", P((k3, 12), (k2, 2)))
    o = call("GET", f"/orders/{so1}")
    ls = [(l["line_no"], l["item_code"], l["warehouse_code"], N(l["quantity"])) for l in sorted(o["lines"], key=lambda l: l["line_no"])]
    check(ls == [(1, "GHE", "K1", 6), (2, "GHE", "K3", 12), (3, "GHE", "K2", 2), (4, "BAN", "K1", 2)], f"chia: dòng gốc K1 6, dòng mới K3 12, K2 2 ngay sau, bàn dời xuống dòng 4 ({ls})")
    g = {l["warehouse_code"]: l for l in o["lines"] if l["item_code"] == "GHE"}
    check((N(g["K3"]["amount"]), N(g["K3"]["discount_amount"]), N(g["K3"]["vat_amount"]), N(g["K3"]["discount_rate"]), N(g["K3"]["unit_price"])) == (1800000, 90000, 171000, 5, 150000),
          "dòng K3: 12 × 150.000 = 1.800.000, CK 5% 90.000, thuế 10% 171.000")
    check(g["K1"]["id"] == line and (N(g["K1"]["amount"]), N(g["K1"]["discount_amount"]), N(g["K1"]["vat_amount"])) == (900000, 45000, 85500), "dòng gốc giữ id, còn 6: 900.000, CK 45.000, thuế 85.500")
    check(tuple(N(o["header"][k]) for k in ("total_goods", "total_discount", "total_vat", "total_amount")) == tot0, f"tổng tiền đơn không đổi {tot0}")
    check([x["added"] for x in res["lines"]] == [False, True, True], "kết quả: dòng gốc + 2 dòng mới")
    rr = rows()
    check(all(rr[("DB01", w)]["state"] == "ok" for w in ("K1", "K2", "K3")), "kiểm đáp ứng: cả ba dòng ghế đủ hàng ở kho của dòng")
    check("chia kho" in sql(f"select detail from audit_log where company_id = {cid} and entity = 'order' and entity_id = '{so1}' order by id desc limit 1"), "nhật ký: ghi chia kho")

    # ---- Đổi cả dòng sang kho khác
    so2 = SO("DB02", [L(ghe, 2, k3)])
    l2 = call("GET", f"/orders/{so2}")["lines"][0]["id"]
    check(N(rows()[("DB02", "K3")]["warehouse_short"]) == 2, "DB02 2 ghế ở K3: K3 đã hứa hết cho DB01 → thiếu 2")
    s = call("GET", f"/atp/lines/{l2}/sources")
    check([(x["warehouse_code"], N(x["available"]), N(x["suggest"])) for x in s["sources"]] == [("K2", 4, 2)], f"nguồn: K2 còn dư 4, gợi ý 2 ({s['sources']})")
    res = call("POST", f"/atp/lines/{l2}/split", P((k2, 2)))
    o2 = call("GET", f"/orders/{so2}")
    check(len(o2["lines"]) == 1 and o2["lines"][0]["id"] == l2 and o2["lines"][0]["warehouse_code"] == "K2" and not res["lines"][0]["added"], "chuyển cả 2 sang K2: đổi kho xuất, không thêm dòng")
    check(rows()[("DB02", "K2")]["state"] == "ok", "DB02 đủ hàng ở K2")
    check("đổi kho xuất K3 → K2" in sql(f"select detail from audit_log where company_id = {cid} and entity_id = '{so2}' order by id desc limit 1"), "nhật ký: đổi kho xuất K3 → K2")

    # ---- Phần đã lập hoá đơn ở lại dòng gốc
    so3 = SO("DB03", [L(ghe, 5, k3)])
    l3 = call("GET", f"/orders/{so3}")["lines"][0]["id"]
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "partner_id": kh, "partner_name": None, "partner_address": None,
        "contact_person": None, "description": "HD", "header_account": "131", "invoice_series": None, "invoice_no": None, "invoice_date": D(0), "due_date": None, "order_id": None,
        "attachments_count": 0, "post": False, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": ghe, "warehouse_id": k3, "quantity": 2, "unit_price": 150000, "vat_rate": 10, "discount_rate": 5, "order_line_id": l3}]})
    x = call("POST", f"/atp/lines/{l3}/split", P((k2, 5)), expect=400)
    call("POST", f"/atp/lines/{l3}/split", P((k2, 4)), expect=400)                       # còn 3 chưa lập (hoá đơn nháp vẫn tính)
    call("POST", f"/atp/lines/{l3}/split", P((k1, 3)))
    o3 = call("GET", f"/orders/{so3}")
    ls = sorted(((l["line_no"], l["warehouse_code"], N(l["quantity"])) for l in o3["lines"]))
    check(ls == [(1, "K3", 2), (2, "K1", 3)] and [l for l in o3["lines"] if l["line_no"] == 1][0]["id"] == l3, f"đã lập hoá đơn 2: chuyển hết 3 còn lại → dòng gốc giữ 2 ở K3 (liên kết hoá đơn), dòng mới K1 3 ({ls})")
    # Sửa đơn sau khi chia (đơn đã có hoá đơn: dòng giữ nguyên, đổi kho được)
    body = {"kind": "SO", "order_no": "DB03", "order_date": D(0), "delivery_date": D(6), "partner_id": kh, "description": "sửa sau chia", "status": "open", "valid_until": None,
            "lines": [{"item_id": l["item_id"], "quantity": N(l["quantity"]), "unit_price": N(l["unit_price"]), "description": None, "discount_rate": N(l["discount_rate"]), "vat_rate": 10,
                       "warehouse_id": l["warehouse_id"]} for l in sorted(o3["lines"], key=lambda l: l["line_no"])]}
    call("PUT", f"/orders/{so3}", body)
    check(call("GET", f"/orders/{so3}")["header"]["description"] == "sửa sau chia", "sửa đơn đã chia (đã có hoá đơn) lưu được — dòng hàng khớp")

    # ---- Đơn không đang thực hiện
    so4 = SO("DB04", [L(ghe, 3, k1)], status="draft")
    l4 = call("GET", f"/orders/{so4}")["lines"][0]["id"]
    call("POST", f"/atp/lines/{l4}/split", P((k3, 1)), expect=400)
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        k4, k5 = WH("K4"), WH("K5")
        for w, q in ((k4, 20), (k5, 3)): sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {ghe}, {w}, {q}, {q * 100000})")
        SO("DB05", [L(ghe, 8, k2)])                                                   # K2 còn dư 2 → thiếu 6; K4 dư 20, K5 dư 3
        save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)
    print("TẤT CẢ OK")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "orders", "item_openings", "items", "partners", "warehouses", "audit_log"))
                  + f"delete from plants where company_id = {cid}; delete from jobs where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T346'") == "0" and os.path.exists(SP):
        os.remove(SP)
