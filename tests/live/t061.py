import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state061.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

# Tháng được nhắc khoá sổ: tháng trước; trước ngày 10 thì tháng trước nữa (TodoEndpoints "period-lock") — tính theo ngày chạy.
import datetime as _dt
_t = _dt.date.today()
_pm = (_t.replace(day=1) - _dt.timedelta(days=1)).replace(day=1)
if _t.day < 10:
    _pm = (_pm - _dt.timedelta(days=1)).replace(day=1)
LOCK_MONTH, LOCK_DAY = _pm.strftime("%m/%Y"), _pm.replace(day=15).isoformat()
# Hạn hoá đơn mua: còn 2 ngày (trong 7 ngày tới, chưa quá hạn → vàng) — tính theo ngày chạy.
AP_DUE = (_t + _dt.timedelta(days=2)).strftime("%d/%m/%Y")

if step == "run":
    cid = call("POST", "/companies", {"code": "T061", "name": "Don vi thu viec can lam", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    r = call("GET", "/todo")
    # Hạn nộp thuế (lịch thuế) phụ thuộc ngày chạy — không tính.
    check([i for i in r["items"] if i["key"] != "tax"] == [], "đơn vị trống: không có việc (trừ hạn nộp thuế theo lịch)")
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Cong ty A", "x", ""], ["NCC01", "Nha cung cap B", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Tồn tối thiểu"], [["A1", "Hang A", "Cái", "Hàng hoá", 10], ["A2", "Hang B", "Cái", "Hàng hoá", ""]]))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"],
                                 [["1111", "", 50_000_000, ""], ["131", "KH01", 20_000_000, ""], ["331", "NCC01", "", 15_000_000], ["4111", "", "", 55_000_000]]))
    imp("opening-invoices", xlsx(["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ"],
                                 [["131", "KH01", "HD-OLD", "01/11/2025", "01/12/2025", 20_000_000], ["331", "NCC01", "M-1", "01/12/2025", AP_DUE, 15_000_000]]))
    call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": LOCK_DAY, "posting_date": LOCK_DAY, "partner_id": None, "partner_name": None,
                               "partner_address": None, "contact_person": None, "description": "Chi nhap", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                               "header_account": "1111", "attachments_count": 0, "post": False,
                               "lines": [{"debit_account": "6428", "credit_account": None, "amount": 300_000, "description": None, "partner_id": None, "job_id": None}]})
    call("POST", "/voucher-templates", {"name": "Phan bo chi phi", "voucher_type": "PK", "partner_id": None, "contact_person": None, "description": "{ky}", "header_account": None,
                                        "bank_account_id": None, "frequency": "monthly", "day_of_month": 0, "start_date": "2026-11-01", "end_date": None, "auto_post": True,
                                        "is_active": True, "lines": [{"debit_account": "6428", "credit_account": "242", "amount": 1_000_000, "description": None, "partner_id": None, "job_id": None}]})
    sql(f"insert into cash_requests(company_id, kind, request_no, request_date, account, amount, reason, status) values ({cid}, 'payment', 'DN001', '2026-12-01', '331', 4000000, 'Tra NCC', 'submitted')")

    r = call("GET", "/todo")
    T = {i["key"]: i for i in r["items"]}
    print(" ", [(i["key"], i["severity"], i["title"]) for i in r["items"]])
    for k in ["drafts", "recurring", "ar-overdue", "ap-due", "cash-requests", "reorder", "period-lock", "cash-count"]:
        check(k in T, f"có việc {k}: {T.get(k, {}).get('title')}")
    check(r["items"][0]["severity"] == "high" and T["ar-overdue"]["severity"] == "high" and T["ar-overdue"]["amount"] == 20_000_000, "nợ quá hạn 20 tr đứng đầu (đỏ)")
    check(T["ap-due"]["severity"] == "warn" and T["ap-due"]["amount"] == 15_000_000 and T["ap-due"]["route"] == "ap/payment-proposal", f"hoá đơn mua hạn {AP_DUE} (vàng) → đề xuất thanh toán")
    check((T["drafts"]["count"], T["recurring"]["count"], T["recurring"]["amount"], T["cash-requests"]["amount"], T["reorder"]["count"]) == (1, 1, 1_000_000, 4_000_000, 1),
          "1 nháp, 1 kỳ định kỳ 1 tr, đề nghị 4 tr, 1 mặt hàng dưới tồn tối thiểu")
    check(LOCK_MONTH in T["period-lock"]["title"] and T["cash-count"]["amount"] == 50_000_000, f"tháng {LOCK_MONTH} chưa khoá; quỹ 50 tr chưa kiểm kê")

    vid = sql(f"select id from vouchers where company_id = {cid} and status = 'draft'")
    call("POST", f"/vouchers/{vid}/post")
    call("POST", "/voucher-templates/generate", {"items": [{"template_id": int(sql(f"select id from voucher_templates where company_id = {cid}")), "period": "2026-11"}]})
    sql(f"insert into fiscal_periods(company_id, year, month, is_locked) values ({cid}, {_pm.year}, {_pm.month}, true)")   # khoá sau khi lập kỳ định kỳ
    call("POST", "/cash-counts", {"count_date": "2026-12-08", "count_time": None, "account": None, "members": [], "denominations": [{"value": 500000, "count": 99}], "reason": None, "conclusion": None})
    T2 = {i["key"] for i in call("GET", "/todo")["items"]}
    check(not ({"drafts", "recurring", "period-lock", "cash-count"} & T2) and {"ar-overdue", "ap-due"} <= T2, f"xử lý xong → hết 4 việc, còn {sorted(T2)}")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from voucher_templates where company_id = {cid}; delete from cash_counts where company_id = {cid}; delete from cash_requests where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
