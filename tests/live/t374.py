import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông CHI PHÍ TRẢ TRƯỚC, DỰ PHÒNG GIẢM GIÁ HÀNG TỒN KHO (docs/CHAY_THONG_QUY_TRINH_20261218.md): trả trước tiền thuê văn phòng 12 tháng
# (242, có hoá đơn GTGT) → khai chi phí trả trước → phân bổ hằng tháng → cuối năm hàng tồn có giá bán ước tính thấp hơn giá gốc → lập dự phòng
# 2294 (phiếu kế toán) → B01 [149] → năm sau bán hàng, hoàn nhập dự phòng. Thêm khoản trả trước 36 tháng: B01 tách chi phí trả trước ngắn hạn [151]
# / dài hạn [261] (phần còn phân bổ sau 12 tháng). Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t374.py run | clean. Đơn vị T374.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state374.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, files=None):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T374", "name": "Đơn vị thử trả trước, dự phòng", "tax_code": "0109876574", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002274", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    cn, ncc, kh = P("CNHA", "Chủ nhà cho thuê", is_supplier=True), P("NCC1", "Nhà cung cấp", is_supplier=True), P("KH1", "Khách hàng", is_customer=True)
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng lỗi mốt", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]

    def gl(acc, to=None, frm=None):
        d = (f" and posting_date <= '{to}'" if to else "") + (f" and posting_date >= '{frm}'" if frm else "")
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{d}") or 0))

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": x[3] if len(x) > 3 else None, "vat_base": x[4] if len(x) > 4 else None} for x in lines]})["id"]

    def tv(t, date, lines, partner, header=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if t == "HD" else None, "invoice_no": None,
             "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value",
             "costs": None, "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                                            "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        return call("POST", "/trade-vouchers", b)["id"]

    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}
    gv("BC", "2026-10-01", [("1121", "4111", 500000000)], "Góp vốn", bank_id=bank, header="1121")

    # ---- 1. Trả trước tiền thuê văn phòng 11/2026 – 10/2027: 120tr + GTGT 12tr
    gv("BN", "2026-11-01", [("242", "1121", 120000000), ("1331", "1121", 12000000, 10, 120000000)], "Trả trước tiền thuê văn phòng 12 tháng", partner=cn, bank_id=bank, header="1121")
    tt = call("POST", "/assets", {"kind": "tool", "code": "TT-THUE", "name": "Tiền thuê văn phòng 11/2026 – 10/2027", "category": "Chi phí trả trước", "asset_account": "242",
                                  "dep_account": None, "expense_account": "6427", "department": "Văn phòng", "job_id": None, "original_cost": 120000000, "start_date": "2026-11-01",
                                  "months": 12, "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False})["id"]
    # Thuê kho 36 tháng 11/2026 – 10/2029: 360tr (phân bổ 10tr/tháng) — phần sau 12 tháng là chi phí trả trước dài hạn
    gv("BN", "2026-11-01", [("242", "1121", 360000000)], "Trả trước tiền thuê kho 36 tháng", partner=cn, bank_id=bank, header="1121")
    call("POST", "/assets", {"kind": "tool", "code": "TT-KHO", "name": "Tiền thuê kho 11/2026 – 10/2029", "category": "Chi phí trả trước", "asset_account": "242",
                             "dep_account": None, "expense_account": "6427", "department": "Kho", "job_id": None, "original_cost": 360000000, "start_date": "2026-11-01",
                             "months": 36, "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False})
    for m in (11, 12):
        call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": m})
    check(gl("6427") == 40000000 and gl("242") == 440000000, f"phân bổ tháng 11, 12: 2 × (10tr + 10tr) vào 6427, 242 còn 100tr + 340tr ({gl('6427')}, {gl('242')})")

    # ---- 2. Hàng tồn 100 cái × 1tr; cuối năm giá bán ước tính 900.000, chi phí bán ước tính 50.000 → giá trị thuần 850.000 → dự phòng 15tr
    tv("MH", "2026-11-10", [{"item_id": hh, "quantity": 100, "unit_price": 1000000}], ncc, header="331")
    pv = gv("PK", "2026-12-31", [("632", "2294", 15000000)], "Trích lập dự phòng giảm giá hàng tồn kho HH1: 100 × (1.000.000 − 850.000)")
    b01 = fin("B01", "2026-01-01", "2026-12-31")
    check(b01.get("141") == 100000000 and b01.get("149") == -15000000 and b01.get("140") == 85000000 and b01.get("270") == b01.get("440"),
          f"B01 31/12: hàng tồn kho [141] 100tr, dự phòng [149] (15tr), [140] 85tr, cân ({b01.get('141')}, {b01.get('149')}, {b01.get('140')})")
    # 31/12/2026: thuê văn phòng còn 100tr (hết 10/2027) ngắn hạn; thuê kho còn 340tr: 01–12/2027 120tr ngắn hạn, 220tr dài hạn.
    check(b01.get("151") == 220000000 and b01.get("261") == 220000000 and b01.get("260") == 220000000,
          f"B01: chi phí trả trước ngắn hạn [151] 220tr, dài hạn [261] 220tr ({b01.get('151')}, {b01.get('261')}, {b01.get('260')})")
    w = call("GET", "/reports/financial?code=B01&from=2026-01-01&to=2026-12-31").get("warnings") or []
    check(not any("242" in x for x in w), f"B01: không cảnh báo TK 242 khi mọi số dư đã khai chi phí trả trước ({w})")
    b02 = fin("B02", "2026-01-01", "2026-12-31")
    check(b02.get("11") == 15000000, f"B02: giá vốn [11] gồm dự phòng 15tr ({b02.get('11')})")

    # ---- 3. Năm 2027: bán 100 cái × 880.000 → hoàn nhập dự phòng
    tv("HD", "2027-01-15", [{"item_id": hh, "quantity": 100, "unit_price": 880000}], kh, header="131")
    gv("PK", "2027-01-31", [("2294", "632", 15000000)], "Hoàn nhập dự phòng giảm giá hàng tồn kho HH1 đã bán")
    jan = lambda a: gl(a, frm="2027-01-01", to="2027-01-31")
    check(gl("2294") == 0 and jan("632") == 100000000 - 15000000 and jan("5111") == -88000000, f"2027: giá vốn 100tr − hoàn nhập 15tr = 85tr, doanh thu 88tr ({jan('632')}, {jan('5111')})")
    call("POST", "/period-end/run", {"job": "allocation", "year": 2027, "month": 1})
    check(gl("242") == 420000000, f"phân bổ tiếp tháng 01/2027: 242 còn 90tr + 330tr ({gl('242')})")
    r = call("GET", "/reports/financial?code=B01&from=2027-01-01&to=2027-01-31")
    cur = {l["code"]: round(float(l["current"] or 0)) for l in r["lines"] if l["code"]}
    prv = {l["code"]: round(float(l["previous"] or 0)) for l in r["lines"] if l["code"]}
    check(cur.get("151") == 210000000 and cur.get("261") == 210000000 and prv.get("151") == 220000000 and prv.get("261") == 220000000,
          f"B01 31/01/2027: [151] 90tr + 120tr, [261] 210tr; cột đầu năm [151] / [261] 220tr ({cur.get('151')}, {cur.get('261')}, {prv.get('151')}, {prv.get('261')})")
    # Khoản trả trước chưa khai ở danh mục: xếp ngắn hạn, có cảnh báo.
    gv("PK", "2027-01-31", [("242", "3388", 5000000)], "Chi phí trả trước chưa khai danh mục")
    w = call("GET", "/reports/financial?code=B01&from=2027-01-01&to=2027-01-31").get("warnings") or []
    check(any("242" in x and "5.000.000" in x for x in w), f"B01: cảnh báo 5tr dư Nợ TK 242 chưa khai chi phí trả trước ({w})")
    tb = call("GET", "/reports/trial-balance?from=2026-10-01&to=2027-01-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  f"delete from depreciation_lines where asset_id in (select id from fixed_assets where company_id = {cid}); delete from fixed_assets where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "items", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T374'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
