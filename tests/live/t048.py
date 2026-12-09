import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state048.json")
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


def pk(date, debit, credit, amount, desc, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]}


def adj(year, quarter, kind, amount, desc="x", expect=200):
    return call("POST", "/tax/cit-adjustments", {"year": year, "quarter": quarter, "kind": kind, "description": desc, "amount": amount, "account": None, "source": None}, expect=expect)


def raw_post(path, body):
    req = urllib.request.Request(B + path, method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def vals(a):
    return {l["code"]: l["value"] for l in a["lines"]}




def raw_get_full(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def ln(item, price, vat):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 1, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def tv(t, date, partner, lines):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban hang", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


def pkvat(date, amount, base, desc, partner):
    v = pk(date, "131", "33311", amount, desc, partner)
    v["lines"][0]["vat_rate"] = 8
    v["lines"][0]["vat_base"] = base
    return v



def loan(code, amount, rate, start, term, method, accrue=True, end=None, expect=200, **kw):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": kw.get("lender"), "account": "3411", "currency": "VND", "amount": amount,
         "interest_rate": rate, "start_date": start, "end_date": end, "opening_balance": 0, "repayment_method": method, "term_months": term,
         "payment_day": kw.get("day"), "accrue_interest": accrue, "note": None, "is_active": True}
    return call("POST", "/loans", b, expect=expect)


def pkl(date, debit, credit, amount, desc, loan_id):
    v = pk(date, debit, credit, amount, desc)
    v["lines"][0]["loan_id"] = loan_id
    return v


def lines_of(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint||' L'||coalesce(loan_id::text,'-'), ', ' order by line_no) from voucher_lines where voucher_id = {vid}")





def hdd(partner, date, price):
    v = tv("HD", date, partner, [ln(IT, price, 10)])
    v["due_date"] = None
    return call("POST", "/trade-vouchers", v)


def put_tpl(templates, expect=200):
    return call("PUT", "/mail-templates/debt-reminder", {"templates": templates}, expect=expect)


def pv(partner):
    return call("GET", f"/debt-reminders/preview?partnerId={partner}&date=2026-12-08")


if step == "run":
    cid = call("POST", "/companies", {"code": "T048", "name": "Don vi thu mau thu", "tax_code": "0105555555", "address": "Ha Noi", "phone": "024 1234", "email": "ketoan@example.com",
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế", "Email"],
                         [["KH01", "Khach A & Co", "x", "", "", "a@example.com"], ["KH02", "Khach B", "x", "", "", "b@example.com"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    IT = int(sql(f"select id from items where company_id = {cid}"))
    call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002233", "bank_name": "Ngan hang VCB", "branch": "Ha Noi", "gl_account": "1121",
                                    "currency": "VND", "is_active": True})
    hdd(pid["KH01"], "2026-09-01", 10_000_000)
    hdd(pid["KH01"], "2026-11-20", 5_000_000)
    hdd(pid["KH02"], "2026-11-28", 2_000_000)

    g = call("GET", "/mail-templates/debt-reminder")
    check(g["is_default"] and len(g["templates"]) == 1 and g["templates"][0]["min_days"] == 0 and len(g["fields"]) == 15, "chưa có mẫu riêng: 1 mẫu mặc định, 15 trường")
    p = pv(pid["KH01"])
    check(p["subject"] == "Don vi thu mau thu: thông báo công nợ quá hạn đến ngày 08/12/2026" and p["template_min_days"] == 0, "thư mặc định: tiêu đề như trước")
    check("Kính gửi Khach A &amp; Co" in p["html"] and "<table" in p["html"] and "16.500.000" in p["html"] and "Mã số thuế: 0105555555" in p["html"],
          "thư mặc định: lời chào, bảng 2 hoá đơn 16,5 tr, khối ký tên")

    put_tpl([{"min_days": 0, "subject": "x", "body": "Kính gửi {{ten_kach}}"}], expect=400)
    put_tpl([{"min_days": 0, "subject": "a", "body": "b"}, {"min_days": 0, "subject": "c", "body": "d"}], expect=400)
    put_tpl([{"min_days": 0, "subject": "{{bang_hoa_don}}", "body": "b"}], expect=400)
    put_tpl([{"min_days": d, "subject": "a", "body": "b"} for d in range(6)], expect=400)
    put_tpl([{"min_days": 0, "subject": " ", "body": "b"}], expect=400)
    put_tpl([
        {"min_days": 0, "subject": "Nhắc thanh toán — {{ten_don_vi}}", "body": "Chào {{ten_khach}},\nmong Quý khách thanh toán {{tong_qua_han}} đồng.\n\n{{bang_hoa_don}}\n\n{{chu_ky}}"},
        {"min_days": 60, "subject": "THƯ CẢNH BÁO NỢ QUÁ HẠN {{qua_han_lau_nhat}} NGÀY — {{ma_khach}}",
         "body": "Kính gửi {{ten_khach}},\n\nKhoản nợ đã quá hạn {{qua_han_lau_nhat}} ngày, tổng {{tong_qua_han}} đồng ({{so_khoan}} khoản).\n\n{{bang_hoa_don}}\n\nChuyển khoản về:\n\n{{tai_khoan_nhan}}\n\n{{chu_ky}}"},
    ])
    g = call("GET", "/mail-templates/debt-reminder")
    check(not g["is_default"] and [t["min_days"] for t in g["templates"]] == [0, 60], "đã lưu 2 mức: 0 và 60 ngày")
    p1 = pv(pid["KH01"])
    print("   KH01:", p1["subject"], p1["template_min_days"])
    check(p1["template_min_days"] == 60 and p1["subject"] == "THƯ CẢNH BÁO NỢ QUÁ HẠN 98 NGÀY — KH01", "KH01 quá hạn lâu nhất 98 ngày → mẫu từ 60 ngày")
    check("0011002233" in p1["html"] and "Ngan hang VCB, Ha Noi" in p1["html"] and "(2 khoản)" in p1["html"] and "16.500.000" in p1["html"],
          "thư cảnh báo: tài khoản nhận tiền, số khoản, tổng quá hạn")
    p2 = pv(pid["KH02"])
    check(p2["template_min_days"] == 0 and p2["subject"] == "Nhắc thanh toán — Don vi thu mau thu" and "Chào Khach B,<br/>mong Quý khách thanh toán 2.200.000 đồng." in p2["html"],
          "KH02 quá hạn 10 ngày → mẫu mặc định của đơn vị, xuống dòng giữ nguyên")
    t = call("POST", "/mail-templates/debt-reminder/preview", {"partner_id": pid["KH02"], "subject": "Thử {{ten_khach}}", "body": "<b>đậm?</b> {{tong_qua_han}}"})
    check(t["subject"] == "Thử Khach B" and "&lt;b&gt;đậm?&lt;/b&gt; 2.200.000" in t["html"], "xem thử mẫu chưa lưu; thẻ HTML gõ tay hiện thành chữ")
    call("POST", "/mail-templates/debt-reminder/preview", {"partner_id": pid["KH02"], "subject": "x", "body": "{{sai}}"}, expect=400)
    put_tpl([])
    check(call("GET", "/mail-templates/debt-reminder")["is_default"] and pv(pid["KH01"])["template_min_days"] == 0, "danh sách trống → về mẫu mặc định")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'mail_templates'") == "2", "lưu mẫu ghi nhật ký")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from mail_templates"), sql("select count(*) from bank_accounts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
