import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state055.json")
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





def raw_get_full(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def bankv(t, date, amount, account, desc, bank, partner=None):
    line = {"debit_account": account if t == "BN" else "1121", "credit_account": account if t == "BC" else "1121", "amount": amount,
            "description": desc, "partner_id": partner, "job_id": None}
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1,
                                      "bank_account_id": bank, "header_account": "1121", "attachments_count": 0, "post": True, "lines": [line]})["id"]


def statement_xlsx():
    wb = openpyxl.Workbook(); ws = wb.active
    ws.append(["NGAN HANG TMCP NGOAI THUONG"]); ws.append(["SAO KE TAI KHOAN"]); ws.append(["So tai khoan: 0011002233", "", "Tu ngay 01/03/2026"]); ws.append([])
    ws.append(["STT", "Ngày giao dịch", "Số tham chiếu", "Diễn giải", "Ghi nợ", "Ghi có", "Số dư"])
    rows = [("03/03/2026", "FT1", "CONG TY A THANH TOAN HOA DON", None, 11_000_000, 111_000_000),
            ("05/03/2026", "FT2", "TT NCC01 TIEN HANG", 5_000_000, None, 106_000_000),
            ("06/03/2026", "FT3", "PHI CHUYEN TIEN", 11_000, None, 105_989_000),
            ("25/03/2026", "FT4", "TRA LAI TIEN GUI THANG 3", None, 25_000, 106_014_000),
            ("26/03/2026", "FT5", "Cong ty A chuyen tien dot 2", None, 2_000_000, 108_014_000)]
    for i, r in enumerate(rows, 1):
        ws.append([i, *r])
    ws.append(["", "Cộng", "", "", 5_011_000, 13_025_000, ""])
    b = io.BytesIO(); wb.save(b); return b.getvalue()


def upload_stmt(bank, content, expect=200):
    boundary = uuid.uuid4().hex
    data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"saoke.xlsx\"\r\n"
            "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(B + f"/bank-statements/import?bankAccountId={bank}", method="POST",
                                 headers={**H, "Content-Type": f"multipart/form-data; boundary={boundary}"}, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} POST /bank-statements/import -> {code} {txt[:250] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt)


