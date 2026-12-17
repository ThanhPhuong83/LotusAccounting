import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (288 — nhiều nhà máy: khả năng đáp ứng đơn bán, phiếu xuất kho kiêm vận chuyển nội bộ của lệnh điều chuyển): kiểm đáp ứng tính lệnh điều chuyển;
# gợi ý kho khác (cùng nhà máy / nhà máy khác có số ngày vận chuyển) cho dòng đơn bán thiếu ở kho xuất; lập lệnh điều chuyển từ dòng; phiếu 03/XKNB của lần xuất
# điền sẵn lệnh điều động và kho của nhà máy nhận.
# Chạy: python tests/live/t341.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-351-shot.js). Đơn vị T341. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state341.json")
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
    cid = call("POST", "/companies", {"code": "T341", "name": "Đơn vị thử đáp ứng đơn bán nhiều nhà máy", "tax_code": "0109998887", "address": "1 Đường Thử", "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    WH = lambda c, n, addr, keeper: call("POST", "/warehouses", {"code": c, "name": n, "address": addr, "keeper": keeper, "is_active": True})["id"]
    k1, k1b, k2 = WH("K1", "Kho NM1", "Kho NM1, KCN Thăng Long, Hà Nội", "Thủ kho Một"), WH("K1B", "Kho phụ NM1", "Kho phụ NM1, Hà Nội", None), WH("K2", "Kho NM2", "Kho NM2, KCN Quế Võ, Bắc Ninh", "Thủ kho Hai")
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế xoay", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 100000})["id"]
    for w, q in ((k1, 5), (k1b, 3), (k2, 50)): sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {ghe}, {w}, {q}, {q * 100000})")
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách mua ghế", "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})["id"]
    call("PUT", "/plants/settings", {"enabled": True, "costing": True})
    n1 = call("GET", "/plants")["plants"][0]["id"]
    PL = lambda pid, c, n, wh, **k: (call("PUT" if pid else "POST", f"/plants/{pid}" if pid else "/plants", {"code": c, "name": n, "address": None, "is_default": False, "is_active": True, "job_id": None,
        "material_warehouse_id": None, "finished_warehouse_id": None, "note": None, "warehouse_ids": wh, "work_center_ids": [], **k}) or {}).get("id")
    n2 = PL(None, "NM2", "Nhà máy 2", [k2], material_warehouse_id=k2, finished_warehouse_id=k2)
    PL(n1, "NM1", "Nhà máy chính", None, is_default=True, material_warehouse_id=k1, finished_warehouse_id=k1)
    call("PUT", f"/plants/items/{ghe}", {"plants": [{"plant_id": n1, "source": "transfer", "source_plant_id": n2, "transfer_days": 3, "bom_id": None}, {"plant_id": n2, "source": "buy", "source_plant_id": None, "transfer_days": 0, "bom_id": None}]})
    SO = lambda no, q, n, w: call("POST", "/orders", {"kind": "SO", "order_no": no, "order_date": D(0), "delivery_date": D(n), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
                                                     "lines": [{"item_id": ghe, "quantity": q, "unit_price": 150000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})["id"]
    so1 = SO("DB01", 20, 10, k1)
    rows = lambda: {r["order_no"]: r for r in call("GET", "/atp/sales-orders")["rows"]}
    r = rows()["DB01"]
    check(r["state"] == "transfer" and N(r["warehouse_short"]) == 15, "DB01 20 ghế ở K1 (có 5): cả đơn vị đủ, kho xuất thiếu 15 → cần chuyển kho")
    line = r["line_id"]

    # ---- Nguồn khác
    s = call("GET", f"/atp/lines/{line}/sources")
    src = {x["warehouse_code"]: x for x in s["sources"]}
    check(N(s["short"]) == 15 and [x["warehouse_code"] for x in s["sources"]] == ["K2", "K1B"], f"nguồn khác: K2 trước (đủ đúng hạn), K1B sau ({[x['warehouse_code'] for x in s['sources']]})")
    x = src["K2"]
    check((x["plant_code"], x["transfer_days"], x["ship_date"][:10], x["arrive_date"][:10], x["full_on_time"]) == ("NM2", 3, D(7), D(10), True) and N(x["available"]) >= 15,
          "K2 (NM2): 3 ngày vận chuyển, gửi ngày +7, về ngày +10 đúng hạn, đủ 15")
    y = src["K1B"]
    check(y["same_plant"] and y["transfer_days"] == 0 and N(y["available"]) == 3 and not y["full_on_time"], "K1B cùng nhà máy: chuyển kho ngay, chỉ dư 3")
    so2 = SO("DB02", 1, 5, None)
    call("GET", f"/atp/lines/{[r for r in call('GET', '/atp/sales-orders?onlyShort=false')['rows'] if r['order_no'] == 'DB02'][0]['line_id']}/sources", expect=400)   # dòng chưa ghi kho

    # ---- Lập lệnh điều chuyển từ dòng
    call("POST", f"/atp/lines/{line}/transfer", {"from_warehouse_id": k1b, "quantity": 3}, expect=400)          # cùng nhà máy: phiếu chuyển kho
    call("POST", f"/atp/lines/{line}/transfer", {"from_warehouse_id": k2, "quantity": 0}, expect=400)
    call("POST", f"/atp/lines/{line}/transfer", {"from_warehouse_id": 999999, "quantity": 15}, expect=400)
    t = call("POST", f"/atp/lines/{line}/transfer", {"from_warehouse_id": k2, "quantity": 15})
    h = call("GET", f"/plant-transfers/{t['id']}")
    check((h["from_warehouse_id"], h["to_warehouse_id"], h["ship_date"][:10], h["due_date"][:10], N(h["lines"][0]["quantity"])) == (k2, k1, D(7), D(10), 15) and "DB01" in (h["note"] or ""),
          f"lập lệnh {t['transfer_no']}: K2 → K1, xuất ngày +7, đến ngày +10, 15 ghế, ghi đơn DB01")
    r = rows()["DB01"]
    check(r["state"] == "ok" and N(r["warehouse_short"]) == 0, "kiểm đáp ứng tính lệnh điều chuyển: DB01 đủ hàng ở K1 đúng hạn")
    tl = call("GET", f"/atp/items/{ghe}?warehouseId={k2}")
    check(any(p["kind"] == "TR" and N(p["out"]) == 15 and p["date"][:10] == D(7) for p in tl["points"]), "diễn biến tồn K2: điều chuyển đi 15 ngày +7")
    tl = call("GET", f"/atp/items/{ghe}?warehouseId={k1}")
    check(any(p["kind"] == "TR" and N(p["in"]) == 15 and p["date"][:10] == D(10) for p in tl["points"]), "diễn biến tồn K1: điều chuyển về 15 ngày +10")
    SO("DB03", 40, 8, k2)
    check(N(rows()["DB03"]["warehouse_short"]) == 5, "đơn mới 40 ghế ở K2: 50 − 15 đã hứa điều chuyển = 35, thiếu 5")

    # ---- Xuất hàng: phiếu xuất kho kiêm vận chuyển nội bộ của lần xuất
    mv = call("POST", f"/plant-transfers/{t['id']}/moves", {"kind": "ship", "date": D(0), "lines": [{"item_id": ghe, "quantity": 15}], "post": True})
    dft = call("GET", f"/einvoices/stock/defaults?voucherId={mv['voucher_id']}")
    tr = dft["transport"]
    check(dft["form"] == "03/XKNB" and dft["transfer_no"] == t["transfer_no"] and tr["order_ref"].startswith(f"Lệnh điều chuyển {t['transfer_no']} ngày ")
          and tr["to_address"] == "Kho NM1, KCN Thăng Long, Hà Nội" and tr["receiver_contact"] == "Thủ kho Một" and tr["from_address"] == "Kho NM2, KCN Quế Võ, Bắc Ninh" and dft["to_warehouse"] == "Kho NM1",
          f"phiếu 03/XKNB điền sẵn: lệnh điều động {t['transfer_no']}, kho nhận là K1 của NM1 (không phải kho đi đường), thủ kho nhận")
    sid = call("POST", "/einvoice/series", {"template_code": "6", "serial": f"K{TODAY.year % 100:02d}NAA", "name": None, "is_default": False, "is_active": True, "note": None, "connection_id": None,
                                            "provider_template": None, "provider_invoice_type": None})["id"]
    e = call("POST", "/einvoices/stock/prepare", {"voucher_id": mv["voucher_id"], "series_id": sid, "transport": {**tr, "vehicle": "99C-123.45"}})["id"]
    m = call("GET", f"/plant-transfers/{t['id']}")["moves"][0]
    check(m["einvoice_id"] == e and m["einvoice_status"] == "draft", "lệnh điều chuyển: lần xuất có phiếu xuất kho nháp")
    note = sql(f"select note from einvoices where id = {e}")
    check(sql(f"select transport->>'order_ref' from einvoices where id = {e}").startswith("Lệnh điều chuyển"), "phiếu nháp lưu lệnh điều động nội bộ")
    rc = call("POST", f"/plant-transfers/{t['id']}/moves", {"kind": "receive", "date": D(0), "lines": [{"item_id": ghe, "quantity": 15}], "post": True})
    m2 = [x for x in call("GET", f"/plant-transfers/{t['id']}")["moves"] if x["kind"] == "receive"][0]
    check(m2["einvoice_id"] is None and m2["einvoice_status"] == "none", "lần nhận không cần phiếu xuất kho")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}|{t['transfer_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("plant_transfers", "vouchers", "orders", "item_plants", "item_openings", "items", "partners", "warehouses", "audit_log"))
                  + f"delete from plants where company_id = {cid}; delete from jobs where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T341'") == "0" and os.path.exists(SP):
        os.remove(SP)
