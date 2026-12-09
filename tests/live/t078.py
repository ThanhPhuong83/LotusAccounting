import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state078.json")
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


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def pk(date, debit, credit, amount, desc="x"):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": date, "description": desc, "currency": "VND", "exchange_rate": 1, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount}]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T078", "name": "Don vi thu quyet toan TNDN", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2025-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000_000_000, ""], ["4111", "", 1_000_000_000]]))
    pk("2025-06-30", "1111", "5113", 500_000_000, "Doanh thu dich vu Q2")
    pk("2025-06-30", "6428", "1111", 300_000_000, "Chi phi Q2")
    q2 = call("POST", "/tax/cit", {"year": 2025, "quarter": 2})
    check(q2["amount"] == 40_000_000, f"tạm tính quý 2: 20% × 200 tr = {q2['amount']:,.0f}")
    call("POST", "/tax/payments", {"kind": "cit", "amount": 40_000_000, "date": "2025-07-20", "cash_account": "1111"})
    pk("2025-11-15", "1111", "5113", 50_000_000, "Doanh thu dich vu Q4")

    a = call("GET", "/tax/cit-annual?year=2025")
    check(a["payable"] == 50_000_000 and a["recorded"] == 40_000_000 and a["settlement"] is None and a["settlement_due"].startswith("2026-03-31"),
          f"quyết toán 2025: phải nộp 50 tr, đã ghi nhận 40 tr, hạn chênh lệch 31/03/2026")
    check(any("Lập bút toán chênh lệch quyết toán" in w for w in a["warnings"]), "cảnh báo gợi ý lập bút toán chênh lệch")
    r = call("POST", "/tax/cit-annual/settle", {"year": 2025})
    vid = r["voucher_id"]
    check(r["amount"] == 10_000_000, f"lập {r['voucher_no']}: chênh lệch 10 tr")
    check(sql(f"select posting_date||' '||string_agg(debit_account||'/'||credit_account||':'||amount_vnd::bigint, ' ') from vouchers v join voucher_lines l on l.voucher_id = v.id "
              f"where v.id = {vid} group by v.id") == "2025-12-31 8211/3334:10000000", "phiếu 31/12/2025 Nợ 8211 / Có 3334")
    call("POST", "/tax/cit-annual/settle", {"year": 2025}, expect=(400, 409))
    a = call("GET", "/tax/cit-annual?year=2025")
    check(a["settlement"]["voucher_no"] == r["voucher_no"] and not any("khác số quyết toán" in w for w in a["warnings"]), "quyết toán ghi nhận phiếu, hết cảnh báo lệch")

    s = call("GET", "/tax/payment-status?asOf=2026-03-15")
    R = {x["period"]: x for x in s["rows"] if x["kind"] == "cit"}
    check("Quyết toán năm 2025" in R and R["Quyết toán năm 2025"]["due"].startswith("2026-03-31") and R["Quyết toán năm 2025"]["status"] == "due"
          and R["Quyết toán năm 2025"]["interest"] + R["Quyết toán năm 2025"]["accruing"] == 0 and "Quý 4/2025" not in R,
          f"nộp thuế 15/03/2026: kỳ Quyết toán năm 2025 hạn 31/03, chưa quá hạn ({sorted(R)})")
    s = call("GET", "/tax/payment-status?asOf=2026-04-10")
    R = {x["period"]: x for x in s["rows"] if x["kind"] == "cit"}
    check(R["Quyết toán năm 2025"]["status"] == "overdue" and R["Quyết toán năm 2025"]["overdue_days"] == 10, f"10/04/2026: quá hạn 10 ngày ({R['Quyết toán năm 2025']['overdue_days']})")

    # Xoá phiếu → hết đánh dấu, chênh lệch (nếu lập lại bằng tay ngày 31/12) về kỳ quý 4.
    call("DELETE", f"/vouchers/{vid}")
    check(sql(f"select count(*) from cit_settlements where company_id = {cid}") == "0", "xoá phiếu → xoá đánh dấu quyết toán")
    pk("2025-12-31", "8211", "3334", 10_000_000, "Tu ghi tay")
    R = {x["period"]: x for x in call("GET", "/tax/payment-status?asOf=2026-03-15")["rows"] if x["kind"] == "cit"}
    check("Quý 4/2025" in R and "Quyết toán năm 2025" not in R, "bút toán ghi tay (không đánh dấu) vẫn vào quý 4 như trước")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
