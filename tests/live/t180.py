import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: B01 tách vay dài hạn [338] khỏi vay ngắn hạn [320] theo khế ước vay — lịch trả nợ (gốc đến hạn sau 12 tháng), ngày đáo hạn, khế ước không
# xác định kỳ hạn và dư nợ không gắn khế ước (ngắn hạn + cảnh báo); hệ số nợ dài hạn; thuyết minh B09 mục 7.1, 7.2. Chạy: python -I tests/live/t180.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state180.json")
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


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None, partner=None, loan=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": partner, "job_id": job, "loan_id": loan,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None, partner=None, loan=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": partner, "job_id": job, "loan_id": loan,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def loan(code, amount, start, term=None, method="none", end=None):
    return call("POST", "/loans", {"code": code, "contract_no": f"HD-{code}", "lender_id": None, "account": "3411", "currency": "VND", "amount": amount,
                                   "interest_rate": 9, "start_date": start, "end_date": end, "opening_balance": 0, "repayment_method": method,
                                   "term_months": term, "payment_day": None, "accrue_interest": False, "note": None, "is_active": True})["id"]


def b01(to):
    r = call("GET", f"/reports/financial?code=B01&from=2026-01-01&to={to}")
    return r, {l["code"]: l for l in r["lines"] if l["code"]}


if step == "run":
    cid = call("POST", "/companies", {"code": "T180", "name": "Don vi thu vay dai han", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    k1 = loan("KU1", 1_200_000_000, "2026-06-01", term=36, method="equal_principal")     # 36 kỳ 33.333.333, kỳ cuối 33.333.345
    k2 = loan("KU2", 500_000_000, "2026-06-30", end="2028-06-30")                         # trả một lần khi đáo hạn
    k3 = loan("KU3", 200_000_000, "2026-07-01")                                           # không lịch, không đáo hạn
    k4 = loan("KU4", 300_000_000, "2026-01-15", end="2027-06-30")                         # đáo hạn trong 12 tháng
    pk("2026-06-01", [line("1121", "3411", 1_200_000_000, loan=k1)])
    pk("2026-06-30", [line("1121", "3411", 500_000_000, loan=k2), line("1121", "3411", 200_000_000, loan=k3)])
    pk("2026-01-15", [line("1121", "3411", 300_000_000, loan=k4)])
    pk("2026-08-01", [line("1121", "3411", 100_000_000)])                                  # không gắn khế ước
    # 1) Cuối năm 2026: dài hạn = KU1 gốc các kỳ sau 31/12/2027 (18 kỳ: 600.000.006) + KU2 500tr.
    r, x = b01("2026-12-31")
    check(x["338"]["current"] == 1_100_000_006 and x["320"]["current"] == 1_199_999_994, f"vay dài hạn [338] ({x['338']['current']}, ngắn hạn {x['320']['current']})")
    check(x["320"]["current"] + x["338"]["current"] == 2_300_000_000 and x["330"]["current"] == x["338"]["current"], "tổng vay giữ nguyên, [330] gồm [338]")
    check(x["270"]["current"] == x["440"]["current"], "B01 cân")
    w = " ".join(r.get("warnings") or [])
    check("KU3" in w and "100.000.000" in w and "không thuộc khế ước" in w, f"cảnh báo khế ước không kỳ hạn, dư nợ không khế ước ({w})")
    # 2) 30/06/2027: KU1 còn 12 kỳ sau 30/06/2028 (11 × 33.333.333 + kỳ cuối 33.333.345); KU2 đáo hạn đúng 30/06/2028 (không sau 12 tháng) → ngắn hạn.
    r, x = b01("2027-06-30")
    check(x["338"]["current"] == 400_000_008, f"30/06/2027: KU1 12 kỳ cuối, KU2 ngắn hạn ({x['338']['current']})")
    # 3) Đầu năm (cột so sánh) không có vay; hệ số nợ dài hạn.
    fr = {y["code"]: y for y in call("GET", "/reports/financial-ratios?from=2026-12-01&to=2026-12-31&compare=period")["rows"]}
    check(fr["long_debt_assets"]["current"] == round(1_100_000_006 / 2_300_000_000 * 100, 2), f"hệ số nợ dài hạn ({fr['long_debt_assets']['current']})")
    # 4) Thuyết minh B09: 7.1 theo kỳ hạn (khớp B01), 7.2 chi tiết khế ước.
    nt = {x["no"]: x for x in call("GET", "/reports/financial-notes?from=2026-01-01&to=2026-12-31")["sections"]}
    t71 = {r["label"]: r["values"] for r in nt["7.1"]["rows"]}
    check(t71["a) Vay và nợ thuê tài chính ngắn hạn"] == [1_199_999_994, 0] and t71["b) Vay và nợ thuê tài chính dài hạn"] == [1_100_000_006, 0]
          and t71["Nợ vay dài hạn đến hạn trả (trong 12 tháng tới)"][0] == 899_999_994 and t71["Vay ngắn hạn"][0] == 300_000_000
          and t71["Cộng"][0] == 2_300_000_000, f"7.1 theo kỳ hạn ({t71})")
    t72 = nt["7.2"]["rows"]
    lab = {r["label"].split(" ")[0]: r for r in t72}
    check(len(t72) == 6 and lab["KU1"]["values"] == [1_200_000_000, 599_999_994, 600_000_006] and "lãi suất 9%/năm" in lab["KU1"]["label"]
          and lab["KU3"]["label"].endswith("*") and t72[-2]["label"] == "Dư nợ không gắn khế ước vay" and t72[-1]["values"] == [2_300_000_000, 1_199_999_994, 1_100_000_006],
          f"7.2 chi tiết khế ước ({[r['label'][:30] for r in t72]})")
    check(len(call("GET", "/reports/financial-notes/pdf?from=2026-01-01&to=2026-12-31", raw=True)) > 1000
          and len(call("GET", "/reports/financial-notes/xlsx?from=2026-01-01&to=2026-12-31", raw=True)) > 1000, "tải thuyết minh PDF, Excel")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from loan_contracts where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
