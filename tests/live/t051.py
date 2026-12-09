import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state051.json")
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

def ln(item, qty, wh, price=None, ol=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None, "order_line_id": ol,
            "source_line_id": None, "source_opening_id": None}


def hd(date, partner, lines, sp=None, order=None, t="HD"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Chung tu", "header_account": "131" if t == "HD" else "331",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp}


def order(kind, date, partner, lines, sp=None, valid=None, src=None, delivery=None):
    return {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": "open",
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10} for i, q, p in lines],
            "currency": "VND", "exchange_rate": 1, "valid_until": valid, "salesperson_id": sp, "source_order_id": src}


def pk(date, debit, credit, amount, desc):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": None, "job_id": None}]}


def pl(dep, n, gross, esi=0, ehi=0, eui=0, pit=0, csi=0, chi=0, cui=0, cun=0):
    return {"department": dep, "headcount": n, "gross": gross, "emp_si": esi, "emp_hi": ehi, "emp_ui": eui, "pit": pit, "other_deduct": 0,
            "co_si": csi, "co_hi": chi, "co_ui": cui, "co_union": cun, "net": None, "emp_union": 0}


if step == "run":
    cid = call("POST", "/companies", {"code": "T051", "name": "Don vi thu du bao luong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 500_000_000, ""], ["4111", "", "", 500_000_000]]), True)
    call("POST", "/payroll/mappings", {"department": "Xuong", "expense_account": "622", "job_id": None, "deduct_account": "", "deduct_partner_id": None})
    call("POST", "/payroll/batches", {"year": 2026, "month": 11, "lines": [
        pl("Xuong", 10, 100_000_000, 8_000_000, 1_500_000, 1_000_000, 2_000_000, 17_500_000, 3_000_000, 1_000_000, 2_000_000)]})
    call("POST", "/payroll/payments", {"year": 2026, "month": 11, "cash_account": "1111", "bank_account_id": None, "date": "2026-12-05",
                                       "items": [{"kind": "salary", "amount": 50_000_000}]})
    cur = call("GET", "/system/settings")
    check(cur["payroll_pay_day"] == 10, "ngày trả lương mặc định 10")
    call("PUT", "/system/settings", {**cur, "payroll_pay_day": 32}, expect=400)
    call("PUT", "/system/settings", {**cur, "payroll_pay_day": 15})
    check(call("GET", "/system/settings")["payroll_pay_day"] == 15, "lưu ngày trả lương 15")

    q = "/reports/cash-forecast?unit=month&count=4&date=2026-12-08&includeOrders=false&includeLoans=false&includeTaxes=false"
    f = call("GET", q)
    pays = [p["pay_out"] for p in f["periods"]]
    print("   lương:", [p["label"] for p in f["periods"]], pays)
    check(pays == [71_500_000, 121_500_000, 121_500_000, 121_500_000],
          "T12: lương T11 còn 37,5 tr (15/12) + BH, KPCĐ 34 tr (31/12); T01–T03: ước tính 87,5 + 34 tr mỗi tháng")
    docs = [(i["date"][:10], i["doc"], i["amount"]) for i in f["items"] if i["kind"] == "pay"]
    for d in docs[:3]: print("  ", d)
    check(docs[0] == ("2026-12-15", "Lương tháng 11/2026 (còn phải trả)", 37_500_000) and "ước tính theo bảng lương 11/2026" in docs[2][1], "diễn giải còn phải trả / ước tính")
    check(f["warnings"] == [], "không có cảnh báo")
    call("POST", "/cash-recurring", {"name": "Lương nhân viên", "direction": "out", "amount": 90_000_000, "frequency": "monthly", "day_of_month": 15,
                                     "start_date": "2026-01-01", "end_date": None, "account": None, "note": None, "is_active": True})
    f = call("GET", q)
    check(any("Lương nhân viên" in w and "tính trùng" in w for w in f["warnings"]), "khoản định kỳ giống tiền lương → cảnh báo tính trùng")
    f = call("GET", q + "&includePayroll=false")
    check(all(p["pay_out"] == 0 for p in f["periods"]) and not f["warnings"], "tắt lương: không tính, không cảnh báo")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from payroll_payments where company_id = {cid}; delete from payroll_batches where company_id = {cid}; delete from vouchers where company_id = {cid};"
                  f" delete from company_settings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from payroll_batches"), sql("select count(*) from company_settings"), sql("select count(*) from cash_recurring"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
