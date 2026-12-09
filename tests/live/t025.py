import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state025.json")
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



def pk(date, lines, desc="Thu 025", partner=None):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": desc,
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                   "attachments_count": 0, "post": True, "lines": lines})
    return r["id"]


def L(dr, cr, amt, partner=None, loan=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": None, "partner_id": partner, "job_id": None, "loan_id": loan}


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T025", "name": "Don vi thu phan he Tien", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Hạn thanh toán (ngày)"],
                         [["KH01", "Khách A", "x", "", 30], ["NCC01", "NCC B", "", "x", 15], ["BANKV", "Ngân hàng cho vay", "", "x", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán"], [["NH01", "0011001234567", "Vietcombank", "1121"]]), True)
    bank = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"],
                                 [["1111", "", 50_000_000, ""], ["1121", "", 100_000_000, ""], ["131", "KH01", 40_000_000, ""], ["242", "", 40_000_000, ""],
                                  ["331", "NCC01", "", 30_000_000], ["3411", "", "", 200_000_000]]), True)
    imp("opening-invoices", xlsx(["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ"],
                                 [["131", "KH01", "OI-1", "01/12/2025", "31/12/2025", 40_000_000]]), True)

    # ---- Khế ước vay
    loan = call("POST", "/loans", {"code": "KU01", "contract_no": "HDV-2026/01", "lender_id": pid["BANKV"], "account": "3411", "currency": "VND",
                                   "amount": 300_000_000, "interest_rate": 9, "start_date": "2025-06-30", "end_date": "2027-06-30", "opening_balance": 150_000_000,
                                   "note": None, "is_active": True})["id"]
    call("POST", "/loans", {"code": "KU02", "account": "1111", "amount": 1}, expect=400)
    call("POST", "/loans", {"code": "KU03", "account": "3411", "start_date": "2026-05-01", "end_date": "2026-01-01"}, expect=400)
    pk("2026-11-05", [L("1121", "3411", 100_000_000, loan=loan)], "Giải ngân khế ước KU01")
    pk("2026-11-10", [L("635", "1121", 750_000, loan=loan)], "Lãi vay tháng 11")
    pk("2026-11-20", [L("3411", "1121", 20_000_000, loan=loan)], "Trả gốc KU01")
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-11-20", "posting_date": "2026-11-20", "description": "x", "post": True,
                               "lines": [L("6427", "1111", 1000, loan=loan)]}, expect=400)
    call("DELETE", f"/loans/{loan}", expect=(400, 409))
    check(sql(f"select count(*) from ledger_entries where company_id={cid} and loan_id={loan}") == "3", "khế ước chỉ ghi ở bên TK vay / lãi (3 dòng sổ)")

    lr = call("GET", "/reports/loans?from=2026-11-01&to=2026-11-30")
    print("   vay:", [(r["code"], r["opening"], r["drawn"], r["repaid"], r["closing"], r["interest"], r["monthly_interest"], r["status"]) for r in lr])
    k = [r for r in lr if r["code"] == "KU01"][0]; u = [r for r in lr if r["loan_id"] is None][0]
    check((k["opening"], k["drawn"], k["repaid"], k["closing"], k["interest"], k["monthly_interest"]) == (150e6, 100e6, 20e6, 230e6, 750000, 1725000)
          and u["opening"] == 50e6, "báo cáo tiền vay: KU01 dư 230tr, lãi 750k, ước 1,725tr/tháng; 50tr chưa ghi khế ước")

    # ---- Số dư quỹ & ngân hàng, phát sinh theo ngày, nhật ký thu / chi
    cb = call("GET", "/reports/cash-balances?from=2026-11-01&to=2026-11-30")
    print("   số dư:", [(r["account"], r["bank"], r["opening"], r["debit"], r["credit"], r["closing"]) for r in cb])
    b1 = [r for r in cb if r["account"] == "1121"][0]
    check(len([r for r in cb if r["account"] == "1121"]) == 1 and "NH01" in b1["bank"] and b1["closing"] == 179_250_000, "1121 gộp vào TK ngân hàng duy nhất, cuối kỳ 179,25tr")
    ad = call("GET", "/reports/account-daily?account=1121&from=2026-11-01&to=2026-11-30")
    print("   theo ngày:", ad["opening"], [(r["date"][:10], r["debit"], r["credit"], r["closing"]) for r in ad["rows"]])
    check(ad["opening"] == 100e6 and len(ad["rows"]) == 3 and ad["rows"][-1]["closing"] == 179_250_000, "phát sinh theo ngày 1121")
    jr = call("GET", "/reports/cash-journal?kind=receipt&account=112&from=2026-11-01&to=2026-11-30")
    jp = call("GET", "/reports/cash-journal?kind=payment&account=112&from=2026-11-01&to=2026-11-30")
    check(jr["total"] == 100e6 and jr["by_contra"][0]["account"] == "3411" and jp["total"] == 20_750_000 and len(jp["by_contra"]) == 2, "nhật ký thu / chi tiền gửi")
    call("GET", "/reports/cash-journal?kind=receipt&account=131&from=2026-11-01&to=2026-11-30", expect=400)

    # ---- Lập phiếu thu / chi từ hoá đơn
    oi = call("GET", f"/cash/open-invoices?kind=receipt&partnerId={pid['KH01']}")
    check(len(oi["rows"]) == 1 and oi["rows"][0]["remaining"] == 40e6, "hoá đơn còn nợ KH01")
    r = call("POST", "/cash/from-invoices", {"kind": "receipt", "partner_id": pid["KH01"], "cash_account": "1111", "date": "2026-11-25",
                                              "items": [{"invoice_voucher_id": None, "opening_invoice_id": oi["rows"][0]["opening_id"], "amount": 25_000_000}]})
    print("   lập:", r)
    check(r["voucher_type"] == "PT" and sql(f"select count(*)||'/'||sum(amount) from debt_settlements where company_id={cid}") == "1/25000000.00",
          "lập phiếu thu + đối trừ đích danh 25tr")
    oi = call("GET", f"/cash/open-invoices?kind=receipt&partnerId={pid['KH01']}")
    check(oi["rows"][0]["remaining"] == 15e6, "hoá đơn còn 15tr")
    call("POST", "/cash/from-invoices", {"kind": "receipt", "partner_id": pid["KH01"], "cash_account": "1111", "date": "2026-11-25",
                                         "items": [{"opening_invoice_id": oi["rows"][0]["opening_id"], "amount": 16_000_000}]}, expect=400)
    pk("2026-11-02", [L("6427", "331", 10_000_000, partner=pid["NCC01"])], "Dịch vụ NCC01", partner=pid["NCC01"])
    op = call("GET", f"/cash/open-invoices?kind=payment&partnerId={pid['NCC01']}")
    print("   NCC01:", [(x["doc_no"], x["remaining"]) for x in op["rows"]], "chưa chi tiết", op["undetailed"])
    call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": pid["NCC01"], "cash_account": "1121", "date": "2026-11-26",
                                         "items": [{"invoice_voucher_id": op["rows"][0]["voucher_id"], "amount": 10_000_000}]}, expect=400)   # thiếu ngân hàng
    r = call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": pid["NCC01"], "cash_account": "1121", "bank_account_id": bank, "date": "2026-11-26",
                                              "items": [{"invoice_voucher_id": op["rows"][0]["voucher_id"], "amount": 10_000_000}]})
    check(r["voucher_type"] == "BN", "trả qua ngân hàng → giấy báo nợ")

    # ---- Đề nghị thu / chi
    q = call("POST", "/cash-requests", {"kind": "payment", "request_date": "2026-11-27", "due_date": "2026-11-30", "partner_id": pid["NCC01"],
                                        "requester": "Phòng mua", "account": "331", "amount": 5_000_000, "reason": "Tạm ứng NCC"})["id"]
    call("POST", "/cash-requests", {"kind": "payment", "request_date": "2026-11-27", "account": "1111", "amount": 1, "reason": "x"}, expect=400)
    call("POST", "/cash-requests", {"kind": "payment", "request_date": "2026-11-27", "account": "331", "amount": 1, "reason": "x"}, expect=400)  # 331 cần đối tượng
    call("POST", f"/cash-requests/{q}/approve", {"note": None}, expect=400)        # chưa gửi
    call("POST", f"/cash-requests/{q}/voucher", {"cash_account": "1111", "date": "2026-11-28"}, expect=400)
    call("POST", f"/cash-requests/{q}/submit", {})
    call("POST", f"/cash-requests/{q}/approve", {"note": "Đồng ý"})
    v = call("POST", f"/cash-requests/{q}/voucher", {"cash_account": "1111", "date": "2026-11-28"})
    lst = {x["id"]: x for x in call("GET", "/cash-requests")}
    check(v["voucher_type"] == "PC" and lst[q]["status"] == "done" and lst[q]["voucher_no"] == v["voucher_no"] and lst[q]["decision_note"] == "Đồng ý",
          "đề nghị chi: gửi → duyệt → lập phiếu chi")
    q2 = call("POST", "/cash-requests", {"kind": "receipt", "request_date": "2026-11-27", "partner_id": pid["KH01"], "account": "131", "amount": 3_000_000, "reason": "Thu nợ"})["id"]
    call("POST", f"/cash-requests/{q2}/submit", {})
    call("POST", f"/cash-requests/{q2}/reject", {"note": ""}, expect=400)
    call("POST", f"/cash-requests/{q2}/reject", {"note": "Chưa đúng số"})
    call("POST", "/cash-requests", {"id": q2, "kind": "receipt", "request_date": "2026-11-27", "partner_id": pid["KH01"], "account": "131", "amount": 2_000_000, "reason": "Thu nợ"})
    call("DELETE", f"/cash-requests/{q}", expect=400)
    call("DELETE", f"/cash-requests/{q2}")
    check(True, "từ chối có lý do → sửa → xoá nháp; đề nghị đã lập phiếu không xoá")

    # ---- In nhiều chứng từ
    code, body = raw_get("/vouchers/pdf-batch?type=PK&from=2026-11-01&to=2026-11-30&status=posted")
    check(code == 200 and body[:4] == b"%PDF", f"in nhiều phiếu kế toán ({len(body)} byte)")
    code, _ = raw_get("/vouchers/pdf-batch?type=PT&from=2026-01-01&to=2026-01-31")
    check(code == 404, "không có chứng từ → 404")
    open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "batch.pdf"), "wb").write(body)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from cash_requests where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from loan_contracts"), sql("select count(*) from cash_requests"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
