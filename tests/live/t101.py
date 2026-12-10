import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state101.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
RATES = [("2026-01-31", 25_500), ("2026-02-28", 25_300)]


def loan(code, opening):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": None, "account": "3411", "currency": "USD", "amount": 200_000, "interest_rate": 6,
         "overdue_rate": None, "start_date": "2025-06-01", "end_date": "2027-06-01", "opening_balance": opening, "repayment_method": "none",
         "term_months": None, "payment_day": None, "accrue_interest": False, "note": None, "is_active": True}
    return call("POST", "/loans", b)["id"]


def tg_lines(vid):
    return sql(f"select string_agg(l.debit_account||'/'||l.credit_account||':'||l.amount_vnd::bigint||':'||coalesce((select code from loan_contracts where id = l.loan_id), '-'), ' ' "
               f"order by l.line_no) from voucher_lines l where l.voucher_id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T101", "name": "Don vi thu danh gia ty gia khe uoc", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", "0011000101", "Vietcombank", "1122", "USD"]]))
    bank = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    # Đầu kỳ: 3411 dư Có 150.000 USD = 3.810 tr (tỷ giá 25.400), chưa chia khế ước; tiền gửi USD tương ứng.
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có", "Loại tiền", "Dư Nợ nguyên tệ", "Dư Có nguyên tệ"],
                                 [["1122", 3_810_000_000, "", "USD", 150_000, ""], ["3411", "", 3_810_000_000, "USD", "", 150_000]]))
    for d, r in RATES:
        call("POST", "/exchange-rates", {"currency": "USD", "rate_date": d, "rate": r})
    a, b = loan("KA", 100_000), loan("KB", 50_000)
    c = loan("KC", 0)
    st.update(a=a, b=b, c=c); save()

    # Tháng 01: đánh giá lại — 1122 lãi 15 tr; 3411 tách: KA 100.000 USD lỗ 10 tr, KB 50.000 USD lỗ 5 tr (số dư đầu kỳ chia theo dư nợ khai trên khế ước).
    pv = call("GET", "/period-end/preview?job=fx&year=2026&month=1")
    check(any("KA, KB" in n for n in pv["notes"]), f"ghi chú: đánh giá riêng từng khế ước KA, KB ({pv['notes']})")
    r1 = call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 1})
    got = tg_lines(r1["voucher_id"])
    check(got == "1122/515:15000000:- 635/3411:10000000:KA 635/3411:5000000:KB", f"TG 01: một dòng mỗi khế ước, mang mã khế ước ({got})")
    desc = sql(f"select description from voucher_lines where voucher_id = {r1['voucher_id']} and loan_id = {a}")
    check(desc.endswith("khế ước KA"), f"diễn giải dòng khế ước ({desc})")
    led = sql(f"select string_agg(account||':'||trim(currency)||':'||coalesce(loan_id::text, '-'), ' ' order by id) from ledger_entries where voucher_id = {r1['voucher_id']} and loan_id is not null")
    check(led.count("3411:USD") == 2 and led.count("635:USD") == 2, f"sổ cái: 3411 / 635 của TG ghi khế ước, loại tiền USD ({led})")
    s = call("GET", f"/loans/{a}/schedule?asOf=2026-01-31")
    check(s["interest_expense"] == 0 and s["book_vnd"] == 2_550_000_000 and s["outstanding_vnd"] == 2_550_000_000 and s["unrealized_fx"] == 0,
          f"KA 31/01: lãi đã ghi chi phí không gồm chênh lệch tỷ giá, ghi sổ 2.550 tr khớp tỷ giá ({s['interest_expense']} {s['book_vnd']} {s['unrealized_fx']})")
    R = {x["code"]: x for x in call("GET", "/reports/loans?from=2026-01-01&to=2026-01-31")}
    check(R["KA"]["opening"] == 2_540_000_000 and R["KA"]["revalued"] == 10_000_000 and R["KA"]["book_closing"] == 2_550_000_000
          and R["KA"]["closing"] == 2_550_000_000 and R["KA"]["fx_diff"] == 0 and R["KA"]["interest"] == 0 and R["KA"]["drawn"] == 0 and R["KA"]["repaid"] == 0,
          f"báo cáo 01: KA đầu kỳ 2.540 tr, đánh giá lại 10 tr, cuối kỳ 2.550 tr ({R['KA']})")
    check(R["KB"]["opening"] == 1_270_000_000 and R["KB"]["revalued"] == 5_000_000 and "(chưa ghi khế ước)" not in R,
          f"KB đầu kỳ 1.270 tr, đánh giá lại 5 tr; không còn phần chưa ghi khế ước ({list(R)})")

    # Tháng 02: KC giải ngân 20.000 USD (25.450), KA trả gốc 10.000 USD (25.350).
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-02-10", "description": "Giai ngan KC", "currency": "USD", "exchange_rate": 25_450, "post": True,
                               "lines": [{"debit_account": "1122", "credit_account": "3411", "amount": 20_000, "loan_id": c}]})
    call("POST", f"/loans/{a}/repay", {"date": "2026-02-20", "principal": 10_000, "interest": 0, "cash_account": "1122", "bank_account_id": bank, "rate": 25_350})
    s = call("GET", f"/loans/{a}/schedule?asOf=2026-02-28")
    check(s["outstanding"] == 90_000 and s["book_vnd"] == 2_296_500_000 and s["outstanding_vnd"] == 2_277_000_000 and s["unrealized_fx"] == -19_500_000,
          f"KA 28/02 trước đánh giá: ghi sổ 2.296,5 tr, quy đổi 2.277 tr, chênh lệch chưa đánh giá −19,5 tr ({s['book_vnd']} {s['unrealized_fx']})")
    R = {x["code"]: x for x in call("GET", "/reports/loans?from=2026-02-01&to=2026-02-28")}
    check(R["KA"]["opening"] == 2_550_000_000 and R["KA"]["repaid"] == 253_500_000 and R["KA"]["revalued"] == 0 and R["KA"]["fx_diff"] == -19_500_000
          and R["KC"]["drawn"] == 509_000_000 and R["KC"]["fx_diff"] == -3_000_000 and R["KB"]["fx_diff"] == -10_000_000 and "(chưa ghi khế ước)" not in R,
          f"báo cáo 02 trước đánh giá: chênh lệch chưa đánh giá KA −19,5 tr, KB −10 tr, KC −3 tr ({R['KA']['fx_diff']} {R['KB']['fx_diff']} {R['KC']['fx_diff']})")
    r2 = call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 2})
    got = tg_lines(r2["voucher_id"])
    check(got == "635/1122:32500000:- 3411/515:19500000:KA 3411/515:10000000:KB 3411/515:3000000:KC",
          f"TG 02: 1122 lỗ 32,5 tr; KA lãi 19,5 tr, KB 10 tr, KC 3 tr ({got})")
    R = {x["code"]: x for x in call("GET", "/reports/loans?from=2026-02-01&to=2026-02-28")}
    check(R["KA"]["revalued"] == -19_500_000 and R["KA"]["book_closing"] == 2_277_000_000 and all(R[k]["fx_diff"] == 0 for k in ("KA", "KB", "KC"))
          and sum(R[k]["revalued"] for k in ("KA", "KB", "KC")) == -32_500_000,
          f"báo cáo 02 sau đánh giá: đánh giá lại −32,5 tr, hết chênh lệch chưa đánh giá ({[R[k]['revalued'] for k in ('KA', 'KB', 'KC')]})")
    gl = sql(f"select sum(credit - debit)::bigint from (select credit, debit from opening_balances where company_id = {cid} and account like '341%' "
             f"union all select credit, debit from ledger_entries where company_id = {cid} and account like '341%') x")
    check(int(gl) == sum(R[k]["closing"] for k in ("KA", "KB", "KC")), f"tổng dư nợ khế ước = số dư TK 341 trên sổ ({gl})")
    # Chạy lại tháng 02 (thay chứng từ cũ) không nhân đôi.
    r2b = call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 2})
    check(tg_lines(r2b["voucher_id"]) == got, "chạy lại đánh giá tháng 02 ra cùng bút toán")
    s = call("GET", f"/loans/{c}/schedule?asOf=2026-02-28")
    check(s["book_vnd"] == 506_000_000 and s["unrealized_fx"] == 0, f"KC 28/02 sau đánh giá: ghi sổ 506 tr ({s['book_vnd']})")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from loan_contracts where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("delete from exchange_rates where currency = 'USD' and rate_date in ('2026-01-31', '2026-02-28')"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
