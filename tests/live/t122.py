import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhắc khoản khách trả trước (dư Có 131) quá hạn giao hàng / xuất hoá đơn — việc cần làm, chi tiết tuổi nợ, đặt hạn riêng,
# tham số số ngày riêng cho khách (không đổi hạn trả trước nhà cung cấp).
B = "http://localhost:5190/api"
H = {}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state122.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200):
    headers = dict(H)
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    out = json.loads(txt) if txt and txt[0] in "[{" else txt
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {str(out)[:300] if not ok else ''}")
    if not ok:
        save(); sys.exit(1)
    return out


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def pk(date, debit, credit, amount, desc, t="PK", bank=None):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc,
                                                 "partner_id": None, "job_id": None}]})["id"]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T122", "name": "Don vi thu khach tra truoc", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    pid = call("POST", "/partners", {"code": "KH1", "name": "Khach tra truoc", "is_customer": True, "is_supplier": False})["id"]
    # Khách trả trước 50 tr ngày 01/10 (quá 30 ngày mặc định), 20 tr ngày 05/12 (chưa quá hạn).
    def pt(date, amount):
        return call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": pid,
                                          "partner_name": None, "partner_address": None, "contact_person": None, "description": "Khach tra truoc",
                                          "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": "1111", "attachments_count": 0,
                                          "post": True, "lines": [{"debit_account": "1111", "credit_account": "131", "amount": amount, "description": "x",
                                                                   "partner_id": pid, "job_id": None}]})["id"]
    v1 = pt("2026-10-01", 50_000_000)
    pt("2026-12-05", 20_000_000)

    def todo():
        return next((t for t in call("GET", "/todo")["items"] if t["key"] == "customer-prepay-overdue"), None)

    t = todo()
    check(t is not None and t["amount"] == 50_000_000 and t["route"] == "ar/aging", f"việc cần làm: khách trả trước quá hạn 50 tr ({t and t['title']})")
    a = call("GET", f"/reports/debt-aging?account=131&date=2026-12-10&partnerId={pid}")
    pre = {p["doc_no"]: p for p in a["prepaid"]}
    print("   nhận trước:", [(p["doc_no"], p["amount"], p["due_date"][:10], p["days_overdue"]) for p in a["prepaid"]])
    check(a["prepay_days"] == 30 and len(pre) == 2 and sum(p["amount"] for p in a["prepaid"]) == 70_000_000,
          "tuổi nợ 131: chi tiết 2 khoản nhận trước, hạn mặc định ngày thu + 30")
    # Đặt hạn riêng cho khoản 01/10 → hết việc cần làm.
    call("POST", "/ap/prepayment-due", {"voucher_id": v1, "due_date": "2026-12-31"})
    check(todo() is None, "đặt hạn giao hàng 31/12 cho khoản 01/10: hết nhắc")
    call("POST", "/ap/prepayment-due", {"voucher_id": v1, "due_date": None})
    # Tham số riêng cho khách: 90 ngày → khoản 01/10 (70 ngày) chưa quá hạn; hạn NCC không đổi.
    s = call("GET", "/system/settings")
    check(s["customer_prepay_days"] == 30, "mặc định 30 ngày")
    s["customer_prepay_days"] = 90
    call("PUT", "/system/settings", s)
    check(todo() is None and call("GET", f"/reports/debt-aging?account=131&date=2026-12-10&partnerId={pid}")["prepay_days"] == 90,
          "hạn khách trả trước 90 ngày: chưa quá hạn")
    check(call("GET", "/reports/debt-aging?account=331&date=2026-12-10")["prepay_days"] == 30, "hạn trả trước nhà cung cấp vẫn 30 ngày")
    s["customer_prepay_days"] = 0
    call("PUT", "/system/settings", s, expect=400)
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
