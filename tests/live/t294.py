import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (TODO đợt 8 — phải thu / phải trả): hoá đơn đầu kỳ đã đối trừ không xoá / đổi TK, đối tượng / giảm dưới số đã đối trừ / nhập thay;
# xoá nhóm đối tượng đang dùng ở quy tắc chăm sóc khách bị chặn; hạn mặc định số trả trước của 136 / 138 theo số ngày khách trả trước.
# Chạy: python -I tests/live/t294.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state294.json")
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



def vch(t, date, lines, partner=None, post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
                                      "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T294", "name": "Don vi thu cong no dot 8", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/partners", {"code": "K1", "name": "Khach K1", "tax_code": None, "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    # ---- Hoá đơn đầu kỳ đã đối trừ
    oi = lambda **kw: {"id": None, "account": "131", "partner_id": k1, "invoice_no": "HD01", "invoice_date": "2025-12-01", "due_date": None, "amount": 5000000, "note": None, **kw}
    iid = call("POST", "/opening-invoices", oi())["id"]
    pt = vch("PT", "2026-01-10", [{"debit_account": "1111", "credit_account": "131", "amount": 3000000, "partner_id": k1}], k1)
    call("POST", "/debt-settlements", {"account": "131", "partner_id": k1, "items": [{"payment_voucher_id": pt, "invoice_voucher_id": None, "opening_invoice_id": iid, "amount": 3000000}]})
    call("DELETE", f"/opening-invoices/{iid}", expect=400)
    call("POST", "/opening-invoices", oi(id=iid, amount=2000000), expect=400)
    call("POST", "/opening-invoices", oi(id=iid, account="138"), expect=400)
    call("POST", "/opening-invoices", oi(id=iid, amount=4000000, note="sua ghi chu"))
    check(sql(f"select count(*) from debt_settlements where opening_invoice_id = {iid}") == "1", "đối trừ còn nguyên sau khi sửa số còn nợ (≥ số đã đối trừ)")
    hdr = ["account", "partner_code", "invoice_no", "invoice_date", "due_date", "amount", "note"]
    r = call("POST", "/import/opening-invoices?apply=true&replace=true", files=("oi.xlsx", xlsx(hdr, [["131", "K1", "HD02", "2025-12-05", None, 1000, None]]), "application/octet-stream"), expect=400)
    r = call("POST", "/import/opening-invoices?apply=true&replace=false", files=("oi.xlsx", xlsx(hdr, [["131", "K1", "HD01", "2025-12-01", None, 0, None]]), "application/octet-stream"))
    check(r["applied"] is False and any(x["action"] == "error" and "đối trừ" in (x["message"] or "") for x in r["rows"]), "nhập Excel số còn nợ 0 cho hoá đơn đã đối trừ: báo lỗi dòng")
    check(sql(f"select amount::bigint from opening_invoices where id = {iid}") == "4000000", "hoá đơn đầu kỳ vẫn còn")
    # ---- Nhóm đối tượng dùng ở quy tắc chăm sóc khách: không xoá được
    gid = call("POST", "/partner-groups", {"code": "NG1", "name": "Nhom 1", "credit_limit": None, "group_limit": None})["id"]
    admin = sql("select id from users where username = 'admin'")
    sql(f"insert into crm_care_rules(company_id, name, trigger, days, partner_group_id, subject, user_id) values ({cid}, 'R1', 'no_purchase', 30, {gid}, 'Goi khach', {admin})")
    call("DELETE", f"/partner-groups/{gid}", expect=409)
    check(sql(f"select partner_group_id from crm_care_rules where company_id = {cid}") == str(gid), "quy tắc chăm sóc vẫn giữ nhóm")
    # ---- Hạn mặc định số trả trước 138 theo số ngày khách trả trước
    sql(f"insert into company_settings(company_id) values ({cid}) on conflict (company_id) do nothing; update company_settings set prepay_days = 11, customer_prepay_days = 22 where company_id = {cid}")
    vch("PT", "2026-02-01", [{"debit_account": "1111", "credit_account": "1388", "amount": 700000, "partner_id": k1}], k1)
    a = call("GET", f"/reports/debt-aging?account=138&date=2026-02-10&partnerId={k1}")
    check(a["prepay_days"] == 22, f"138: hạn trả trước theo số ngày khách trả trước 22 ({a['prepay_days']})")
    a = call("GET", f"/reports/debt-aging?account=331&date=2026-02-10&partnerId={k1}")
    check(a["prepay_days"] == 11, f"331: theo số ngày trả trước NCC 11 ({a['prepay_days']})")
    print("DONE")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from crm_care_rules where company_id = {cid}; delete from debt_settlements where company_id = {cid}; delete from opening_invoices where company_id = {cid}",
                  f"delete from vouchers where company_id = {cid}; delete from company_settings where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from partner_groups where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
