import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông KHỞI TẠO SỐ DƯ ĐẦU KỲ (docs/CHAY_THONG_QUY_TRINH_20261218.md): đơn vị bắt đầu dùng phần mềm 01/07/2026 → số dư TK (tiền, công nợ theo
# đối tượng, tạm ứng, thuế, vốn, lợi nhuận 6 tháng đầu năm) → hoá đơn công nợ đầu kỳ (tuổi nợ) → tồn kho đầu kỳ → TSCĐ / CCDC đang khấu hao
# → kiểm tra số dư đầu kỳ (cân, tồn kho = TK kho, tài sản = TK 211 / 214 / 242) → phát sinh tháng 7 (thu nợ, bán hàng tồn đầu kỳ, hoàn ứng,
# khấu hao tiếp, nộp thuế) → khoá kỳ đầu chặn sửa số dư → B01, bảng cân đối. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t370.py run | clean. Đơn vị T370.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state370.json")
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
F, T = "2026-07-01", "2026-07-31"

if step == "run":
    cid = call("POST", "/companies", {"code": "T370", "name": "Đơn vị thử khởi tạo số dư", "tax_code": "0109876570", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": F, "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002270", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    kh, ncc, nv = P("KH1", "Khách hàng cũ", is_customer=True), P("NCC1", "Nhà cung cấp cũ", is_supplier=True), P("NV1", "Nhân viên tạm ứng", is_employee=True)
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng tồn đầu kỳ", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    vt = call("POST", "/items", {"code": "VT1", "name": "Vật tư tồn đầu kỳ", "unit": "Kg", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]

    def gl(acc, partner=None, to=None, frm=None):
        p = f" and partner_id = {partner}" if partner else ""
        d = (f" and posting_date <= '{to}'" if to else "") + (f" and posting_date >= '{frm}'" if frm else "")
        led = float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}{d}") or 0)
        opn = 0 if frm else float(sql(f"select coalesce(sum(debit - credit), 0) from opening_balances where company_id = {cid} and account like '{acc}%'{p}") or 0)
        return round(led + opn)

    def ob(acc):
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from opening_balances where company_id = {cid} and account like '{acc}%'") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": x[3] if len(x) > 3 else None, "vat_base": x[4] if len(x) > 4 else None} for x in lines]})["id"]

    def tv(t, date, lines, partner, header=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if t == "HD" else None, "invoice_no": None,
             "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value",
             "costs": None, "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                                            "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        return call("POST", "/trade-vouchers", b)["id"]

    O = lambda acc, debit=0, credit=0, partner=None, expect=200: call("POST", "/opening-balances", {"account": acc, "partner_id": partner, "debit": debit, "credit": credit,
                                                                                                "debit_fc": 0, "credit_fc": 0, "currency": None}, expect=expect)

    # ---- 1. Số dư TK tại 01/07/2026
    O("131", 55000000, expect=400)                      # TK theo dõi đối tượng phải nhập theo đối tượng
    O("112", 1000, expect=400)                          # TK tổng hợp
    O("1111", 50000000, 10, expect=400)                 # vừa Nợ vừa Có
    O("1111", 50000000); O("1121", 300000000); O("131", 55000000, partner=kh); O("141", 3000000, partner=nv)
    O("1561", 21000000); O("152", 5000000); O("2112", 240000000); O("2141", credit=48000000); O("242", 6000000)
    O("331", credit=44000000, partner=ncc); O("3334", credit=5000000); O("4111", credit=500000000); O("4212", credit=82000000)
    chk = call("GET", "/import/opening-check")
    check(not chk["balanced"] and (round(float(chk["debit"])), round(float(chk["credit"]))) == (680000000, 679000000),
          f"số dư đầu kỳ chưa cân được báo: Nợ 680tr / Có 679tr (1561 nhập nhầm 21tr) ({chk['debit']}, {chk['credit']})")

    # ---- 2. Tồn kho đầu kỳ: HH1 100 × 200.000 = 20tr (TK 1561 nhập nhầm 21tr), VT1 500 kg × 10.000
    call("POST", "/item-openings", {"item_id": hh, "warehouse_id": wh, "quantity": 100, "value": 20000000})
    call("POST", "/item-openings", {"item_id": vt, "warehouse_id": wh, "quantity": 500, "value": 5000000})
    chk = call("GET", "/import/opening-check")
    sk = {r["account"]: (round(float(r["stock_value"])), round(float(r["gl_value"])), r["matched"]) for r in chk["stock"]}
    check(sk.get("1561") == (20000000, 21000000, False) and sk.get("152") == (5000000, 5000000, True), f"đối chiếu tồn kho với TK kho: 1561 lệch 1tr được báo ({sk})")
    oid = int(sql(f"select id from opening_balances where company_id = {cid} and account = '1561'"))
    call("POST", "/opening-balances", {"id": oid, "account": "1561", "partner_id": None, "debit": 20000000, "credit": 0, "debit_fc": 0, "credit_fc": 0, "currency": None})
    chk = call("GET", "/import/opening-check")
    sk = {r["account"]: r["matched"] for r in chk["stock"]}
    check(chk["balanced"] and round(float(chk["debit"])) == 679000000 and all(sk.values()), f"sửa 1561 = 20tr: cân 679tr, tồn kho khớp ({chk['debit']}, {sk})")

    # ---- 3. TSCĐ đang khấu hao (từ 01/07/2025, 60 tháng, đã khấu hao 12 tháng = 48tr); CCDC 12tr / 12 tháng từ 01/01/2026, đã phân bổ 6tr
    A = lambda kind, code, acc, dep, exp, cost, months, start, accum: {"kind": kind, "code": code, "name": f"Tài sản {code}", "category": "Thiết bị", "asset_account": acc,
        "dep_account": dep, "expense_account": exp, "department": "Văn phòng", "job_id": None, "original_cost": cost, "start_date": start, "months": months,
        "accumulated_opening": accum, "disposal_date": None, "note": None, "prorate_by_day": False}
    ts = call("POST", "/assets", A("fixed", "TS1", "2112", "2141", "6424", 240000000, 60, "2025-07-01", 48000000))["id"]
    cc = call("POST", "/assets", A("tool", "CC1", "242", "242", "6423", 12000000, 12, "2026-01-01", 6000000))["id"]
    chk = call("GET", "/import/opening-check")
    av = {r["account"]: (round(float(r["asset_value"])), round(float(r["gl_value"])), r["matched"]) for r in chk["assets"]}
    check(av == {"2112": (240000000, 240000000, True), "2141": (-48000000, -48000000, True), "242": (6000000, 6000000, True)}, f"đối chiếu tài sản với TK 211 / 214 / 242 ({av})")

    # ---- 4. Hoá đơn công nợ đầu kỳ (tuổi nợ): KH1 33tr hạn 15/07 + 22tr hạn 20/08; NCC1 44tr hạn 10/07
    OI = lambda acc, p, no, d, due, amt, expect=200: call("POST", "/opening-invoices", {"id": None, "account": acc, "partner_id": p, "invoice_no": no, "invoice_date": d,
                                                                                         "due_date": due, "amount": amt, "note": None}, expect=expect)
    OI("131", kh, "0000101", "2026-05-15", "2026-07-15", 33000000)
    oi = OI("131", kh, "0000102", "2026-06-20", "2026-08-20", 20000000)
    OI("131", kh, "0000101", "2026-05-15", "2026-07-15", 1000, expect=400)        # trùng số hoá đơn
    OI("331", ncc, "0000555", "2026-06-10", "2026-07-10", 44000000)
    li = call("GET", "/opening-invoices")
    check([(c["partner_code"], round(float(c["invoices"])), round(float(c["balance"]))) for c in li["check"]] == [("KH1", 53000000, 55000000)],
          f"đối chiếu hoá đơn đầu kỳ với số dư: KH1 lệch 2tr được báo ({li['check']})")
    oiid = [r["id"] for r in li["rows"] if r["invoice_no"] == "0000102"][0]
    call("POST", "/opening-invoices", {"id": oiid, "account": "131", "partner_id": kh, "invoice_no": "0000102", "invoice_date": "2026-06-20", "due_date": "2026-08-20",
                                       "amount": 22000000, "note": None})
    check(call("GET", "/opening-invoices")["check"] == [], "sửa hoá đơn 22tr: khớp số dư")

    # ---- 5. Phát sinh tháng 7 trên nền số dư đầu kỳ
    ag = call("GET", "/reports/debt-aging?account=131&date=2026-07-31")
    r0 = [r for r in ag["rows"] if r["partner_id"] == kh][0]
    check((round(float(r0["balance"])), round(float(r0["not_due"])), round(float(r0["d1_30"]))) == (55000000, 22000000, 33000000),
          f"tuổi nợ 31/07 theo hoá đơn đầu kỳ: 22tr chưa đến hạn, 33tr quá hạn 1–30 ngày ({r0['balance']}, {r0['not_due']}, {r0['d1_30']})")
    gv("BC", "2026-07-10", [("1121", "131", 33000000)], "KH1 trả hoá đơn 0000101", partner=kh, bank_id=bank, header="1121")
    gv("BN", "2026-07-08", [("331", "1121", 44000000)], "Trả NCC1 hoá đơn 0000555", partner=ncc, bank_id=bank, header="1121")
    gv("BN", "2026-07-20", [("3334", "1121", 5000000)], "Nộp thuế TNDN còn phải nộp", bank_id=bank, header="1121")
    hd = tv("HD", "2026-07-15", [{"item_id": hh, "quantity": 30, "unit_price": 300000}], kh, header="131")
    check(gl("632") == 6000000 and gl("1561") == 14000000, f"bán 30 HH1 tồn đầu kỳ: giá vốn 30 × 200.000 = 6tr, 1561 còn 14tr ({gl('632')}, {gl('1561')})")
    adv = call("GET", "/advances?date=2026-07-31")
    check([(r["partner_code"], round(float(r["balance"]))) for r in adv["rows"]] == [("NV1", 3000000)], f"tạm ứng đầu kỳ của NV1 3tr hiện ở Tạm ứng ({adv['rows']})")
    s1 = call("POST", "/advances/settle", {"partner_id": nv, "account": None, "date": "2026-07-25", "description": None, "advances": None, "diff_action": "refund",
                                           "cash_account": "1111", "bank_account_id": None, "payroll_account": None, "attachments": 1,
                                           "lines": [{"account": "6427", "amount": 2500000, "vat_rate": None, "vat": None, "description": "Chi công tác", "job_id": None}]})
    check(gl("141", nv) == 0 and round(float(s1["diff_amount"])) == 500000, f"hoàn ứng khoản đầu kỳ: chi 2,5tr, thu hồi 500k, 141 về 0 ({gl('141', nv)})")
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 7})
    call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": 7})
    check(gl("6424") == 4000000 and gl("2141") == -52000000 and gl("6423") == 1000000 and gl("242") == 5000000,
          f"khấu hao tiếp (240 − 48) / 48 tháng = 4tr, phân bổ CCDC 1tr ({gl('6424')}, {gl('2141')}, {gl('6423')}, {gl('242')})")
    ag = call("GET", "/reports/debt-aging?account=131&date=2026-07-31")
    r1 = [r for r in ag["rows"] if r["partner_id"] == kh][0]
    check((round(float(r1["balance"])), round(float(r1["not_due"])), round(float(r1["d1_30"]))) == (31900000, 22000000, 9900000),
          f"tuổi nợ sau thu: 0000101 đã thu, 0000102 22tr chưa đến hạn, hoá đơn tháng 7 9,9tr quá hạn ({r1['balance']}, {r1['not_due']}, {r1['d1_30']})")
    ap = call("GET", "/reports/debt-aging?account=331&date=2026-07-31")
    check(all(round(float(r["balance"])) == 0 for r in ap["rows"]), f"331 đầu kỳ đã trả hết ({ap['rows']})")

    # ---- 6. Khoá tháng 7 (kỳ bắt đầu) → không sửa số dư đầu kỳ, tồn kho đầu kỳ được nữa
    call("PUT", "/periods/2026/7", {"locked": True})
    O("1388", 1000, expect=(400, 409, 423))
    call("POST", "/item-openings", {"item_id": vt, "warehouse_id": wh, "quantity": 1, "value": 1000}, expect=(400, 409, 423))
    call("PUT", "/periods/2026/7", {"locked": False})

    # ---- 7. Báo cáo: bảng cân đối tài khoản tháng 7 (số dư đầu = số dư đã nhập), B01
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")
    R = {r["code"]: r for r in tb["rows"]}
    opn = lambda a: round(float(R[a]["opening_debit"]) - float(R[a]["opening_credit"]))
    check((opn("1121"), opn("131"), opn("2141"), opn("4212")) == (300000000, 55000000, -48000000, -82000000) and round(float(tb["total"]["opening_debit"])) == round(float(tb["total"]["opening_credit"])) == 679000000,
          f"bảng cân đối: số dư đầu kỳ đúng số đã nhập ({opn('1121')}, {opn('131')}, {opn('2141')}, {opn('4212')})")
    check(round(float(tb["total"]["closing_debit"])) == round(float(tb["total"]["closing_credit"])), "bảng cân đối tài khoản cân")
    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}
    b01 = fin("B01", F, T)
    check(b01.get("270") == b01.get("440") and b01.get("270", 0) > 0, f"B01 31/07 cân ({b01.get('270')}, {b01.get('440')})")
    b01o = fin("B01", F, F)
    print("    B01 01/07:", {k: b01o.get(k) for k in ("110", "130", "140", "220", "270", "411", "421", "440")})

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from debt_settlements where company_id = {cid}; "
                  f"delete from advance_settlements where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  f"delete from depreciation_lines where asset_id in (select id from fixed_assets where company_id = {cid}); delete from fixed_assets where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "opening_invoices", "opening_balances", "item_openings", "items", "warehouses",
                                                                                     "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T370'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
