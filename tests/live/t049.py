import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state049.json")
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






def company(code, name, tax):
    return call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": None, "phone": None, "email": None,
                                       "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]


def setup(cid, partners, cash):
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], partners), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", cash, ""], ["4111", "", "", cash]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    return pid, int(sql(f"select id from items where company_id = {cid}"))


def fs(code, ids, frm="2026-01-01", to="2026-12-31", expect=200):
    return call("GET", f"/reports/financial-combined?code={code}&from={frm}&to={to}&companies={ids}", expect=expect)


if step == "run":
    a = company("T049A", "Cong ty me A", "0101000001"); st["cids"] = [a]; save()
    b = company("T049B", "Cong ty con B", "0101000002"); st["cids"] = [a, b]; save()
    pa, ia = setup(a, [["KHB", "Cong ty con B", "x", "", "0101000002"], ["KH9", "Khach ngoai", "x", "", "0109999999"]], 500_000_000)
    H["X-Company-Id"] = str(a)
    call("POST", "/trade-vouchers", tv("HD", "2026-03-10", pa["KHB"], [ln(ia, 100_000_000, 10)]))
    call("POST", "/trade-vouchers", tv("HD", "2026-03-11", pa["KH9"], [ln(ia, 50_000_000, 10)]))
    pb, ib = setup(b, [["NCCA", "Cong ty me A", "", "x", "0101000001"]], 300_000_000)
    H["X-Company-Id"] = str(b)
    m = tv("MH", "2026-03-12", pb["NCCA"], [ln(ib, 100_000_000, 10)]); m["header_account"] = "331"; m["lines"][0]["account"] = "6427"
    call("POST", "/trade-vouchers", m)
    H.pop("X-Company-Id", None)

    fs("B09", f"{a},{b}", expect=400); fs("B02", "", expect=400); fs("B02", f"{a},x", expect=400)
    fs("B02", f"{a},999999", expect=403)
    r = fs("B02", f"{a},{b}")
    check([c["code"] for c in r["companies"]] == ["T049A", "T049B"], "2 đơn vị theo mã")
    ln01 = next(l for l in r["lines"] if l["code"] == "01")
    print("   [01]:", ln01["values"], ln01["total"])
    check(ln01["values"] == [150e6, 0] and ln01["total"] == 150e6, "doanh thu [01]: A 150 tr + B 0 = 150 tr")
    check(all(l["total"] == sum(l["values"]) for l in r["lines"] if l["values"] is not None), "mọi chỉ tiêu: tổng = cộng các đơn vị")
    l50 = next(l for l in r["lines"] if l["code"] == "50")
    print("   [50]:", l50["values"], l50["total"])
    check(l50["values"][0] == 150e6 and l50["values"][1] < 0 and l50["total"] == 150e6 + l50["values"][1], "lợi nhuận [50]: A lãi 150, B chịu chi phí dịch vụ mua")
    it = r["intercompany"]
    print("   nội bộ:", [(x["company_code"], x["kind"], x["counterpart"], x["amount"]) for x in it["rows"]])
    check(it["kind"] == "trades" and sorted((x["company_code"], x["kind"], x["counterpart"], x["amount"]) for x in it["rows"])
          == [("T049A", "sale", "T049B", 100e6), ("T049B", "purchase", "T049A", 100e6)], "giao dịch nội bộ: A bán B 100 tr, B mua A 100 tr; khách ngoài không vào")
    r1 = fs("B01", f"{a},{b}", to="2026-12-31")
    bal = sorted((x["company_code"], x["account"], x["counterpart"], x["debit"], x["credit"]) for x in r1["intercompany"]["rows"])
    print("   số dư nội bộ:", bal)
    check(bal == [("T049A", "131", "T049B", 110e6, 0), ("T049B", "331", "T049A", 0, 110e6)], "B01: A phải thu B 110 tr, B phải trả A 110 tr")
    l270 = next(l for l in r1["lines"] if l["code"] == "270")
    l440 = next(l for l in r1["lines"] if l["code"] == "440")
    check(l270["total"] == l440["total"] and l270["total"] == sum(l270["values"]), "B01 tổng hợp: tổng tài sản = tổng nguồn vốn")
    check(any(w.startswith("T049A: ") for w in r1["warnings"]), "cảnh báo từng đơn vị có tiền tố mã đơn vị")
    r3 = fs("B03", f"{a},{b}")
    check(len(r3["companies"]) == 2 and r3["intercompany"]["kind"] == "trades", "B03 tổng hợp chạy được")
    one = fs("B02", f"{a},1")
    check(one["intercompany"]["kind"] in ("none", "trades") and (one["intercompany"]["kind"] == "trades" or any("mã số thuế" in w for w in one["warnings"])),
          "nhóm thiếu mã số thuế: cảnh báo chưa nhận ra giao dịch nội bộ")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"))
    if sql("select count(*) from companies") == "1" and os.path.exists(SP):
        os.remove(SP)
