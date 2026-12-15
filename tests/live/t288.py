import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: tiền / duyệt / công nợ — bù trừ khi có hoá đơn mua bị chặn thanh toán, thư nhắc nợ theo ngày đã chọn, phiếu lập từ đề nghị đã duyệt không duyệt lại,
# sửa bút toán huỷ ngoại tệ, loại tiền theo tài khoản ngân hàng, lãi lỗ bộ phận không phân bổ. Chạy: python -I tests/live/t288.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state288.json")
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

def rule(auto, skip, active=True):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'RPC'")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": "RPC", "doc_kind": "voucher", "doc_types": ["PC"], "min_amount": 0, "is_active": active,
                                     "note": None, "auto_post": True, "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


def status(vid):
    return sql(f"select v.status||' '||coalesce((select a.status from approval_requests a where a.voucher_id = v.id order by id desc limit 1), '-')||' '||"
               f"(select count(*) from ledger_entries where voucher_id = v.id) from vouchers v where v.id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T288", "name": "Don vi thu tien cong no", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    it = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 0, "is_active": True, "cost_method": "average"})["id"]
    p = call("POST", "/partners", {"code": "VL", "name": "Vang lai", "email": "a@example.invalid", "is_customer": True, "is_supplier": True, "is_active": True, "payment_terms_days": 0})["id"]

    def doc(t, date, amount, cur="VND", rate=1, acc=None, partner=None):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner or p, "partner_name": None,
                    "partner_address": None, "contact_person": None, "description": t, "header_account": acc or {"HD": "131", "MH": "331"}[t], "invoice_series": None, "invoice_no": None,
                    "invoice_date": None, "due_date": date, "order_id": None, "attachments_count": 0, "post": True, "currency": cur, "exchange_rate": rate,
                    "lines": [{"item_id": it, "warehouse_id": None, "quantity": 1, "unit_price": amount, "vat_rate": None, "account": "6427" if t == "MH" else None}]})["id"]

    def voucher(t, date, lines, expect=200, vid=None, **kw):
        return call("PUT" if vid else "POST", f"/vouchers/{vid}" if vid else "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": None, "partner_id": None,
                    "description": t, "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True, "lines": lines, **kw}, expect=expect)

    voucher("PK", "2026-01-02", [{"debit_account": "1111", "credit_account": "4111", "amount": 500_000_000}])

    # ---- Bù trừ công nợ khi có hoá đơn mua bị chặn thanh toán
    doc("HD", "2026-02-01", 10_000_000)
    m1 = doc("MH", "2026-02-01", 6_000_000); m2 = doc("MH", "2026-02-02", 3_000_000)
    sql(f"update vouchers set match_issues = 'Lech gia' where id = {m1}")
    c = call("GET", "/ar/offset/candidates")[0]
    check((c["ar"], c["ap"], c["ap_blocked"], c["max"]) == (10_000_000, 9_000_000, 6_000_000, 3_000_000), "đề xuất: phải trả 9tr, bị chặn 6tr, bù trừ tối đa 3tr")
    off = lambda a, ex=200: call("POST", "/ar/offset", {"date": "2026-02-10", "partner_id": p, "amount": a, "ar_account": None, "ap_account": None, "description": None}, expect=ex)
    e = off(4_000_000, 400)
    check("tối đa 3.000.000" in e["message"] and "bị chặn" in e["message"], e["message"])
    r = off(2_000_000)
    check(r["settled"] == 4_000_000 and sql(f"select sum(amount)::bigint from debt_settlements where company_id = {cid} and invoice_voucher_id = {m2}") == "2000000",
          "bù trừ 2tr: đối trừ cả hai bên, vào hoá đơn không bị chặn")
    c = call("GET", "/ar/offset/candidates")[0]
    check(c["max"] == 1_000_000, "còn bù trừ được 1tr")
    sql(f"update vouchers set match_issues = null where id = {m1}")
    check(call("GET", "/ar/offset/candidates")[0]["max"] == 7_000_000, "gỡ chặn → bù trừ được 7tr")

    # ---- Thư nhắc nợ theo ngày đã chọn (chưa cấu hình máy gửi → chỉ xét số khoản quá hạn)
    p2 = call("POST", "/partners", {"code": "K2", "name": "Khach 2", "email": "b@example.invalid", "is_customer": True, "is_active": True, "payment_terms_days": 0})["id"]
    doc("HD", "2026-02-01", 1_000_000, partner=p2)
    check(call("GET", f"/debt-reminders/preview?partnerId={p2}&date=2026-01-15")["invoices"] == 0, "xem trước 15/01: chưa có khoản quá hạn")
    e = call("POST", "/debt-reminders/send", {"partner_id": p2, "to": None, "attach": False, "account": "131", "date": "2026-01-15"}, expect=400)
    check("không có khoản nào quá hạn" in e["message"], "gửi theo đúng ngày xem trước")
    e = call("POST", "/debt-reminders/send", {"partner_id": p2, "to": None, "attach": False, "account": "131"}, expect=400)
    check("không có khoản nào" not in e["message"], f"không truyền ngày = hôm nay ({e['message']})")

    # ---- Lập phiếu từ đề nghị chi
    def req():
        q = call("POST", "/cash-requests", {"kind": "payment", "request_date": "2026-03-01", "due_date": None, "partner_id": None, "account": "6427", "amount": 1_000_000, "reason": "Chi"})["id"]
        call("POST", f"/cash-requests/{q}/submit", {}); call("POST", f"/cash-requests/{q}/approve", {"note": None})
        return q

    def make(q, expect=200, **kw):
        return call("POST", f"/cash-requests/{q}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-03-02", **kw}, expect=expect)

    r = make(req())
    check(status(r["voucher_id"]).startswith("posted - "), "không có quy trình → ghi sổ như cũ")
    rule(False, False); r = make(req())
    check(status(r["voucher_id"]).startswith("posted - "), "đề nghị đã duyệt: phiếu không phải duyệt lại dù có quy trình phiếu chi")
    e = voucher("PC", "2026-03-02", [{"debit_account": "6427", "amount": 1_000_000}], expect=400, header_account="1111")
    check("quy trình" in e["message"], "phiếu chi lập tay vẫn phải duyệt")
    sql(f"update approval_rules set is_active = false where company_id = {cid}")

    # ---- Loại tiền theo tài khoản ngân hàng
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["USD", "001", "NH", "1122", "USD"], ["VND", "002", "NH", "1121", "VND"]]))
    usd, vnd = (int(sql(f"select id from bank_accounts where company_id = {cid} and code = '{x}'")) for x in ("USD", "VND"))
    check(sql(f"select currency from bank_accounts where id = {usd}") == "USD", "có tài khoản ngân hàng USD")
    e = voucher("BC", "2026-03-05", [{"credit_account": "711", "amount": 1_000_000}], expect=400, bank_account_id=usd)
    check("tài khoản USD" in e["message"], e["message"])
    v = voucher("BC", "2026-03-05", [{"credit_account": "711", "amount": 100}], bank_account_id=usd, currency="USD", exchange_rate=25000)["id"]
    voucher("BC", "2026-03-05", [{"credit_account": "711", "amount": 1_000_000}], bank_account_id=vnd)

    # ---- Bút toán huỷ ngoại tệ
    r = call("POST", f"/vouchers/{v}/reverse", {"date": "2026-03-06", "description": None})
    e = voucher("PK", "2026-03-06", [{"debit_account": "711", "credit_account": "1122", "amount": 100}], expect=400, vid=r["id"], currency="USD", exchange_rate=26000)
    check("xoá bút toán huỷ" in e["message"], e["message"])
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account = '1122'") == "0", "bút toán huỷ còn nguyên, TK 1122 về 0")
    call("DELETE", f"/vouchers/{r['id']}")
    k = voucher("PK", "2026-03-06", [{"debit_account": "6427", "credit_account": "3388", "amount": 100_000}])["id"]
    r = call("POST", f"/vouchers/{k}/reverse", {"date": "2026-03-06", "description": None})
    voucher("PK", "2026-03-06", [{"debit_account": "3388", "credit_account": "6427", "amount": 100_000}], vid=r["id"], description="Sua dien giai")

    # ---- Lãi lỗ bộ phận: không phân bổ nhóm nào
    x = call("GET", "/segment-profit?from=2026-01-01&to=2026-12-31&common=none", expect=(200, 404))
    if x is None or "common_groups" not in x:
        x = call("GET", "/reports/segment-profit?from=2026-01-01&to=2026-12-31&common=none")
    check(x["common_groups"] == [], "common=none → không phân bổ nhóm nào")
    # Dữ liệu cho kịch bản giao diện erp-295
    doc("HD", "2026-04-01", 4_000_000, partner=p2)
    h = int(sql(f"select max(id) from vouchers where company_id = {cid} and voucher_type = 'HD'"))
    voucher("PT", "2026-04-02", [{"credit_account": "131", "amount": 1_500_000, "partner_id": p2}], header_account="1111", partner_id=p2)
    w = int(sql(f"select max(id) from vouchers where company_id = {cid} and voucher_type = 'PT'"))
    call("POST", "/debt-settlements", {"account": "131", "partner_id": p2, "items": [{"payment_voucher_id": w, "invoice_voucher_id": h, "opening_invoice_id": None, "amount": 1_500_000}]}, expect=(200, 404, 405))
    doc("HD", "2026-04-03", 200, cur="USD", rate=25000, partner=p2)
    sql(f"update vouchers set match_issues = 'Lech gia' where id = {m1}")
    req()
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        vs = f"(select id from vouchers where company_id = {cid})"
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from debt_settlements where company_id = {cid}; "
                  f"delete from debt_reminders where company_id = {cid}; delete from cash_requests where company_id = {cid}; delete from vouchers where company_id = {cid} and reversal_of is not null; "
                  f"delete from vouchers where company_id = {cid}; delete from bank_accounts where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
