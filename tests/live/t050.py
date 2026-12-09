import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state050.json")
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




def rows_put(lid, rows, expect=200):
    return call("PUT", f"/loans/{lid}/schedule-rows", {"rows": [{"due_date": d, "principal": p, "interest": i, "note": n} for d, p, i, n in rows]}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T050", "name": "Don vi thu lich ngan hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 200_000_000, ""], ["4111", "", "", 200_000_000]]), True)
    k = loan("K1", 100_000_000, 12, "2026-01-25", 3, "none", accrue=False, end="2026-04-25")["id"]
    call("POST", "/vouchers", pkl("2026-01-25", "1111", "3411", 100_000_000, "Giai ngan K1", k))

    g = call("GET", f"/loans/{k}/schedule-rows")
    check(g["rows"] == [] and len(g["generated"]) == 3 and g["formula"] == "equal_principal" and g["generated"][0]["principal"] == 33_333_333, "chưa có lịch ngân hàng; công thức gốc đều gợi ý 3 kỳ")
    g2 = call("GET", f"/loans/{k}/schedule-rows?formula=bullet")
    check([x["principal"] for x in g2["generated"]] == [0, 0, 100e6], "gợi ý theo cách trả gốc cuối kỳ")
    rows_put(k, [("2026-03-25", 30e6, 1e6, None), ("2026-02-25", 40e6, 1e6, None)], expect=400)
    rows_put(k, [("2026-02-25", 30_000_000.5, 1e6, None)], expect=400)
    rows_put(k, [("2026-02-25", 0, 0, None)], expect=400)
    r = rows_put(k, [("2026-02-25", 30_000_000, 1_000_000, "Ky 1"), ("2026-03-25", 40_000_000, 800_000, None), ("2026-04-25", 30_000_000, 400_000, "Tat toan")])
    check((r["rows"], r["repayment_method"]) == (3, "custom"), "lưu 3 kỳ → cách trả nợ: theo lịch ngân hàng")
    lc = next(x for x in call("GET", "/loans") if x["code"] == "K1")
    check((lc["repayment_method"], lc["term_months"]) == ("custom", 3), "danh mục khế ước: custom, 3 kỳ")

    s = call("GET", f"/loans/{k}/schedule?asOf=2026-03-01")
    print("   lịch:", [(x["seq"], x["due_date"][:10], x["principal"], x["interest"], x["status"]) for x in s["rows"]])
    check([(x["principal"], x["interest"]) for x in s["rows"]] == [(30e6, 1e6), (40e6, 800_000), (30e6, 400_000)], "lịch theo đúng số ngân hàng")
    check([x["status"] for x in s["rows"]] == ["overdue", "upcoming", "upcoming"] and s["overdue_principal"] == 30e6 and s["warnings"][0].startswith("Gốc quá hạn"),
          "01/03: kỳ 1 (25/02) quá hạn 30 tr")
    check(not any("khác số tiền vay" in w for w in s["warnings"]), "tổng gốc 100 tr = số vay: không cảnh báo")
    call("POST", f"/loans/{k}/repay", {"date": "2026-03-02", "principal": 30_000_000, "interest": 1_000_000, "cash_account": "1111"})
    s = call("GET", f"/loans/{k}/schedule?asOf=2026-03-05")
    check([x["status"] for x in s["rows"]] == ["paid", "upcoming", "upcoming"] and s["next"]["seq"] == 2 and s["next"]["principal"] == 40e6, "trả kỳ 1 → kỳ tới là kỳ 2")
    f = call("GET", "/reports/cash-forecast?unit=month&count=2&date=2026-03-05&includeOrders=false&includeTaxes=false&includeRecurring=false")
    check([p["loan_out"] for p in f["periods"]] == [40_800_000, 30_400_000], "dự báo dòng tiền dùng lịch ngân hàng: T03 40,8 tr, T04 30,4 tr")

    rows_put(k, [("2026-02-25", 30_000_000, 1_000_000, None), ("2026-03-25", 30_000_000, 800_000, None), ("2026-04-25", 30_000_000, 400_000, None)])
    s = call("GET", f"/loans/{k}/schedule?asOf=2026-03-05")
    check(any("khác số tiền vay" in w and "90.000.000" in w for w in s["warnings"]), "tổng gốc 90 tr ≠ số vay 100 tr → cảnh báo")
    rows_put(k, [])
    s = call("GET", f"/loans/{k}/schedule?asOf=2026-03-05")
    check(s["loan"]["repayment_method"] == "none" and s["rows"] == [] and "chưa khai cách trả nợ" in s["warnings"][0], "bỏ lịch ngân hàng → về chưa khai")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'loan-schedule'") == "3", "nhật ký 3 lần lưu lịch")
    call("PUT", f"/loans/{k}", {**lc, "repayment_method": "custom"})
    check(call("GET", f"/loans/{k}/schedule?asOf=2026-03-05")["warnings"][0].startswith("Chưa nhập lịch trả nợ theo ngân hàng"), "chọn custom ở danh mục khi chưa nhập lịch → nhắc nhập")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from loan_contracts"), sql("select count(*) from loan_schedule_rows"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
