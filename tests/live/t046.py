import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state046.json")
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



def rec(name, direction, amount, freq, day, start, end=None, active=True, expect=200):
    return call("POST", "/cash-recurring", {"name": name, "direction": direction, "amount": amount, "frequency": freq, "day_of_month": day,
                                            "start_date": start, "end_date": end, "account": None, "note": None, "is_active": active}, expect=expect)


def fc(**kw):
    q = "&".join(f"{k}={str(v).lower() if isinstance(v, bool) else v}" for k, v in {"unit": "month", "count": 4, "date": "2026-03-01", **kw}.items())
    return call("GET", "/reports/cash-forecast?" + q)


if step == "run":
    cid = call("POST", "/companies", {"code": "T046", "name": "Don vi thu du bao dong tien", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", ""], ["NH01", "Ngan hang A", "", "x", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 500_000_000, ""], ["4111", "", "", 500_000_000]]), True)

    k1 = loan("K1", 120_000_000, 12, "2026-01-15", 12, "equal_principal", end="2027-01-15", lender=pid["NH01"])["id"]
    k2 = loan("K2", 50_000_000, 10, "2026-01-20", None, "none", accrue=False, end="2026-04-30", lender=pid["NH01"])["id"]
    call("POST", "/vouchers", pkl("2026-01-15", "1111", "3411", 120_000_000, "Giai ngan K1", k1))
    call("POST", "/vouchers", pkl("2026-01-20", "1111", "3411", 50_000_000, "Giai ngan K2", k2))
    call("POST", f"/loans/{k1}/repay", {"date": "2026-02-15", "principal": 10_000_000, "interest": 1_223_014, "cash_account": "1111"})
    call("POST", "/trade-vouchers", tv("HD", "2026-02-20", pid["KH01"], [ln(it, 100_000_000, 10)]))

    rec("x", "x", 1, "monthly", 1, "2026-01-01", expect=400); rec("x", "out", 0, "monthly", 1, "2026-01-01", expect=400)
    rec("x", "out", 1, "weekly", 1, "2026-01-01", expect=400); rec("x", "out", 1, "monthly", 32, "2026-01-01", expect=400)
    rec("x", "out", 1, "monthly", 1, "2026-03-01", end="2026-02-01", expect=400)
    rec("Luong nhan vien", "out", 30_000_000, "monthly", 10, "2026-01-01")
    rec("Cho thue kho", "in", 5_000_000, "quarterly", 15, "2026-01-15")
    rec("Khoan da ngung", "out", 99_000_000, "monthly", 1, "2026-01-01", active=False)
    check(len(call("GET", "/cash-recurring")) == 3, "danh mục khoản định kỳ: 3 dòng")

    f = fc()
    per = f["periods"]
    for x in per:
        print("  ", x["label"], {k: x[k] for k in ("opening", "ar_in", "rec_in", "loan_out", "tax_out", "rec_out", "net", "closing")})
    check(f["opening"] == 658_776_986, "tồn quỹ 01/03: 500 + 120 + 50 − 11.223.014")
    check([x["label"] for x in per] == ["T03/2026", "T04/2026", "T05/2026", "T06/2026"], "4 kỳ tháng 03–06")
    check((per[0]["ar_in"], per[0]["loan_out"], per[0]["tax_out"], per[0]["rec_out"], per[0]["closing"]) == (110e6, 11_012_603, 10e6, 30e6, 717_764_383),
          "T03: thu HĐ quá hạn 110 tr; K1 kỳ 2 (10 tr + 1.012.603); thuế GTGT T02 10 tr (hạn 20/03); lương 30 tr")
    check((per[1]["rec_in"], per[1]["loan_out"], per[1]["rec_out"], per[1]["tax_est_out"], per[1]["closing"]) == (5e6, 62_389_041, 30e6, 10e6 + 29_633_096, 590_742_246),
          "T04: cho thuê quý 5 tr; K1 kỳ 3 + K2 đáo hạn 50 tr + lãi 100 ngày 1.369.863 (khế ước không lịch: cả lãi khi đáo hạn); lương; GTGT tháng 03 ước tính theo tháng 02 = 10 tr (hạn 20/04); TNDN quý 1 theo lợi nhuận đến 01/03 (98.776.986 × 90/60 ngày × 20%) = 29.633.096 (hạn 30/04)")
    check((per[2]["loan_out"], per[3]["loan_out"], [x["tax_est_out"] for x in per], per[3]["closing"]) == (10_887_671, 10_815_342, [0, 10e6 + 29_633_096, 10e6, 10e6], 489_039_233),
          "T05, T06: K1 kỳ 4, 5; GTGT tháng 04, 05 ước tính 10 tr / kỳ")
    check(f["beyond_out"] == sum([10_000_000 + x for x in (740_384, 621_096, 504_658, 392_877, 280_110, 192_329, 92_877)]) or f["beyond_out"] > 70e6, "sau T06: K1 các kỳ 6–12")
    kinds = sorted({i["kind"] for i in f["items"]})
    check(kinds == ["ar", "loan", "rin", "rout", "tax", "taxe"], "khoản dự kiến gồm HĐ bán, nợ vay, thuế còn nợ, thuế ước tính, thu / chi định kỳ")
    loan_docs = [i["doc"] for i in f["items"] if i["kind"] == "loan"][:2]
    print("  ", loan_docs)
    check(loan_docs[0].startswith("Khế ước K1 kỳ 2: gốc 10.000.000 + lãi 1.012.603") and any(i["doc"] == "Khế ước K2 đáo hạn: gốc 50.000.000 + lãi 1.369.863" for i in f["items"]), "diễn giải khoản trả nợ vay")
    check(not any(i["doc"] == "Khoan da ngung" for i in f["items"]), "khoản định kỳ ngừng dùng không vào")

    f2 = fc(includeLoans=False, includeTaxes=False, includeRecurring=False)
    check(all(x["loan_out"] == 0 and x["tax_out"] == 0 and x["rec_in"] == 0 and x["rec_out"] == 0 for x in f2["periods"]) and f2["periods"][0]["ar_in"] == 110e6,
          "tắt nợ vay / thuế / định kỳ: chỉ còn công nợ")
    f3 = fc(includeOverdue=False)
    check(f3["periods"][0]["ar_in"] == 0 and f3["periods"][0]["tax_out"] == 10e6, "bỏ khoản quá hạn: HĐ bán quá hạn ra khỏi, thuế chưa đến hạn vẫn vào")
    f4 = fc(date="2026-05-01")
    check(f4["periods"][0]["loan_out"] == 10_000_000 + 887_671 + 20_000_000 + 1_012_603 + 1_019_178 + 50_000_000 + 1_369_863 and f4["periods"][0]["tax_out"] == 10e6
          and any(i["doc"] == "Khế ước K1 kỳ 2 (quá hạn): gốc 10.000.000 + lãi 1.012.603" for i in f4["items"]),
          "xem từ 01/05: K1 kỳ 2, 3 chưa trả → gốc 20 tr + tiền lãi quá hạn vào kỳ đầu; K2 quá đáo hạn 50 tr + lãi cũng vào")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from loan_contracts"), sql("select count(*) from cash_recurring"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
