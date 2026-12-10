import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state045.json")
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


def ln(item, price, vat):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 1, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def tv(t, date, partner, lines):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban hang", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


def pkvat(date, amount, base, desc, partner):
    v = pk(date, "131", "33311", amount, desc, partner)
    v["lines"][0]["vat_rate"] = 8
    v["lines"][0]["vat_base"] = base
    return v



def loan(code, amount, rate, start, term, method, accrue=True, end=None, expect=200, **kw):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": kw.get("lender"), "account": "3411", "currency": "VND", "amount": amount,
         "interest_rate": rate, "start_date": start, "end_date": end, "opening_balance": 0, "repayment_method": method, "term_months": term,
         "payment_day": kw.get("day"), "accrue_interest": accrue, "note": None, "is_active": True}
    return call("POST", "/loans", b, expect=expect)


def pkl(date, debit, credit, amount, desc, loan_id):
    v = pk(date, debit, credit, amount, desc)
    v["lines"][0]["loan_id"] = loan_id
    return v


def lines_of(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' L'||coalesce(loan_id::text,'-'), ', ' order by line_no) from voucher_lines where voucher_id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T045", "name": "Don vi thu khe uoc vay", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["NH01", "Ngan hang A", "", "x", ""]]), True)
    nh = int(sql(f"select id from partners where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 900_000_000, ""], ["4111", "", "", 900_000_000]]), True)

    loan("BAD", 1, 1, "2026-01-01", 12, "bogus", expect=400)
    loan("BAD", 1, 1, "2026-01-01", 0, "bullet", expect=400)
    k1 = loan("K1", 120_000_000, 12, "2026-01-15", 12, "equal_principal", end="2027-01-15", lender=nh)["id"]
    k2 = loan("K2", 50_000_000, 10, "2026-01-20", 6, "bullet", accrue=False)["id"]
    lst = {x["code"]: x for x in call("GET", "/loans")}
    check((lst["K1"]["repayment_method"], lst["K1"]["term_months"], lst["K1"]["accrue_interest"], lst["K2"]["accrue_interest"]) == ("equal_principal", 12, True, False),
          "danh mục khế ước lưu cách trả, số tháng, trích lãi")
    call("POST", "/vouchers", pkl("2026-01-15", "1111", "3411", 120_000_000, "Giai ngan K1", k1))
    call("POST", "/vouchers", pkl("2026-01-20", "1111", "3411", 50_000_000, "Giai ngan K2", k2))

    pv = call("GET", "/period-end/preview?job=loan-interest&year=2026&month=1")
    print("   T1:", [(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]], pv["notes"])
    check([(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]] == [("635", "335", 670_685)], "lãi T1 K1: 120 tr × 12% × 17 ngày / 365 = 670.685; K2 không trích")
    r = call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 1})
    check(sql(f"select voucher_type||' '||to_char(voucher_date,'DD/MM') from vouchers where id = {r['voucher_id']}") == "LV 31/01" and lines_of(r["voucher_id"]) == f"635/335 670685 L{k1}",
          "chứng từ LV 31/01 Nợ 635 / Có 335 gắn khế ước K1")
    check(sql(f"select count(*) from ledger_entries where voucher_id = {r['voucher_id']} and loan_id = {k1}") == "2", "sổ cái 635 và 335 đều ghi khế ước")
    call("DELETE", f"/vouchers/{r['voucher_id']}", expect=400)

    call("POST", f"/loans/{k1}/repay", {"date": "2026-02-15", "principal": 0, "interest": 0, "cash_account": "1111"}, expect=400)
    call("POST", f"/loans/{k1}/repay", {"date": "2026-02-15", "principal": 200_000_000, "interest": 0, "cash_account": "1111"}, expect=400)
    call("POST", f"/loans/{k1}/repay", {"date": "2026-02-15", "principal": 1.5, "interest": 0, "cash_account": "1111"}, expect=400)
    call("POST", f"/loans/{k1}/repay", {"date": "2026-02-15", "principal": 1, "interest": 0, "cash_account": "331"}, expect=400)
    rp = call("POST", f"/loans/{k1}/repay", {"date": "2026-02-15", "principal": 10_000_000, "interest": 1_223_014, "cash_account": "1111"})
    check((rp["voucher_type"], rp["from_accrued"], rp["to_expense"]) == ("PC", 670_685, 552_329), "trả kỳ 1: lãi 1.223.014 = 670.685 trừ lãi đã trích + 552.329 vào chi phí")
    check(lines_of(rp["id"]) == f"3411/1111 10000000 L{k1}, 335/1111 670685 L{k1}, 635/1111 552329 L{k1}", "phiếu chi: Nợ 3411 / 335 / 635 — Có 1111, đều gắn K1")

    pv2 = call("GET", "/period-end/preview?job=loan-interest&year=2026&month=2")
    print("   T2:", [(l["debit"], l["credit"], l["amount"]) for l in pv2["lines"]], pv2["notes"])
    check([l["amount"] for l in pv2["lines"]] == [506_301] and any("đã ghi chi phí 552.329" in n for n in pv2["notes"]),
          "lãi T2 = 14 ngày × 120 tr + 14 ngày × 110 tr = 1.058.630 − đã ghi 552.329 = 506.301")
    r2 = call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 2})
    st2 = {j["job"]: j for j in call("GET", "/period-end/status?year=2026&month=2")["jobs"]}
    check("loan-interest" in st2 and st2["loan-interest"]["run"]["amount"] == 506_301 and not st2["loan-interest"]["stale"], "màn cuối kỳ: bước Trích lãi vay đã chạy, không lệch")
    call("POST", "/period-end/undo", {"job": "loan-interest", "year": 2026, "month": 2})
    r2b = call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 2})
    check(sql(f"select amount_vnd::bigint from voucher_lines where voucher_id = {r2b['voucher_id']}") == "506301", "huỷ rồi chạy lại: cùng số")

    s = call("GET", f"/loans/{k1}/schedule?asOf=2026-03-20")
    rows = s["rows"]
    print("   lịch:", [(x["seq"], x["due_date"][:10], x["principal"], x["interest"], x["status"]) for x in rows[:4]])
    check(len(rows) == 12 and rows[0]["interest"] == 1_223_014 and rows[1]["interest"] == 1_012_603 and s["plan_total"]["principal"] == 120e6, "lịch 12 kỳ gốc 10 tr, lãi theo ngày thực tế")
    check([x["status"] for x in rows[:4]] == ["paid", "overdue", "upcoming", "upcoming"], "kỳ 1 đã trả, kỳ 2 (15/03) quá hạn, kỳ 3 chưa đến")
    check((s["outstanding"], s["repaid"], s["overdue_principal"], s["accrued_interest"], s["month_interest"]) == (110e6, 10e6, 10e6, 506_301, 723_288),
          "dư nợ 110 tr, gốc quá hạn 10 tr, lãi đã trích chưa trả 506.301, lãi tạm tính 1–20/3 723.288")
    check(s["next"]["seq"] == 3 and s["next"]["principal"] == 10e6, "kỳ trả tới: kỳ 3")
    # Từ 075: thêm cảnh báo tiền lãi kỳ 2 (hạn 15/03) chưa trả.
    check(len(s["warnings"]) == 2 and "Gốc quá hạn" in s["warnings"][0] and "Tiền lãi đến hạn theo lịch chưa trả" in s["warnings"][1],
          "cảnh báo gốc quá hạn + tiền lãi đến hạn chưa trả (đáo hạn khớp lịch)")
    s2 = call("GET", f"/loans/{k2}/schedule?asOf=2026-03-20")
    check([x["principal"] for x in s2["rows"]] == [0, 0, 0, 0, 0, 50e6] and s2["overdue_principal"] == 0 and s2["accrued_interest"] == 0, "K2 trả gốc cuối kỳ, không trích lãi")
    check(any("đáo hạn" not in w for w in s2["warnings"]) or s2["warnings"] == [], "K2 không cảnh báo")
    call("GET", "/loans/999999/schedule", expect=404)
    rep = {x["code"]: x for x in call("GET", "/reports/loans?from=2026-01-01&to=2026-03-31")}
    check(rep["K1"]["interest"] == 670_685 + 552_329 + 506_301 and rep["K1"]["closing"] == 110e6, "báo cáo tiền vay: lãi K1 = tổng đã ghi 635, dư cuối 110 tr")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from loan_contracts"), sql("select count(*) from period_jobs"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
