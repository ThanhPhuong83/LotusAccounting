import datetime, io, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (290 — báo cáo quyết toán nhập - xuất - tồn nộp hải quan, mẫu 25 / 26): mã loại hình trên chứng từ hàng; loại hình sản xuất xuất khẩu theo sổ kho
# (nhập E31, nhập lại từ xưởng, tái xuất trả lại hàng mua, bán trong nước, xuất cho lệnh, xuất khác; sản phẩm nhập từ sản xuất, xuất E62, bán trong nước, tái nhập A31;
# vật tư cả hai nguồn nhân phần nhập khẩu; mã / ĐVT hải quan); loại hình gia công theo sổ hàng của khách của đơn có mã E21; tồn đầu kỳ nhập tay / theo bản chốt trước;
# chốt, mở lại, thứ tự chốt; Excel; việc cần làm; không tắt phân hệ khi có số liệu.
# Chạy: python tests/live/t343.py run | clean (run ui: in "UI cid=<cid>|<id báo cáo>|<số hoá đơn xuất khẩu>" rồi đợi Enter — ui/erp-353-shot.js). Đơn vị T343. Ngày trong năm nay, trước hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state343.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, raw=False):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, body_ = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, body_ = e.code, e.read()
    good = code in expect if isinstance(expect, tuple) else code == expect
    txt = "" if raw and good else body_.decode("utf-8", "replace")
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); sys.exit(1)
    if raw:
        return body_
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: round(float(x or 0), 6)
Y = datetime.date.today().year
D = lambda m, d=10: f"{Y}-{m:02d}-{d:02d}"

