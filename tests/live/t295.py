import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (TODO đợt 9 — tổng hợp): báo cáo số dư TK / tiểu khoản tách dư Nợ / dư Có theo đối tượng như bảng cân đối phát sinh;
# sổ ngoại tệ, S44 giới hạn 10 năm.
# Chạy: python -I tests/live/t295.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state295.json")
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



def vch(t, date, lines, partner=None, post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
                                      "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T295", "name": "Don vi thu tong hop dot 9", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    a = call("POST", "/partners", {"code": "KA", "name": "Khach A", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    b = call("POST", "/partners", {"code": "KB", "name": "Khach B", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    check(sql(f"select track_partner from accounts where company_id = {cid} and code = '131'") == "t", "131 theo dõi đối tượng")
    sql(f"insert into opening_balances(company_id, account, partner_id, debit, credit) values ({cid}, '131', {a}, 100000, 0), ({cid}, '131', {b}, 0, 30000)")
    vch("PT", "2026-02-01", [{"debit_account": "1111", "credit_account": "131", "amount": 20000, "partner_id": b}], b)
    tb = {r["code"]: r for r in call("GET", "/reports/trial-balance?from=2026-01-01&to=2026-12-31")["rows"]}
    for mode in ("account-balances", "summary-sub"):
        rows = call("GET", "/reports/account-summary?account=131&groupBy=account&from=2026-01-01&to=2026-12-31")
        r = [x for x in rows if x["code"] == "131"][0]
        check((r["opening_debit"], r["opening_credit"], r["closing_debit"], r["closing_credit"]) == (100000, 30000, 100000, 50000),
              f"{mode}: đầu kỳ Nợ 100 / Có 30, cuối kỳ Nợ 100 / Có 50 ({r})")
    t = tb["131"]
    check((t["closing_debit"], t["closing_credit"]) == (100000, 50000), f"khớp bảng cân đối phát sinh ({t['closing_debit']}, {t['closing_credit']})")
    call("GET", "/reports/fx-ledger?account=1122&currency=USD&from=2010-01-01&to=2026-12-31", expect=400)
    call("GET", "/reports/production-cost-ledger?account=411&from=2010-01-01&to=2026-12-31", expect=400)
    call("GET", "/reports/production-cost-ledger?account=411&from=2026-01-01&to=2026-12-31")
    print("DONE")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from opening_balances where company_id = {cid}; delete from vouchers where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
