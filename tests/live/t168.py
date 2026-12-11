# Thử live: điều chỉnh CCDC — đổi số kỳ phân bổ còn lại từ một tháng (không chứng từ), chặn TSCĐ / tháng đã phân bổ, phân bổ hết đúng giá trị, huỷ điều chỉnh.
# Chạy: python -I tests/live/t168.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state168.json")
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


def asset(code, name, cost, start, months, cat, dept, kind="fixed", opening=0, disposal=None):
    return {"kind": kind, "code": code, "name": name, "category": cat, "asset_account": "2112" if kind == "fixed" else "242",
            "dep_account": "2141" if kind == "fixed" else "242", "expense_account": "6424", "department": dept, "job_id": None,
            "original_cost": cost, "start_date": start, "months": months, "accumulated_opening": opening, "disposal_date": disposal, "note": None,
            "prorate_by_day": False}



def pb(m):
    pv = call("GET", f"/period-end/preview?job=allocation&year=2026&month={m}")
    return [(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T168", "name": "Don vi thu dieu chinh CCDC", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    cc = call("POST", "/assets", asset("CC1", "May tinh xach tay", 12_000_000, "2026-01-01", 12, "CCDC", "Van phong", kind="tool"))["id"]
    ts = call("POST", "/assets", asset("TS1", "O to", 120_000_000, "2026-01-01", 120, "TSCD", "Van phong"))["id"]
    check(pb(1) == [("6424", "242", 1_000_000)], "phân bổ T1: 12tr / 12 = 1tr")
    for m in (1, 2):
        call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": m})
    call("POST", f"/assets/{ts}/adjust", {"date": "2026-03-01", "remaining_months": 5, "reason": None}, expect=400)          # TSCĐ dùng đánh giá lại
    call("POST", f"/assets/{cc}/adjust", {"date": "2026-01-15", "remaining_months": 5, "reason": None}, expect=400)          # tháng bắt đầu
    call("POST", f"/assets/{cc}/adjust", {"date": "2026-02-10", "remaining_months": 5, "reason": None}, expect=400)          # T2 đã phân bổ
    call("POST", f"/assets/{cc}/adjust", {"date": "2026-03-01", "remaining_months": 0, "reason": None}, expect=400)
    call("POST", f"/assets/{cc}/adjust", {"date": "2026-03-01", "remaining_months": 5, "reason": "Rut ngan thoi gian su dung"})
    check(pb(3) == [("6424", "242", 2_000_000)], f"từ T3: còn 10tr chia 5 kỳ = 2tr ({pb(3)})")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'DL'") == "0", "không lập chứng từ")
    for m in (3, 4, 5, 6, 7):
        call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": m})
    check(pb(8) == [], "phân bổ hết sau 5 kỳ (T3–T7), T8 không còn")
    alloc = int(float(sql(f"select coalesce(sum(debit), 0) from ledger_entries where company_id = {cid} and account = '6424'")))
    check(alloc == 12_000_000, f"tổng phân bổ đúng 12tr ({alloc})")
    # Huỷ điều chỉnh khi đã phân bổ từ tháng đó → chặn; huỷ các tháng rồi huỷ điều chỉnh → trở lại 1tr / tháng.
    call("DELETE", f"/assets/{cc}/revalue", expect=400)
    for m in (7, 6, 5, 4, 3):
        call("POST", "/period-end/undo", {"job": "allocation", "year": 2026, "month": m})
    call("DELETE", f"/assets/{cc}/revalue")
    check(pb(3) == [("6424", "242", 1_000_000)], "huỷ điều chỉnh: T3 lại 1tr")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null where company_id = {cid}; delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); delete from vouchers where company_id = {cid}; delete from fixed_assets where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
