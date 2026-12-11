import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (S44-DN, S45-DN): sổ nguồn vốn kinh doanh — TK 411 dư Có (phát sinh tăng bên Có), chia cột 4111 / 4112 / 4118, lọc người góp vốn, rút vốn;
# sổ chi phí đầu tư xây dựng — TK 241 phát sinh Nợ chia theo khoản mục phí (chưa phân khoản mục riêng cột), ghi Có (bàn giao) và số dư lấy tổng, lọc công trình;
# sổ S36 TK 154 / 627 vẫn như cũ (t149). Không đổi CSDL. Chạy: python -I tests/live/t152.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state152.json")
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


def pk(date, lines, partner=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": f"PK {date}", "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": p, "job_id": j,
                                                 "expense_item_id": it} for d, c, a, desc, p, j, it in lines]})["id"]


def book(q):
    return call("GET", "/reports/production-cost-ledger?" + q)


if step == "run":
    cid = call("POST", "/companies", {"code": "T152", "name": "Don vi thu S44 S45", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["CD01", "Co dong A", "x"], ["CD02", "Co dong B", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    a, b = pid["CD01"], pid["CD02"]

    # S44: góp vốn A 500tr, B 300tr; thặng dư vốn cổ phần A 20tr; B rút 100tr.
    pk("2026-01-05", [("1111", "4111", 500_000_000, "A gop von", a, None, None), ("1111", "4111", 300_000_000, "B gop von", b, None, None),
                      ("1111", "4112", 20_000_000, "Thang du von", a, None, None)])
    pk("2026-06-30", [("4111", "1111", 100_000_000, "B rut von", b, None, None)])
    s44 = book("account=411&from=2026-01-01&to=2026-12-31")
    check(s44["credit_nature"] and s44["mode"] == "sub" and [c["key"] for c in s44["columns"]] == ["4111", "4112", "4118"], "S44: TK dư Có, cột 4111 / 4112 / 4118")
    check(s44["total_debit"]["by"] == {"4111": 800_000_000, "4112": 20_000_000} and s44["total_credit"]["by"] == {"4111": 100_000_000},
          f"tăng (Có) {s44['total_debit']['by']}, giảm (Nợ) {s44['total_credit']['by']}")
    check(s44["closing"]["total"] == 720_000_000 and s44["closing"]["by"] == {"4111": 700_000_000, "4112": 20_000_000, "4118": 0}, f"cuối kỳ {s44['closing']}")
    sa = book(f"account=411&from=2026-01-01&to=2026-12-31&partnerId={a}")
    check(sa["closing"]["total"] == 520_000_000 and len(sa["debits"]) == 2 and not sa["credits"], "lọc người góp vốn A: 520tr")
    s2 = book("account=411&from=2026-07-01&to=2026-12-31")
    check(s2["opening"]["total"] == 720_000_000 and s2["opening"]["by"]["4111"] == 700_000_000, "nửa cuối năm: đầu kỳ 720tr (dư Có dương)")

    # S45: công trình CT1 — xây lắp 100tr, thiết bị 50tr; CT2 — 10tr chưa phân khoản mục; bàn giao CT1 150tr sang 2111.
    item = lambda code, name: call("POST", "/expense-items", {"code": code, "name": name, "parent_id": None, "is_active": True})["id"]
    xl, tb = item("XL", "Chi phi xay lap"), item("TB", "Chi phi thiet bi")
    job = lambda code: call("POST", "/jobs", {"code": code, "name": f"Cong trinh {code}", "is_active": True})["id"]
    ct1, ct2 = job("CT1"), job("CT2")
    pk("2026-03-10", [("2412", "1111", 100_000_000, "Xay lap", None, ct1, xl), ("2412", "1111", 50_000_000, "Thiet bi", None, ct1, tb),
                      ("2412", "1111", 10_000_000, "Khao sat", None, ct2, None)])
    pk("2026-09-30", [("2111", "2412", 150_000_000, "Ban giao CT1", None, ct1, None)])
    s45 = book("account=241&from=2026-01-01&to=2026-12-31")
    cols = {c["key"]: c["title"] for c in s45["columns"]}
    check(s45["mode"] == "item" and list(cols.values()) == ["TB - Chi phi thiet bi", "XL - Chi phi xay lap", "Chưa phân khoản mục"], f"S45: cột khoản mục {list(cols.values())}")
    check(s45["total_debit"]["by"] == {str(xl): 100_000_000, str(tb): 50_000_000, "none": 10_000_000}, "phát sinh Nợ theo khoản mục")
    check(s45["total_credit"]["total"] == 150_000_000 and s45["total_credit"]["by"] is None and s45["closing"] == {"total": 10_000_000, "by": None},
          "ghi Có bàn giao 150tr, số dư tổng 10tr (không chia khoản mục)")
    c1 = book(f"account=241&from=2026-01-01&to=2026-12-31&jobId={ct1}")
    check(c1["total_debit"]["total"] == 150_000_000 and c1["closing"]["total"] == 0, "công trình CT1: 150tr, bàn giao hết")
    sub = book("account=241&from=2026-01-01&to=2026-12-31&by=sub")
    check(sub["closing"]["by"] == {"2411": 0, "2412": 10_000_000, "2413": 0}, "chọn chia theo TK chi tiết: số dư theo 2411 / 2412 / 2413")
    check(not book("account=154&from=2026-01-01&to=2026-12-31")["credit_nature"], "154 vẫn là TK dư Nợ")
    print("XONG t152")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from expense_items where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
