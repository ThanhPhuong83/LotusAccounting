import datetime, io, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (vật tư khách giao vào bảng định mức thực tế nộp hải quan, mẫu 27 / 16/ĐMTT/GSQL, không đổi CSDL): lệnh của đơn nhận gia công có mã loại hình E21 tính vật tư khách giao
# = phiếu đưa vào sản xuất − nhập lại từ xưởng (không tính hỏng ở kho, đơn trong nước), tách khỏi cùng vật tư đơn vị tự mua, ghi nhập khẩu (ghi chú trống) dù vật tư khai nguồn
# trong nước; sản phẩm tự chọn theo phiếu giao thành phẩm; số dở dang; nhắc lệnh thiếu phiếu đưa vật tư; Excel; quyết toán gia công không đổi.
# Chạy: python tests/live/t344.py run | clean (run ui: in "UI cid=<cid>|<id bảng định mức>" rồi đợi Enter — ui/erp-354-shot.js). Đơn vị T344. Ngày trong năm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state344.json")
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
    cid = call("POST", "/companies", {"code": "T344", "name": "Đơn vị thử định mức gia công", "tax_code": "0101244344", "address": "1 Lê Lợi", "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": f"{Y}-01-01", "is_active": True, "package": "factory"})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    on = [m["code"] for m in call("GET", "/system/modules")["modules"] if m["enabled"]]
    call("PUT", "/system/modules", {"modules": on + ["customs"]})
    call("PUT", "/toll-orders/settings", {"enabled": True})
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Cái": call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 0 if t == "finished" else 10, "is_active": True, "cost_method": "average", "purchase_price": 1000})["id"]
    ao, vai, nut, chi, cong = I("AO", "Áo sơ mi", "finished"), I("VAI", "Vải cotton", "material", "Mét"), I("NUT", "Nút áo", "material"), I("CHI", "Chỉ may", "material", "Cuộn"), I("CONG", "Tiền công gia công", "service", "Lần")
    P = lambda c, **k: call("POST", "/partners", {"code": c, "name": c, "tax_code": None, "is_customer": False, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    ncc, kh = P("NCC", is_supplier=True), P("KHNN", is_customer=True)

    def tv(t, date, acc, lines, partner=None, order=None, e=200, **k):
        r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
                                             "description": t + " thử 344", "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
                                             "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "production_order_id": order, **k,
                                             "lines": [{"item_id": i, "warehouse_id": w, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": 1000, "discount_rate": None, "discount_amount": None, "vat_rate": None,
                                                        "account": None, "job_id": None, "order_line_id": None, **x} for i, q, x in lines]}, expect=e)
        return r["id"] if e == 200 else r

    tv("MH", D(1), "331", [(nut, 600, {"vat_rate": 10})], ncc, is_import=True, customs_type="E31")     # nút tự cung ứng, nhập khẩu
    tv("MH", D(1, 2), "331", [(chi, 200, {"vat_rate": 10}), (vai, 200, {"vat_rate": 10})], ncc)       # chỉ, vải mua trong nước

    # ---- Đơn nhận gia công có mã E21: vải khách giao (hao 5%), nút và chỉ đơn vị tự cung ứng; đơn trong nước không có mã loại hình
    TO = lambda mats, q, **k: call("POST", "/toll-orders", {"order_no": None, "order_date": D(3, 1), "due_date": None, "material_date": None, "partner_id": kh, "contract_no": "HĐGC-NN-01", "currency": "VND", "warehouse_id": w,
                                                           "fee_item_id": cong, "scrap_rule": "return", "description": None, "lines": [{"item_id": ao, "quantity": q, "price": 20000, "vat_rate": 0, "note": None,
                                                           "materials": [{"item_id": i, "per_unit": pu, "loss_rate": lr, "supplied": s} for i, pu, lr, s in mats]}], **k})["id"]
    t1 = TO([(vai, 2, 5, True), (nut, 5, 0, False), (chi, 1, 0, False)], 100, customs_type="E21")
    t0 = TO([(vai, 3, 0, True)], 20)
    DOC = lambda oid, kind, it, q, d, **k: call("POST", f"/toll-orders/{oid}/docs", {"kind": kind, "date": d, "lines": [{"item_id": it, "quantity": q, "lot_no": None, "spec": None, "unit_value": None}], **k})
    PO = lambda oid, q, d: call("POST", f"/toll-orders/{oid}/production-orders", {"order_date": d, "due_date": None, "warehouse_id": None, "lines": [{"item_id": ao, "quantity": q}]})["id"]
    DONE = lambda po, q, d: call("POST", f"/production-orders/{po}/completions", {"date": d, "lines": [{"line_id": call("GET", f"/production-orders/{po}")["lines"][0]["id"], "quantity": q, "note": None}]})
    DOC(t1, "receive", vai, 250, D(3, 2)); DOC(t0, "receive", vai, 60, D(3, 2))
    p1 = PO(t1, 100, D(3, 3))
    DOC(t1, "use", vai, 220, D(3, 4), production_order_id=p1); DOC(t1, "restore", vai, 10, D(3, 6), production_order_id=p1)
    DOC(t1, "loss", vai, 3, D(3, 7), reason="Ẩm mốc trong kho")                                       # hỏng ở kho: không vào định mức
    tv("XK", D(3, 4), "621", [(nut, 500, {}), (chi, 100, {})], order=p1)
    DONE(p1, 100, D(3, 10)); DOC(t1, "deliver", ao, 100, D(3, 12))
    p0 = PO(t0, 20, D(3, 3)); DOC(t0, "use", vai, 60, D(3, 4), production_order_id=p0); DONE(p0, 20, D(3, 10))

    # ---- Lệnh sản xuất xuất khẩu của chính đơn vị cũng ra áo: vải mua trong nước
    o = call("POST", "/production-orders", {"code": None, "order_date": D(4, 1), "due_date": None, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None, "lines": [{"item_id": ao, "quantity": 50, "note": None}]})["id"]
    tv("XK", D(4, 2), "621", [(vai, 105, {})], order=o)
    DONE(o, 50, D(4, 10)); tv("NK", D(4, 12), "154", [(ao, 50, {})])

    # ---- Bảng định mức: áo vào bảng theo phiếu giao thành phẩm của đơn có mã loại hình (không có hoá đơn bán thuế 0%)
    rid = call("POST", "/customs-norms", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01PJ"})["id"]; st["rid"] = rid; save()
    g = lambda: call("GET", f"/customs-norms/{rid}")
    r = g()
    pa = next(p for p in r["products"] if p["product_id"] == ao)
    check(pa["selected"] and N(pa["completed"]) == 150, f"áo tự chọn theo phiếu giao gia công; thu được 100 (gia công) + 50 (tự sản xuất), đơn trong nước không tính: {N(pa['completed'])}")
    mats = {(m["material_id"], m["supplied"]): m for m in pa["materials"]}
    check(set(mats) == {(-vai, True), (vai, False), (nut, False), (chi, False)}, f"vải khách giao tách khỏi vải tự mua: {sorted(mats)}")
    sv = mats[(-vai, True)]
    check((N(sv["input"]), N(sv["returned"]), N(sv["used"]), N(sv["norm"])) == (220, 10, 210, 1.4), f"vải khách giao: đưa vào 220, nhập lại 10, dùng 210 / 150 = 1,4 (hỏng ở kho, đơn trong nước không tính): {sv}")
    check(N(mats[(vai, False)]["used"]) == 105 and N(mats[(nut, False)]["norm"]) == round(500 / 150, 6), "vải tự mua 105, nút 500 / 150")
    rows = [(x["material_code"], x["quantity"] and N(x["quantity"]), x["note"]) for x in r["rows"] if x["product_code"] == "AO"]
    check(rows == [("CHI", round(100 / 150, 6), "X"), ("NUT", round(500 / 150, 6), ""), ("VAI", 1.4, ""), ("VAI", 0.7, "X")],
          f"bảng theo mẫu: vải khách giao ghi nhập khẩu (ghi chú trống), vải tự mua trong nước ghi X: {rows}")
    check(r["errors"] == [] and not any("Chưa rõ nguồn" in x for x in r["warnings"]), f"không lỗi; vải khách giao không bị nhắc thiếu nguồn: {r['warnings']}")

    # ---- Khai nguồn của vải là mua trong nước: phần khách giao vẫn là nhập khẩu theo hợp đồng gia công
    call("PUT", f"/customs-norms/items/{vai}", {"customs_code": "NPL-V", "customs_name": None, "customs_unit": "Yard", "unit_factor": 1.0936, "source": "domestic", "import_percent": None, "no_norm": False})
    rows = [(x["material_code"], x["quantity"] and N(x["quantity"]), x["note"]) for x in g()["rows"] if x["material_code"] == "NPL-V"]
    check(rows == [("NPL-V", round(1.4 * 1.0936, 6), ""), ("NPL-V", round(0.7 * 1.0936, 6), "X")], f"mã, ĐVT khai hải quan áp cả phần khách giao: {rows}")

    # ---- Số dở dang nhập tay cho vật tư khách giao
    call("PUT", f"/customs-norms/{rid}", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01PJ", "note": None, "products": [ao], "wip": [{"product_id": ao, "material_id": -vai, "quantity": 15}]})
    sv = next(m for m in next(p for p in g()["products"] if p["product_id"] == ao)["materials"] if m["supplied"])
    check((N(sv["wip"]), N(sv["used"]), N(sv["norm"])) == (15, 195, 1.3), f"dở dang 15 m vải khách giao: dùng 195, định mức 1,3: {sv}")
    call("PUT", f"/customs-norms/{rid}", {"from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31", "customs_office": "01PJ", "note": None, "products": [ao], "wip": []})

    # ---- Lệnh gia công báo hoàn thành mà chưa ghi phiếu đưa vải vào sản xuất: nhắc
    t2 = TO([(vai, 2, 0, True)], 10, customs_type="E21")
    p2 = PO(t2, 10, D(5, 1)); DONE(p2, 10, D(5, 5))
    code2 = sql(f"select code from production_orders where id = {p2}")
    r = g(); check(any("chưa có phiếu đưa vật tư khách giao" in x and code2 in x for x in r["warnings"]), f"nhắc lệnh gia công thiếu phiếu đưa vật tư: {r['warnings']}")

    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid}|{rid}", flush=True); input("Enter để kết thúc…"); sys.exit(0)

    # ---- Chốt, Excel
    call("POST", f"/customs-norms/{rid}/finalize")
    import openpyxl
    ws = openpyxl.load_workbook(io.BytesIO(call("GET", f"/customs-norms/{rid}/xlsx", raw=True)))["DMTT"]
    xr = [[c.value for c in row] for row in ws.iter_rows(min_row=12, max_row=15, max_col=9)]
    check([x[4] for x in xr] == ["CHI", "NPL-V", "NPL-V", "NUT"] and [x[8] for x in xr] == ["X", "", "X", ""], f"Excel mẫu 16/ĐMTT: hai dòng vải theo nguồn: {xr}")
    a = g(); check(a["status"] == "final" and any(m["supplied"] for p in a["products"] for m in p["materials"]), "bản chốt giữ dấu vật tư khách giao")

    # ---- Quyết toán gia công (290) vẫn tính đúng theo sổ hàng của khách
    gid = call("POST", "/customs-settlements", {"kind": "gc", "from_date": f"{Y}-01-01", "to_date": f"{Y}-12-31"})["id"]
    gv = next(x for x in call("GET", f"/customs-settlements/{gid}")["items"] if x["part"] == "m" and x["item_id"] == vai)
    check((N(gv["in"]), N(gv["out3"]), N(gv["closing"])) == (260, 223, 37), f"mẫu 25 gia công: nhận 250 + nhập lại 10, dùng 220 + hỏng 3, còn 37: {gv}")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        H["X-Company-Id"] = str(cid)
        print(sql(f"""
            delete from customs_settlements where company_id = {cid};
            delete from customs_norm_reports where company_id = {cid};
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
