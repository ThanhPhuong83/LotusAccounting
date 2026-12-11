import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: bảng kê số dư tiền theo ngày — cột quỹ / từng TK ngân hàng, số dư đầu kỳ, từng ngày mang số dư sang, thu / chi trong ngày; trạng thái tỷ giá xuất quỹ.
# Chạy: python -I tests/live/t166.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state166.json")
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




def v(t, date, lines, bank=None, header="1111"):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_date": date, "description": f"{t} {date}", "currency": "VND", "exchange_rate": 1, "post": True,
                                      "header_account": header, "bank_account_id": bank, "lines": lines})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T166", "name": "Don vi thu so du tien theo ngay", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    b1 = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "001", "bank_name": "Ngan hang A", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    b2 = call("POST", "/bank-accounts", {"code": "BIDV", "account_no": "002", "bank_name": "Ngan hang B", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    v("PT", "2026-03-01", [{"credit_account": "3388", "amount": 10_000_000}])                                # quỹ +10tr (trước kỳ)
    v("BC", "2026-03-02", [{"credit_account": "3388", "amount": 5_000_000}], bank=b1, header="1121")       # VCB +5tr (trước kỳ)
    v("PC", "2026-03-10", [{"debit_account": "6422", "amount": 2_000_000}])                                 # quỹ −2tr
    v("BC", "2026-03-10", [{"credit_account": "3388", "amount": 3_000_000}], bank=b2, header="1121")        # BIDV +3tr
    v("PT", "2026-03-12", [{"credit_account": "3388", "amount": 1_000_000}])                                # quỹ +1tr
    d = call("GET", "/reports/cash-daily?from=2026-03-05&to=2026-03-15")
    cols = {c["label"]: c["key"] for c in d["columns"]}
    vcb = next(k for l, k in cols.items() if "Ngan hang A" in l); bidv = next(k for l, k in cols.items() if "Ngan hang B" in l)
    cash = next(c["key"] for c in d["columns"] if c["account"] == "1111")
    check(len(d["columns"]) == 3 and d["opening"][cash] == 10_000_000 and d["opening"][vcb] == 5_000_000 and d["opening"].get(bidv, 0) == 0 and d["opening_total"] == 15_000_000,
          f"3 cột (quỹ, VCB, BIDV); đầu kỳ quỹ 10tr, VCB 5tr ({d['opening']})")
    R = {r["date"][:10]: r for r in d["rows"]}
    check(len(d["rows"]) == 11 and not R["2026-03-05"]["moved"], "đủ 11 ngày, ngày không phát sinh mang số dư sang")
    r10 = R["2026-03-10"]
    check(r10["moved"] and r10["receipts"] == 3_000_000 and r10["payments"] == 2_000_000 and r10["balances"][cash] == 8_000_000 and r10["balances"][bidv] == 3_000_000
          and r10["total"] == 16_000_000, f"10/03: quỹ 8tr, BIDV 3tr, tổng 16tr ({r10})")
    check(R["2026-03-15"]["total"] == 17_000_000 and R["2026-03-15"]["balances"][cash] == 9_000_000, "15/03: quỹ 9tr, tổng 17tr")
    call("GET", "/reports/cash-daily?from=2026-03-15&to=2026-03-01", expect=400)
    call("GET", "/reports/cash-daily?from=2025-01-01&to=2026-12-31", expect=400)
    st_fx = call("GET", "/fx-book/state")
    check(st_fx["mode"] in ("transaction", "book"), f"trạng thái tỷ giá xuất quỹ đọc được ({st_fx['mode']})")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from bank_accounts where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
