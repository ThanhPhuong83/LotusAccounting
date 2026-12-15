import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state028.json")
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

if step == "run":
    cid = call("POST", "/companies", {"code": "T028", "name": "Don vi thu Phai tra", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"],
                         [["NCC01", "NCC A", "", "x"], ["NCC02", "NCC B", "", "x"], ["NCC03", "NCC C", "", "x"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    p = [x for x in call("GET", "/partners") if x["code"] == "NCC01"][0]
    p["bank_account_no"] = "0123456789"; p["bank_name"] = "VCB"
    call("PUT", f"/partners/{p['id']}", p)
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán"], [["NH01", "0011001234567", "Vietcombank", "1121"]]), True)
    bank = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"],
                                 [["331", "NCC01", "", 30_000_000], ["331", "NCC02", "", 12_000_000], ["331", "NCC03", 3_000_000, ""],
                                  ["1121", "", 100_000_000, ""], ["4111", "", "", 61_000_000]]), True)
    imp("opening-invoices", xlsx(["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ"],
                                 [["331", "NCC01", "OA1", "01/11/2025", "30/11/2026", 10_000_000], ["331", "NCC01", "OA2", "01/12/2025", "12/12/2026", 20_000_000],
                                  ["331", "NCC02", "OB1", "15/12/2025", "31/01/2027", 12_000_000]]), True)
    # NCC03: ứng trước 3tr đầu kỳ + hoá đơn dịch vụ 10tr (Có 331) ngày 01/12 → còn 7tr.
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-12-01", "posting_date": "2026-12-01",
        "partner_id": pid["NCC03"], "partner_name": None, "partner_address": None, "contact_person": None, "description": "Dich vu NCC03",
        "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": "6427", "credit_account": "331", "amount": 10_000_000, "description": "Dich vu", "partner_id": pid["NCC03"], "job_id": None}]})

    due = call("GET", "/ap/due-invoices?dueBy=2026-12-15")
    got = sorted((r["partner_code"], r["doc_no"], r["remaining"]) for r in due["rows"])
    print("   đến hạn 15/12:", got)
    check(len(got) == 3 and ("NCC01", "OA1", 10e6) in got and ("NCC01", "OA2", 20e6) in got and got[2][0] == "NCC03" and got[2][2] == 7e6,
          "đến hạn 15/12: OA1, OA2 (NCC01) + PK NCC03 còn 7tr (đã trừ ứng trước); OB1 hạn 2027 chưa vào")
    oa1 = [r for r in due["rows"] if r["doc_no"] == "OA1"][0]
    check(oa1["bank_account_no"] == "0123456789" and oa1["days_overdue"] > 0, "kèm số tài khoản NCC, OA1 đã quá hạn")
    check(len(call("GET", "/ap/due-invoices?dueBy=2027-02-01")["rows"]) == 4, "đến hạn 01/02/2027: thêm OB1")
    call("GET", "/ap/due-invoices?account=131", expect=400)
    check([(a["partner_code"], a["advance"]) for a in due["advances"]] == [("NCC03", 3e6)], "báo khoản ứng trước chưa đối trừ đã tạm trừ: NCC03 3tr")

    ids = {r["doc_no"]: r for r in call("GET", "/ap/due-invoices?dueBy=2027-02-01")["rows"]}
    def item(doc, amt):
        r = ids[doc]
        return {"partner_id": r["partner_id"], "invoice_voucher_id": r["voucher_id"], "opening_invoice_id": r["opening_id"], "amount": amt}
    before = sql(f"select count(*) from vouchers where company_id = {cid}")
    call("POST", "/ap/pay-batch", {"cash_account": "6427", "date": "2026-12-08", "items": [item("OA1", 10_000_000)]}, expect=400)
    call("POST", "/ap/pay-batch", {"cash_account": "1121", "date": "2026-12-08", "items": [item("OA1", 10_000_000)]}, expect=400)
    call("POST", "/ap/pay-batch", {"cash_account": "1121", "bank_account_id": bank, "date": "2026-12-08", "items": []}, expect=400)
    call("POST", "/ap/pay-batch", {"cash_account": "1121", "bank_account_id": bank, "date": "2026-12-08",
                                   "items": [item("OA1", 10_000_000), item("OB1", 99_000_000)]}, expect=400)
    n3 = [d for d in ids if ids[d]["partner_code"] == "NCC03"][0]
    call("POST", "/ap/pay-batch", {"cash_account": "1111", "date": "2026-12-08", "items": [item(n3, 10_000_000)]}, expect=400)
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == before, "trả quá số còn nợ sau khi trừ ứng trước: chặn (tránh trả trùng); một NCC lỗi → không lập phiếu nào (cả giao dịch huỷ)")

    res = call("POST", "/ap/pay-batch", {"cash_account": "1121", "bank_account_id": bank, "date": "2026-12-08",
                                         "items": [item("OA1", 10_000_000), item("OA2", 5_000_000), [i for k, i in [(d, item(d, 7_000_000)) for d in ids] if ids[k]["partner_code"] == "NCC03"][0]]})
    print("   đã trả:", [(r["partner_code"], r["voucher_no"], r["voucher_type"], r["invoices"], r["total"], r["bank_account_no"]) for r in res])
    check(len(res) == 2 and [r["partner_code"] for r in res] == ["NCC01", "NCC03"] and all(r["voucher_type"] == "BN" for r in res), "2 giấy báo nợ, mỗi NCC một phiếu")
    check(res[0]["total"] == 15e6 and res[0]["invoices"] == 2 and res[1]["total"] == 7e6, "tổng từng phiếu đúng")
    v1 = res[0]["voucher_id"]
    check(sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint, ',' order by id) from voucher_lines where voucher_id = {v1}")
          == "331/1121 10000000,331/1121 5000000", "BN NCC01: Nợ 331 / Có 1121 từng hoá đơn")
    check(sql(f"select status||'|'||bank_account_id from vouchers where id = {v1}") == f"posted|{bank}", "đã ghi sổ, đúng TK ngân hàng")
    check(sql(f"select count(*)||'|'||sum(amount)::bigint from debt_settlements where company_id = {cid}") == "3|22000000", "đối trừ đích danh 3 hoá đơn = 22tr")
    after = sorted((r["doc_no"], r["remaining"]) for r in call("GET", "/ap/due-invoices?dueBy=2027-02-01")["rows"])
    print("   còn lại:", after)
    check(after == [("OA2", 15e6), ("OB1", 12e6)], "sau khi trả: OA2 còn 15tr, OB1 12tr; OA1 và NCC03 hết nợ")

    code, body = raw_get(f"/vouchers/pdf-batch?type=BN&from=2026-12-08&to=2026-12-08&ids={v1},{res[1]['voucher_id']}")
    check(code == 200 and body[:4] == b"%PDF", f"in đúng các phiếu vừa lập ({len(body)} byte)")
    code, _ = raw_get(f"/vouchers/pdf-batch?type=BN&from=2026-12-08&to=2026-12-08&ids=999999999")
    check(code == 404, "ids không thuộc công ty → 404")

    # Phiếu chi tiền mặt + mô tả chung
    res = call("POST", "/ap/pay-batch", {"cash_account": "1111", "date": "2026-12-08", "description": "Tra no thang 12", "items": [item("OB1", 2_000_000)]})
    check(res[0]["voucher_type"] == "PC" and sql(f"select description from vouchers where id = {res[0]['voucher_id']}") == "Tra no thang 12", "1111 → phiếu chi, dùng diễn giải chung")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from partner_groups"), sql("select count(*) from mail_settings"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
