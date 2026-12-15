import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (TODO đợt 6 — mua hàng): hộp hoá đơn đầu vào chỉ tính chứng từ đã ghi sổ là đã hạch toán; bảng kê hàng mua vào tách thuế GTGT hàng NK;
# biểu đồ mua hàng trừ giảm giá hàng mua, hàng về chưa có hoá đơn tính tới ngày cuối kỳ; Mua hàng phân tích gồm chi phí mua về sau / giảm giá;
# gợi ý đặt hàng giá lần trước theo từng nhà cung cấp; mẫu thư xem được với quyền xem chứng từ.
# Chạy: python -I tests/live/t292.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state292.json")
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


def status(*ids):
    return sql(f"select string_agg(status, ',' order by id) from vouchers where id = any(array[{','.join(str(i) for i in ids)}])")


def bal(acc):
    return int(sql(f"select coalesce(sum(debit - credit), 0)::bigint from ledger_entries where company_id = {st['cid']} and account like '{acc}%'"))


def submit(vid):
    return call("POST", "/approvals/submit", {"voucher_id": vid, "cash_request_id": None, "note": None})


def rule(on=True):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']}")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": "Phieu kho", "doc_kind": "voucher", "doc_types": ["XK", "NK", "CK", "CP"], "min_amount": 0, "is_active": on,
                                     "note": None, "auto_post": True, "auto_submit": False, "skip_submitter": True, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


