import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (121): khế ước cho vay — danh mục riêng (TK 128x / 228x), giải ngân gắn khế ước, trích lãi dự thu cuối tháng Nợ 1388 / Có 515, thu nợ (Có 1283, 1388, 515),
# lịch thu nợ, báo cáo tổng hợp khế ước cho vay; không lẫn vào khế ước vay. Chạy: python -I tests/live/t167.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state167.json")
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




def pk(date, debit, credit, amount, desc, loan_id=None, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None, "partner_address": None,
            "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0,
            "post": True, "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None,
                                     "loan_id": loan_id}]}


def lend(code, amount, rate, start, end, account="1283", expect=200, partner=None, **kw):
    b = {"code": code, "contract_no": f"HDCV-{code}", "lender_id": partner, "account": account, "currency": "VND", "amount": amount, "interest_rate": rate,
         "start_date": start, "end_date": end, "opening_balance": 0, "repayment_method": kw.get("method", "none"), "term_months": kw.get("term"), "payment_day": None,
         "accrue_interest": True, "note": None, "is_active": True}
    return call("POST", "/lendings", b, expect=expect)


def lines_of(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' L'||coalesce(loan_id::text,'-')||' P'||coalesce(partner_id::text,'-'), ', ' order by line_no) "
               f"from voucher_lines where voucher_id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T167", "name": "Don vi thu khe uoc cho vay", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["CTY-B", "Cong ty vay B", "x"]]))
    b = int(sql(f"select id from partners where company_id = {cid} and code = 'CTY-B'"))
    lend("CV1", 1, 12, "2026-01-01", "2026-12-31", account="3411", expect=400)              # khế ước cho vay không dùng TK vay
    l1 = lend("CV1", 100_000_000, 12, "2026-01-01", "2026-12-31", partner=b)["id"]
    check([x["code"] for x in call("GET", "/lendings")] == ["CV1"] and all(x["code"] != "CV1" for x in call("GET", "/loans")), "danh mục cho vay riêng, không lẫn khế ước vay")
    check(sql(f"select direction||'|'||account from loan_contracts where id = {l1}") == "lend|1283", "khế ước cho vay: chiều lend, TK 1283")
    call("POST", "/vouchers", pk("2026-01-01", "1121", "4111", 500_000_000, "Gop von"))
    g = call("POST", "/vouchers", pk("2026-01-01", "1283", "1121", 100_000_000, "Giai ngan cho vay CV1", loan_id=l1, partner=b))["id"]
    check(sql(f"select string_agg(account||':'||coalesce(loan_id::text,'-'), ',' order by account) from ledger_entries where voucher_id = {g}") == f"1121:-,1283:{l1}",
          "giải ngân: sổ cái TK 1283 ghi khế ước, TK tiền không")
    pv = call("GET", "/period-end/preview?job=loan-interest&year=2026&month=1")
    check([(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]] == [("1388", "515", 1_019_178)], f"trích lãi dự thu T1: 100tr × 12% × 31 / 365 = 1.019.178 ({pv['lines']})")
    r = call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 1})
    check(lines_of(r["voucher_id"]) == f"1388/515 1019178 L{l1} P{b}", "chứng từ LV: Nợ 1388 (bên vay B) / Có 515, gắn khế ước")
    # Thu nợ: 30tr gốc + 1,5tr lãi → Có 1283, Có 1388 phần đã trích, Có 515 phần còn lại.
    c = call("POST", f"/loans/{l1}/repay", {"date": "2026-02-10", "principal": 30_000_000, "interest": 1_500_000, "cash_account": "1111"})
    check(c["voucher_type"] == "PT" and c["from_accrued"] == 1_019_178, f"thu nợ lập phiếu thu, lãi trừ vào dự thu 1.019.178 ({c})")
    got = sql(f"select string_agg(account||' '||n::bigint, ', ' order by account) from (select account, sum(debit - credit) n from ledger_entries where voucher_id = {c['id']} group by 1) x")
    check(got == "1111 31500000, 1283 -30000000, 1388 -1019178, 515 -480822", f"bút toán thu nợ ({got})")
    call("POST", f"/loans/{l1}/repay", {"date": "2026-02-10", "principal": 80_000_000, "interest": 0, "cash_account": "1111"}, expect=400)   # vượt dư nợ 70tr
    sc = call("GET", f"/loans/{l1}/schedule?asOf=2026-02-28")
    check(sc["outstanding"] == 70_000_000 and sc["drawn"] == 100_000_000 and sc["repaid"] == 30_000_000 and sc["interest_expense"] == 1_500_000,
          f"lịch thu nợ: dư nợ 70tr, lãi ghi nhận 1,5tr ({sc['outstanding']}, {sc['interest_expense']})")
    # Báo cáo tổng hợp khế ước cho vay.
    rep = call("GET", "/reports/lendings?from=2026-01-01&to=2026-02-28")
    x = rep[0]
    check((x["opening"], x["disbursed"], x["collected"], x["closing"], x["interest_income"], x["interest_received"], x["interest_receivable"])
          == (0, 100_000_000, 30_000_000, 70_000_000, 1_500_000, 1_500_000, 0), f"tổng hợp cho vay ({x})")
    rep2 = call("GET", "/reports/lendings?from=2026-02-01&to=2026-02-28")[0]
    check((rep2["opening"], rep2["disbursed"], rep2["collected"], rep2["interest_income"]) == (100_000_000, 0, 30_000_000, 480_822), f"tháng 2 ({rep2})")
    check(call("GET", "/reports/loans?from=2026-01-01&to=2026-02-28") == [] or all(r.get("code") != "CV1" for r in (call("GET", "/reports/loans?from=2026-01-01&to=2026-02-28").get("rows", []) if isinstance(call("GET", "/reports/loans?from=2026-01-01&to=2026-02-28"), dict) else call("GET", "/reports/loans?from=2026-01-01&to=2026-02-28"))),
          "báo cáo tiền vay không có khế ước cho vay")
    pv2 = call("GET", "/period-end/preview?job=loan-interest&year=2026&month=2")
    check([(l["debit"], l["credit"], l["amount"]) for l in pv2["lines"]] == [("1388", "515", 252_329)] and "đã ghi doanh thu 480.822" in " ".join(pv2["notes"]),
          f"trích T2: lãi tháng (100tr 9 ngày + 70tr 19 ngày) × 12% / 365 = 733.151 − đã ghi 515 trong tháng 480.822 = 252.329 ({pv2['notes']})")
    call("POST", "/vouchers", pk("2026-02-15", "1111", "3411", 1_000_000, "Sai chieu", loan_id=l1), expect=400)      # khế ước cho vay trên dòng 341
    fc = call("GET", "/reports/cash-forecast?unit=month&count=3")
    li = [i for i in fc["items"] if i["kind"] == "lend"]
    check(len(li) == 1 and "CV1" in li[0]["doc"] and li[0]["amount"] >= 70_000_000 and sum(x["lend_in"] for x in fc["periods"]) == li[0]["amount"],
          f"dự báo dòng tiền: thu nợ cho vay CV1 (gốc 70tr + lãi) là khoản thu ({li})")
    # Khế ước cho vay USD: đánh giá tỷ giá cuối tháng tách riêng khế ước (dòng TK 1283 mang mã khế ước).
    check(sql("select count(*) from exchange_rates where currency = 'USD' and rate_date in ('2026-10-01', '2026-10-31')") == "0", "tháng 10/2026 chưa có tỷ giá USD")
    st["rates"] = True; save()
    for dte, rt in (("2026-10-01", 25_000), ("2026-10-31", 25_500)):
        call("POST", "/exchange-rates", {"currency": "USD", "rate_date": dte, "rate": rt})
    l2 = call("POST", "/lendings", {"code": "CV2", "contract_no": "HDCV-CV2", "lender_id": b, "account": "1283", "currency": "USD", "amount": 10_000, "interest_rate": 0,
                                    "start_date": "2026-10-01", "end_date": "2027-09-30", "opening_balance": 0, "repayment_method": "none", "term_months": None,
                                    "payment_day": None, "accrue_interest": False, "note": None, "is_active": True})["id"]
    def usd(debit, credit, amount, loan=None):
        return {"voucher_type": "PK", "voucher_date": "2026-10-01", "description": "USD", "currency": "USD", "exchange_rate": 25_000, "post": True,
                "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "x", "partner_id": None, "loan_id": loan}]}
    call("POST", "/vouchers", usd("1122", "4111", 20_000))
    call("POST", "/vouchers", usd("1283", "1122", 10_000, l2))
    fx = call("GET", "/period-end/preview?job=fx&year=2026&month=10")
    lend_lines = [l for l in fx["lines"] if "1283" in (l["debit"], l["credit"])]
    check(len(lend_lines) == 1 and lend_lines[0]["loan_id"] == l2 and lend_lines[0]["amount"] == 5_000_000,
          f"đánh giá tỷ giá 31/10: 10.000 USD × (25.500 − 25.000) = 5tr trên 1283, gắn khế ước CV2 ({lend_lines})")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from loan_contracts where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("rates"):
        sql("delete from exchange_rates where currency = 'USD' and rate_date in ('2026-10-01', '2026-10-31')")
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"),
          sql("select count(*) from exchange_rates where currency = 'USD'"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
