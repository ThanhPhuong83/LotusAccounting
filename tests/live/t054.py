import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state054.json")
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
    a = company("T054A", "Cong ty me A", "0101000011"); st["cids"] = [a]; save()
    b = company("T054B", "Cong ty con B", "0101000012"); st["cids"] = [a, b]; save()
    pa, ia = setup(a, [["KHB", "Cong ty con B", "x", "", "0101000012"], ["KH9", "Khach ngoai", "x", "", "0109999999"]], 500_000_000)
    H["X-Company-Id"] = str(a)
    call("POST", "/trade-vouchers", tv("HD", "2026-03-10", pa["KHB"], [ln(ia, 100_000_000, 10)]))
    call("POST", "/trade-vouchers", tv("HD", "2026-03-11", pa["KH9"], [ln(ia, 50_000_000, 10)]))
    call("POST", "/trade-vouchers", tv("HD", "2026-12-30", pa["KHB"], [ln(ia, 20_000_000, 10)]))
    pb, ib = setup(b, [["NCCA", "Cong ty me A", "", "x", "0101000011"]], 300_000_000)
    H["X-Company-Id"] = str(b)
    m = tv("MH", "2026-03-12", pb["NCCA"], [ln(ib, 100_000_000, 10)]); m["header_account"] = "331"; m["lines"][0]["account"] = "6427"
    call("POST", "/trade-vouchers", m)
    H.pop("X-Company-Id", None)

    plain = fs("B02", f"{a},{b}")
    check(plain["eliminated"] is False and all(l["consolidated"] is None for l in plain["lines"]), "không chọn loại trừ: không có cột hợp nhất")
    r = call("GET", f"/reports/financial-combined?code=B02&from=2026-01-01&to=2026-12-31&companies={a},{b}&eliminate=true")
    L = {l["code"]: l for l in r["lines"] if l["code"]}
    for c in ("01", "10", "26", "30", "50"):
        print("  ", c, L[c]["total"], L[c]["elimination"], L[c]["consolidated"])
    check((L["01"]["total"], L["01"]["elimination"], L["01"]["consolidated"]) == (170e6, -100e6, 70e6), "[01]: 170 − doanh thu nội bộ khớp 100 = 70")
    check((L["26"]["total"], L["26"]["consolidated"]) == (100e6, 0) and L["10"]["consolidated"] == 70e6, "[26] chi phí B mua của A (642) loại 100; [10] tính lại 70")
    check(L["50"]["consolidated"] == L["50"]["total"] == 70e6 and L["50"]["elimination"] == 0, "lợi nhuận trước thuế [50] không đổi 70 tr")
    check(len(r["elimination_notes"]) == 1 and "chênh 20.000.000" in r["elimination_notes"][0], "A ghi bán 120, B ghi mua 100 → báo chênh 20 tr")
    check(sorted((e["kind"], e["line"], e["amount"]) for e in r["eliminations"]) == [("trade-cost", "26", 100e6), ("trade-revenue", "01", 100e6)], "2 bút toán loại trừ B02")

    r1 = call("GET", f"/reports/financial-combined?code=B01&from=2026-01-01&to=2026-12-31&companies={a},{b}&eliminate=true")
    L1 = {l["code"]: l for l in r1["lines"] if l["code"]}
    print("   131:", L1["131"]["total"], L1["131"]["consolidated"], " 311:", L1["311"]["total"], L1["311"]["consolidated"])
    check((L1["131"]["elimination"], L1["311"]["elimination"]) == (-110e6, -110e6), "B01: phải thu 131 và phải trả 311 cùng loại 110 tr")
    check(L1["270"]["consolidated"] == L1["440"]["consolidated"] == L1["270"]["total"] - 110e6, "hợp nhất: tổng tài sản = tổng nguồn vốn (cùng giảm 110 tr)")
    check(any("chênh 22.000.000" in n for n in r1["elimination_notes"]), "A phải thu B 132 tr, B phải trả A 110 tr → chênh 22 tr")
    r3 = call("GET", f"/reports/financial-combined?code=B03&from=2026-01-01&to=2026-12-31&companies={a},{b}&eliminate=true")
    check(r3["eliminated"] is True and all((l["elimination"] or 0) == 0 for l in r3["lines"]) and not any("chưa loại trừ dòng tiền" in w for w in r3["warnings"]),
          "B03: có loại trừ dòng tiền nội bộ — chưa thu / chi giữa A và B nên không đổi")
    r4 = call("GET", f"/reports/financial-combined?code=B03I&from=2026-01-01&to=2026-12-31&companies={a},{b}&eliminate=true")
    L4 = {l["code"]: l for l in r4["lines"] if l["code"]}
    check(r4["eliminated"] and L4["70"]["consolidated"] == L4["70"]["total"], "B03 gián tiếp: có loại trừ, tiền cuối kỳ không đổi")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"))
    if sql("select count(*) from companies") == "1" and os.path.exists(SP):
        os.remove(SP)