if step == "run":
    cid = call("POST", "/companies", {"code": "T292", "name": "Don vi thu mua hang dot 6", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    sup = lambda code, tax: call("POST", "/partners", {"code": code, "name": "NCC " + code, "tax_code": tax, "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    n1, n2 = sup("N1", "0101000001"), sup("N2", "0101000002")
    A = call("POST", "/items", {"code": "A", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average",
                                "purchase_price": 900, "min_stock": 100, "max_stock": 200, "supplier_id": n1})["id"]

    def tv(t, date, lines, partner, acc="331", post=True, expect=200, inv=None, **kw):
        r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                 "partner_address": None, "contact_person": None, "description": t, "header_account": acc, "invoice_series": "C26TAA" if inv else None, "invoice_no": inv,
                 "invoice_date": date if inv else None, "due_date": date, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
                 "cost_method": "value", "lines": [{"warehouse_id": wh, "vat_rate": 10, "account": None, **l} for l in lines], **kw}, expect=expect)
        return r["id"] if expect == 200 else None

    # ---- Hộp hoá đơn đầu vào: chứng từ nháp chưa là đã hạch toán
    sql(f"""insert into input_invoices(company_id, seller_tax_code, seller_name, invoice_series, invoice_no, invoice_date, net_amount, vat_amount, total_amount)
            values ({cid}, '0101000001', 'NCC N1', 'C26TAA', '0000011', '2026-03-01', 10000, 1000, 11000)""")
    mh = tv("MH", "2026-03-01", [{"item_id": A, "quantity": 10, "unit_price": 1000}], n1, post=False, inv="0000011")
    box = lambda: [r for r in call("GET", "/input-invoices?from=2026-01-01&to=2026-12-31") if r["invoice_no"] == "0000011"][0]
    check(box()["status"] == "missing", f"hoá đơn mua còn nháp: chưa hạch toán ({box()['status']})")
    call("POST", f"/trade-vouchers/{mh}/post")
    check(box()["status"] == "booked", f"ghi sổ xong: đã hạch toán ({box()['status']})")

    # ---- Biểu đồ mua hàng: giảm giá hàng mua trừ giá trị mua
    src = int(sql(f"select id from trade_lines where voucher_id = {mh}"))
    gm = tv("CP", "2026-03-10", [{"item_id": A, "quantity": 10, "unit_price": None, "source_line_id": src}], n1, inv="0000012", price_only=True,
            costs=[{"description": "Giam gia", "account": None, "partner_id": None, "amount": 2000, "vat_rate": 10}])
    d = call("GET", "/reports/purchase-dashboard?from=2026-03-01&to=2026-03-31")
    check(float(d["kpi"]["net"]) == 8000, f"giá trị mua 10.000 − giảm giá 2.000 = {d['kpi']['net']}")

    # ---- Hàng về chưa có hoá đơn: tính tới ngày cuối kỳ
    hl = tv("MH", "2026-04-05", [{"item_id": A, "quantity": 5, "unit_price": 1000}], n2, invoice_later=True)
    sql(f"""with r as (insert into invoice_receipts(company_id, partner_id, receipt_date, invoice_series, invoice_no, invoice_date, net_amount, vat_amount)
                       values ({cid}, {n2}, '2026-05-10', 'C26TAA', '0000099', '2026-05-10', 5000, 500) returning id)
            update vouchers set invoice_receipt_id = (select id from r) where id = {hl}""")
    pend = lambda to: call("GET", f"/reports/purchase-dashboard?from=2026-01-01&to={to}")["pending_invoices"]
    check(pend("2026-04-30") == 1 and pend("2026-05-31") == 0 and pend("2026-03-31") == 0, f"chưa có hoá đơn tại 30/04: 1; tại 31/05: 0; tại 31/03: 0 ({pend('2026-04-30')}/{pend('2026-05-31')}/{pend('2026-03-31')})")

    # ---- Bảng kê hàng mua vào: có cột thuế GTGT hàng nhập khẩu
    ln = [r for r in call("GET", "/trade-vouchers/lines?type=MH,TM&from=2026-03-01&to=2026-03-31") if r["voucher_id"] == mh][0]
    check(float(ln["import_vat"]) == 0 and float(ln["vat_amount"]) + float(ln["net_amount"]) == float(ln["total_amount"]), "hàng mua trong nước: Thuế GTGT + Giá trị = Tổng thanh toán")

    # ---- Mua hàng phân tích: chi phí mua gồm giảm giá hàng mua (CP)
    rep = call("GET", "/report-engine/purchase/purchase-analysis/run?from=2026-03-01&to=2026-03-31&group1=item")
    row = rep["rows"][0]["cells"]
    check(float(row["goods"]) == 10000 and float(row["extra"]) == -2000 and float(row["qty"]) == 10, f"giá trị hàng 10.000, chi phí mua −2.000 (giảm giá), SL 10 ({row})")

    # ---- Gợi ý đặt hàng: giá lần trước theo nhà cung cấp
    tv("MH", "2026-06-01", [{"item_id": A, "quantity": 1, "unit_price": 1500}], n2)
    r = [x for x in call("GET", "/purchase/reorder") if x["item_id"] == A][0]
    sp = r["supplier_prices"] if isinstance(r["supplier_prices"], dict) else json.loads(r["supplier_prices"])
    check(r["supplier_id"] == n1 and float(r["unit_price"]) == 1000 and r["last_date"][:10] == "2026-03-01", f"NCC mặc định N1: giá lần trước của N1 = 1.000 ({r['unit_price']}, {r['last_date']})")
    check(float(sp[str(n2)]["price"]) == 1500, "có giá lần trước của N2 = 1.500 để đổi NCC")

    # ---- Mẫu thư: người chỉ có quyền xem chứng từ xem được, không sửa được
    rid = call("POST", "/roles", {"code": "T292V", "name": "Vai tro T292V", "permissions": ["voucher.view"]})["id"]
    st["role"] = rid; save()
    uid = call("POST", "/users", {"must_change_password": False, "username": "t292v", "full_name": "Nguoi dung T292V", "email": None, "password": "Thu@123456", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["user"] = uid; save()
    admin = H["Authorization"]
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t292v", "password": "Thu@123456"})["token"]
    kinds = call("GET", "/mail-templates")
    check(len(kinds) > 0, "quyền xem chứng từ: xem được danh sách mẫu thư")
    call("PUT", f"/mail-templates/{kinds[0]['key']}", {"templates": []}, expect=403)
    H["Authorization"] = admin
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if st.get("user"):
        print(sql(f"delete from audit_log where user_id = {st['user']}; delete from user_companies where user_id = {st['user']}; delete from users where id = {st['user']}"))
    if st.get("role"):
        print(sql(f"delete from roles where id = {st['role']}"))
    if cid:
        for q in (f"delete from input_invoices where company_id = {cid}; update vouchers set invoice_receipt_id = null where company_id = {cid}; delete from invoice_receipts where company_id = {cid}",
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}",
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
