import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (270 — nhiều nhà máy): bật / tắt, kho và trung tâm theo nhà máy, quy trình riêng, lệnh sản xuất đúng kho của nhà máy; hoạch định từng nhà máy và điều chuyển;
# lệnh điều chuyển xuất, đi đường, nhận, trả lại, hao hụt; tồn kho, giá trị không đổi khi đi đường; giá thành riêng từng nhà máy; phạm vi dữ liệu; không bật thì như cũ.
# Chạy: python tests/live/t328.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-338-shot.js). Đơn vị T328. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state328.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, h=None):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    print(f"{'OK ' if code == expect else 'BAD'} {method} {path} -> {code} {txt[:300] if code != expect or code >= 400 else ''}")
    if code != expect:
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
    cid = call("POST", "/companies", {"code": "T328", "name": "Đơn vị thử nhiều nhà máy", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    WH = lambda c, n: call("POST", "/warehouses", {"code": c, "name": n, "address": None, "is_active": True})["id"]
    k1, t1, k2, t2 = WH("K1", "Vật tư NM1"), WH("T1", "Thành phẩm NM1"), WH("K2", "Vật tư NM2"), WH("T2", "Thành phẩm NM2")
    I = lambda c, n, t, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    ban, khung, thep, son = I("BAN", "Bàn", "finished"), I("KHUNG", "Khung bàn", "finished"), I("THEP", "Thép", "material"), I("SON", "Sơn", "material", min_stock=10)
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    bom = lambda it, *m: call("PUT", f"/boms/{it}", {"lines": [{"material_id": x, "quantity": q, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []} for x, q in m], "reason": "thử", "base_quantity": 1})
    bom(ban, (khung, 1), (son, 0.5)); bom(khung, (thep, 4))
    for it, w, q, v in ((thep, k1, 100, 100000), (thep, k2, 500, 500000), (khung, t2, 10, 60000)): sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {it}, {w}, {q}, {v})")
    WC = lambda c: call("POST", "/work-centers", {"code": c, "name": c, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0,
                                                  "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    h1, h2 = WC("HAN1"), WC("HAN2")
    op = lambda w, r: {"operations": [{"seq": 10, "name": "Hàn", "work_center_id": w, "setup_hours": 0, "run_hours": r, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]}
    call("PUT", f"/routings/{khung}", op(h1, 1))
    so = lambda it, q, n, no, w: call("POST", "/orders", {"kind": "SO", "order_no": no, "order_date": D(0), "delivery_date": D(n), "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                                         "lines": [{"item_id": it, "quantity": q, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})["id"]
    mo = lambda it, q, n, e=200, **k: call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(n), "job_id": None, "warehouse_id": None, "finished_warehouse_id": None, "description": None,
                                                                          "lines": [{"id": None, "item_id": it, "quantity": q, "note": None}], **k}, expect=e)
    RUN = lambda e=200, **k: call("POST", "/mrp/runs", {"date": D(0), "to": D(60), "bucket": "day", **k}, expect=e)
    pick = lambda r: sorted((o["item_code"], o.get("plant_code"), o.get("source_plant_code"), "TR" if o.get("source_plant_code") else "MO" if o["make"] else "PO", N(o["quantity"]), o["need_date"][:10]) for o in r["orders"])

    # ---- Chưa bật: như cũ
    so(ban, 40, 20, "DB01", t1)
    old = pick(RUN()); check([x[:5] for x in old if x[0] in ("BAN", "KHUNG")] == [("BAN", None, None, "MO", 40), ("KHUNG", None, None, "MO", 30)], "chưa bật: hoạch định gộp mọi kho, bàn 40, khung 30 (trừ 10 khung tồn ở kho T2)")
    check(call("GET", "/plants") == {"enabled": False, "costing": True, "plants": []}, "danh sách nhà máy: chưa bật")
    call("POST", "/plants", {"code": "X", "name": "x", "is_default": False, "is_active": True}, expect=400); RUN(400, plant_id=1)
    m0 = mo(khung, 5, 10)["id"]; check(call("GET", f"/production-orders/{m0}")["plant_id"] is None, "lệnh sản xuất không ghi nhà máy")
    old = pick(RUN())
    scr = lambda: {"costing/plants", "inventory/plant-transfers"} & set(call("GET", "/data-scope/me")["hidden_screens"]); check(len(scr()) == 2, "hai màn nhà máy ẩn")

    # ---- Bật
    call("PUT", "/plants/settings", {"enabled": True, "costing": True}); P = lambda: {p["code"]: p for p in call("GET", "/plants")["plants"]}
    p = P(); check(list(p) == ["NM1"] and {w["code"] for w in p["NM1"]["warehouses"]} == {"K1", "T1", "K2", "T2", "KHO1"} and len(p["NM1"]["work_centers"]) == 2 and p["NM1"]["job_code"] == "NM1", "bật: một nhà máy nhận mọi kho, trung tâm, có vụ việc tập hợp chi phí")
    check(len(scr()) == 0, "hai màn nhà máy hiện ra"); check(call("GET", f"/production-orders/{m0}")["plant_code"] == "NM1", "lệnh cũ vào nhà máy mặc định")
    check([x[0:1] + x[3:] for x in pick(RUN())] == [x[0:1] + x[3:] for x in old], "một nhà máy: hoạch định ra đúng số như lúc chưa bật")
    n1 = p["NM1"]["id"]
    PL = lambda pid, c, n, wh, wc, e=200, **k: (call("PUT" if pid else "POST", f"/plants/{pid}" if pid else "/plants", {"code": c, "name": n, "address": None, "is_default": False, "is_active": True, "job_id": None, "material_warehouse_id": None,
                                                     "finished_warehouse_id": None, "note": None, "warehouse_ids": wh, "work_center_ids": wc, **k}, expect=e) or {}).get("id")
    PL(None, "NM1", "Trùng", [], [], 409); PL(None, "NM2", "Nhà máy 2", [k2], [h2], 400, material_warehouse_id=k1)
    n2 = PL(None, "NM2", "Nhà máy 2", [k2, t2], [h2], material_warehouse_id=k2, finished_warehouse_id=t2); PL(n1, "NM1", "Nhà máy chính", None, None, is_default=True, material_warehouse_id=k1, finished_warehouse_id=t1)
    p = P(); check([w["code"] for w in p["NM2"]["warehouses"]] == ["K2", "T2"] and p["NM2"]["job_code"] == "NM2" and [w["code"] for w in p["NM1"]["warehouses"]] == ["K1", "KHO1", "T1"], "nhà máy 2 nhận hai kho, một trung tâm, vụ việc riêng")
    PL(n1, "NM1", "Nhà máy chính", [k1], None, 400, is_default=True); PL(n1, "NM1", "x", None, None, 400); call("DELETE", f"/plants/{n1}", expect=409); call("DELETE", f"/plants/{n2}", expect=409); call("PUT", "/plants/settings", {"enabled": False}, expect=409)
    check({w["code"]: w["plant_code"] for w in call("GET", "/warehouses")}["K2"] == "NM2", "danh sách kho có mã nhà máy")

    # ---- Nơi làm, quy trình riêng
    SRC = lambda it, *ls, e=200: call("PUT", f"/plants/items/{it}", {"plants": [{"plant_id": a, "source": b, "source_plant_id": c, "transfer_days": d, "bom_id": None} for a, b, c, d in ls]}, expect=e)
    SRC(khung, (n1, "transfer", n2, 2), (n2, "transfer", n1, 2), e=400); SRC(khung, (n1, "transfer", n1, 2), e=400); SRC(khung, (n1, "transfer", None, 2), e=400); SRC(khung, (n1, "bay", None, 0), e=400)
    SRC(khung, (n1, "transfer", n2, 2), (n2, "make", None, 0)); check([(x["plant_code"], x["source"], x["source_plant_code"], x["transfer_days"]) for x in call("GET", "/plants/items")] == [("NM1", "transfer", "NM2", 2), ("NM2", "make", None, 0)], "khung làm ở NM2, NM1 nhận điều chuyển 2 ngày")
    call("PUT", f"/routings/{khung}?plantId={n2}", op(h1, 2), expect=400); call("PUT", f"/routings/{khung}?plantId={n2}", op(h2, 0.5))
    check(N(call("GET", f"/routings/{khung}?plantId={n2}")[0]["run_hours"]) == 0.5 and N(call("GET", f"/routings/{khung}")[0]["run_hours"]) == 1, "quy trình riêng NM2, quy trình chung giữ nguyên")

    # ---- Lệnh sản xuất
    mo(khung, 5, 10, 400, plant_id=n2, warehouse_id=k1); mo(khung, 5, 10, 400, plant_id=n2, job_id=p["NM1"]["job_id"])
    m2 = mo(khung, 8, 10, plant_id=n2)["id"]; d = call("GET", f"/production-orders/{m2}"); check((d["plant_code"], d["warehouse_id"], d["finished_warehouse_id"], d["job_code"]) == ("NM2", k2, t2, "NM2"), "lệnh ở NM2: tự điền kho và vụ việc của NM2")
    check([o["work_center_code"] for o in d["operations"]] == ["HAN2"] and N(d["operations"][0]["planned_hours"]) == 4, "lấy quy trình riêng của NM2"); check([o["work_center_code"] for o in call("GET", f"/production-orders/{m0}")["operations"]] == ["HAN1"], "lệnh NM1 vẫn ở HAN1")
    b1 = call("GET", f"/production-ops/board?plantId={n2}"); check([c["code"] for c in b1["centers"]] == ["HAN2"] and {o["order_code"] for o in b1["operations"]} == {d["code"]}, "bảng lịch lọc theo nhà máy")
    body = {"code": d["code"], "order_date": D(0), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": t1, "description": None, "lines": [{"id": d["lines"][0]["id"], "item_id": khung, "quantity": 8, "note": None}], "plant_id": n1}
    call("PUT", f"/production-orders/{m2}", body); d = call("GET", f"/production-orders/{m2}"); check(d["plant_code"] == "NM1" and d["job_code"] == "NM1" and [o["work_center_code"] for o in d["operations"]] == ["HAN1"], "đổi nhà máy: lập lại quy trình theo nhà máy mới")
    call("POST", f"/production-orders/{m2}/status", {"status": "cancelled"}); call("POST", f"/production-orders/{m0}/status", {"status": "cancelled"})

    # ---- Hoạch định từng nhà máy
    r = RUN(); x = pick(r); check([y for y in x if y[0] in ("BAN", "KHUNG")] == [("BAN", "NM1", None, "MO", 40, D(20)), ("KHUNG", "NM1", "NM2", "TR", 40, D(20)), ("KHUNG", "NM2", None, "MO", 30, D(18))], "NM1 cần 40 khung: điều chuyển từ NM2, NM2 còn 10 nên làm thêm 30, sớm hơn 2 ngày")
    check(not [y for y in x if y[0] == "THEP"], "30 khung cần 120 thép, NM2 còn 500: không mua"); check({y[1] for y in x if y[0] == "SON"} == {"NM1"} and sum(y[4] for y in x if y[0] == "SON") == 30, "tồn tối thiểu 10 sơn khai chung: giữ một lần, không nhân theo nhà máy")
    it = {(i["item_code"], i["plant_code"]): i for i in r["items"]}; check(N(it["THEP", "NM2"]["on_hand"]) == 500 and N(it["KHUNG", "NM1"]["on_hand"]) == 0 and it["KHUNG", "NM1"]["source_plant_code"] == "NM2", "kết quả ghi tồn, nhu cầu riêng từng nhà máy")
    y = pick(RUN(plant_id=n1)); check([z for z in y if z[0] == "KHUNG"] == [("KHUNG", "NM1", "NM2", "TR", 40, D(20))], "chạy riêng NM1: chỉ nêu cần điều chuyển đến 40"); RUN(400, plant_id=n1, warehouse_ids=[k1])
    check([z[1] for z in pick(RUN(warehouse_ids=[t1])) if z[0] == "KHUNG"] == [None], "chọn một kho: tính như trước")
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)

    # ---- Lập chứng từ từ kết quả
    ids = lambda f: [{"id": o["id"]} for o in r["orders"] if f(o)]
    CV = lambda kind, ls, e=200, **k: call("POST", f"/mrp/runs/{r['id']}/convert", {"kind": kind, "lines": ls, "order_date": D(0), **k}, expect=e)
    tr = ids(lambda o: o["source_plant_code"]); CV("MO", tr, 400); CV("TR", ids(lambda o: o["item_code"] == "BAN"), 400)
    t = CV("TR", tr)[0]; CV("TR", tr, 409); m = CV("MO", ids(lambda o: o["make"])); q = [call("GET", f"/production-orders/{z['id']}") for z in m]
    check({(z["products"] if "products" in z else z["lines"][0]["item_code"], z["plant_code"], z["warehouse_id"]) for z in q} == {("BAN", "NM1", k1), ("KHUNG", "NM2", k2)}, "lập lệnh sản xuất: mỗi lệnh đúng nhà máy, đúng kho")
    po = CV("PO", [{"id": z["id"], "supplier_id": ncc} for z in ids(lambda o: o["item_code"] == "SON")])[0]; check({l["warehouse_id"] for l in call("GET", f"/orders/{po['id']}")["lines"]} == {k1}, "đơn mua sơn nhận về kho vật tư NM1")
    r2 = pick(RUN()); check(not [z for z in r2 if z[0] in ("BAN", "KHUNG")], "chạy lại: lệnh điều chuyển, lệnh sản xuất đã tính là nguồn")

    # ---- Điều chuyển: xuất, đi đường, nhận, trả, hao hụt
    T = lambda: call("GET", f"/plant-transfers/{t['id']}"); h = T(); check((h["from_warehouse_id"], h["to_warehouse_id"], h["ship_date"][:10], h["due_date"][:10]) == (t2, k1, D(18), D(20)), "lệnh điều chuyển: từ kho thành phẩm NM2 sang kho vật tư NM1, xuất ngày 18, đến ngày 20")
    call("PUT", f"/plant-transfers/{t['id']}", {"order_date": D(0), "ship_date": D(0), "due_date": D(2), "from_warehouse_id": t2, "to_warehouse_id": k1, "note": None, "lines": [{"item_id": khung, "quantity": 10}]})
    MV = lambda kind, qty, n=0, e=200, **k: call("POST", f"/plant-transfers/{t['id']}/moves", {"kind": kind, "date": D(n), "lines": [{"item_id": khung, "quantity": qty}], **k}, expect=e)
    stock = lambda: {a: N(b) for a, b in (z.split("|") for z in sql(f"select w.code, sum(q) from (select warehouse_id, quantity as q from item_openings where item_id = {khung} union all select warehouse_id, qty_in - qty_out from stock_entries where item_id = {khung}) s join warehouses w on w.id = s.warehouse_id group by 1 having sum(q) <> 0").splitlines() if z)}
    MV("receive", 1, e=400); MV("ship", 11, e=400); a = MV("ship", 10); check(stock() == {"DD-NM1": 10}, "đã xuất: 10 khung ở kho hàng đi đường, vẫn là tồn kho của đơn vị")
    check(sql(f"select count(*) from ledger_entries where voucher_id = {a['voucher_id']}") == "0", "xuất điều chuyển không sinh bút toán")
    call("DELETE", f"/trade-vouchers/{a['voucher_id']}", expect=409); check([z["stage"] for z in call("GET", "/plant-transfers")] == ["transit"], "danh sách: đang đi đường")
    tw = int(sql(f"select id from warehouses where company_id = {cid} and is_transit")); call("PUT", f"/warehouses/{tw}", {"code": "Z", "name": "z", "is_active": True}, expect=400)
    call("POST", "/trade-vouchers", {"voucher_type": "CK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "post": True, "lines": [{"item_id": khung, "warehouse_id": tw, "to_warehouse_id": k1, "quantity": 1}]}, expect=400)
    i2 = {(z["item_code"], z["plant_code"]): z for z in RUN()["items"]}[("KHUNG", "NM1")]; check([(l["kind"], N(l["supply"]), l["date"][:10]) for l in i2["lines"] if l["kind"] == "TR"] == [("TR", 10, D(2))], "hoạch định: hàng đi đường về NM1 ngày 2, không tính là tồn sẵn")
    MV("receive", 11, e=400); MV("receive", 7); MV("loss", 1, e=400); MV("loss", 1, reason="Gãy khi vận chuyển", e=400); ls = MV("loss", 1, reason="Gãy khi vận chuyển", account="632"); MV("return", 2, reason="Sai màu")
    check(stock() == {"K1": 7, "T2": 2}, "nhận 7, hao hụt 1, trả lại 2: hết hàng đi đường"); check(N(sql(f"select sum(debit) from ledger_entries where voucher_id = {ls['voucher_id']} and account = '632'")) == 6000, "hao hụt 1 khung ghi Nợ 632 theo giá tồn 6.000")
    z = T()["lines"][0]; check((N(z["shipped"]), N(z["received"]), N(z["lost"]), N(z["returned"]), N(z["in_transit"]), N(z["to_ship"])) == (10, 7, 1, 2, 0, 2), "trả lại 2 thì còn phải xuất 2")
    mv = T()["moves"]; call("DELETE", f"/plant-transfers/moves/{mv[0]['id']}", expect=409); call("DELETE", f"/plant-transfers/moves/{mv[-1]['id']}"); check(stock()["DD-NM1"] == 2, "xoá lần trả lại: 2 khung quay lại đi đường")
    call("POST", f"/plant-transfers/{t['id']}/status", {"status": "done"}, expect=400); call("POST", f"/plant-transfers/{t['id']}/status", {"status": "cancelled"}, expect=400); MV("receive", 2); call("POST", f"/plant-transfers/{t['id']}/status", {"status": "done"})
    call("DELETE", f"/plant-transfers/{t['id']}", expect=409); check(stock() == {"K1": 9}, "kết thúc: 9 khung ở NM1")

    # ---- Giá thành riêng từng nhà máy
    mth = (TODAY.year, TODAY.month); jb = {c: P()[c]["job_id"] for c in ("NM1", "NM2")}
    PK = lambda acc, amt, job: call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Chi phí", "currency": "VND", "exchange_rate": 1, "attachments_count": 0, "post": True,
                                                          "lines": [{"debit_account": acc, "credit_account": "1111", "amount": amt, "description": None, "partner_id": None, "job_id": job}]})
    for acc, amt, job in (("621", 400000, jb["NM1"]), ("621", 100000, jb["NM2"]), ("622", 50000, jb["NM2"]), ("6278", 100000, None)): PK(acc, amt, job)
    CI = lambda mode, e=200, **k: call("POST", "/costing/preview", {"year": mth[0], "month": mth[1], "wip_closing": 0, "products": [{"item_id": khung, "warehouse_id": t1, "quantity": 10, "coefficient": 1}], "mode": mode, **k}, expect=e)
    CI("simple", 400); c = CI("job", shared_basis="621", pools=[{"job_id": jb[k_], "wip_closing": 0, "wip_quantity": None, "products": [{"item_id": khung, "warehouse_id": w_, "quantity": 10, "coefficient": 1}]} for k_, w_ in (("NM1", t1), ("NM2", t2))])
    check([(z["job_code"], N(z["total"])) for z in c["pools"]] == [("NM1", 480000), ("NM2", 170000)], "giá thành riêng: NM1 480.000, NM2 170.000 (100.000 chi phí chung đơn vị chia 4 : 1)")

    # ---- Phạm vi dữ liệu theo nhà máy
    role = int(sql("select id from roles order by id limit 1")); sql(f"delete from users where username = 't328kho'")
    u = call("POST", "/users", {"must_change_password": False, "email": None, "username": "t328kho", "full_name": "Thủ kho NM2", "password": "Thukho@12345", "role_id": role, "is_admin": False, "is_active": True, "company_ids": [cid]}, expect=200)["id"]; st["uid"] = u; save()
    call("PUT", f"/data-scope/users/{u}", {"warehouse_ids": [], "stat_code_ids": [], "job_ids": [], "plant_ids": [n2]}); check([z["plants"][0]["code"] for z in call("GET", "/data-scope/users") if z["id"] == u] == ["NM2"], "giao phạm vi nhà máy NM2")
    check(sorted(sql(f"select code from warehouses where id = any(user_scope_ids({cid}, {u}, 'warehouse')) and not is_transit").split()) == ["K2", "T2"], "người dùng thấy kho của NM2"); w9 = WH("K9", "Kho mới"); PL(n2, "NM2", "Nhà máy 2", [k2, t2, w9], None, material_warehouse_id=k2, finished_warehouse_id=t2)
    check("K9" in sql(f"select code from warehouses where id = any(user_scope_ids({cid}, {u}, 'warehouse'))").split(), "kho thêm sau vào NM2 thì tự thấy")

    # ---- Kế hoạch sản xuất của một nhà máy
    pid = call("POST", "/production-plans", {"name": "KH NM2", "from": D(1), "to": D(28), "bucket": "week", "warehouse_id": None, "item_ids": [khung], "plant_id": n2})["id"]; g = call("GET", f"/production-plans/{pid}"); check(g["plant_id"] == n2 and [z["code"] for z in g["grid"]["centers"]] == ["HAN2"], "kế hoạch NM2: chỉ tải máy của NM2")
    sb = call("GET", f"/reports/stock-by-warehouse?date={D(30)}&plantId={n2}"); allp = call("GET", f"/reports/stock-by-warehouse?date={D(30)}")
    check(sb and all(r["plant_id"] == n2 for r in sb) and len(allp) > len(sb), "tồn kho theo kho: lọc theo nhà máy NM2")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if st.get("uid"): sql(f"delete from user_data_scopes where user_id = {st['uid']}; delete from user_companies where user_id = {st['uid']}; delete from users where id = {st['uid']}")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "plant_transfers", "production_plans", "mrp_runs", "mrp_forecasts", "vouchers", "production_orders", "orders", "boms", "routing_operations", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T328'") == "0" and os.path.exists(SP):
        os.remove(SP)
