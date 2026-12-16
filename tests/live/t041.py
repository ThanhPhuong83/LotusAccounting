import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state041.json")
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


if step == "run":
    cid = call("POST", "/companies", {"code": "T041", "name": "Don vi thu quyet toan TNDN", "tax_code": "0109999999", "address": "Ha Noi", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2025-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", ""]]), True)
    kh = int(sql(f"select id from partners where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 900_000_000, ""], ["4111", "", "", 900_000_000]]), True)

    # Lỗ các năm trước (theo quyết toán đã nộp): 2020 quá 5 năm với 2026, 2022 và 2024 còn chuyển.
    call("PUT", "/tax/cit-losses", {"losses": [{"loss_year": 2020, "amount": 50_000_000, "note": "QT 2020"}, {"loss_year": 2022, "amount": 30_000_000, "note": "QT 2022"},
                                               {"loss_year": 2024, "amount": 40_000_000, "note": "QT 2024"}]})

    # ---- Năm 2025: lỗ
    call("POST", "/vouchers", pk("2025-05-10", "131", "5113", 50_000_000, "Doanh thu dich vu 2025", kh))
    call("POST", "/vouchers", pk("2025-06-10", "6427", "1111", 80_000_000, "Chi phi dich vu mua ngoai 2025"))
    adj(2025, 4, "nondeductible", 5_000_000, "Chi phi khong hoa don")
    call("POST", "/vouchers", pk("2026-01-20", "3334", "1111", 3_000_000, "Nop thue TNDN tam tinh quy 4/2025"))
    a = call("GET", "/tax/cit-annual?year=2025")
    v = vals(a)
    print("   2025:", {k: v[k] for k in ("A1", "B1", "B12", "C1", "C3a", "C4", "C6", "D", "E", "G", "I")})
    check((v["A1"], v["B1"], v["B4"], v["B12"], v["C4"], v["C6"], v["D"], v["E"], v["G"]) == (-30e6, 5e6, 5e6, -25e6, -25e6, 0, 0, 3e6, -3e6),
          "2025: LN −30 + 5 = −25 → lỗ, thuế 0; tạm nộp 20/01/2026 thuộc năm 2025 → nộp thừa 3tr")
    check(a["loss_this_year"] == 25e6 and any("lỗ" in w and "2026–2030" in w for w in a["warnings"]), "cảnh báo lỗ 25tr chuyển cho 2026–2030")
    check(a["company"]["tax_code"] == "0109999999" and "nháp" in a["note"], "kèm MST + ghi chú bản nháp")
    check([l["code"] for l in a["lines"]][:3] == ["A", "A1", "B"] and [l["code"] for l in a["lines"]][-5:] == ["G1", "G2", "G3", "H", "I"], "đủ chỉ tiêu A → I theo thứ tự")
    # Khai chuyển lỗ trong năm lỗ: không trừ được → cảnh báo
    tmp = adj(2025, 4, "loss", 10_000_000, "Chuyen lo nham")["id"]
    a = call("GET", "/tax/cit-annual?year=2025")
    check(vals(a)["C3a"] == 0 and any("thu nhập chỉ đủ trừ" in w for w in a["warnings"]), "khai chuyển lỗ 10tr năm lỗ: C3a = 0 + cảnh báo")
    call("DELETE", f"/tax/cit-adjustments/{tmp}")
    call("POST", "/tax/cit-annual/record-loss", {"year": 2025})
    check(sql(f"select amount::bigint||'|'||note from cit_losses where company_id = {cid} and loss_year = 2025") == "25000000|Theo quyết toán trên phần mềm", "ghi lỗ 2025 = 25tr")
    call("POST", "/tax/cit-annual/record-loss", {"year": 2025})
    check(sql(f"select count(*) from cit_losses where company_id = {cid}") == "4", "ghi lại lần 2 không nhân đôi (thay số cũ)")
    check(call("GET", "/tax/cit-losses?year=2026")["available"] == 95e6, "lỗ còn được chuyển 2026 = 30 (2022) + 40 (2024) + 25 (2025); 2020 đã hết hạn")

    # ---- Năm 2026: lãi
    call("POST", "/vouchers", pk("2026-03-10", "131", "5113", 300_000_000, "Doanh thu dich vu 2026", kh))
    call("POST", "/vouchers", pk("2026-04-10", "6427", "1111", 100_000_000, "Chi phi dich vu mua ngoai 2026"))
    adj(2026, 1, "nondeductible", 10_000_000, "Chi phi khong duoc tru")
    adj(2026, 2, "nontaxable", 4_000_000, "Hoan nhap du phong")
    adj(2026, 3, "exempt", 6_000_000, "Co tuc duoc chia")
    adj(2026, 4, "loss", 96_000_000, "Chuyen lo qua so con", expect=400)
    adj(2026, 4, "loss", 50_000_000, "Chuyen lo cac nam truoc")
    for d, amt in (("2026-04-28", 10_000_000), ("2026-07-29", 10_000_000), ("2027-01-30", 2_000_000), ("2027-02-02", 5_000_000)):
        call("POST", "/vouchers", pk(d, "3334", "1111", amt, f"Nop thue TNDN {d}"))
    a = call("GET", "/tax/cit-annual?year=2026")
    v = vals(a)
    print("   2026:", {k: v[k] for k in ("A1", "B1", "B8", "B12", "C2", "C3a", "C4", "C7", "C10", "D", "E", "G", "H", "I")})
    check((v["A1"], v["B1"], v["B4"], v["B8"], v["B11"], v["B12"], v["B13"], v["C1"], v["C2"], v["C3"], v["C3a"], v["C4"], v["C6"], v["C7"], v["C8"])
          == (200e6, 10e6, 10e6, 4e6, 4e6, 206e6, 206e6, 206e6, 6e6, 50e6, 50e6, 150e6, 150e6, 150e6, 0), "A1 200 + B1 10 − B8 4 = 206; − miễn 6 − lỗ 50 = 150 (thuế suất 20%)")
    check((v["C10"], v["C16"], v["D"], v["D1"], v["E"], v["E1"], v["G"], v["H"], v["I"]) == (30e6, 30e6, 30e6, 30e6, 22e6, 22e6, 8e6, 6e6, 2e6),
          "D 30tr; E = 10 + 10 + 2 (30/01/2027 tính, 20/01/2026 và 02/02/2027 không — hạn 30/01/2027 thứ bảy lùi sang 01/02); G 8; H 6; I 2")
    check(v["C8a"] is None and next(l for l in a["lines"] if l["code"] == "C8a")["is_rate"], "C8a là thuế suất, để trống khi 20%")
    sched = [(x["loss_year"], x["amount"], x["used_before"], x["used_this_year"], x["remaining"], x["last_year"]) for x in a["losses"]]
    print("   03-2A:", sched)
    check(sched == [(2022, 30e6, 0, 30e6, 0, 2027), (2024, 40e6, 0, 20e6, 20e6, 2029), (2025, 25e6, 0, 0, 25e6, 2030)], "03-2A: trừ lỗ cũ trước (2022 hết, 2024 còn 20), 2020 không hiện")
    w = a["warnings"]
    check(any("80%" in x for x in w) and any("8211" in x for x in w) and not any("năm 2026 lỗ" in x.lower() for x in w), "cảnh báo tạm nộp < 80% + chưa ghi 8211")
    call("POST", "/tax/cit-annual/record-loss", {"year": 2026}, expect=400)
    call("POST", "/tax/cit", {"year": 2026, "quarter": 4})
    a = call("GET", "/tax/cit-annual?year=2026")
    check(a["recorded"] == 30e6 and not any("8211" in x for x in a["warnings"]), "lập bút toán 8211 quý 4 → hết cảnh báo lệch")
    # Năm sau: lỗ 2024 còn 20, 2025 còn 25 (đã trừ phần dùng 2026)
    l27 = call("GET", "/tax/cit-losses?year=2027")
    check(l27["available"] == 45e6, "lỗ còn được chuyển 2027 = 20 (2024) + 25 (2025)")

    cols = [{"title": "Mã chỉ tiêu"}, {"title": "Chỉ tiêu"}, {"title": "Số tiền", "type": "money"}, {"title": "Cách tính"}]
    rows = [[l["code"], l["name"], None if l["is_rate"] else l["value"], l["formula"] or ""] for l in a["lines"]]
    body = {"title": "TO KHAI 03/TNDN", "subtitle": "Nam 2026", "columns": cols, "rows": rows, "totals": None, "file_name": "QT TNDN 2026"}
    code, ct, data = raw_post("/export/xlsx", body)
    check(code == 200 and data[:2] == b"PK", f"xuất Excel tờ khai ({len(data)} byte)")
    wb = openpyxl.load_workbook(io.BytesIO(data))
    cells = [c for row in wb.active.iter_rows(values_only=True) for c in row]
    check(30_000_000 in cells and 206_000_000 in cells, "Excel có D 30tr, B12 206tr")
    code, ct, data = raw_post("/export/pdf", body)
    check(code == 200 and data[:4] == b"%PDF", f"xuất PDF tờ khai ({len(data)} byte)")
    call("GET", "/tax/cit-annual?year=1999", expect=400)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from cit_adjustments where company_id = {cid}; delete from cit_losses where company_id = {cid};"
                  f" delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from cit_adjustments"), sql("select count(*) from cit_losses"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
