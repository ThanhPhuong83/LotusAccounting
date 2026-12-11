import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (107): bảng kê thu mua hàng hoá, dịch vụ mua vào không có hoá đơn (mẫu 01/TNDN) — số CCCD người bán (danh mục, nhập Excel), chọn hoá đơn
# mua hàng đã ghi sổ không số hoá đơn trong kỳ (bỏ có hoá đơn / nháp / ngoài kỳ), tên địa chỉ theo chứng từ, CCCD → MST, bản in PDF.
# Chạy: python -I tests/live/t143.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state143.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def mh(date, partner, lines, inv=None, post=True, name=None, addr=None, desc="Thu mua"):
    return call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": name, "partner_address": addr, "contact_person": None, "description": desc, "header_account": "1111",
                                            "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None,
                                            "due_date": None, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": d, "vat_rate": None,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                                                       "unit_price": p, "order_line_id": None} for q, p, d in lines]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T143", "name": "Don vi thu bang ke 01TNDN", "tax_code": "0109999143", "address": "So 1 Ha Noi", "phone": None,
                                      "email": None, "director": "GD Thu 143", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Số CCCD / CMND", "Mã số thuế", "Địa chỉ"],
                         [["NCC01", "Ba Nguyen Thi A", "x", "001190000001", None, "Xa Dong Anh"], ["NCC02", "Cong ty B", "x", None, "0101234567", "Ha Noi"],
                          ["NCC03", "Ong C", "x", None, None, None]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    check(sql(f"select id_card_no from partners where id = {pid['NCC01']}") == "001190000001", "nhập Excel đối tượng: cột Số CCCD / CMND")
    p1 = next(p for p in call("GET", "/partners") if p["code"] == "NCC01")
    check(p1["id_card_no"] == "001190000001", "danh mục đối tượng trả id_card_no")
    body = {k: p1[k] for k in ("code", "name", "tax_code", "address", "phone", "email", "contact_person", "is_customer", "is_supplier", "is_employee",
                                "group_id", "bank_account_no", "bank_name", "payment_terms_days", "credit_limit", "note", "is_active")}
    call("PUT", f"/partners/{p1['id']}", {**body, "id_card_no": "001190000099"})
    check(sql(f"select id_card_no from partners where id = {pid['NCC01']}") == "001190000099", "sửa số CCCD trên form đối tượng")
    call("PUT", f"/partners/{p1['id']}", {**body, "id_card_no": "1" * 21}, expect=400)
    st["item"] = call("POST", "/items", {"code": "H143", "name": "Rau sach", "unit": "kg", "item_type": "goods", "vat_rate": None, "is_active": True,
                                         "cost_method": "average"})["id"]; save()

    v1 = mh("2026-02-03", pid["NCC01"], [(100, 20_000, None)])
    mh("2026-02-10", pid["NCC02"], [(10, 50_000, None)], inv="0000123")
    v3 = mh("2026-02-15", pid["NCC03"], [(10, 50_000, None), (5, 30_000, "Ca tuoi")], name="Ong C (cho dau moi)", addr="Cho Long Bien")
    mh("2026-02-20", pid["NCC01"], [(1, 1_000_000, None)], post=False)
    mh("2026-04-01", pid["NCC01"], [(1, 300_000, None)])
    v6 = mh("2026-03-05", pid["NCC02"], [(2, 400_000, None)], inv="  ")

    rows = call("GET", "/tax/no-invoice-purchases?from=2026-01-01&to=2026-03-31")
    for r in rows:
        print("  ", [r[k] for k in ("voucher_no", "voucher_date", "seller", "address", "id_no", "item", "quantity", "unit_price", "amount", "note")])
    check([r["voucher_id"] for r in rows] == [v1, v3, v3, v6], "quý 1: MH không số hoá đơn đã ghi sổ (bỏ MH có hoá đơn, nháp, ngoài kỳ), theo ngày")
    r1, r3a, r3b, r6 = rows
    check((r1["seller"], r1["address"], r1["id_no"], r1["item"], r1["quantity"], r1["unit_price"], r1["amount"])
          == ("Ba Nguyen Thi A", "Xa Dong Anh", "001190000099", "Rau sach", 100, 20000, 2_000_000), "dòng 1: người bán, CCCD, mặt hàng, 100 × 20.000")
    check((r3a["seller"], r3a["address"], r3a["id_no"], r3a["item"], r3b["item"], r3a["amount"] + r3b["amount"])
          == ("Ong C (cho dau moi)", "Cho Long Bien", None, "Rau sach", "Ca tuoi", 650_000), "chứng từ 3: tên / địa chỉ ghi trên chứng từ, diễn giải dòng, chưa có CCCD")
    check(r6["id_no"] == "0101234567", "người bán không có CCCD → mã số thuế")
    check(sum(r["amount"] for r in rows) == 3_450_000, "tổng 3.450.000")
    call("GET", "/tax/no-invoice-purchases?from=2026-03-31&to=2026-01-01", expect=400)

    pdf = call("GET", "/tax/no-invoice-purchases/pdf?from=2026-01-01&to=2026-03-31&place=Cho%20Dau%20Moi&buyer=Nguyen%20Van%20Mua", raw=True)
    check(pdf[:4] == b"%PDF", f"in bảng kê 01/TNDN: PDF {len(pdf)} byte")
    open("C:/temp/uicheck/erp/bang_ke_01tndn.pdf", "wb").write(pdf)
    try:
        from pypdf import PdfReader
        txt = " ".join(p.extract_text() for p in PdfReader(io.BytesIO(pdf)).pages)
        check("01/TNDN" in txt and "KHÔNG CÓ HOÁ ĐƠN" in txt and "Cho Dau Moi" in txt and "Nguyen Van Mua" in txt and "3.450.000" in txt
              and "001190000099" in txt, "PDF: mẫu 01/TNDN, nơi thu mua, người phụ trách, CCCD, tổng 3.450.000")
    except ImportError:
        print("   (không có pypdf, bỏ qua đọc chữ)")

    # Quý 2: chi phí mua (CP) không hoá đơn, chi phí trên MH không hoá đơn (cùng người bán; người khác thì không), trả thẳng cho cá nhân có CCCD.
    def tv(t, date, partner, lines, costs, header="1111", inv=None):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                                "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
                                                "header_account": header, "invoice_series": None, "invoice_no": inv, "invoice_date": date if inv else None,
                                                "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                                "cost_method": "value", "lines": lines, "costs": costs})["id"]

    def line(q, price=None, src=None):
        return {"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": None, "discount_rate": None,
                "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": price, "order_line_id": None, "source_line_id": src}

    def pc(date, partner, debit, amount, inv=None):
        ls = [{"debit_account": debit, "credit_account": None, "amount": amount, "description": f"Tra {debit}", "partner_id": None, "job_id": None}]
        if inv:   # có hoá đơn GTGT: dòng thuế Nợ 1331 kê hoá đơn
            ls.append({"debit_account": "1331", "credit_account": None, "amount": amount // 10, "description": "Thue GTGT", "partner_id": None, "job_id": None,
                       "vat_rate": 10, "vat_base": amount, "invoice_series": "C26TAA", "invoice_no": inv, "invoice_date": date})
        return call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                          "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Chi {debit}",
                                          "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0,
                                          "post": True, "lines": ls})["id"]

    m8 = tv("MH", "2026-04-08", pid["NCC03"], [line(10, 40_000)],
            [{"description": "Boc xep", "account": "1562", "partner_id": None, "amount": 50_000, "vat_rate": None},
             {"description": "Van chuyen cong ty B", "account": "1562", "partner_id": pid["NCC02"], "amount": 70_000, "vat_rate": None}])
    src = call("GET", f"/trade-vouchers/{m8}")["lines"][0]["id"]
    cp = tv("CP", "2026-04-09", pid["NCC01"], [line(10, None, src)], [{"description": "Cho hang ve kho", "account": None, "partner_id": None, "amount": 200_000, "vat_rate": None}],
            header="331")
    tv("CP", "2026-04-09", pid["NCC02"], [line(10, None, src)], [{"description": "Van chuyen co HD", "account": None, "partner_id": None, "amount": 90_000, "vat_rate": 10}],
       header="331", inv="0000555")
    p1 = pc("2026-04-10", pid["NCC01"], "6427", 150_000)
    pc("2026-04-11", pid["NCC03"], "6427", 120_000)          # không có CCCD
    pc("2026-04-12", pid["NCC01"], "3341", 500_000)          # trả lương: không phải mua hàng
    pc("2026-04-13", pid["NCC01"], "6427", 100_000, inv="0000777")   # có hoá đơn GTGT
    q2 = call("GET", "/tax/no-invoice-purchases?from=2026-04-01&to=2026-06-30")
    for r in q2:
        print("  ", [r[k] for k in ("voucher_no", "voucher_type", "seller", "id_no", "item", "amount")])
    got = [(r["voucher_type"], r["item"], r["amount"]) for r in q2]
    check(got == [("MH", "Rau sach", 300_000), ("MH", "Rau sach", 400_000), ("MH", "Boc xep", 50_000), ("CP", "Cho hang ve kho", 200_000),
                  ("PC", "Tra 6427", 150_000)], f"quý 2: MH, chi phí cùng người bán trên MH, CP không hoá đơn, chi thẳng cá nhân có CCCD ({got})")
    check(next(r for r in q2 if r["voucher_id"] == cp)["id_no"] == "001190000099" and next(r for r in q2 if r["voucher_id"] == p1)["seller"] == "Ba Nguyen Thi A",
          "CP / PC: người bán, số CCCD")
    print("XONG t143")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
