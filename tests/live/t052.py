import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state052.json")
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



def paytax(kind, amount, date, cash="1111", bank=None, desc=None, expect=200):
    return call("POST", "/tax/payments", {"kind": kind, "amount": amount, "date": date, "cash_account": cash, "bank_account_id": bank, "description": desc}, expect=expect)


def status(as_of):
    r = call("GET", f"/tax/payment-status?asOf={as_of}")
    return r, {(x["kind"], x["period"]): x for x in r["rows"]}, {x["kind"]: x for x in r["summary"]}


if step == "run":
    cid = call("POST", "/companies", {"code": "T052", "name": "Don vi thu tien cham nop", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", ""]]), True)
    kh = int(sql(f"select id from partners where company_id = {cid}"))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 500_000_000, ""], ["4111", "", "", 500_000_000]]), True)
    call("POST", "/trade-vouchers", tv("HD", "2026-01-15", kh, [ln(it, 100_000_000, 10)]))
    paytax("vat", 8_000_000, "2026-02-25")
    s, rows, sm = status("2026-03-31")
    est = sm["vat"]["interest"]
    check(est == 33_000, "tiền chậm nộp ước tính GTGT tháng 01: 9.600 + 23.400 = 33.000")

    def late(kind, amount, date="2026-03-31", desc=None, expect=200):
        return call("POST", "/tax/late-interest", {"kind": kind, "amount": amount, "date": date, "description": desc}, expect=expect)
    late("other", 1, expect=400); late("bogus", 1, expect=400); late("vat", 0, expect=400); late("vat", 1.5, expect=400)
    r = late("vat", est)
    check(sql(f"select v.voucher_type||' '||l.debit_account||'/'||l.credit_account||' '||l.amount_vnd::bigint||' '||v.status from vouchers v join voucher_lines l on l.voucher_id = v.id where v.id = {r['id']}")
          == "PK 811/3339 33000 posted", "phiếu kế toán Nợ 811 / Có 3339 33.000, ghi sổ")
    check(sql(f"select description from vouchers where id = {r['id']}") == "Tiền chậm nộp thuế GTGT đến ngày 31/03/2026", "diễn giải mặc định")

    s, rows, sm = status("2026-03-31")
    o = rows[("other", "Ngày 31/03/2026")]
    check((o["amount"], o["unpaid"], o["status"], o["interest"], o["accruing"]) == (33_000, 33_000, "due", 0, 0), "3339: 33.000 chưa nộp, không tính chậm nộp chồng")
    check(sm["other"]["ledger_balance"] == 33_000 and sm["other"]["account"] == "3339", "khớp dư Có 3339")
    s2, rows2, sm2 = status("2026-04-30")
    check(rows2[("other", "Ngày 31/03/2026")]["overdue_days"] == 0 and sm2["other"]["interest"] == 0, "30/04 vẫn không báo quá hạn, không chậm nộp chồng")
    f = call("GET", "/reports/cash-forecast?unit=month&count=1&date=2026-04-01&includeOrders=false&includeLoans=false&includeRecurring=false&includePayroll=false")
    check(any(i["kind"] == "tax" and "tiền chậm nộp" in i["doc"] and i["amount"] == 33_000 for i in f["items"]), "dự báo dòng tiền có khoản tiền chậm nộp phải nộp")
    sg = call("GET", "/tax/cit-adjustments/suggest?year=2026&quarter=1")
    check(any(x["kind"] == "nondeductible" and x["amount"] == 33_000 for x in sg), "gợi ý TNDN: tiền chậm nộp là chi phí không được trừ")
    p = paytax("other", 33_000, "2026-04-05")
    check(sql(f"select l.debit_account||'/'||l.credit_account from voucher_lines l where l.voucher_id = {p['id']}") == "3339/1111", "nộp tiền chậm nộp: Nợ 3339 / Có 1111")
    s3, rows3, sm3 = status("2026-04-30")
    check(rows3[("other", "Ngày 31/03/2026")]["status"] == "paid" and sm3["other"]["unpaid"] == 0 and sm3["other"]["ledger_balance"] == 0, "đã nộp đủ, dư 3339 = 0")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
