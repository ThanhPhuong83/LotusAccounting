# Thử live: lãi lỗ theo bộ phận / kênh / khu vực (mã thống kê gắn trên bút toán) — doanh thu, giá vốn, chi phí theo mã, cột chưa gắn mã, tổng khớp kết quả
# kinh doanh, phân bổ chi phí chung (641 / 642 chưa gắn mã) theo doanh thu / lãi gộp / giá vốn / chia đều, gộp theo mã cấp 1, bỏ kết chuyển KC.
# Chạy: python -I tests/live/t186.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state186.json")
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



def pk(date, lines, desc="Phat sinh thu 186"):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def ln(d, c, amt, stat=None, partner=None):
    return {"debit_account": d, "credit_account": c, "amount": amt, "description": f"{d}/{c}", "partner_id": partner, "job_id": None, "stat_code_id": stat}


def rep(basis="revenue", level="leaf", common="641,642"):
    r = call("GET", f"/reports/segment-profit?from=2026-03-01&to=2026-03-31&basis={basis}&level={level}&common={common}")
    cols = {c["code"]: str(c["id"]) for c in r["columns"]}
    lines = {l["key"]: l for l in r["lines"]}
    get = lambda key, code=None: float(lines[key]["values"][cols[code]]) if code else None
    return r, cols, lines, get


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T186", "name": "Don vi thu lai lo theo bo phan", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/partners", {"code": "KH01", "name": "Khach le", "is_customer": True, "is_supplier": False, "is_active": True})
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    code = lambda c, name, parent=None: call("POST", "/stat-codes", {"code": c, "name": name, "parent_id": parent, "is_active": True})["id"]
    bac = code("MB", "Mien Bac")
    nam = code("MN", "Mien Nam")
    hn, hp, hcm = code("HN", "Ha Noi", bac), code("HP", "Hai Phong", bac), code("HCM", "TP HCM", nam)
    # Doanh thu, giá vốn, chi phí theo khu vực; chi phí chung chưa gắn mã.
    pk("2026-03-10", [ln("131", "5113", 100_000_000, hn, kh), ln("131", "5113", 50_000_000, hp, kh), ln("131", "5113", 50_000_000, hcm, kh),
                      ln("131", "5113", 10_000_000, None, kh)], "Doanh thu thang 3")
    pk("2026-03-15", [ln("632", "1561", 60_000_000, hn), ln("632", "1561", 20_000_000, hp), ln("632", "1561", 40_000_000, hcm)], "Gia von")
    pk("2026-03-20", [ln("6418", "1111", 5_000_000, hn), ln("6418", "1111", 10_000_000), ln("6428", "1111", 30_000_000),
                      ln("635", "1111", 2_000_000), ln("811", "1111", 1_000_000)], "Chi phi")
    pk("2026-02-20", [ln("131", "5113", 7_000_000, hn, kh)], "Ngoai ky")
    if step == "ui":
        print("cid", cid)
        sys.exit(0)

    # 1) Theo doanh thu thuần: chi phí chung 40 tr → HN 20, HP 10, HCM 10.
    r, cols, L, g = rep()
    check(set(cols) == {"HN", "HP", "HCM"}, f"cột theo mã có phát sinh ({list(cols)})")
    check(g("direct", "HN") == 35_000_000 and g("direct", "HP") == 30_000_000 and g("direct", "HCM") == 10_000_000
          and float(L["direct"]["unassigned"]) == -33_000_000 and float(L["direct"]["total"]) == 42_000_000, "lợi nhuận trực tiếp theo mã, chưa gắn mã")
    check(float(r["common_pool"]) == 40_000_000 and g("allocated", "HN") == 20_000_000 and g("allocated", "HCM") == 10_000_000
          and float(L["allocated"]["unassigned"]) == -40_000_000, "phân bổ 40 tr theo doanh thu thuần")
    check(g("profit", "HN") == 15_000_000 and g("profit", "HCM") == 0 and float(L["profit"]["total"]) == 42_000_000, "lợi nhuận sau phân bổ, tổng 42 tr")
    pl = float(sql(f"select sum(credit - debit) from ledger_entries where company_id = {cid} and posting_date between '2026-03-01' and '2026-03-31' "
                   f"and account ~ '^(5|6|7|8)'"))
    check(pl == 42_000_000, f"tổng = lãi lỗ trên sổ ({pl})")
    # 2) Tiêu thức khác, chỉ 641.
    _, _, _, g = rep("gross")
    check(g("allocated", "HP") == 15_000_000 and g("allocated", "HCM") == 5_000_000, "theo lãi gộp: HP 15 tr, HCM 5 tr")
    _, _, L2, g = rep("equal")
    check(sum(float(v) for v in L2["allocated"]["values"].values()) == 40_000_000 and g("allocated", "HP") == 13_333_333, "chia đều")
    r4, _, _, g = rep("revenue", common="641")
    check(float(r4["common_pool"]) == 10_000_000 and g("allocated", "HN") == 5_000_000, "chỉ phân bổ 641 chưa gắn mã")
    # 3) Gộp theo mã cấp 1: Miền Bắc = HN + HP.
    _, cols, L, g = rep(level="top")
    check(set(cols) == {"MB", "MN"} and g("direct", "MB") == 65_000_000 and g("profit", "MB") == 35_000_000 and g("profit", "MN") == 0, "gộp Miền Bắc / Miền Nam")
    # 4) Kết chuyển lãi lỗ tháng 03 (KC) không làm đổi báo cáo.
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 3})
    _, _, L, g = rep()
    check(float(L["profit"]["total"]) == 42_000_000 and g("direct", "HN") == 35_000_000, "sau kết chuyển KC: số liệu không đổi")
    call("POST", "/period-end/undo", {"job": "closing", "year": 2026, "month": 3})
    call("GET", "/reports/segment-profit?from=2026-03-01&to=2026-03-31&basis=abc", expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"update stat_codes set parent_id = null where company_id = {cid}; delete from stat_codes where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
