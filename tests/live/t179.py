import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (135): phân tích tài chính — 22 chỉ số (thêm nợ dài hạn / tổng TS, thanh toán lãi vay, vòng quay phải trả, vốn lưu động), so với kỳ liền trước /
# cùng kỳ năm trước, tiêu chuẩn mặc định + đơn vị sửa, tô ngoài tiêu chuẩn, mũi tên tốt / xấu. Chạy: python -I tests/live/t179.py run | ui | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state179.json")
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


def line(dr, cr, amt, job=None, partner=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": partner, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None, partner=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": partner, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def ratios(frm, to, compare="period"):
    r = call("GET", f"/reports/financial-ratios?from={frm}&to={to}&compare={compare}")
    return r, {x["code"]: x for x in r["rows"]}


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T179", "name": "Don vi thu phan tich tai chinh", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    kh = call("POST", "/partners", {"code": "KH", "name": "Khach", "is_customer": True, "is_supplier": False})["id"]
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000_000_000, ""], ["4111", "", 1_000_000_000]]))
    pk("2026-11-10", [line("1111", "347", 500_000_000)])   # nợ dài hạn [330] (mẫu B01 xếp 341 vào vay ngắn hạn [320])
    pk("2026-11-15", [line("131", "5113", 200_000_000, partner=kh), line("635", "335", 10_000_000)])
    pk("2026-12-05", [line("131", "5113", 300_000_000, partner=kh), line("1111", "131", 100_000_000, partner=kh)])
    if step == "ui":
        print("cid", cid)
        sys.exit(0)
    # 1) Tháng 12 so với tháng 11 (kỳ liền trước).
    r, x = ratios("2026-12-01", "2026-12-31")
    check(len(r["rows"]) == 22 and r["compare"] == "period" and r["prev_from"][:10] == "2026-11-01" and r["prev_to"][:10] == "2026-11-30", "kỳ liền trước = tháng 11")
    check(x["long_debt_assets"]["current"] == 25 and x["long_debt_assets"]["previous"] == 29.41, f"nợ dài hạn / tổng TS ({x['long_debt_assets']})")
    check(x["interest_coverage"]["previous"] == 20 and x["interest_coverage"]["current"] is None, "thanh toán lãi vay: (190 + 10) / 10 tháng 11")
    check(x["debt_assets"]["current"] == 25.5 and x["debt_assets"]["previous"] == 30 and x["debt_assets"]["trend"] == "down" and x["debt_assets"]["better"] is True
          and x["debt_assets"]["status"] == "ok" and x["debt_assets"]["standard"] == "20 ≤ H ≤ 60", f"hệ số nợ, mũi tên tốt ({x['debt_assets']})")
    rt = x["receivable_turnover"]
    check(rt["current"] == 1 and rt["previous"] == 2 and rt["status"] == "ok" and rt["trend"] == "down" and rt["better"] is False,
          f"vòng quay phải thu quy năm so tiêu chuẩn, mũi tên xấu ({rt})")
    check(x["equity_ratio"]["status"] in ("ok", "low", "high") and x["payable_turnover"]["current"] is None and x["working_capital_turnover"]["current"] is not None,
          "các chỉ số mới có mặt")
    # 2) Cùng kỳ năm trước: chưa có số liệu.
    r2, y = ratios("2026-12-01", "2026-12-31", "year")
    check(r2["prev_from"][:10] == "2025-12-01" and y["long_debt_assets"]["previous"] == 0 and y["long_debt_assets"]["current"] == 25, "so với cùng kỳ năm trước")
    # 3) Tiêu chuẩn đơn vị sửa.
    std = call("GET", "/reports/financial-ratios/standards")
    check(len(std) == 22 and next(s for s in std if s["code"] == "cash")["min"] == 0.5 and not any(s["custom"] for s in std), "tiêu chuẩn mặc định")
    items = [{"code": s["code"], "min": s["min"], "max": s["max"]} for s in std]
    bad = [dict(i, min=70, max=60) if i["code"] == "debt_assets" else i for i in items]
    call("PUT", "/reports/financial-ratios/standards", {"items": bad}, expect=400)
    call("PUT", "/reports/financial-ratios/standards", {"items": [{"code": "khong_co", "min": 1, "max": None}]}, expect=400)
    mine = [dict(i, min=30) if i["code"] == "debt_assets" else i for i in items]
    check(call("PUT", "/reports/financial-ratios/standards", {"items": mine})["saved"] == 1, "lưu 1 chỉ số khác mặc định")
    r, x = ratios("2026-12-01", "2026-12-31")
    d = x["debt_assets"]
    check(d["status"] == "low" and d["previous_status"] == "ok" and d["standard"] == "30 ≤ H ≤ 60" and d["custom_standard"], f"tiêu chuẩn riêng: tháng 12 dưới chuẩn ({d})")
    call("PUT", "/reports/financial-ratios/standards", {"items": items})
    check(not any(s["custom"] for s in call("GET", "/reports/financial-ratios/standards")), "trả về mặc định")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from opening_balances where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
