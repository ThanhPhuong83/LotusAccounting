import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state042.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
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
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def pk(date, debit, credit, amount, desc, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]}


def adj(year, quarter, kind, amount, desc="x", expect=200):
    return call("POST", "/tax/cit-adjustments", {"year": year, "quarter": quarter, "kind": kind, "description": desc, "amount": amount, "account": None, "source": None}, expect=expect)


def raw_post(path, body):
    req = urllib.request.Request(B + path, method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def vals(a):
    return {l["code"]: l["value"] for l in a["lines"]}




def raw_get_full(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def ln(item, qty, price, vat):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def hd(date, partner, lines):
    return {"voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban dich vu", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


if step == "run":
    cid = call("POST", "/companies", {"code": "T042", "name": "Don vi thu ho so QT TNDN", "tax_code": "0108888888", "address": "Ha Noi", "phone": None, "email": None,
                                      "director": "Nguyen Van A", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", ""], ["KH02", "Khach nuoc ngoai", "x", "", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV1", "Dich vu tu van", "Lần", "Dịch vụ", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 900_000_000, ""], ["4111", "", "", 900_000_000]]), True)

    call("POST", "/trade-vouchers", hd("2026-03-01", pid["KH01"], [ln(it, 1, 100_000_000, 10)]))
    call("POST", "/trade-vouchers", hd("2026-03-02", pid["KH02"], [ln(it, 1, 50_000_000, 0)]))
    for d, dr, cr, amt, desc, p in (
            ("2026-03-05", "5211", "131", 5_000_000, "Chiet khau thuong mai", pid["KH01"]),
            ("2026-03-06", "5213", "131", 2_000_000, "Giam gia dich vu", pid["KH01"]),
            ("2026-03-07", "5212", "131", 3_000_000, "Tra lai", pid["KH01"]),
            ("2026-03-08", "5111", "3332", 4_000_000, "Thue TTDB phai nop", None),
            ("2026-03-09", "632", "1111", 60_000_000, "Gia von dich vu", None),
            ("2026-03-10", "6417", "1111", 8_000_000, "Chi phi ban hang", None),
            ("2026-03-11", "6427", "1111", 12_000_000, "Chi phi quan ly", None),
            ("2026-03-12", "1111", "515", 1_000_000, "Lai tien gui", None),
            ("2026-03-13", "635", "335", 6_000_000, "Trich truoc lai vay", None),
            ("2026-03-14", "635", "1111", 1_000_000, "Phi chuyen tien ngoai te", None),
            ("2026-03-15", "1111", "711", 3_000_000, "Thanh ly phe lieu", None),
            ("2026-03-16", "811", "1111", 2_000_000, "Phat vi pham hop dong", None)):
        call("POST", "/vouchers", pk(d, dr, cr, amt, desc, p))
    call("PUT", "/tax/cit-losses", {"losses": [{"loss_year": 2024, "amount": 20_000_000, "note": "QT 2024"}]})
    adj(2026, 4, "loss", 10_000_000, "Chuyen lo 2024")

    a = call("GET", "/tax/cit-annual?year=2026")
    k = {l["code"]: l["value"] for l in a["appendix_1a"]}
    print("   03-1A:", {c: k[c] / 1e6 for c in sorted(k)})
    check([l["code"] for l in a["appendix_1a"]] == [f"{i:02d}" for i in range(1, 20)], "03-1A đủ 19 chỉ tiêu [01] → [19]")
    check((k["01"], k["02"], k["03"], k["04"], k["05"], k["06"], k["07"]) == (150e6, 50e6, 14e6, 5e6, 2e6, 3e6, 4e6),
          "[01] 150 (146 trên B02 + TTĐB 4 cộng lại), [02] xuất khẩu 50 (HĐ 0%), giảm trừ 14 = CK 5 + giảm giá 2 + trả lại 3 + TTĐB 4")
    check((k["08"], k["09"], k["10"], k["11"], k["12"], k["13"], k["14"]) == (1e6, 80e6, 60e6, 8e6, 12e6, 7e6, 6e6),
          "[08] 1; [09] 80 = 60 + 8 + 12; [13] 7, lãi vay [14] 6 (635 đối ứng 335)")
    check((k["15"], k["16"], k["17"], k["18"], k["19"]) == (50e6, 3e6, 2e6, 1e6, 51e6), "[15] 150 − 14 + 1 − 80 − 7 = 50; [18] 1; [19] 51")
    v = vals(a)
    check(v["A1"] == k["19"] and not any("03-1A" in w for w in a["warnings"]), "A1 tờ khai = [19] phụ lục, không cảnh báo lệch")
    check((v["C3a"], v["C4"], v["D"]) == (10e6, 41e6, 8_200_000), "51 − lỗ 10 = 41 × 20% = 8,2 tr")

    code, ct, data = raw_get_full("/tax/cit-annual/export?year=2026&format=xlsx")
    check(code == 200 and data[:2] == b"PK", f"tải bộ hồ sơ Excel ({len(data)} byte)")
    wb = openpyxl.load_workbook(io.BytesIO(data))
    check(wb.sheetnames == ["03-TNDN", "03-1A", "03-2A"], "3 trang tính: 03-TNDN, 03-1A, 03-2A")
    def cells(ws):
        return [c for row in ws.iter_rows(values_only=True) for c in row if c is not None]
    s1, s2, s3 = (cells(wb[n]) for n in wb.sheetnames)
    check("Mã số thuế: 0108888888" in s1 and "Mẫu số 03/TNDN" in s1 and 51_000_000 in s1 and 8_200_000 in s1 and "Nguyen Van A" in s1, "tờ khai: MST, mẫu số, A1 51 tr, D 8,2 tr, người ký")
    check("Mẫu số 03-1A/TNDN" in s2 and 150_000_000 in s2 and "[19]" in s2 and 14_000_000 in s2, "03-1A: [01] 150 tr, [03] 14 tr")
    check("Mẫu số 03-2A/TNDN" in s3 and 2024 in s3 and 20_000_000 in s3 and 10_000_000 in s3 and "Tổng cộng" in s3, "03-2A: lỗ 2024 20 tr, chuyển 10 tr, dòng tổng")
    check(any(isinstance(c, str) and "Bản nháp" in c for c in s1), "ghi chú bản nháp trên tờ khai")
    code, ct, data = raw_get_full("/tax/cit-annual/export?year=2026&format=pdf")
    import pypdf
    pdf = pypdf.PdfReader(io.BytesIO(data))
    texts = [p.extract_text() for p in pdf.pages]
    print("   chân trang:", [t.splitlines()[0] for t in texts])
    check(code == 200 and data[:4] == b"%PDF" and len(texts) == 4, f"bộ hồ sơ PDF 4 trang: tờ khai 2 + 03-1A + 03-2A ({len(data)} byte)")
    check(texts[0].startswith("Mẫu 03/TNDN — trang 1/2") and texts[1].startswith("Mẫu 03/TNDN — trang 2/2") and texts[2].startswith("Mẫu 03-1A/TNDN — trang 1/1")
          and texts[3].startswith("Mẫu 03-2A/TNDN — trang 1/1"), "đánh số trang riêng từng mẫu")
    check("150.000.000" in texts[2] and "51.000.000" in texts[2] and "20.000.000" in texts[3] and "Nguyen Van A" in texts[1], "PDF có số 03-1A, 03-2A, người ký")
    code, ct, data = raw_get_full("/tax/cit-annual/export?year=2026&format=doc")
    check(code == 400, "định dạng khác xlsx / pdf → 400")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from cit_adjustments where company_id = {cid}; delete from cit_losses where company_id = {cid};"
                  f" delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from items"), sql("select count(*) from cit_adjustments"), sql("select count(*) from cit_losses"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
