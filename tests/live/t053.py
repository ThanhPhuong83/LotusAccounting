import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state053.json")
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




def so(partner, price, oid=None, override=False, expect=200):
    b = {"kind": "SO", "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": partner, "description": None, "status": "open",
         "lines": [{"item_id": IT, "description": None, "quantity": 1, "unit_price": price, "discount_rate": None, "discount_amount": None, "vat_rate": 10}],
         "currency": "VND", "exchange_rate": 1, "valid_until": None, "salesperson_id": None, "source_order_id": None, "credit_override": override}
    return call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect=expect)


def hd_(partner, price, order=None, order_line=None, override=False, expect=200):
    v = tv("HD", "2026-03-05", partner, [ln(IT, price, 10)])
    v["order_id"] = order
    v["lines"][0]["order_line_id"] = order_line
    v["credit_override"] = override
    return call("POST", "/trade-vouchers", v, expect=expect)


def settings(include_orders=True):
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0, "include_orders": include_orders})


def check_(partner, amount, **kw):
    q = "&".join([f"partnerId={partner}", f"amount={amount}"] + [f"{k}={v}" for k, v in kw.items()])
    return call("GET", "/credit/check?" + q)


if step == "run":
    cid = call("POST", "/companies", {"code": "T053", "name": "Don vi thu han muc nhom", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"],
                         [["KH01", "Cua hang 1", "x", "", ""], ["KH02", "Cua hang 2", "x", "", ""], ["KH03", "Khach le", "x", "", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    IT = int(sql(f"select id from items where company_id = {cid}"))
    call("POST", "/partner-groups", {"code": "X", "name": "Sai", "credit_limit": None, "group_limit": -1}, expect=400)
    g = call("POST", "/partner-groups", {"code": "ABC", "name": "Chuoi ABC", "credit_limit": 100_000_000, "group_limit": 150_000_000})["id"]
    for code in ("KH01", "KH02"):
        row = next(p for p in call("GET", "/partners") if p["code"] == code)
        row["group_id"] = g
        call("PUT", f"/partners/{row['id']}", row)
    settings()

    so1 = so(pid["KH01"], 60_000_000)["id"]
    so(pid["KH02"], 50_000_000)
    c = check_(pid["KH02"], 33_000_000)
    print("   ", c["messages"])
    check(c["over_limit"] and c["blocked"] and any(m.startswith("Vượt hạn mức chung nhóm Chuoi ABC 4.000.000") for m in c["messages"])
          and not any(m.startswith("Vượt hạn mức nợ") for m in c["messages"]), "KH02 đơn 33 tr: riêng 88 ≤ 100 nhưng cả nhóm 121 + 33 = 154 > 150")
    so(pid["KH02"], 30_000_000, expect=409)
    so(pid["KH03"], 400_000_000)
    ol = int(sql(f"select id from order_lines where order_id = {so1}"))
    hd_(pid["KH01"], 60_000_000, order=so1, order_line=ol)
    ov = call("GET", "/credit/overview")
    grp = ov["groups"]
    print("   nhóm:", grp)
    check(len(grp) == 1 and (grp[0]["group_code"], grp[0]["members"], grp[0]["exposure"], grp[0]["available"], grp[0]["status"]) == ("ABC", 2, 121e6, 29e6, "ok"),
          "lập HĐ từ đơn: tổng nhóm vẫn 121 tr (66 dư nợ + 55 đơn mở), còn được nợ 29 tr")
    hd_(pid["KH01"], 30_000_000, expect=409)
    hd_(pid["KH01"], 30_000_000, override=True)
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'") == "1", "duyệt vượt hạn mức nhóm ghi nhật ký")
    g2 = call("GET", "/credit/overview")["groups"][0]
    check((g2["exposure"], g2["status"]) == (154e6, "over"), "sau duyệt vượt: nhóm 154 tr > 150 → vượt")
    settings(include_orders=False)
    g3 = call("GET", "/credit/overview")["groups"][0]
    check(g3["exposure"] == 99e6, "tắt tính đơn mở: tổng nhóm chỉ dư nợ 66 + 33 = 99 tr")
    check(call("GET", "/partner-groups")[0]["group_limit"] == 150e6, "danh mục nhóm lưu hạn mức chung")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from credit_settings"), sql("select count(*) from partner_groups"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