if step == "run":
    cid = call("POST", "/companies", {"code": "T343", "name": "Đơn vị thử quyết toán hải quan", "tax_code": "0101243343", "address": "1 Lê Lợi", "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": f"{Y}-01-01", "is_active": True, "package": "factory"})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    check("costing/customs-settlement" in call("GET", "/data-scope/me")["hidden_screens"], "gói Nhà máy: phân hệ hải quan tắt, màn quyết toán ẩn")
    check(call("POST", "/customs-settlements", {"kind": "sxxk", "from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31"}, expect=403)["code"] == "module_off", "tắt thì máy chủ chặn ghi")
    on = [m["code"] for m in call("GET", "/system/modules")["modules"] if m["enabled"]]
    call("PUT", "/system/modules", {"modules": on + ["customs"]})
    check("costing/customs-settlement" not in call("GET", "/data-scope/me")["hidden_screens"], "bật phân hệ: màn hiện")
    types = call("GET", "/customs-settlements/types"); check(types["MH"][0]["code"] == "E31" and types["HD"][0]["code"] == "E62" and types["TL"][0]["code"] == "A31", "gợi ý mã loại hình theo loại chứng từ")

    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Cái": call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 0 if t == "finished" else 10, "is_active": True, "cost_method": "average", "purchase_price": 1000})["id"]
    ao, vai, nut, chi, cong = I("AO", "Áo sơ mi", "finished"), I("VAI", "Vải cotton", "material", "Mét"), I("NUT", "Nút áo", "material"), I("CHI", "Chỉ may", "material", "Cuộn"), I("CONG", "Tiền công gia công", "service", "Lần")
    P = lambda c, **k: call("POST", "/partners", {"code": c, "name": c, "tax_code": None, "is_customer": False, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    ncc, kh = P("NCC", is_supplier=True), P("KH", is_customer=True)
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {vai}, {w}, 100, 100000)")

    def tv(t, date, acc, lines, partner=None, order=None, e=200, **k):
        r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
                                             "description": t + " thử 343", "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
                                             "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "production_order_id": order, **k,
                                             "lines": [{"item_id": i, "warehouse_id": w, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": 1000, "discount_rate": None, "discount_amount": None, "vat_rate": None,
                                                        "account": None, "job_id": None, "order_line_id": None, **x} for i, q, x in lines]}, expect=e)
        return r["id"] if e == 200 else r

    # ---- Mã loại hình trên chứng từ
    check("một chữ cái" in tv("MH", D(1), "331", [(vai, 1, {"vat_rate": 10})], ncc, e=400, is_import=True, customs_type="E3")["message"], "mã loại hình sai dạng: chặn")
    check("nhập khẩu" in tv("MH", D(1), "331", [(vai, 1, {"vat_rate": 10})], ncc, e=400, customs_type="E31")["message"], "hoá đơn mua trong nước không ghi mã loại hình")
    check("không ghi mã loại hình" in tv("NK", D(1), "331", [(vai, 1, {})], ncc, e=400, customs_type="E31")["message"], "phiếu nhập kho không ghi mã loại hình")
    m1 = tv("MH", D(1), "331", [(vai, 1000, {"vat_rate": 10})], ncc, is_import=True, customs_no="TKN-E31-1", customs_date=D(1, 8), customs_type="e31")
    check(sql(f"select customs_type || ' ' || customs_no from vouchers where id = {m1}") == "E31 TKN-E31-1", "hoá đơn mua nhập khẩu lưu mã loại hình (viết hoa), số tờ khai")
    tv("MH", D(1, 12), "331", [(vai, 200, {"vat_rate": 10})], ncc)                                     # vải mua trong nước: không vào mẫu 25
    tv("MH", D(1, 13), "331", [(nut, 700, {"vat_rate": 10})], ncc, is_import=True, customs_type="E31")
    tv("MH", D(1, 14), "331", [(nut, 300, {"vat_rate": 10})], ncc)                                     # nút cả hai nguồn: phần nhập khẩu 70%
    tv("MH", D(1, 15), "331", [(chi, 50, {"vat_rate": 10})], ncc, is_import=True, customs_type="A12")  # nhập kinh doanh: không vào báo cáo
    mline = call("GET", f"/trade-vouchers/{m1}")["lines"][0]["id"]
    tv("TM", D(2), "331", [(vai, 30, {"vat_rate": 10, "source_line_id": mline})], ncc, customs_type="B13", customs_no="TKX-B13-1")   # 25.11.1 tái xuất

    o = call("POST", "/production-orders", {"code": None, "order_date": D(3, 1), "due_date": None, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None, "lines": [{"item_id": ao, "quantity": 100, "note": None}]})["id"]
    tv("XK", D(3, 2), "621", [(vai, 600, {}), (nut, 500, {})], order=o)          # 25.11.3
    tv("NK", D(3, 20), "621", [(vai, 20, {})], order=o)                          # nhập lại từ xưởng: 25.10
    call("POST", f"/production-orders/{o}/completions", {"date": D(3, 15), "lines": [{"line_id": call("GET", f"/production-orders/{o}")["lines"][0]["id"], "quantity": 100, "note": None}]})
    tv("NK", D(3, 25), "154", [(ao, 100, {})])                                    # 26.10
    tv("HD", D(4), "131", [(vai, 50, {"vat_rate": 10})], kh)                      # 25.11.2 bán vật tư trong nước
    tv("XK", D(4, 12), "811", [(vai, 10, {})])                                   # 25.11.4 xuất khác
    h1 = tv("HD", D(5), "131", [(ao, 60, {"vat_rate": 0})], kh, customs_type="E62", customs_no="TKX-E62-1", customs_date=D(5))
    check(sql(f"select customs_type || ' ' || customs_no || ' ' || customs_date from vouchers where id = {h1}") == f"E62 TKX-E62-1 {D(5)}", "hoá đơn bán xuất khẩu lưu mã loại hình, số / ngày tờ khai")
    hline = call("GET", f"/trade-vouchers/{h1}")["lines"][0]["id"]
    tv("HD", D(5, 20), "131", [(ao, 10, {"vat_rate": 10})], kh)                   # 26.11.1 bán trong nước
    tv("TL", D(6), "131", [(ao, 5, {"vat_rate": 0, "source_line_id": hline})], kh, customs_type="A31", customs_no="TKN-A31-1")   # 26.10a
    tv("HD", D(6, 2), "131", [(ao, 1, {"vat_rate": 0})], kh, post=False, customs_type="E62")   # nháp: chưa vào báo cáo

    it = lambda i, **k: call("PUT", f"/customs-norms/items/{i}", {"customs_code": None, "customs_name": None, "customs_unit": None, "unit_factor": 1, "source": None, "import_percent": None, "no_norm": False, **k})
    it(vai, source="import")                                                    # vải khai nguồn nhập khẩu: 200 m mua trong nước tính riêng, không nhân tỷ lệ

    # ---- Lập báo cáo sản xuất xuất khẩu
    call("POST", "/customs-settlements", {"kind": "xx", "from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31"}, expect=400)
    call("POST", "/customs-settlements", {"kind": "sxxk", "from_date": f"{Y}-01-01", "to_date": f"{Y + 2}-01-01"}, expect=400)
    rid = call("POST", "/customs-settlements", {"kind": "sxxk", "from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01PJ", "note": "Thử"})["id"]; st["rid"] = rid; save()
    call("POST", "/customs-settlements", {"kind": "sxxk", "from_date": f"{Y}-06-01", "to_date": f"{Y + 1}-05-31"}, expect=409)
    g = lambda i=None: call("GET", f"/customs-settlements/{i or rid}")
    r = g()
    item = lambda r, part, i: next(x for x in r["items"] if x["part"] == part and x["item_id"] == i)
    v = item(r, "m", vai)
    check((N(v["opening"]), N(v["in"]), N(v["out1"]), N(v["out2"]), N(v["out3"]), N(v["out4"]), N(v["closing"]), N(v["book"])) == (100, 1020, 30, 50, 600, 10, 430, 630),
          f"vải: đầu kỳ 100, nhập E31 1.000 + nhập lại 20, tái xuất 30, bán 50, sản xuất 600, khác 10, cuối 430; sổ 630 (gồm 200 mua trong nước): {v}")
    n = item(r, "m", nut); check((N(n["share"]), N(n["in"]), N(n["out3"]), N(n["closing"])) == (0.7, 700, 350, 350), f"nút cả hai nguồn: xuất sản xuất 500 × 70% = 350: {n}")
    check(not any(x["item_id"] == chi for x in r["items"]), "chỉ nhập theo A12: không vào mẫu 25")
    a = item(r, "p", ao); check((N(a["in"]), N(a["in_return"]), N(a["out1"]), N(a["out2"]), N(a["closing"])) == (100, 5, 10, 60, 35), f"áo: nhập từ sản xuất 100, tái nhập 5, bán trong nước 10, xuất khẩu 60, cuối 35: {a}")
    w_ = " | ".join(r["warnings"])
    check("khác tồn theo sổ" in w_ and "VAI" in w_ and "NUT 70%" in w_ and "1 chứng từ nháp" in w_ and "Chưa có báo cáo đã chốt" in w_, f"nhắc: tồn khác sổ, vật tư cả hai nguồn, chứng từ nháp, tồn đầu kỳ cộng theo sổ: {w_}")
    check(r["errors"] == [] and r["customs_office"] == "01PJ" and r["kind_name"] == "Sản xuất xuất khẩu", "không lỗi; mã hải quan nơi nộp")
    mv = call("GET", f"/customs-settlements/{rid}/moves?part=m&itemId={vai}")
    check([(x["col"][:7], N(x["quantity"])) for x in mv] == [("25.10 N", 1000), ("25.11.1", 30), ("25.11.3", 600), ("25.10 N", 20), ("25.11.2", 50), ("25.11.4", 10)] and mv[0]["customs_no"] == "TKN-E31-1",
          f"chi tiết dòng vải theo ngày, chỉ tiêu: {[(x['col'], x['quantity']) for x in mv]}")

    # ---- Mã, ĐVT hải quan; gộp mã
    it(vai, customs_code="NPL01", customs_name="Vải dệt thoi 100% cotton", customs_unit="Yard", unit_factor=1.0936, source="import")
    it(nut, customs_code="NPL01", customs_unit="Yard", unit_factor=1, source="mixed", import_percent=60)
    r = g(); m = r["materials"]
    check(len(m) == 1 and m[0]["code"] == "NPL01" and m[0]["unit"] == "Yard" and N(m[0]["opening"]) == 109.36 and N(m[0]["closing"]) == round(430 * 1.0936 + 700 - 300, 6),
          f"hai mã nội bộ cùng mã hải quan: cộng một dòng, quy ra yard; nút theo tỷ lệ khai 60%: {m}")
    it(nut, source="mixed", import_percent=70)
    p = r["products"]; check(len(p) == 1 and p[0]["code"] == "AO" and N(p[0]["in_return"]) == 5 and "TKN-A31-1" in p[0]["note"], "mẫu 26: ghi chú tờ khai tái nhập")

    # ---- Tồn đầu kỳ nhập tay, tồn cuối âm
    put = lambda e=200, i=None, **k: call("PUT", f"/customs-settlements/{i or rid}", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01PJ", "note": "Thử", "openings": [], **k}, expect=e)
    put(400, openings=[{"part": "m", "item_id": vai, "quantity": -1}]); put(400, openings=[{"part": "x", "item_id": vai, "quantity": 1}])
    put(openings=[{"part": "m", "item_id": vai, "quantity": 0}])
    r = g(); v = item(r, "m", vai); check((v["opening_from"], N(v["closing"])) == ("manual", 330) and not [x for x in r["warnings"] if "Chưa có báo cáo đã chốt" in x], "tồn đầu kỳ nhập tay 0: cuối kỳ 330")
    put(openings=[{"part": "m", "item_id": vai, "quantity": 0}, {"part": "p", "item_id": ao, "quantity": 0}, {"part": "m", "item_id": nut, "quantity": 0}])
    tv("XK", D(7), "621", [(vai, 400, {})], order=o)                              # dùng cả vải mua trong nước, vải khai nguồn nhập khẩu: 330 − 400
    r = g(); check(any("NPL01" in x and "âm" in x for x in r["errors"]), "xuất quá phần nhập khẩu: tồn cuối kỳ âm là lỗi")
    check("âm" in call("POST", f"/customs-settlements/{rid}/finalize", expect=400)["message"], "tồn âm: không chốt được")
    xid = sql(f"select id from vouchers where company_id = {cid} and voucher_type = 'XK' and posting_date = '{D(7)}'")
    call("POST", f"/trade-vouchers/{xid}/unpost"); call("DELETE", f"/trade-vouchers/{xid}")

    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid}|{rid}|{sql(f'select voucher_no from vouchers where id = {h1}')}", flush=True); input("Enter để kết thúc…"); sys.exit(0)

    # ---- Chốt, ảnh chụp, Excel
    call("POST", f"/customs-settlements/{rid}/finalize"); put(409); call("DELETE", f"/customs-settlements/{rid}", expect=409)
    a = g(); tv("XK", D(8), "621", [(vai, 5, {})], order=o); b = g(); check(a["status"] == "final" and a["materials"] == b["materials"], "chốt rồi: chứng từ mới không làm đổi báo cáo")
    import openpyxl
    wb = openpyxl.load_workbook(io.BytesIO(call("GET", f"/customs-settlements/{rid}/xlsx", raw=True)))
    s25, s26 = wb["Mau25"], wb["Mau26"]
    c25 = [[c.value for c in row] for row in s25.iter_rows(min_row=1, max_col=13)]
    check(c25[0][0].startswith("Mẫu số 25") and c25[1][0] == "BÁO CÁO QUYẾT TOÁN NHẬP - XUẤT - TỒN KHO NGUYÊN LIỆU, VẬT TƯ NHẬP KHẨU" and c25[4][0] == "(25.1) Mã hải quan: 01PJ"
          and c25[7][0] == "(25.4) Loại hình báo cáo: Sản xuất xuất khẩu" and c25[10][1] == "(25.6) Mã nguyên liệu, vật tư" and c25[10][11] == "(25.12) Tồn kho cuối kỳ", "Excel mẫu 25: tiêu đề, phần đầu, cột theo chỉ tiêu")
    row = c25[11]; check(row[1] == "NPL01" and abs(row[11] - N(a["materials"][0]["closing"])) < 1e-6 and abs(row[6] - (row[7] + row[8] + row[9] + row[10])) < 1e-6, f"Excel mẫu 25: dòng NPL01, xuất = cộng 4 chỉ tiêu con: {row}")
    c26 = [[c.value for c in row] for row in s26.iter_rows(min_row=11, max_row=12, max_col=13)]
    check(c26[0][5] == "(26.10) Nhập kho từ sản xuất, gia công lại" and c26[1][1] == "AO" and c26[1][9] == 60 and c26[1][11] == 35, f"Excel mẫu 26: áo xuất khẩu 60, tồn 35: {c26[1]}")

    # ---- Kỳ sau lấy tồn cuối kỳ bản đã chốt; thứ tự chốt, mở lại
    r2 = call("POST", "/customs-settlements", {"kind": "sxxk", "from_date": f"{Y + 1}-01-01", "to_date": f"{Y + 1}-12-31"})["id"]; st["rid2"] = r2; save()
    n2 = g(r2); v2 = item(n2, "m", vai); check((v2["opening_from"], N(v2["opening"])) == ("prior", 330) and n2["customs_office"] == "01PJ", "kỳ sau: tồn đầu kỳ = tồn cuối bản chốt (330), mã hải quan như lần trước")
    call("POST", f"/customs-settlements/{rid}/reopen")
    check("chưa chốt" in call("POST", f"/customs-settlements/{r2}/finalize", expect=409)["message"], "kỳ trước còn nháp: không chốt kỳ sau")
    call("POST", f"/customs-settlements/{rid}/finalize"); call("POST", f"/customs-settlements/{r2}/finalize")
    check("kỳ sau" in call("POST", f"/customs-settlements/{rid}/reopen", expect=409)["message"], "kỳ sau đã chốt: không mở lại kỳ trước")
    call("POST", f"/customs-settlements/{r2}/reopen"); call("DELETE", f"/customs-settlements/{r2}")

    # ---- Gia công theo sổ hàng của khách
    call("PUT", "/toll-orders/settings", {"enabled": True})
    TO = lambda e=200, **k: call("POST", "/toll-orders", {"order_no": None, "order_date": D(9, 1), "due_date": None, "material_date": None, "partner_id": kh, "contract_no": "HĐGC-NN-01", "currency": "VND", "warehouse_id": w,
                                                         "fee_item_id": cong, "scrap_rule": "return", "description": None, "lines": [{"item_id": ao, "quantity": 50, "price": 20000, "vat_rate": 0, "note": None,
                                                         "materials": [{"item_id": vai, "per_unit": 2, "loss_rate": 0, "supplied": True}]}], **k}, expect=e)
    check("E21" in TO(400, customs_type="E31")["message"], "đơn nhận gia công chỉ ghi mã nhập nguyên liệu gia công")
    gid = call("POST", "/customs-settlements", {"kind": "gc", "from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31"})["id"]; st["gid"] = gid; save()
    check(any("E21" in x for x in g(gid)["errors"]), "chưa có đơn gia công có mã loại hình: báo lỗi")
    t1 = TO(customs_type="e21")["id"]; check(call("GET", f"/toll-orders/{t1}")["customs_type"] == "E21", "đơn gia công lưu mã E21")
    t0 = TO()["id"]                                                                   # gia công trong nước: không vào báo cáo
    DOC = lambda oid, kind, it, q, d, **k: call("POST", f"/toll-orders/{oid}/docs", {"kind": kind, "date": d, "lines": [{"item_id": it, "quantity": q, "lot_no": None, "spec": None, "unit_value": k.pop("price", None)}], **k})
    DOC(t1, "receive", vai, 120, D(9, 2)); DOC(t0, "receive", vai, 999, D(9, 2))
    po = call("POST", f"/toll-orders/{t1}/production-orders", {"order_date": D(9, 3), "due_date": None, "warehouse_id": None, "lines": [{"item_id": ao, "quantity": 50}]})["id"]
    DOC(t1, "use", vai, 104, D(9, 4), production_order_id=po); DOC(t1, "restore", vai, 2, D(9, 5), production_order_id=po); DOC(t1, "loss", vai, 1, D(9, 6), reason="Rách khi vận chuyển")
    call("POST", f"/production-orders/{po}/completions", {"date": D(9, 10), "lines": [{"line_id": call("GET", f"/production-orders/{po}")["lines"][0]["id"], "quantity": 50, "note": None}]})
    DOC(t1, "deliver", ao, 45, D(9, 12)); DOC(t1, "return", vai, 7, D(9, 13))
    r = g(gid); gv, ga = item(r, "m", vai), item(r, "p", ao)
    check((N(gv["in"]), N(gv["out1"]), N(gv["out3"]), N(gv["closing"]), N(gv["book"])) == (122, 7, 105, 10, 10), f"gia công: nhận 120 + nhập lại 2, trả khách 7, dùng 104 + hỏng 1, còn 10 (đơn trong nước không tính): {gv}")
    check((N(ga["in"]), N(ga["out2"]), N(ga["closing"])) == (50, 45, 5), f"gia công: hoàn thành 50, giao 45, còn 5: {ga}")
    check("Rách khi vận chuyển" in r["materials"][0]["note"] and r["kind_name"] == "Gia công" and r["errors"] == [], "ghi chú hỏng, mất ở 25.13")
    call("POST", f"/customs-settlements/{gid}/finalize")

    # ---- Nhắc hạn, không tắt phân hệ
    sql(f"update customs_settlements set status = 'draft', snapshot = null, from_date = from_date - 365, to_date = current_date - 80 where id = {gid}")
    check("customs-settlement-due" in {x["key"] for x in call("GET", "/todo")["items"]}, "việc cần làm: báo cáo nháp sắp hết hạn nộp")
    check("hải quan" in call("PUT", "/system/modules", {"modules": on}, expect=409)["message"], "đã có báo cáo quyết toán: không tắt phân hệ được")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        H["X-Company-Id"] = str(cid)
        print(sql(f"""
            delete from customs_settlements where company_id = {cid};
            delete from customs_items where company_id = {cid};
            delete from toll_docs where company_id = {cid};
            delete from toll_invoices where order_id in (select id from toll_orders where company_id = {cid});
            delete from production_completions where order_id in (select id from production_orders where company_id = {cid});
            delete from vouchers where company_id = {cid};
            delete from production_orders where company_id = {cid};
            delete from toll_orders where company_id = {cid};
            delete from period_jobs where company_id = {cid};
            delete from company_settings where company_id = {cid};
            delete from companies where id = {cid};"""))
    if os.path.exists(SP): os.remove(SP)
    print("đã dọn")
