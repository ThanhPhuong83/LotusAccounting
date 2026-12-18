import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình CUỐI KỲ (docs/CHAY_THONG_QUY_TRINH_20261218.md): góp vốn, mua TSCĐ (thuế 1332), CCDC (242), mua bán hàng, lương tháng 11
# → khấu hao, phân bổ CCDC, khấu trừ thuế GTGT, kết chuyển lãi lỗ → khoá sổ (chặn ghi, chặn chạy lại) → B01 / B02 / B03 khớp sổ cái → tờ khai 01/GTGT
# (khấu trừ, chuyển kỳ sau = số dư 133) → mở khoá, thêm chứng từ, kết chuyển lại. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t363.py run | clean. Đơn vị T363.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state363.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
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

if step == "run":
    cid = call("POST", "/companies", {"code": "T363", "name": "Đơn vị thử chạy thông cuối kỳ", "tax_code": "0109876563", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Nhà cung cấp", "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH1", "name": "Khách hàng", "is_customer": True, "is_active": True})["id"]
    hb = call("POST", "/items", {"code": "HB", "name": "Hàng bán", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]

    def gl(acc, partner=None, to=T):
        p = f" and partner_id = {partner}" if partner else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%' and posting_date <= '{to}'{p}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def tv(t, date, lines, partner=None, header=None, extra=None, expect=200):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": date,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None,
             "salesperson_id": None, "credit_override": False, "price_only": False, "delivery": False,
             "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                             "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        b.update(extra or {})
        r = call("POST", "/trade-vouchers", b, expect=expect)
        return r["id"] if r and expect == 200 else None

    def gv(d, lines, desc, partner=None, expect=200, base=None):
        r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                       "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                       "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                       "lines": [{"debit_account": a, "credit_account": b, "amount": amt, "description": desc, "partner_id": partner,
                                                  "job_id": None, "vat_rate": 10 if base and a.startswith("133") else None,
                                                  "vat_base": base if a.startswith("133") else None} for a, b, amt in lines]}, expect=expect)
        return r["id"] if r and expect == 200 else None

    def fin(code, to=T):
        r = call("GET", f"/reports/financial?code={code}&from=2026-01-01&to={to}")
        return {l["code"]: round(float(l["current"] or 0)) for l in r["lines"] if l["code"]}, r

    # ---- 1. Phát sinh tháng 11
    gv("2026-11-01", [("1121", "4111", 500000000)], "Góp vốn")
    asset_v = gv("2026-11-02", [("2112", "331", 120000000), ("1332", "331", 12000000)], "Mua máy đóng gói", partner=ncc, base=120000000)
    ast = lambda kind, code, acc, dep, exp, cost, months: {"kind": kind, "code": code, "name": f"Tài sản {code}", "category": "Thiết bị", "asset_account": acc,
                                                          "dep_account": dep, "expense_account": exp, "department": "Văn phòng", "job_id": None, "original_cost": cost,
                                                          "start_date": "2026-11-01", "months": months, "accumulated_opening": 0, "disposal_date": None, "note": None,
                                                          "prorate_by_day": False}
    call("POST", "/assets", ast("fixed", "TS1", "2112", "2141", "6424", 120000000, 60))
    gv("2026-11-03", [("242", "1111", 6000000)], "Mua bàn ghế văn phòng (CCDC)")
    call("POST", "/assets", ast("tool", "CC1", "242", "242", "6423", 6000000, 6))
    gv("2026-11-03", [("1111", "1121", 20000000)], "Rút tiền gửi về quỹ")
    tv("MH", "2026-11-05", [{"item_id": hb, "quantity": 100, "unit_price": 100000}], ncc, extra={"invoice_no": "201"})
    tv("HD", "2026-11-20", [{"item_id": hb, "quantity": 80, "unit_price": 250000}], kh, header="131")
    gv("2026-11-30", [("6421", "3341", 3000000)], "Lương nhân viên văn phòng tháng 11")
    # Trước khi chạy cuối kỳ
    check(gl("1331") == 1000000 and gl("1332") == 12000000 and gl("33311") == -2000000, f"thuế đầu vào 1331 1tr, 1332 12tr; đầu ra 2tr ({gl('1331')}, {gl('1332')}, {gl('33311')})")

    # ---- 2. Cuối kỳ theo thứ tự màn hình
    stt = call("GET", "/period-end/status?year=2026&month=11")
    print("    trạng thái cuối kỳ:", [(j.get("job"), j.get("done") or j.get("status")) for j in (stt if isinstance(stt, list) else stt.get("jobs", []))])
    pv = call("GET", "/period-end/preview?job=depreciation&year=2026&month=11")
    check(round(float(pv["total"])) == 2000000, f"xem trước khấu hao: 120tr / 60 tháng = 2tr ({pv['total']})")
    r = call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 11})
    vid = r.get("voucher_id") or r.get("id")
    check(gl("2141") == -2000000 and gl("6424") == 2000000, f"khấu hao: Nợ 6424 / Có 2141 2tr ({gl('6424')}, {gl('2141')})")
    call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": 11})
    check(gl("6423") == 1000000 and gl("242") == 5000000, f"phân bổ CCDC: Nợ 6423 / Có 242 1tr, 242 còn 5tr ({gl('6423')}, {gl('242')})")
    pv = call("GET", "/period-end/preview?job=vat-offset&year=2026&month=11")
    print("    xem trước khấu trừ:", pv.get("lines"), pv.get("notes"))
    call("POST", "/period-end/run", {"job": "vat-offset", "year": 2026, "month": 11})
    check(gl("33311") == 0 and gl("1331") + gl("1332") == 11000000, f"khấu trừ: 33311 về 0, còn được khấu trừ 11tr ({gl('33311')}, 1331 {gl('1331')}, 1332 {gl('1332')})")
    pv = call("GET", "/period-end/preview?job=closing&year=2026&month=11")
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 11})
    profit = 20000000 - 8000000 - 2000000 - 1000000 - 3000000
    check(all(gl(a) == 0 for a in ("511", "632", "642", "911")), f"kết chuyển: 511, 632, 642, 911 hết số dư ({[gl(a) for a in ('511', '632', '642', '911')]})")
    check(gl("4212") == -profit, f"lợi nhuận tháng {profit:,} vào Có 4212 ({gl('4212')})")
    stt = call("GET", "/period-end/status?year=2026&month=11")
    print("    trạng thái cuối kỳ:", stt)

    # ---- 3. Khoá sổ tháng 11
    call("PUT", "/periods/2026/11", {"locked": True})
    gv("2026-11-15", [("6421", "1111", 100000)], "Chi sau khoá sổ", expect=400)
    tv("HD", "2026-11-25", [{"item_id": hb, "quantity": 1, "unit_price": 250000}], kh, header="131", expect=400)
    check(int(sql(f"select count(*) from vouchers where company_id = {cid} and posting_date = '2026-11-15'")) == 0, "khoá sổ: chặn ghi chứng từ tháng 11")
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 11}, expect=400)

    # ---- 4. Báo cáo tài chính
    b01, raw01 = fin("B01")
    print("    B01:", {k: v for k, v in b01.items() if k in ("100", "110", "130", "140", "150", "200", "220", "221", "222", "223", "260", "270", "300", "310", "311", "313", "400", "410", "411", "421", "421b", "440")}, raw01.get("check"), raw01.get("warnings"))
    check(b01.get("270") == b01.get("440") and b01.get("270", 0) > 0, f"B01: tổng tài sản = tổng nguồn vốn ({b01.get('270')}, {b01.get('440')})")
    assets = gl("1") + gl("2")
    check(b01.get("270") == assets, f"B01 tổng tài sản = số dư TK loại 1 + 2 ({b01.get('270')}, {assets})")
    check(b01.get("222") == 120000000 and b01.get("223") == -2000000, f"B01: nguyên giá TSCĐ 120tr, hao mòn (2tr) ({b01.get('222')}, {b01.get('223')})")
    check(b01.get("421") == profit, f"B01: lợi nhuận chưa phân phối {profit:,} ({b01.get('421')})")
    b02, raw02 = fin("B02")
    print("    B02:", {k: v for k, v in b02.items()}, raw02.get("warnings"))
    check(b02.get("01") == 20000000 and b02.get("11") == 8000000 and b02.get("26") == 6000000, f"B02: doanh thu 20tr, giá vốn 8tr, chi phí QLDN 6tr ({b02.get('01')}, {b02.get('11')}, {b02.get('26')})")
    check(b02.get("50") == profit, f"B02: lợi nhuận trước thuế {profit:,} ({b02.get('50')})")
    b03, raw03 = fin("B03")
    print("    B03:", {k: v for k, v in b03.items() if v}, raw03.get("warnings"))
    cash = gl("111") + gl("112")
    check(b03.get("70") == cash, f"B03: tiền cuối kỳ = 111 + 112 ({b03.get('70')}, {cash})")

    # ---- 5. Tờ khai thuế GTGT tháng 11
    vr = call("GET", f"/tax/vat-return?from={F}&to={T}")
    v = {k: round(float(x)) for k, x in vr["values"].items() if isinstance(x, (int, float))}
    print("    01/GTGT:", {k: x for k, x in v.items() if x}, vr.get("warnings"))
    check(v.get("23") == 130000000 and not vr.get("warnings"), f"tờ khai: giá trị hàng mua vào [23] 130tr (hàng 10tr + máy 120tr), không cảnh báo ({v.get('23')}, {vr.get('warnings')})")
    check(v.get("25") == 13000000 and v.get("28") == 2000000, f"tờ khai: thuế đầu vào được khấu trừ [25] 13tr, đầu ra [28] 2tr ({v.get('c25')}, {v.get('c28')})")
    check(v.get("40") in (0, None) and v.get("43") == 11000000, f"tờ khai: không phải nộp, chuyển kỳ sau [43] 11tr ({v.get('c40')}, {v.get('c43')})")
    check(v.get("43") == gl("1331") + gl("1332"), f"[43] = số dư 133 sau khấu trừ ({v.get('c43')}, {gl('1331') + gl('1332')})")
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    # ---- 6. Mở khoá để sửa: chạy lại kết chuyển
    call("PUT", "/periods/2026/11", {"locked": False})
    gv("2026-11-30", [("6421", "1111", 500000)], "Chi phí phát hiện sau")
    st2 = call("GET", "/period-end/status?year=2026&month=11")
    print("    trạng thái sau khi thêm chứng từ:", st2)
    call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 11})
    check(gl("4212") == -(profit - 500000) and gl("911") == 0 and gl("642") == 0, f"kết chuyển lại: lợi nhuận {profit - 500000:,} ({gl('4212')})")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "fixed_assets", "items", "partners", "warehouses", "audit_log", "company_settings"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T363'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
