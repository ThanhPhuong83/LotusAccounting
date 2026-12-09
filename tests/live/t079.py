import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state079.json")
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



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def loan(code, amount, rate, start, term, method, currency="VND", expect=200, **kw):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": None, "account": "3411", "currency": currency, "amount": amount, "interest_rate": rate,
         "overdue_rate": kw.get("overdue"), "start_date": start, "end_date": kw.get("end"), "opening_balance": 0, "repayment_method": method, "term_months": term,
         "payment_day": kw.get("day"), "accrue_interest": True, "note": None, "is_active": True}
    return call("POST", "/loans", b, expect=expect)


def pk(date, debit, credit, amount, loan_id, currency="VND", rate=1, expect=200):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": date, "description": "Giai ngan", "currency": currency, "exchange_rate": rate, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "loan_id": loan_id}]}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T079", "name": "Don vi thu khe uoc ngoai te", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", "0011000999", "Vietcombank", "1122", "USD"]]))
    bank = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 2_000_000_000, ""], ["4111", "", 2_000_000_000]]))
    call("POST", "/exchange-rates", {"currency": "USD", "rate_date": "2026-02-28", "rate": 25_500})
    call("POST", "/exchange-rates", {"currency": "USD", "rate_date": "2026-03-31", "rate": 25_700})

    # Danh mục: kiểm loại tiền, số lẻ, lãi suất quá hạn.
    loan("XAU1", 10, 5, "2026-02-01", 10, "bullet", currency="XAU", expect=400)
    loan("USDX", 100.555, 5, "2026-02-01", 10, "bullet", currency="USD", expect=400)
    loan("LOW", 1_000_000, 12, "2026-02-01", 10, "bullet", overdue=5, expect=400)
    l1 = loan("L1", 1_200_000_000, 12, "2026-01-15", 12, "equal_principal", day=15)["id"]
    l2 = loan("L2", 100_000, 6, "2026-02-01", 10, "bullet", currency="USD", end="2026-12-01")["id"]
    st["l1"], st["l2"] = l1, l2; save()
    check(float(next(x for x in call("GET", "/loans") if x["id"] == l2)["amount"]) == 100_000, "khế ước USD 100.000")

    pk("2026-01-15", "1111", "3411", 1_200_000_000, l1)
    pk("2026-02-01", "1122", "3411", 100_000, l2, expect=400)                  # khế ước USD ghi chứng từ VND → chặn
    pk("2026-02-01", "1122", "3411", 100_000, l2, currency="USD", rate=25_400)

    s = call("GET", f"/loans/{l1}/schedule?asOf=2026-02-28")
    check(s["overdue_principal"] == 100_000_000 and s["overdue_since"].startswith("2026-02-16") and s["overdue_days"] == 13
          and s["month_interest"] == 11_046_575 and s["month_penalty"] == 213_699 and float(s["loan"]["overdue_rate"]) == 18,
          f"L1 28/02: gốc quá hạn 100 tr từ 16/02 (13 ngày), lãi tháng 11.046.575 + quá hạn 213.699, lãi quá hạn 18% ({s['month_interest']} {s['month_penalty']})")
    s2 = call("GET", f"/loans/{l2}/schedule?asOf=2026-02-28")
    check(s2["outstanding"] == 100_000 and s2["loan"]["currency"] == "USD" and s2["loan"]["decimals"] == 2 and s2["month_interest"] == 460.27
          and s2["rate"] == 25_500 and s2["outstanding_vnd"] == 2_550_000_000, f"L2 28/02: dư nợ 100.000 USD, lãi tháng 460,27 USD, ≈ 2,55 tỷ ({s2['month_interest']})")

    pv = call("GET", "/period-end/preview?job=loan-interest&year=2026&month=2")
    r = call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 2})
    lv = r["voucher_id"]
    got = sql(f"select string_agg(l.debit_account||'/'||l.credit_account||':'||l.amount_vnd::bigint||':L'||(select code from loan_contracts where id = l.loan_id), ' ' order by l.line_no) "
              f"from voucher_lines l where l.voucher_id = {lv}")
    check(got == "635/335:11260274:LL1 635/335:11736885:LL2", f"LV tháng 02: L1 lãi + quá hạn 11.260.274, L2 460,27 USD × 25.500 ({got})")
    tag = sql(f"select trim(currency)||' '||credit_fc from ledger_entries where voucher_id = {lv} and account = '335' and loan_id = {l2}")
    check(tag == "USD 460.27", f"335 của khế ước USD mang nguyên tệ ({tag})")
    check(any("lãi quá hạn" in n for n in r["notes"]) or "quá hạn" in json.dumps(pv, ensure_ascii=False), "ghi chú có lãi quá hạn")

    # Trả nợ khế ước USD bằng 1122 theo tỷ giá chứng từ.
    call("POST", f"/loans/{l2}/repay", {"date": "2026-03-02", "principal": 10_000, "interest": 460.27, "cash_account": "1121", "bank_account_id": bank}, expect=400)
    call("POST", f"/loans/{l2}/repay", {"date": "2026-03-02", "principal": 10_000.123, "interest": 0, "cash_account": "1122", "bank_account_id": bank}, expect=400)
    rp = call("POST", f"/loans/{l2}/repay", {"date": "2026-03-02", "principal": 10_000, "interest": 460.27, "cash_account": "1122", "bank_account_id": bank, "rate": 25_600})
    got = sql(f"select v.voucher_type||' '||trim(v.currency)||' '||v.exchange_rate::int||' '||string_agg(l.debit_account||'/'||l.credit_account||':'||l.amount||'/'||l.amount_vnd::bigint, ' ' order by l.line_no) "
              f"from vouchers v join voucher_lines l on l.voucher_id = v.id where v.id = {rp['id']} group by v.id")
    check(got == "BN USD 25600 3411/1122:10000.00/256000000 335/1122:460.27/11782912", f"giấy báo nợ USD: gốc 10.000, lãi trừ 335 ({got})")
    s2 = call("GET", f"/loans/{l2}/schedule?asOf=2026-03-02")
    check(s2["outstanding"] == 90_000 and s2["accrued_interest"] == 0 and s2["repaid"] == 10_000, "L2 sau trả: còn 90.000 USD, lãi đã trích hết")
    # Trả L1 ngày 05/03: gốc quá hạn + lãi đã trích.
    call("POST", f"/loans/{l1}/repay", {"date": "2026-03-05", "principal": 100_000_000, "interest": 11_260_274, "cash_account": "1111"})
    s = call("GET", f"/loans/{l1}/schedule?asOf=2026-03-14")
    check(s["overdue_principal"] == 0 and s["month_penalty"] == 65_753, f"L1 tháng 03: hết quá hạn, lãi quá hạn 01–04/03 = 65.753 ({s['month_penalty']})")
    s = call("GET", f"/loans/{l1}/schedule?asOf=2026-03-31")
    check(s["overdue_principal"] == 100_000_000 and s["overdue_since"].startswith("2026-03-16") and s["month_penalty"] == 328_767,
          f"31/03: kỳ 2 (hạn 15/03) quá hạn 16 ngày → lãi quá hạn tháng 03 = 20 ngày × 100 tr × 6% / 365 = 328.767 ({s['month_penalty']})")

    # Đánh giá tỷ giá tháng 03: 335 USD đã trả hết → chênh lệch đã thực hiện 46.027; 3411 90.000 USD × 25.700.
    fx = call("GET", "/period-end/preview?job=fx&year=2026&month=3")
    L = [(x["debit"], x["credit"], x["amount"]) for x in fx["lines"]]
    check(("635", "335", 46_027) in L and ("635", "3411", 29_000_000) in L, f"đánh giá tỷ giá: 335 thực hiện 46.027, 3411 lỗ 29 tr ({L})")

    rep = call("GET", "/reports/loans?from=2026-03-01&to=2026-03-31")
    R = {x["code"]: x for x in rep}
    check(R["L2"]["currency"] == "USD" and R["L2"]["closing_fc"] == 90_000 and R["L2"]["closing"] == 2_313_000_000 and R["L2"]["fx_diff"] == 29_000_000
          and R["L2"]["repaid_fc"] == 10_000, f"báo cáo tiền vay: L2 90.000 USD = 2.313 tr, chênh lệch tỷ giá 29 tr ({R['L2']['closing']} {R['L2']['fx_diff']})")
    check(R["L1"]["closing"] == 1_100_000_000 and R["L1"]["closing_fc"] is None and R["L1"]["fx_diff"] == 0, "L1 VND như cũ")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from loan_contracts where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("delete from exchange_rates where currency = 'USD' and rate_date in ('2026-02-28', '2026-03-31')"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
