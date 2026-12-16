import datetime, io, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (264 — định mức thực tế nộp hải quan): tính từ lệnh sản xuất, phiếu xuất / nhập lại, dở dang ước tính và nhập tay, bán thành phẩm quy ra vật tư, nguồn nhập khẩu / trong nước,
# mã + ĐVT hải quan, KXDĐM, chốt giữ ảnh chụp, Excel theo mẫu, công tắc phân hệ, nhắc hạn nộp.
# Chạy: python tests/live/t321.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-331-shot.js). Đơn vị T321. Cần gói openpyxl.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state321.json")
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
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    ok = code == expect
    txt = out.decode("utf-8", "replace") if not raw or not ok else ""
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return out if raw else json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
if step == "run":
    Y = datetime.date.today().year
    cid = call("POST", "/companies", {"code": "T321", "name": "Đơn vị thử xuất khẩu", "tax_code": "0101243150", "address": "1 Lê Lợi", "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": f"{Y}-01-01", "is_active": True, "package": "factory"})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    # ---- Công tắc phân hệ: gói Nhà máy không có sẵn, bật thêm khi cấu hình
    check("costing/customs-norms" in call("GET", "/data-scope/me")["hidden_screens"], "gói Nhà máy: phân hệ hải quan tắt, màn ẩn")
    check(call("POST", "/customs-norms", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31"}, expect=403)["code"] == "module_off", "tắt thì máy chủ chặn ghi")
    on = [m["code"] for m in call("GET", "/system/modules")["modules"] if m["enabled"]]
    check("Sản xuất" in call("PUT", "/system/modules", {"modules": ["customs"]}, expect=400)["message"], "cần bật Sản xuất"); call("PUT", "/system/modules", {"modules": on + ["customs"]})

    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Cái": call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 0 if t == "finished" else 10, "is_active": True, "cost_method": "average", "purchase_price": 1000})["id"]
    ao, qu, than, vai, chi, nut, phan = I("AO", "Áo sơ mi", "finished"), I("QUAN", "Quần", "finished"), I("THAN", "Thân áo", "finished"), I("VAI", "Vải cotton", "material", "Mét"), I("CHI", "Chỉ may", "material", "Cuộn"), I("NUT", "Nút áo", "material"), I("PHAN", "Phấn", "material", "Viên")
    P = lambda c, **k: call("POST", "/partners", {"code": c, "name": c, "tax_code": None, "is_customer": False, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    ncc, kh = P("NCC", is_supplier=True), P("KH", is_customer=True)

    def tv(t, date, acc, lines, partner=None, order=None, **k):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " thử 321",
                                                "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                                "cost_method": "value", "costs": None, "production_order_id": order, **k,
                                                "lines": [{"item_id": i, "warehouse_id": w, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": 1000, "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None, **x}
                                                          for i, q, x in lines]})["id"]

    D = lambda m, d=10: f"{Y}-{m:02d}-{d:02d}"
    tv("NK", D(1), "331", [(i, 10000, {}) for i in (vai, chi, nut, phan)], ncc)
    sql(f"update vouchers set is_import = true, customs_no = 'TK1' where id = {tv('MH', D(1, 12), '331', [(nut, 800, {'vat_rate': 10})], ncc)}"); tv("MH", D(1, 13), "331", [(nut, 200, {"vat_rate": 10}), (chi, 100, {"vat_rate": 10})], ncc)
    # Định mức kế hoạch
    bom = lambda p, ls: call("PUT", f"/boms/{p}", {"lines": [{"material_id": m, "quantity": q, "loss_rate": 0, "note": None} for m, q in ls]})
    bom(than, [(vai, 1.4)]); bom(ao, [(than, 1), (nut, 6)]); bom(qu, [(vai, 2)])

    def lsx(item, qty, m, done, mats, back=(), finish=True):
        o = call("POST", "/production-orders", {"code": None, "order_date": D(m, 1), "due_date": None, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None, "lines": [{"item_id": item, "quantity": qty, "note": None}]})["id"]
        tv("XK", D(m, 2), "621", [(i, q, {}) for i, q in mats], order=o)
        if back: tv("NK", D(m, 20), "621", [(i, q, {}) for i, q in back], order=o)
        call("POST", f"/production-orders/{o}/completions", {"date": D(m, 15), "lines": [{"line_id": call("GET", f"/production-orders/{o}")["lines"][0]["id"], "quantity": done, "note": None}]})
        if finish: call("POST", f"/production-orders/{o}/status", {"status": "done"})
        return o

    lsx(than, 100, 2, 100, [(vai, 155)], [(vai, 5)])                       # thân: 150 / 100 = 1,5 mét
    tv("NK", D(2, 25), "154", [(than, 100, {})])
    lsx(ao, 80, 3, 80, [(than, 80), (nut, 500), (chi, 4), (phan, 3)])      # áo: 1 thân, 6,25 nút, 0,05 cuộn chỉ
    o2 = lsx(qu, 100, 4, 40, [(vai, 200)], finish=False)                   # quần đang làm: dở dang ước tính 120
    tv("XK", D(5), "621", [(vai, 7, {})])                                  # không gắn lệnh
    tv("NK", D(3, 25), "154", [(ao, 80, {})]); tv("HD", D(6), "131", [(ao, 10, {"vat_rate": 0})], kh)

    # ---- Lập bảng
    call("POST", "/customs-norms", {"from_date": D(5), "to_date": D(4)}, expect=400)
    rid = call("POST", "/customs-norms", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01AB"})["id"]
    g = lambda: call("GET", f"/customs-norms/{rid}")
    r = g(); prod = {p["code"]: p for p in r["products"]}; mat = lambda p, m, f="norm": float(next(x for x in prod[p]["materials"] if x["code"] == m)[f])
    check(set(prod) == {"AO", "QUAN", "THAN"} and [p for p in prod if prod[p]["selected"]] == ["AO"], "gợi ý sản phẩm đã bán thuế suất 0%")
    check((mat("THAN", "VAI"), mat("AO", "NUT"), mat("AO", "THAN")) == (1.5, 6.25, 1) and next(x for x in prod["AO"]["materials"] if x["code"] == "THAN")["made"], "định mức thực tế = (đưa vào − thu hồi) / thu được")
    check((mat("QUAN", "VAI", "wip"), mat("QUAN", "VAI")) == (120, 2), "lệnh đang làm: dở dang ước tính 200 − 2 × 40 = 120")
    rows = [(x["material_code"], None if x["quantity"] is None else float(x["quantity"]), x["note"]) for x in r["rows"]]
    check(rows == [("CHI", 0.05, "X"), ("NUT", 5, ""), ("NUT", 1.25, "X"), ("PHAN", 0.0375, "X"), ("VAI", 1.5, "X")], f"bảng theo mẫu: thân áo quy ra vải, nút tách 80% nhập khẩu: {rows}")
    check(any("không gắn lệnh" in x for x in r["warnings"]) and r["deadline"][:10] == (datetime.date(Y, 12, 31) + datetime.timedelta(days=90)).isoformat(), "cảnh báo phiếu xuất không gắn lệnh; hạn ngày thứ 90")

    check(any("Chưa rõ nguồn của 2 vật tư" in x and "PHAN, VAI" in x for x in r["warnings"]), "nhắc vật tư không có hoá đơn mua, chưa rõ nguồn")
    # ---- Mã hải quan, ĐVT, nguồn, KXDĐM
    it = lambda i, e=200, **k: call("PUT", f"/customs-norms/items/{i}", {"customs_code": None, "customs_name": None, "customs_unit": None, "unit_factor": 1, "source": None, "import_percent": None, "no_norm": False, **k}, expect=e)
    it(vai, customs_code="NPL01", customs_name="Vải dệt thoi 100% cotton", customs_unit="Yard", unit_factor=1.0936, source="import"); it(phan, no_norm=True); it(nut, source="mixed", import_percent=60); it(ao, customs_code="SP-AO"); it(chi, 400, unit_factor=0); it(chi, 400, source="x")
    r = g(); rows = {(x["material_code"], x["note"]): x for x in r["rows"]}
    check(r["rows"][0]["product_code"] == "SP-AO" and float(rows[("NPL01", "")]["quantity"]) == 1.6404 and rows[("NPL01", "")]["material_unit"] == "Yard", "mã, tên, ĐVT khai hải quan: 1,5 mét = 1,6404 yard")
    check(rows[("PHAN", "KXDĐM")]["quantity"] is None and (float(rows[("NUT", "")]["quantity"]), float(rows[("NUT", "X")]["quantity"])) == (3.75, 2.5) and not any("Chưa rõ nguồn" in x for x in r["warnings"]), "KXDĐM không ghi lượng; nút theo tỷ lệ khai 60%")

    # ---- Chọn sản phẩm, sửa dở dang
    put = lambda e=200, **k: call("PUT", f"/customs-norms/{rid}", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01AB", "note": None, "products": [ao, qu], "wip": [], **k}, expect=e)
    put(); r = g(); check([x["product_code"] for x in r["rows"] if x["no"] == 2] == ["QUAN"] and any("ước tính" in x for x in r["warnings"]), "thêm quần; nhắc số dở dang là ước tính")
    put(wip=[{"product_id": qu, "material_id": vai, "quantity": 100}]); r = g(); prod = {p["code"]: p for p in r["products"]}
    check((mat("QUAN", "VAI"), mat("QUAN", "VAI", "wip_estimated")) == (2.5, 120) and not any("ước tính" in x for x in r["warnings"]), "nhập dở dang theo kiểm kê: (200 − 100) / 40 = 2,5")
    put(400, wip=[{"product_id": qu, "material_id": vai, "quantity": -1}]); put(wip=[{"product_id": qu, "material_id": vai, "quantity": 300}])
    check("âm" in call("POST", f"/customs-norms/{rid}/finalize", expect=400)["message"], "dở dang lớn hơn đã xuất: không chốt được"); put(products=[]); check("Chưa chọn" in call("POST", f"/customs-norms/{rid}/finalize", expect=400)["message"], "chưa chọn sản phẩm: không chốt được")
    put(wip=[{"product_id": qu, "material_id": vai, "quantity": 100}])
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid}"); input("Enter để kết thúc…"); sys.exit(0)

    # ---- Chốt, ảnh chụp, Excel
    call("POST", f"/customs-norms/{rid}/finalize"); put(409); call("DELETE", f"/customs-norms/{rid}", expect=409)
    a = g(); tv("XK", D(7), "621", [(vai, 50, {})], order=o2); b = g(); check(a["status"] == "final" and a["rows"] == b["rows"], "chốt rồi: chứng từ mới không làm đổi bảng")
    import openpyxl
    ws = openpyxl.load_workbook(io.BytesIO(call("GET", f"/customs-norms/{rid}/xlsx", raw=True))).active; cells = [[c.value for c in row] for row in ws.iter_rows(min_row=1, max_col=9)]
    check(cells[0][8] == "Mẫu số 16/ĐMTT/GSQL" and cells[5][0] == "ĐỊNH MỨC THỰC TẾ SẢN XUẤT SẢN PHẨM XUẤT KHẨU" and [str(x) for x in cells[10]] == [f"({n})" for n in range(1, 10)], "Excel đúng tiêu đề, 9 cột của mẫu")
    check(cells[11][:8] == [1, "SP-AO", "Áo sơ mi", "Cái", "CHI", "Chỉ may", "Cuộn", 0.05] and cells[12][0] is None and len([c for c in cells[11:] if c[4]]) == len(a["rows"]), "Excel: sản phẩm ghi ở dòng đầu, đủ dòng vật tư")
    call("POST", f"/customs-norms/{rid}/reopen"); r = g(); prod = {p["code"]: p for p in r["products"]}; check(r["status"] == "draft" and mat("QUAN", "VAI") == 3.75, "mở lại: tính theo sổ hiện tại (250 − 100) / 40")

    # ---- Nhắc hạn, không tắt được khi đã có số liệu
    sql(f"update customs_norm_reports set from_date = from_date - 365, to_date = current_date - 80 where id = {rid}"); check("customs-norm-due" in {x["key"] for x in call("GET", "/todo")["items"]}, "việc cần làm: sắp hết hạn nộp")
    check("hải quan" in call("PUT", "/system/modules", {"modules": on}, expect=409)["message"], "đã có bảng định mức: không tắt phân hệ được")
    call("DELETE", f"/customs-norms/{rid}"); print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("customs_norm_reports", "vouchers", "production_orders", "boms", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T321'") == "0" and os.path.exists(SP):
        os.remove(SP)
