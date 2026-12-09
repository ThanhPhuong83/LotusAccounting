import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state020.json")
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


def ln(item, qty, wh, src=None, opening=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": None,
            "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": src, "source_opening_id": opening}



def pk(date, dr, cr, amt, partner):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu 020",
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                   "attachments_count": 0, "post": True,
                                   "lines": [{"debit_account": dr, "credit_account": cr, "amount": amt, "description": "Thu 020", "partner_id": partner,
                                              "job_id": None, "vat_rate": None, "vat_base": None}]})
    return r["id"]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T020", "name": "Don vi thu tuoi no", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    r = imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Hạn thanh toán (ngày)"],
                             [["KH01", "Khách A", "x", "", 30], ["NCC01", "NCC B", "", "x", ""]]), True)
    check(r["created"] == 2, "2 đối tượng")
    pid = dict(x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())
    r = imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"],
                                     [["131", "KH01", 300_000_000, ""], ["331", "NCC01", "", 200_000_000], ["4111", "", "", 100_000_000]]), True)
    check(r["applied"], "số dư đầu kỳ")

    head = ["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ", "Ghi chú"]
    bad = [["131", "KH01", "0000101", "01/11/2025", "01/12/2025", 100_000_000, ""],
           ["131", "KH01", "0000999", "05/01/2026", "", 1, ""],          # sau ngày bắt đầu
           ["1111", "KH01", "X1", "01/12/2025", "", 1, ""],              # TK không theo đối tượng
           ["131", "KH01", "X2", "10/12/2025", "01/12/2025", 1, ""],     # hạn trước ngày HĐ
           ["131", "KH09", "X3", "10/12/2025", "", 1, ""],               # chưa có đối tượng
           ["131", "KH01", "0000101", "01/11/2025", "", 5, ""]]          # trùng
    r = imp("opening-invoices", xlsx(head, bad), False)
    for x in r["rows"]:
        if x["action"] == "error": print("   ", x["key"], "→", x["message"])
    check(r["errors"] == 5 and r["created"] == 1, "5 dòng lỗi được báo đúng")
    good = [["131", "KH01", "0000101", "01/11/2025", "01/12/2025", 100_000_000, "HĐ cũ"],
            ["131", "KH01", "0000150", "15/12/2025", "", 150_000_000, ""],
            ["331", "NCC01", "PN-01", "01/12/2025", "10/01/2026", 200_000_000, ""]]
    r = imp("opening-invoices", xlsx(head, good), True)
    msgs = [x["message"] for x in r["rows"] if x["message"]]
    print("   nhắc:", msgs)
    check(r["applied"] and r["created"] == 3 and any("nhỏ hơn số dư" in m for m in msgs), "nhập 3 hoá đơn + nhắc phần chưa chi tiết")
    g = call("GET", "/opening-invoices?account=13")
    check(len(g["rows"]) == 2 and len(g["check"]) == 1 and str(g["rows"][1]["effective_due"])[:10] == "2026-01-14", "hạn = ngày HĐ + 30 ngày nợ; đối chiếu lệch 1 dòng")

    # Thu 120tr ngày 20/01 → trừ HĐ 0000101 (hạn 01/12) hết, HĐ 0000150 còn 130tr; phần chưa chi tiết 50tr (hạn 01/01) còn nguyên? —
    # theo hạn: 0000101 (01/12/2025) → chưa chi tiết (01/01/2026) → 0000150 (14/01/2026).
    pk("2026-01-20", "1111", "131", 120_000_000, int(pid["KH01"]))
    # Bán thêm 80tr ngày 01/02 (hạn = +30 = 03/03)
    pk("2026-02-01", "131", "5111", 80_000_000, int(pid["KH01"]))
    a = call("GET", "/reports/debt-aging?account=131&date=2026-03-31&detail=true")
    row = a["rows"][0]
    print("   KH01:", {k: row[k] for k in ("balance", "not_due", "d1_30", "d31_60", "d61_90", "d91_180", "over_180", "advance", "max_days_overdue")})
    print("   docs:", [(d["doc_no"], str(d["due_date"])[:10], d["paid"], d["remaining"], d["days_overdue"]) for d in a["docs"]])
    check(row["balance"] == 300_000_000 + 80_000_000 - 120_000_000 and row["advance"] == 0, "còn nợ 260tr")
    # Còn: chưa chi tiết 30tr (quá 89 → 61–90), 0000150 150tr (quá 76 → 61–90), bán 80tr hạn 03/03 (quá 28 → 1–30)
    check(row["d61_90"] == 180_000_000 and row["d1_30"] == 80_000_000 and row["not_due"] == 0, "chia cột tuổi nợ đúng")
    # Nhà cung cấp: trả 250tr (thừa 50tr → trả trước)
    pk("2026-01-25", "331", "1111", 250_000_000, int(pid["NCC01"]))
    b = call("GET", "/reports/debt-aging?account=331&date=2026-01-31")
    r2 = b["rows"][0]
    check(r2["advance"] == 50_000_000 and r2["balance"] == -50_000_000, "trả thừa thành trả trước")
    # Một đối tượng
    one = call("GET", f"/reports/debt-aging?account=131&date=2026-01-10&partnerId={pid['KH01']}")
    print("   10/01:", [(d["doc_no"], d["remaining"], d["days_overdue"]) for d in one["docs"]])
    check(one["rows"][0]["not_due"] == 150_000_000 and one["rows"][0]["d31_60"] == 100_000_000, "tại 10/01: HĐ 0000101 quá 40 ngày, 0000150 trong hạn")
    # Form: sửa / xoá
    inv = g["rows"][0]
    call("POST", "/opening-invoices", {"id": inv["id"], "account": "131", "partner_id": inv["partner_id"], "invoice_no": "0000150",
                                       "invoice_date": "2025-11-01", "due_date": None, "amount": 1, "note": None}, 400)
    call("POST", "/opening-invoices", {"id": inv["id"], "account": "131", "partner_id": inv["partner_id"], "invoice_no": "0000101",
                                       "invoice_date": "2025-11-01", "due_date": "2025-12-05", "amount": 100_000_000, "note": "sửa"})
    call("DELETE", f"/opening-invoices/{inv['id']}")
    call("DELETE", f"/opening-invoices/{inv['id']}", expect=404)
    r = imp("opening-invoices", xlsx(head, [["331", "NCC01", "PN-02", "01/12/2025", "", 10, ""]]), True, replace=True)
    check(sql(f"select count(*) from opening_invoices where company_id = {cid}") == "1", "thay toàn bộ")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from opening_balances"), sql("select count(*) from opening_invoices"))
    if os.path.exists(SP):
        os.remove(SP)