if step == "run":
    cid = call("POST", "/companies", {"code": "T055", "name": "Don vi thu doi chieu NH", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Cong ty A", "x", "", ""], ["NCC01", "Nha cung cap B", "", "x", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002233", "bank_name": "Ngan hang VCB", "branch": None, "gl_account": "1121",
                                           "currency": "VND", "is_active": True})["id"]
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1121", "", 100_000_000, ""], ["4111", "", "", 100_000_000]]), True)
    v1 = bankv("BC", "2026-03-02", 11_000_000, "131", "Thu tien Cong ty A", bank, pid["KH01"])
    v2 = bankv("BN", "2026-03-05", 5_000_000, "331", "Tra tien NCC B", bank, pid["NCC01"])
    v3 = bankv("BN", "2026-03-20", 3_000_000, "331", "Tra tien NCC B dot 2", bank, pid["NCC01"])

    code, ct, data = raw_get_full("/bank-statements/template")
    check(code == 200 and data[:2] == b"PK", "tải tệp mẫu sao kê")
    r = upload_stmt(bank, statement_xlsx())
    check((r["lines"], r["matched"]) == (5, 2), "nhập 5 giao dịch (bỏ dòng tiêu đề, dòng Cộng), tự khớp 2")
    sid = r["id"]
    d = call("GET", f"/bank-statements/{sid}")
    L = {l["reference"]: l for l in d["lines"]}
    check((L["FT1"]["voucher_id"], L["FT1"]["match_kind"], L["FT2"]["voucher_id"]) == (v1, "auto", v2), "FT1 khớp BC ngày 02/03 (lệch 1 ngày), FT2 khớp BN cùng ngày")
    check((L["FT3"]["suggest_account"], L["FT4"]["suggest_account"], L["FT5"]["suggest_account"], L["FT5"]["suggest_partner_id"]) == ("6427", "515", "131", pid["KH01"]),
          "gợi ý: phí 6427, lãi 515, tiền khách 131 + đối tượng Cong ty A")
    s = d["summary"]
    print("   ", s)
    check((s["book_balance"], s["statement_unmatched"], s["book_unmatched"], s["statement_closing"], s["difference"]) == (103e6, 2_014_000, -3e6, 108_014_000, 0),
          "đối chiếu: sổ 103 + chưa ghi sổ 2,014 − chưa qua NH (−3) = sao kê 108,014 → lệch 0")
    check([b["voucher_id"] for b in d["book_unmatched"]] == [v3], "trên sổ chưa có trên sao kê: BN 3 tr ngày 20/03")
    upload_stmt(bank, statement_xlsx(), expect=409)

    call("POST", f"/bank-statements/{sid}/create-vouchers", {"lines": [{"line_id": L["FT3"]["id"], "account": "1121", "partner_id": None, "description": None}]}, expect=400)
    call("POST", f"/bank-statements/{sid}/create-vouchers", {"lines": [{"line_id": L["FT1"]["id"], "account": "131", "partner_id": pid["KH01"], "description": None}]}, expect=400)
    c = call("POST", f"/bank-statements/{sid}/create-vouchers", {"lines": [
        {"line_id": L["FT3"]["id"], "account": "6427", "partner_id": None, "description": None},
        {"line_id": L["FT4"]["id"], "account": "515", "partner_id": None, "description": None},
        {"line_id": L["FT5"]["id"], "account": "131", "partner_id": pid["KH01"], "description": None}]})
    types = [x["voucher_type"] for x in c["created"]]
    check(types == ["BN", "BC", "BC"], "lập BN phí, BC lãi, BC tiền khách")
    v_fee = c["created"][0]["voucher_id"]
    check(sql(f"select l.debit_account||'/'||l.credit_account||' '||l.amount_vnd::bigint||' '||v.bank_account_id from vouchers v join voucher_lines l on l.voucher_id = v.id where v.id = {v_fee}")
          == f"6427/1121 11000 {bank}", "BN phí: Nợ 6427 / Có 1121 11.000, đúng tài khoản ngân hàng")
    d = call("GET", f"/bank-statements/{sid}")
    s = d["summary"]
    check((s["statement_unmatched"], s["matched"], s["difference"], s["book_balance"]) == (0, 5, 0, 105_014_000), "sau lập chứng từ: 5/5 khớp, lệch 0, sổ 105,014")

    call("DELETE", f"/bank-statements/{sid}/lines/{L['FT2']['id']}/match")
    d = call("GET", f"/bank-statements/{sid}")
    check(v2 in [b["voucher_id"] for b in d["book_unmatched"]], "bỏ khớp FT2 → BN 5 tr trở lại danh sách trên sổ")
    call("POST", f"/bank-statements/{sid}/match", {"line_id": L["FT2"]["id"], "voucher_id": v3}, expect=400)
    call("POST", f"/bank-statements/{sid}/match", {"line_id": L["FT2"]["id"], "voucher_id": v2})
    d = call("GET", f"/bank-statements/{sid}")
    check(next(l for l in d["lines"] if l["reference"] == "FT2")["match_kind"] == "manual", "khớp tay FT2 với BN 5 tr")
    lst = call("GET", f"/bank-statements?bankAccountId={bank}")
    check(len(lst) == 1 and (lst[0]["lines"], lst[0]["matched"]) == (5, 5), "danh sách sao kê: 5/5")
    call("DELETE", f"/bank-statements/{sid}")
    check(sql(f"select count(*) from vouchers where id = {v_fee}") == "1" and call("GET", f"/bank-statements?bankAccountId={bank}") == [], "xoá sao kê: chứng từ đã lập vẫn còn")
    r2 = upload_stmt(bank, statement_xlsx())
    check(r2["matched"] == 5, "nhập lại sao kê: tự khớp cả 5 (gồm 3 chứng từ vừa lập)")
    st["sid"] = r2["id"]; save()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from bank_statements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from bank_accounts"), sql("select count(*) from bank_statements"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
