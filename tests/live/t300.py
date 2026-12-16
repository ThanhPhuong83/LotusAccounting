import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (245): số dư đầu kỳ chi tiết theo vụ việc, mã thống kê, khoản mục phí — nhập tay, sửa, Excel; tổng hợp phát sinh theo vụ việc / mã thống kê, sổ chi phí lọc vụ việc,
# dở dang 154 theo vụ việc vào tính giá thành (không dùng khi đã khai dở dang đầu kỳ), bảng cân đối phát sinh không đổi.
# Chạy: python -I tests/live/t300.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state300.json")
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



def ob(acc, debit=0, credit=0, expect=200, **k):
    return call("POST", "/opening-balances", {"account": acc, "partner_id": None, "debit": debit, "credit": credit, "debit_fc": 0, "credit_fc": 0, "currency": "VND", **k}, expect=expect)


def summ(by, acc):
    return {r["code"]: (r["opening_debit"], r["opening_credit"], r["closing_debit"]) for r in call("GET", f"/reports/account-summary?groupBy={by}&account={acc}&from=2026-01-01&to=2026-01-31")}


if step == "run":
    cid = call("POST", "/companies", {"code": "T300", "name": "Don vi thu so du chi tiet", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    j1, j2 = (call("POST", "/jobs", {"code": c, "name": "Cong trinh " + c, "is_active": True})["id"] for c in ("CT1", "CT2"))
    s1 = call("POST", "/stat-codes", {"code": "KV1", "name": "Khu vuc 1", "is_active": True})["id"]
    e1 = call("POST", "/expense-items", {"code": "KM1", "name": "Khoan muc 1", "is_active": True})["id"]
    ob("2412", 500, job_id=j1); ob("2412", 300, job_id=j2, expense_item_id=e1); ob("2412", 200); ob("242", 70, stat_code_id=s1)
    ob("2412", 5, job_id=99999999, expect=400); ob("2412", 5, stat_code_id=99999999, expect=400); ob("2412", 5, expense_item_id=99999999, expect=400)
    ob("2412", 550, job_id=j1)   # cùng tổ hợp: thay số
    rows = call("GET", "/opening-balances")
    check(sorted((r["account"], r["job_code"] or "", r["stat_code"] or "", r["expense_item_code"] or "", r["debit"]) for r in rows)
          == [("2412", "", "", "", 200), ("2412", "CT1", "", "", 550), ("2412", "CT2", "", "KM1", 300), ("242", "", "KV1", "", 70)], f"danh sách số dư chi tiết ({rows})")
    check(summ("job", "2412") == {"CT1": (550, 0, 550), "CT2": (300, 0, 300), "": (200, 0, 200)}, f"tổng hợp theo vụ việc có số đầu kỳ ({summ('job', '2412')})")
    check(summ("stat", "242") == {"KV1": (70, 0, 70)}, "tổng hợp theo mã thống kê")
    check(summ("account", "241")["2412"] == (1050, 0, 1050), "số dư TK = tổng các dòng chi tiết")
    tb = call("GET", "/reports/trial-balance?from=2026-01-01&to=2026-01-31")
    tb = next(v for v in tb.values() if isinstance(v, list) and v and isinstance(v[0], dict)) if isinstance(tb, dict) else tb
    line = [r for r in tb if "2412" in (r.get("account"), r.get("code"))][0]
    check(1050 in [v for v in line.values() if isinstance(v, (int, float))], f"bảng cân đối phát sinh: 1.050 ({line})")
    led = lambda job: float(call("GET", f"/reports/production-cost-ledger?account=241&from=2026-01-01&to=2026-01-31{'&jobId=' + str(job) if job else ''}")["opening"]["total"])
    try:
        check((led(None), led(j1)) == (1050, 550), "sổ chi phí đầu tư lọc vụ việc: có số dư đầu kỳ của vụ việc")
    except (KeyError, TypeError):
        d = call("GET", f"/reports/production-cost-ledger?account=241&from=2026-01-01&to=2026-01-31&jobId={j1}")
        check("550" in json.dumps(d), f"sổ chi phí đầu tư lọc vụ việc có 550 ({json.dumps(d)[:300]})")
    # Sửa theo id: đổi chi tiết; trùng dòng khác bị chặn
    r0 = [r for r in rows if r["account"] == "2412" and not r["job_code"]][0]["id"]
    ob("2412", 200, id=r0, job_id=j1, expect=409)
    ob("2412", 250, id=r0, job_id=j1, stat_code_id=s1)
    check(summ("job", "2412") == {"CT1": (800, 0, 800), "CT2": (300, 0, 300)}, "sửa dòng: chuyển sang CT1")
    ob("242", 1, id=r0, expect=404)
    # Excel
    H0 = ["Tài khoản", "Dư Nợ", "Dư Có", "Mã vụ việc", "Mã thống kê", "Mã khoản mục phí"]
    bad = xlsx(H0, [["2412", 5, "", "KHONGCO", "", ""]])
    r = call("POST", "/import/opening-balances?apply=true&replace=false", files=("a.xlsx", bad, "application/octet-stream"))
    check("KHONGCO" in json.dumps(r, ensure_ascii=False), "Excel: mã vụ việc không có → báo lỗi dòng")
    r = call("POST", "/import/opening-balances?apply=true&replace=true", files=("a.xlsx", xlsx(H0, [["154", 1000000, "", "CT1", "", ""], ["154", 400000, "", "CT2", "", ""], ["1111", 5000000, "", "", "", ""], ["4111", "", 6400000, "", "", ""]]), "application/octet-stream"))
    check(summ("job", "154") == {"CT1": (1000000, 0, 1000000), "CT2": (400000, 0, 400000)}, f"Excel thay toàn bộ: 154 theo công trình ({summ('job', '154')})")
    # Dở dang đầu kỳ theo vụ việc vào tính giá thành
    w = {x["job_code"]: x["amount"] for x in call("GET", "/costing?year=2026&month=1")["wip_entries"]}
    check(w == {"CT1": 1000000, "CT2": 400000}, f"tính giá thành: dở dang đầu kỳ theo vụ việc ({w})")
    sql(f"insert into wip_openings(company_id, account, job_id, material, labor, machine, overhead) values ({cid}, '154', {j1}, 700000, 0, 0, 0)")
    w = {x["job_code"]: x["amount"] for x in call("GET", "/costing?year=2026&month=1")["wip_entries"]}
    check(w == {"CT1": 700000}, f"đã khai chi phí dở dang đầu kỳ: dùng số đó, không cộng số dư 154 ({w})")
    call("DELETE", f"/jobs/{j2}", expect=(400, 409, 500))
    print("TẤT CẢ OK")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from wip_openings where company_id = {cid}; delete from opening_balances where company_id = {cid}; delete from jobs where company_id = {cid}; delete from stat_codes where company_id = {cid}; "
                  f"delete from expense_items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}",):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
