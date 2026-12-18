import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông NGOẠI TỆ (docs/CHAY_THONG_QUY_TRINH_20261218.md), đơn vị ghi tỷ giá ghi sổ: góp vốn USD → mua hàng nhập khẩu bằng USD (chịu)
# → trả NCC một phần (chênh lệch 515 / 635 ngay) → bán xuất khẩu bằng USD → khách trả một phần → đánh giá lại số dư ngoại tệ cuối tháng
# (1122, 131, 331 theo tỷ giá 30/11) → số dư nguyên tệ / VNĐ theo đối tượng, sổ cái. Các phép kiểm không dừng ở lỗi đầu.
# Tỷ giá USD tháng 11/2026 dùng chung danh mục: bài thử chỉ thêm ngày chưa có và xoá đúng những ngày đã thêm khi dọn.
# Chạy: python tests/live/t368.py run | clean. Đơn vị T368.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state368.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, files=None):
    data, headers = None, dict(H)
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
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
F, T = "2026-11-01", "2026-11-30"
RATES = {"2026-11-01": 25000, "2026-11-10": 25200, "2026-11-20": 25400, "2026-11-25": 25450, "2026-11-30": 25500}

if step == "run":
    cid = call("POST", "/companies", {"code": "T368", "name": "Đơn vị thử chạy thông ngoại tệ", "tax_code": "0109876568", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; st["rates"] = []; save(); H["X-Company-Id"] = str(cid)
    for d, r in RATES.items():
        if sql(f"select count(*) from exchange_rates where currency = 'USD' and rate_date = '{d}'") == "0":
            call("POST", "/exchange-rates", {"currency": "USD", "rate_date": d, "rate": r}); st["rates"].append(d); save()
    cur = {d: round(float(sql(f"select rate from exchange_rates where currency = 'USD' and rate_date = '{d}'"))) for d in RATES}
    check(cur == RATES, f"tỷ giá USD tháng 11 đúng như bài thử ({cur})")
    s = call("PUT", "/system/settings", {"fx_rate_mode": "book"})
    check(s["fx_rate_mode"] == "book", "đơn vị ghi tỷ giá ghi sổ")
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    usd = call("POST", "/bank-accounts", {"code": "VCB-USD", "account_no": "0011003377", "bank_name": "VCB", "branch": None, "gl_account": "1122", "currency": "USD", "is_active": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC-US", "name": "Global Supplier Inc", "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH-JP", "name": "Japan Buyer Co", "is_customer": True, "is_active": True})["id"]
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng nhập khẩu", "unit": "Cái", "item_type": "goods", "vat_rate": 0, "is_active": True, "cost_method": "fifo"})["id"]

    def gl(acc, partner=None, fc=False):
        p = f" and partner_id = {partner}" if partner else ""
        col = "debit_fc - credit_fc" if fc else "debit - credit"
        v = float(sql(f"select coalesce(sum({col}), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0)
        return round(v, 2) if fc else round(v)

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def vnd(vid):
        return sql(f"select string_agg(account || ':' || (debit - credit)::bigint, ' ' order by account, debit - credit) from ledger_entries where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": "USD", "exchange_rate": RATES[d],
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": a, "credit_account": b, "amount": amt, "description": desc, "partner_id": partner,
                                                     "job_id": None, "vat_rate": None, "vat_base": None} for a, b, amt in lines]})["id"]

    def tv(t, date, lines, partner, header=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if t == "HD" else None, "invoice_no": "0000123" if t == "MH" else None,
             "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "USD", "exchange_rate": RATES[date], "cost_method": "value",
             "costs": None, "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                                            "job_id": None, "order_line_id": None, "vat_rate": 0}, **l) for l in lines]}
        return call("POST", "/trade-vouchers", b)["id"]

    # ---- 1. Góp vốn 10.000 USD @25.000
    gv("BC", "2026-11-01", [("1122", "4111", 10000)], "Góp vốn bằng USD", bank_id=usd, header="1122")
    check((gl("1122", fc=True), gl("1122")) == (10000, 250000000), f"1122: 10.000 USD / 250tr ({gl('1122', fc=True)}, {gl('1122')})")

    # ---- 2. Nhập khẩu 100 cái × 20 USD = 2.000 USD @25.200 (chịu)
    mh = tv("MH", "2026-11-10", [{"item_id": hh, "quantity": 100, "unit_price": 20}], ncc, header="331")
    check(vnd(mh) == "1561:50400000 331:-50400000" and gl("331", ncc, fc=True) == -2000, f"nhập khẩu: Nợ 1561 / Có 331 50,4tr, 331 nợ 2.000 USD ({vnd(mh)})")

    # ---- 3. Trả NCC 1.500 USD @25.400: Nợ 331 theo tỷ giá ghi sổ công nợ 25.200 = 37,8tr; Có 1122 theo ghi sổ bình quân 25.000 = 37,5tr → lãi 515 300k
    bn = gv("BN", "2026-11-20", [("331", "1122", 1500)], "Trả tiền hàng nhập khẩu", partner=ncc, bank_id=usd, header="1122")
    print("    trả NCC:", postings(bn), "|", vnd(bn))
    check(gl("331", ncc) == -12600000 and gl("1122") == 212500000 and gl("515") == -300000,
          f"trả NCC: 331 còn 500 USD / 12,6tr, 1122 212,5tr, lãi 515 300k ({gl('331', ncc)}, {gl('1122')}, {gl('515')})")

    # ---- 4. Xuất khẩu 50 cái × 20 USD = 1.000 USD @25.400 (thuế 0%); giá vốn 50 × 504.000
    hd = tv("HD", "2026-11-20", [{"item_id": hh, "quantity": 50, "unit_price": 20, "vat_rate": 0}], kh, header="131")
    print("    xuất khẩu:", vnd(hd))
    check(gl("131", kh) == 25400000 and gl("131", kh, fc=True) == 1000 and gl("5111") == -25400000 and gl("632") == 25200000,
          f"xuất khẩu: 131 1.000 USD / 25,4tr, doanh thu 25,4tr, giá vốn 25,2tr ({gl('131', kh)}, {gl('5111')}, {gl('632')})")

    # ---- 5. Khách trả 600 USD @25.450: Nợ 1122 15.270.000; Có 131 theo ghi sổ 25.400 = 15.240.000 → lãi 515 30k
    bc = gv("BC", "2026-11-25", [("1122", "131", 600)], "Japan Buyer trả tiền", partner=kh, bank_id=usd, header="1122")
    print("    khách trả:", postings(bc), "|", vnd(bc))
    check(gl("131", kh) == 10160000 and gl("131", kh, fc=True) == 400 and gl("515") == -330000 and gl("1122") == 227770000,
          f"khách trả: 131 còn 400 USD / 10,16tr, 515 330k, 1122 227,77tr ({gl('131', kh)}, {gl('515')}, {gl('1122')})")

    # ---- 6. Đánh giá lại cuối tháng @25.500: 1122 9.100 USD (+4.280.000), 131 400 USD (+40.000), 331 500 USD (lỗ 150.000)
    pv = call("GET", "/period-end/preview?job=fx&year=2026&month=11")
    print("    xem trước đánh giá:", [(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]], pv.get("notes"))
    got = sorted((l["debit"], l["credit"], round(float(l["amount"]))) for l in pv["lines"])
    check(got == sorted([("1122", "4131", 4280000), ("131", "4131", 40000), ("4131", "331", 150000)]) or
          got == sorted([("1122", "515", 4280000), ("131", "515", 40000), ("635", "331", 150000)]),
          f"đánh giá lại: 1122 +4.280.000, 131 +40.000, 331 −150.000 ({got})")
    call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 11})
    if gl("4131") != 0:
        print("    4131 sau đánh giá:", gl("4131"))
    check((gl("1122"), gl("131", kh), gl("331", ncc)) == (232050000, 10200000, -12750000),
          f"sau đánh giá: 1122 = 9.100 × 25.500, 131 = 400 × 25.500, 331 = 500 × 25.500 ({gl('1122')}, {gl('131', kh)}, {gl('331', ncc)})")
    check(gl("515") + gl("635") + gl("4131") == -330000 - 4280000 - 40000 + 150000,
          f"chênh lệch tỷ giá cả tháng: lãi thực hiện 330k, đánh giá lại lãi 4,32tr / lỗ 150k ({gl('515')}, {gl('635')}, {gl('4131')})")
    call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 11})
    check((gl("1122"), gl("131", kh), gl("331", ncc)) == (232050000, 10200000, -12750000), "chạy lại đánh giá không ghi trùng")

    # ---- 7. Kết chuyển, báo cáo
    if gl("4131") != 0:
        call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 11})
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")
    cb = call("GET", f"/reports/cash-balances?from={F}&to={T}")
    cb = cb["rows"] if isinstance(cb, dict) else cb
    r1122 = [r for r in cb if r["account"] == "1122"][0]
    check((round(float(r1122["closing_fc"]), 2), round(float(r1122["closing"]))) == (9100, 232050000), f"số dư tiền 1122: 9.100 USD / 232,05tr ({r1122})")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from debt_settlements where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "items", "warehouses", "partners", "bank_accounts", "company_settings", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    for d in st.get("rates", []):
        sql(f"delete from exchange_rates where currency = 'USD' and rate_date = '{d}'")
    if sql("select count(*) from companies where code = 'T368'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
