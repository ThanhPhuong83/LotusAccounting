import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state039.json")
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

def ln(item, qty, wh, price=None, ol=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None, "order_line_id": ol,
            "source_line_id": None, "source_opening_id": None}


def hd(date, partner, lines, sp=None, order=None, t="HD"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Chung tu", "header_account": "131" if t == "HD" else "331",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp}


def order(kind, date, partner, lines, sp=None, valid=None, src=None, delivery=None):
    return {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": "open",
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10} for i, q, p in lines],
            "currency": "VND", "exchange_rate": 1, "valid_until": valid, "salesperson_id": sp, "source_order_id": src}


def pk(date, debit, credit, amount, desc):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": None, "job_id": None}]}


if step == "run":
    import datetime
    cid = call("POST", "/companies", {"code": "T039", "name": "Don vi thu He thong", "tax_code": "0109999999", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    s = call("GET", "/system/settings")
    check((s["vat_period"], s["cit_rate"], s["noncash_threshold"], s["large_cash_threshold"], s["draft_age_days"], s["holidays"]) == ("M", 20, 5e6, 20e6, 30, []), "mặc định")
    call("PUT", "/system/settings", {"vat_period": "X"}, expect=400)
    call("PUT", "/system/settings", {"cit_rate": 60}, expect=400)
    call("PUT", "/system/settings", {"draft_age_days": 0}, expect=400)
    s = call("PUT", "/system/settings", {"vat_period": "q", "cit_rate": 15, "noncash_threshold": 10_000_000, "large_cash_threshold": 5_000_000, "draft_age_days": 10,
                                         "holidays": ["2026-05-01", "2026-04-30", "2027-02-01", "2026-04-30"]})
    check(s["vat_period"] == "Q" and [h[:10] for h in s["holidays"]] == ["2026-04-30", "2026-05-01", "2027-02-01"], "lưu: quý, 3 ngày lễ (bỏ trùng, sắp xếp)")

    cal = call("GET", "/tax/calendar?year=2026")
    check(len(cal) == 9, "lịch theo quý (mặc định theo tuỳ chọn) — từ 2026 không còn lệ phí môn bài")
    vat_q1 = [x for x in cal if "GTGT, TNCN quý 1" in x["title"]][0]
    cit_q4 = [x for x in call("GET", "/tax/calendar?year=2027") if "TNDN quý 4/2026" in x["title"]][0]
    check(vat_q1["due_date"].startswith("2026-05-04") and cit_q4["due_date"].startswith("2027-02-02"),
          "hạn 30/4 (lễ) → 1/5 (lễ) → 2–3/5 (cuối tuần) → 04/05; 30/01/2027 thứ Bảy → 01/02 lễ → 02/02")
    check(len(call("GET", "/tax/calendar?year=2026&period=M")) == 17, "chọn tay theo tháng vẫn được")
    check(call("GET", "/tax/cit?year=2026&quarter=1")["rate"] == 15, "TNDN dùng thuế suất 15% từ tuỳ chọn")
    check(call("GET", "/tax/cit?year=2026&quarter=1&rate=20")["rate"] == 20, "nhập tay thuế suất vẫn được")
    check(call("GET", "/tax/noncash-payments?from=2026-01-01&to=2026-03-31")["threshold"] == 10e6, "ngưỡng hoá đơn mua 10tr từ tuỳ chọn")

    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 50_000_000, ""], ["4111", "", "", 50_000_000]]), True)
    call("POST", "/vouchers", {**pk("2026-11-20", "6422", "1111", 6_000_000, "Chi tiep khach"), "voucher_type": "PC"})
    d15 = (datetime.date.today() - datetime.timedelta(days=15)).isoformat()
    call("POST", "/vouchers", {**pk(d15, "6422", "1111", 1_000_000, "Nhap"), "post": False})
    an = {r["rule"]: r for r in call("GET", f"/reports/voucher-anomalies?from=2026-11-01&to={datetime.date.today().isoformat()}")["rows"]}
    check("large_cash_payment" in an and "5.000.000" in an["large_cash_payment"]["detail"].replace(",", "."), "chi tiền mặt 6tr ≥ ngưỡng 5tr: " + an.get("large_cash_payment", {}).get("detail", ""))
    check("old_draft" in an, "nháp 15 ngày > 10 ngày theo tuỳ chọn")
    td = json.loads(call("POST", "/assistant/tools/tax_deadlines", {})["content"])
    check(td["vat_period"] == "quý", "công cụ trợ lý dùng kỳ quý theo tuỳ chọn")

    # ---- Nhật ký
    req = urllib.request.Request(B + "/auth/login", method="POST", headers={"Content-Type": "application/json"}, data=json.dumps({"username": "admin", "password": "sai-mat-khau"}).encode())
    try:
        urllib.request.urlopen(req)
    except urllib.error.HTTPError as e:
        check(e.code == 401, "đăng nhập sai → 401")
    tok = call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
    H["Authorization"] = "Bearer " + tok
    au = call("GET", "/system/audit?action=login_failed")
    check(au["total"] >= 1 and "admin" in au["rows"][0]["detail"] and au["rows"][0]["entity"] == "auth", "nhật ký ghi đăng nhập sai kèm tên + IP: " + au["rows"][0]["detail"])
    check(call("GET", "/system/audit?action=login")["total"] >= 1, "nhật ký đăng nhập thành công")
    au = call("GET", "/system/audit?entity=settings")
    check(au["total"] == 1 and "GTGT Q" in au["rows"][0]["detail"], "nhật ký sửa tuỳ chọn đơn vị (chỉ của đơn vị này)")
    check(call("GET", "/system/audit?entity=voucher&q=PC")["total"] >= 1, "tìm theo số chứng từ")
    call("GET", "/system/audit?from=2026-12-31&to=2026-01-01", expect=400)

    # ---- Sao lưu
    code, body = raw_get("/system/backup")
    check(code == 200 and body[:2] == b"PK", f"tải tệp sao lưu ({len(body)} byte)")
    wb = openpyxl.load_workbook(io.BytesIO(body))
    print("   trang:", wb.sheetnames)
    check(wb.sheetnames[0] == "Thong tin" and "Chung tu" in wb.sheetnames and "But toan" in wb.sheetnames, "đủ trang thông tin, chứng từ, bút toán")
    check(wb["Chung tu"].max_row - 1 == int(sql(f"select count(*) from vouchers where company_id = {cid}")), "số chứng từ trong tệp = trong CSDL")
    check(wb["So du dau ky"].max_row - 1 == 2, "2 dòng số dư đầu kỳ")
    check(call("GET", "/system/audit?action=export")["total"] == 1, "nhật ký ghi lần sao lưu")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from company_settings"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
