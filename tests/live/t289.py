import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: bảng kê chứng từ lọc theo mã thống kê (gồm mã con) / khế ước / "không có", bù trừ và đề xuất thanh toán theo TK con của 131 / 331.
# Chạy: python -I tests/live/t289.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state289.json")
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


if step == "run":
    cid = call("POST", "/companies", {"code": "T289", "name": "Don vi thu bang ke", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    it = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 0, "is_active": True, "cost_method": "average"})["id"]
    p = call("POST", "/partners", {"code": "VL", "name": "Vang lai", "is_customer": True, "is_supplier": True, "is_active": True, "payment_terms_days": 0})["id"]

    def doc(t, date, amount, cur="VND", rate=1, acc=None, partner=None):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner or p, "partner_name": None,
                    "partner_address": None, "contact_person": None, "description": t, "header_account": acc or {"HD": "131", "MH": "331"}[t], "invoice_series": None, "invoice_no": None,
                    "invoice_date": None, "due_date": date, "order_id": None, "attachments_count": 0, "post": True, "currency": cur, "exchange_rate": rate,
                    "lines": [{"item_id": it, "warehouse_id": None, "quantity": 1, "unit_price": amount, "vat_rate": None, "account": "6427" if t == "MH" else None}]})["id"]

    def voucher(t, date, lines, expect=200, vid=None, **kw):
        return call("PUT" if vid else "POST", f"/vouchers/{vid}" if vid else "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": None, "partner_id": None,
                    "description": t, "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True, "lines": lines, **kw}, expect=expect)


    reg = lambda **k: call("GET", "/reports/voucher-register?from=2026-01-01&to=2026-12-31&" + "&".join(f"{a}={b}" for a, b in k.items()))
    tot = lambda rows: sum(int(x["debit"]) for x in rows)

    voucher("PK", "2026-01-02", [{"debit_account": "1111", "credit_account": "4111", "amount": 500_000_000}])
    # ---- Mã thống kê cha / con, vụ việc
    a = call("POST", "/stat-codes", {"code": "BP", "name": "Bo phan", "is_active": True})["id"]
    b = call("POST", "/stat-codes", {"code": "BP1", "name": "Bo phan 1", "parent_id": a, "is_active": True})["id"]
    j = call("POST", "/jobs", {"code": "DA", "name": "Du an", "is_active": True})["id"]
    voucher("PK", "2026-02-01", [{"debit_account": "6427", "credit_account": "3388", "amount": 1_000_000, "stat_code_id": a, "job_id": j},
                                 {"debit_account": "6427", "credit_account": "3388", "amount": 2_000_000, "stat_code_id": b},
                                 {"debit_account": "6427", "credit_account": "3388", "amount": 4_000_000}])
    check(tot(reg(account=6427)) == 7_000_000, "không lọc: 7tr")
    check(tot(reg(account=6427, stat=f"g{a}")) == 3_000_000, "mã cha gồm mã con: 3tr")
    check(tot(reg(account=6427, stat=a)) == 1_000_000, "chỉ mã cha: 1tr")
    check(tot(reg(account=6427, stat=b)) == 2_000_000, "mã con: 2tr")
    check(tot(reg(account=6427, stat=0)) == 4_000_000, "không mã thống kê: 4tr")
    check(tot(reg(account=6427, jobId=j)) == 1_000_000 and tot(reg(account=6427, jobId=0)) == 6_000_000, "vụ việc 1tr, không vụ việc 6tr")
    check(tot(reg(account=6427, partnerId=0)) == 7_000_000 and reg(account=6427, partnerId=p) == [], "không đối tượng: 7tr")
    tree = {r["key"]: r["debit"] for r in call("GET", "/reports/account-summary?account=6427&groupBy=stat&tree=true&from=2026-01-01&to=2026-12-31")}
    check(all(tot(reg(account=6427, stat=k if k is not None else 0)) == int(v) for k, v in tree.items()), f"mở từ dòng nào cũng khớp tổng của dòng ({tree})")
    req = urllib.request.Request(B + "/reports/voucher-register?from=2026-01-01&to=2026-12-31&stat=abc", headers=H)
    try:
        urllib.request.urlopen(req); check(False, "mã sai phải báo lỗi")
    except urllib.error.HTTPError as e:
        check(e.code == 400, "mã thống kê sai → 400")

    # ---- Khế ước
    ku = call("POST", "/loans", {"code": "KU1", "contract_no": "HD1", "lender_id": p, "account": "3411", "currency": "VND", "amount": 50_000_000, "interest_rate": 8.5, "start_date": "2026-03-01",
                                 "end_date": "2027-03-01", "is_active": True, "accrue_interest": True, "repayment_method": "none"})["id"]
    voucher("PK", "2026-03-01", [{"debit_account": "1111", "credit_account": "3411", "amount": 50_000_000, "partner_id": p, "loan_id": ku}])
    voucher("PK", "2026-03-02", [{"debit_account": "1111", "credit_account": "3411", "amount": 5_000_000, "partner_id": p}])
    cr = lambda rows: sum(int(x["credit"]) for x in rows)
    check(cr(reg(account=3411, loanId=ku)) == 50_000_000 and cr(reg(account=3411, loanId=0)) == 5_000_000, "lọc theo khế ước 50tr, chưa ghi khế ước 5tr")
    ch = call("POST", "/lendings", {"code": "CV1", "contract_no": "CV1", "lender_id": p, "account": "1283", "currency": "VND", "amount": 10_000_000, "interest_rate": 6.25, "start_date": "2026-03-01",
                                    "end_date": "2027-03-01", "is_active": True, "accrue_interest": True, "repayment_method": "none"}, expect=(200, 400))

    # ---- TK con của 131 / 331
    for c, par, n, na in (("1311", "131", "Phai thu A", "B"), ("1312", "131", "Phai thu B", "B"), ("3311", "331", "Phai tra A", "B"), ("3312", "331", "Phai tra B", "B")):
        call("POST", "/accounts", {"code": c, "name": n, "parent_code": par, "nature": na, "track_partner": True, "is_active": True})
    doc("HD", "2026-04-01", 9_000_000, acc="1312"); doc("MH", "2026-04-01", 4_000_000, acc="3312"); doc("MH", "2026-04-01", 1_000_000, acc="3311")
    c = call("GET", "/ar/offset/candidates?arAccount=1312&apAccount=3312")
    check(len(c) == 1 and c[0]["max"] == 4_000_000, "bù trừ theo TK con 1312 / 3312: tối đa 4tr")
    check(call("GET", "/ar/offset/candidates?arAccount=1311&apAccount=3311") == [], "1311 không dư → không có đối tượng")
    call("POST", "/ar/offset", {"date": "2026-04-02", "partner_id": p, "amount": 1_000_000, "ar_account": "131", "ap_account": "331", "description": None}, expect=400)
    call("POST", "/ar/offset", {"date": "2026-04-02", "partner_id": p, "amount": 1_000_000, "ar_account": "1312", "ap_account": "3312", "description": None})
    check(sql(f"select sum(debit)::bigint from ledger_entries where company_id = {cid} and account = '3312'") == "1000000", "phiếu bù trừ ghi Nợ 3312")
    due = call("GET", "/ap/due-invoices?dueBy=2026-12-31&account=3312")
    check([int(x["remaining"]) for x in due["rows"]] == [3_000_000], "đề xuất thanh toán theo 3312: còn 3tr")
    d = due["rows"][0]
    call("POST", "/ap/pay-batch", {"account": "3312", "cash_account": "1111", "bank_account_id": None, "date": "2026-04-03", "description": None,
                                   "items": [{"partner_id": p, "invoice_voucher_id": d["voucher_id"], "opening_invoice_id": None, "amount": 1_000_000}]})
    check([int(x["remaining"]) for x in call("GET", "/ap/due-invoices?dueBy=2026-12-31&account=3312")["rows"]] == [2_000_000], "trả 1tr vào TK 3312")
    for c, n in (("1411", "Tam ung A"), ("1412", "Tam ung B")):
        call("POST", "/accounts", {"code": c, "name": n, "parent_code": "141", "nature": "D", "track_partner": True, "is_active": True})
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from loan_contracts where company_id = {cid}; "
                  f"delete from stat_codes where company_id = {cid} and parent_id is not null; delete from stat_codes where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
