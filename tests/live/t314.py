import datetime, io, json, threading, time, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (LD04): chuyển lỗ TNDN — năm khai chuyển nhiều hơn thu nhập thì phụ lục 03-2A, C3a và số còn chuyển sang năm sau cùng lấy số thực trừ; sửa năm cũ thì năm sau tính lại;
# năm trước ngày dùng phần mềm lấy số đã khai. Chạy: python tests/live/t314.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state314.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


M = 1_000_000


def pk(date, dr, cr, amount):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None,
        "description": "x", "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": dr, "credit_account": cr, "amount": amount, "description": "x", "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]


def adj(year, amount, expect=200):
    return call("POST", "/tax/cit-adjustments", {"year": year, "quarter": 4, "kind": "loss", "description": "Chuyen lo", "amount": amount, "account": None, "source": None}, expect=expect)


def annual(year):
    a = call("GET", f"/tax/cit-annual?year={year}")
    c3a = next(float(l["value"]) for l in a["lines"] if l["code"] == "C3a")
    return c3a, {x["loss_year"]: (float(x["used_before"]), float(x["used_this_year"]), float(x["remaining"])) for x in a["losses"]}, a["warnings"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T314", "name": "Don vi thu chuyen lo", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2025-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    call("PUT", "/tax/cit-losses", {"losses": [{"loss_year": 2022, "amount": 50 * M, "note": None}, {"loss_year": 2024, "amount": 100 * M, "note": None}]})
    adj(2023, 50 * M)                                   # năm trước khi dùng phần mềm: lấy số đã khai
    pk("2025-06-10", "1111", "711", 40 * M); pk("2026-06-10", "1111", "711", 70 * M)
    adj(2025, 100 * M)
    c3a, s, w = annual(2025)
    check(c3a == 40 * M and s[2024] == (0, 40 * M, 60 * M) and s[2022] == (50 * M, 0, 0), f"2025 khai 100, thu nhập 40: phụ lục 03-2A = C3a = 40, còn 60 ({c3a}, {s})")
    check(any("60.000.000" in x and "chuyển sang" in x for x in w), f"cảnh báo phần chưa trừ được ({[x for x in w if 'lỗ' in x]})")
    av = lambda y: float(call("GET", f"/tax/cit-losses?year={y}")["available"])
    check(av(2026) == 60 * M, f"năm 2026 còn được chuyển 60 ({av(2026)})")
    adj(2026, 60 * M + 1, expect=400); adj(2026, 60 * M)
    c3a, s, _ = annual(2026); check(c3a == 60 * M and s[2024] == (40 * M, 60 * M, 0), f"2026 chuyển hết 60 ({c3a}, {s})")
    q = call("GET", "/tax/cit?year=2026&quarter=4"); check(float(q["taxable_income"]) == 10 * M, "tạm tính quý 2026: thu nhập tính thuế 10")
    pk("2025-07-10", "1111", "711", 30 * M)             # sửa năm cũ: 2025 trừ được 70, 2026 chỉ còn 30
    c3a, s, _ = annual(2026); check(av(2026) == 30 * M and c3a == 30 * M and s[2024] == (70 * M, 30 * M, 0), f"sửa số liệu 2025: 2026 tính lại ({c3a}, {s})")
    import io, openpyxl
    wb = openpyxl.load_workbook(io.BytesIO(call("GET", "/tax/cit-annual/export?year=2025&format=xlsx", raw=True)))
    cells = [c.value for ws in wb for row in ws.iter_rows() for c in row if isinstance(c.value, (int, float))]
    check(70 * M in cells and 100 * M in cells, "Excel lấy cùng số thực trừ")
    check(call("GET", "/tax/cit-annual/export?year=2025&format=pdf", raw=True)[:4] == b"%PDF", "PDF xuất được")
    print("XONG", cid)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from cit_adjustments where company_id = {cid}; delete from cit_losses where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
