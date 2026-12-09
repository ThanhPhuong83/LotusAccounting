import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state035.json")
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
    cid = call("POST", "/companies", {"code": "T035", "name": "Don vi thu Tien luong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán"], [["NH01", "0011001234567", "Vietcombank", "1121"]]), True)
    bank = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 100_000_000, ""], ["1121", "", 500_000_000, ""], ["4111", "", "", 600_000_000]]), True)
    call("POST", "/payroll/mappings", {"department": "Xuong", "expense_account": "622", "job_id": None, "deduct_account": "", "deduct_partner_id": None})
    call("POST", "/payroll/mappings", {"department": "VP", "expense_account": "6421", "job_id": None, "deduct_account": "", "deduct_partner_id": None})
    call("POST", "/payroll/batches", {"year": 2026, "month": 11, "lines": [
        pl("Xuong", 10, 100_000_000, 8_000_000, 1_500_000, 1_000_000, 2_000_000, 17_500_000, 3_000_000, 1_000_000, 2_000_000),
        pl("VP", 2, 40_000_000, 3_200_000, 600_000, 400_000, 1_500_000, 7_000_000, 1_200_000, 400_000, 800_000)]})
    call("POST", "/payroll/batches", {"year": 2026, "month": 12, "lines": [pl("Xuong", 10, 50_000_000)]})

    s = call("GET", "/payroll/payments/status?year=2026")
    nov = {x["kind"]: x["due"] for x in [r for r in s["rows"] if r["month"] == 11][0]["items"]}
    print("   phải trả T11:", nov)
    check(nov == {"salary": 121_800_000, "si": 35_700_000, "hi": 6_300_000, "ui": 2_800_000, "union": 2_800_000, "pit": 3_500_000}, "phải trả tháng 11 theo bảng lương")

    def pay(month, items, cash="1121", date="2026-12-05", expect=200):
        return call("POST", "/payroll/payments", {"year": 2026, "month": month, "cash_account": cash, "bank_account_id": bank if cash.startswith("112") else None,
                                                  "date": date, "items": [{"kind": k, "amount": a} for k, a in items]}, expect=expect)
    pay(10, [("salary", 1)], expect=400)
    pay(11, [("bonus", 1)], expect=400)
    pay(11, [("salary", 1), ("salary", 2)], expect=400)
    call("POST", "/payroll/payments", {"year": 2026, "month": 11, "cash_account": "1121", "bank_account_id": None, "date": "2026-12-05", "items": [{"kind": "salary", "amount": 1}]}, expect=400)
    r1 = pay(11, [("salary", 100_000_000)])
    check(r1["voucher_type"] == "BN" and sql(f"select debit_account||'/'||credit_account||' '||amount_vnd::bigint from voucher_lines where voucher_id = {r1['id']}") == "3341/1121 100000000",
          "trả lương 100tr: BN Nợ 3341 / Có 1121")
    pay(11, [("salary", 30_000_000)], expect=400)
    r2 = pay(11, [("salary", 21_800_000)], cash="1111")
    check(r2["voucher_type"] == "PC", "phần còn lại 21,8tr trả tiền mặt: phiếu chi")
    r3 = pay(11, [("si", 35_700_000), ("hi", 6_300_000), ("ui", 2_800_000), ("union", 2_800_000), ("pit", 3_500_000)], date="2026-12-20")
    lines = sql(f"select string_agg(debit_account||' '||amount_vnd::bigint, ',' order by debit_account) from voucher_lines where voucher_id = {r3['id']}")
    print("   nộp BH:", lines)
    check(lines == "3335 3500000,3382 2800000,3383 35700000,3384 6300000,3386 2800000", "một giấy báo nợ nộp BHXH, BHYT, BHTN, KPCĐ, TNCN")
    pay(11, [("pit", 1)], expect=400)

    s = call("GET", "/payroll/payments/status?year=2026")
    left = {r["month"]: {x["kind"]: x["left"] for x in r["items"]} for r in s["rows"]}
    print("   còn lại:", left, "sổ cái:", s["gl_balances"])
    check(all(v == 0 for v in left[11].values()) and left[12]["salary"] == 50_000_000, "T11 hết nợ, T12 còn lương 50tr")
    check(s["gl_balances"].get("salary") == 50_000_000 and all(s["gl_balances"].get(k, 0) == 0 for k in ("si", "hi", "ui", "union", "pit")),
          "số dư sổ cái 3341 = 50tr = còn phải trả, các TK nộp = 0")
    lst = call("GET", "/payroll/payments?year=2026")
    check(len(lst) == 7, "7 dòng thanh toán (2 lần trả lương + 5 khoản nộp)")

    # Huỷ phiếu chi tiền mặt → dòng theo dõi tự mất, còn lại quay về 21,8tr
    call("POST", f"/vouchers/{r2['id']}/unpost")
    s = call("GET", "/payroll/payments/status?year=2026")
    check([x for x in [r for r in s["rows"] if r["month"] == 11][0]["items"] if x["kind"] == "salary"][0]["left"] == 21_800_000, "bỏ ghi sổ phiếu chi: coi như chưa trả")
    call("DELETE", f"/vouchers/{r2['id']}")
    s = call("GET", "/payroll/payments/status?year=2026")
    check([x for x in [r for r in s["rows"] if r["month"] == 11][0]["items"] if x["kind"] == "salary"][0]["left"] == 21_800_000, "xoá phiếu chi: lương T11 còn 21,8tr")

    sm = call("GET", "/reports/payroll-summary?year=2026")
    x = [r for r in sm if r["month"] == 11 and r["department"] == "Xuong"][0]
    check(len(sm) == 3 and x["total_cost"] == 123_500_000 and x["co_insurance"] == 21_500_000 and x["net"] == 87_500_000, "tổng hợp: Xưởng T11 chi phí 123,5tr (lương 100 + DN đóng 23,5)")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from payroll_payments where company_id = {cid}; delete from payroll_batches where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from payroll_batches"), sql("select count(*) from payroll_mappings"), sql("select count(*) from payroll_payments"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
