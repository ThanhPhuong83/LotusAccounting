import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state044.json")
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



def paytax(kind, amount, date, cash="1111", bank=None, desc=None, expect=200):
    return call("POST", "/tax/payments", {"kind": kind, "amount": amount, "date": date, "cash_account": cash, "bank_account_id": bank, "description": desc}, expect=expect)


def status(as_of):
    r = call("GET", f"/tax/payment-status?asOf={as_of}")
    return r, {(x["kind"], x["period"]): x for x in r["rows"]}, {x["kind"]: x for x in r["summary"]}


if step == "run":
    cid = call("POST", "/companies", {"code": "T044", "name": "Don vi thu nop thue", "tax_code": "0106666666", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", ""]]), True)
    kh = int(sql(f"select id from partners where company_id = {cid}"))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["DV", "Dich vu", "Lần", "Dịch vụ", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 900_000_000, ""], ["4111", "", "", 894_000_000], ["33311", "", "", 6_000_000]]), True)

    call("POST", "/vouchers", pk("2026-01-10", "1331", "1111", 4_000_000, "Thue GTGT dau vao"))
    call("POST", "/trade-vouchers", tv("HD", "2026-01-15", kh, [ln(it, 100_000_000, 10)]))
    call("POST", "/vouchers", pk("2026-01-31", "3341", "3335", 2_000_000, "Thue TNCN khau tru thang 01"))
    call("POST", "/trade-vouchers", tv("HD", "2026-02-10", kh, [ln(it, 50_000_000, 10)]))
    call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": 2})
    check(sql(f"select string_agg(l.debit_account||'/'||l.credit_account||' '||l.amount_vnd::bigint, ',') from vouchers v join voucher_lines l on l.voucher_id = v.id where v.company_id = {cid} and v.voucher_type = 'KT'")
          == "33311/1331 4000000", "khấu trừ tháng 02: Nợ 33311 / Có 1331 4 tr")
    call("POST", "/vouchers", pk("2026-03-05", "1111", "33311", 300_000, "Thue GTGT ban le thu tien mat"))
    call("POST", "/vouchers", pk("2026-03-31", "8211", "3334", 5_000_000, "Thue TNDN tam tinh quy 1"))

    paytax("bogus", 1, "2026-01-19", expect=400); paytax("vat", 0, "2026-01-19", expect=400); paytax("vat", 1.5, "2026-01-19", expect=400)
    paytax("vat", 1, "2026-01-19", cash="331", expect=400); paytax("vat", 1, "2026-01-19", cash="1121", expect=400)
    r = paytax("vat", 6_000_000, "2026-01-19", desc="Nop thue GTGT thang 12/2025")
    check(r["voucher_type"] == "PC" and sql(f"select l.debit_account||'/'||l.credit_account||' '||l.amount_vnd::bigint||' '||v.status from vouchers v join voucher_lines l on l.voucher_id = v.id where v.id = {r['id']}")
          == "33311/1111 6000000 posted", "phiếu chi Nợ 33311 / Có 1111 6 tr, ghi sổ")
    paytax("vat", 8_000_000, "2026-02-25")
    r = paytax("pit", 2_500_000, "2026-02-20")
    check(sql(f"select description from vouchers where id = {r['id']}") == "Nộp thuế TNCN", "diễn giải mặc định: Nộp thuế TNCN")
    paytax("cit", 5_000_000, "2026-04-20")

    s, rows, sm = status("2026-03-31")
    for k, x in rows.items():
        print("  ", k, {f: x[f] for f in ("due", "amount", "paid", "unpaid", "late_days", "interest", "overdue_days", "accruing", "status")})
    check([k for k in rows if k[0] == "vat"] == [("vat", "Số dư đầu kỳ"), ("vat", "Tháng 01/2026"), ("vat", "Tháng 02/2026"), ("vat", "Tháng 03/2026")], "GTGT: số dư đầu + 3 tháng")
    o = rows[("vat", "Số dư đầu kỳ")]
    check(o["due"][:10] == "2026-01-20" and o["status"] == "paid" and o["interest"] == 0, "số dư đầu kỳ (tháng 12/2025) hạn 20/01, nộp 19/01 đúng hạn")
    j = rows[("vat", "Tháng 01/2026")]
    check((j["due"][:10], j["amount"], j["paid"], j["paid_late"], j["late_days"], j["interest"], j["unpaid"], j["overdue_days"], j["accruing"], j["status"])
          == ("2026-02-20", 10e6, 8e6, 8e6, 4, 9_600, 2e6, 39, 23_400, "overdue"),
          "tháng 01: 10 tr, nộp 8 tr ngày 25/02 chậm 4 ngày (9.600), còn 2 tr quá hạn 39 ngày (23.400)")
    f = rows[("vat", "Tháng 02/2026")]
    check((f["amount"], f["unpaid"], f["overdue_days"], f["accruing"]) == (1e6, 1e6, 11, 3_300), "tháng 02: 5 − khấu trừ 4 = 1 tr, quá hạn 11 ngày")
    m = rows[("vat", "Tháng 03/2026")]
    check((m["amount"], m["status"], m["due"][:10]) == (300_000, "due", "2026-04-20"), "tháng 03: thuế bán lẻ thu tiền mặt là nghĩa vụ (không phải tiền nộp), chưa đến hạn")
    p = rows[("pit", "Tháng 01/2026")]
    check((p["amount"], p["paid"], p["status"], sm["pit"]["advance"]) == (2e6, 2e6, "paid", 500_000), "TNCN tháng 01 nộp đủ ngày 20/02, thừa 0,5 tr")
    c = rows[("cit", "Quý 1/2026")]
    check((c["due"][:10], c["unpaid"], c["status"]) == ("2026-04-30", 5e6, "due"), "TNDN quý 1 hạn 30/04, tiền nộp 20/04 sau ngày xem chưa tính")
    v = sm["vat"]
    check((v["amount"], v["paid"], v["unpaid"], v["overdue"], v["interest"], v["ledger_balance"]) == (17.3e6, 14e6, 3.3e6, 3e6, 36_300, 3.3e6),
          "tổng GTGT: phải nộp 17,3, đã nộp 14, còn 3,3 (khớp dư Có 3331), quá hạn 3, chậm nộp 36.300")
    check(all(x["ledger_balance"] == x["unpaid"] - x["advance"] for x in s["summary"]), "mọi loại thuế: còn nợ − nộp thừa = số dư sổ cái")
    check(s["totals"]["overdue"] == 3e6 and s["totals"]["interest"] == 36_300 and s["totals"]["advance"] == 500_000, "tổng quá hạn, chậm nộp, nộp thừa")
    w = s["warnings"]
    for x in w: print("   ⚠", x)
    check(len(w) == 3 and "tháng 01/2026 quá hạn 39 ngày" in w[0] and "tháng 02/2026 quá hạn 11 ngày" in w[1] and "chưa lập bút toán khấu trừ" in w[2] and "tháng 01/2026" in w[2],
          "cảnh báo: 2 kỳ quá hạn + tháng 01 chưa khấu trừ thuế đầu vào")
    s2, rows2, sm2 = status("2026-05-31")
    check(rows2[("cit", "Quý 1/2026")]["status"] == "paid" and rows2[("vat", "Tháng 01/2026")]["overdue_days"] == 100, "31/05: TNDN quý 1 đã nộp đúng hạn; GTGT tháng 01 quá hạn 100 ngày")
    call("PUT", "/system/settings", {**call("GET", "/system/settings"), "vat_period": "Q"})
    s3, rows3, sm3 = status("2026-03-31")
    q = rows3[("vat", "Quý 1/2026")]
    check((q["amount"], q["due"][:10], q["status"], q["paid"]) == (11.3e6, "2026-04-30", "due", 8e6), "kê khai quý: GTGT quý 1 = 11,3 tr hạn 30/04, đã nộp 8 tr trước hạn")
    check(rows3[("vat", "Số dư đầu kỳ")]["due"][:10] == "2026-02-02", "số dư đầu kỳ quý 4/2025 hạn 31/01 (thứ Bảy) → 02/02")

    # Chứng từ nộp thuế GTGT (Nợ 33311 / Có tiền) không phải thuế đầu ra: không làm lệch đối chiếu, tờ khai.
    def rec(a, b): return call("GET", f"/tax/vat-reconcile?from={a}&to={b}")
    def vw(a, b): return [w for w in call("GET", f"/tax/vat-return?from={a}&to={b}")["warnings"] if "TK 3331" in w]
    x = rec("2026-01-01", "2026-03-31")
    check(not [i for i in x["issues"] if i["side"] == "out"] and x["vat_paid"] == 14_000_000, f"đối chiếu quý 1: không lệch đầu ra, đã nộp 14 tr ({x['vat_paid']})")
    check(all(m["list_vat"] == m["gl_vat"] for m in x["months"] if m["side"] == "out"), "đối chiếu theo tháng: đầu ra khớp")
    check(not vw("2026-01-01", "2026-03-31"), "tờ khai quý 1 không cảnh báo lệch TK 3331 vì đã nộp thuế")
    pay = int(sql(f"select max(v.id) from vouchers v join voucher_lines l on l.voucher_id = v.id where v.company_id = {cid} and l.debit_account = '33311' and v.voucher_type = 'PC'"))
    call("POST", f"/vouchers/{pay}/reverse", {"date": "2026-06-10", "description": None})
    x = rec("2026-06-01", "2026-06-30")
    check(not x["issues"] and x["vat_paid"] == -8_000_000 and not vw("2026-06-01", "2026-06-30"), "bút toán huỷ phiếu nộp thuế: không lệch, số đã nộp -8 tr")
    bad = pk("2026-07-05", "33311", "131", 70_000, "Giam thue ghi tay thieu thue suat", kh)
    call("POST", "/vouchers", bad)
    x = rec("2026-07-01", "2026-07-31")
    check([i["gl_vat"] for i in x["issues"]] == [-70_000] and len(vw("2026-07-01", "2026-07-31")) == 1, "ghi giảm 33311 không đối ứng tiền vẫn báo lệch")
    late = pk("2026-08-31", "131", "33311", 90_000, "Chung tu hai ngay khac thang", kh)
    late["posting_date"] = "2026-09-01"
    call("POST", "/vouchers", late)
    x = rec("2026-09-01", "2026-09-30")
    check([(m["month"], m["list_vat"], m["gl_vat"]) for m in x["months"] if m["side"] == "out"] == [(9, 90_000, 90_000)], f"ngày chứng từ 31/08, hạch toán 01/09: cùng xếp tháng 9 ({x['months']})")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from company_settings where company_id = {cid};"
                  f" delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from items"), sql("select count(*) from company_settings"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
