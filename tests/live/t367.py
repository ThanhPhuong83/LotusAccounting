import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông vòng đời TÀI SẢN (docs/CHAY_THONG_QUY_TRINH_20261218.md): TSCĐ mua chịu có thuế → ghi tăng → khấu hao tháng 9 (sản xuất 6274)
# → điều chuyển sang văn phòng từ tháng 10 (6424) → thanh lý 15/11 (Nợ 2141, 811 / Có 2112; tiền thu 711, 33311) → khấu hao tháng 11 không còn TSCĐ
# → không huỷ ghi giảm khi đã khấu hao tháng sau; CCDC 10 cái → điều chuyển 4 cái (tách) → ghi giảm 2 cái hỏng → phân bổ theo bộ phận
# → sổ TSCĐ, khấu hao theo bộ phận, số dư 211 / 214 / 242 = sổ cái. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t367.py run | clean. Đơn vị T367.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state367.json")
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
if step == "run":
    cid = call("POST", "/companies", {"code": "T367", "name": "Đơn vị thử chạy thông tài sản", "tax_code": "0109876567", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Công ty Máy Móc", "is_supplier": True, "is_active": True, "tax_code": "0101234567"})["id"]
    kh = call("POST", "/partners", {"code": "KH1", "name": "Công ty Mua Lại", "is_customer": True, "is_active": True})["id"]

    def gl(acc, partner=None, to=None, frm=None):
        p = f" and partner_id = {partner}" if partner else ""
        d = (f" and posting_date <= '{to}'" if to else "") + (f" and posting_date >= '{frm}'" if frm else "")
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}{d}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": x[3] if len(x) > 3 else None, "vat_base": x[4] if len(x) > 4 else None} for x in lines]})["id"]

    def dep(month, expect=200):
        return call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": month}, expect=expect)

    def alloc(month):
        return call("POST", "/period-end/run", {"job": "allocation", "year": 2026, "month": month})

    A = lambda kind, code, acc, depacc, exp, cost, months, dept, **k: dict({"kind": kind, "code": code, "name": f"Tài sản {code}", "category": "Thiết bị", "asset_account": acc,
        "dep_account": depacc, "expense_account": exp, "department": dept, "job_id": None, "original_cost": cost, "start_date": "2026-09-01", "months": months,
        "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False}, **k)

    # ---- 1. TSCĐ: máy 120tr, 60 tháng, mua chịu có thuế 10% → ghi tăng
    ts = call("POST", "/assets", A("fixed", "TS1", "2112", "2141", "6274", 120000000, 60, "Phân xưởng"))["id"]
    call("POST", f"/assets/{ts}/increase", {"date": "2026-09-01", "credit_account": "331", "partner_id": ncc, "vat_amount": 12000000, "vat_rate": None, "description": None}, expect=400)
    inc = call("POST", f"/assets/{ts}/increase", {"date": "2026-09-01", "credit_account": "331", "partner_id": ncc, "vat_amount": 12000000, "vat_rate": 10, "description": None})
    incid = inc["voucher_id"] if isinstance(inc, dict) else inc
    check(postings(incid) == "1332/331:12000000 2112/331:120000000" and gl("331", ncc) == -132000000,
          f"ghi tăng: Nợ 2112 120tr, Nợ 1332 12tr / Có 331 132tr ({postings(incid)})")
    call("POST", f"/assets/{ts}/increase", {"date": "2026-09-01", "credit_account": "331", "partner_id": ncc, "vat_amount": 0, "vat_rate": None, "description": None}, expect=409)

    # ---- 2. CCDC 10 cái, 6tr, 6 tháng (242) ở văn phòng
    gv("PK", "2026-09-01", [("242", "331", 6000000)], "Mua 10 bộ bàn ghế văn phòng", partner=ncc)
    cc = call("POST", "/assets", A("tool", "CC1", "242", "242", "6423", 6000000, 6, "Văn phòng", quantity=10, unit="Bộ"))["id"]

    # ---- 3. Tháng 9: khấu hao 2tr (6274), phân bổ 1tr (6423)
    dep(9); alloc(9)
    check(gl("6274") == 2000000 and gl("2141") == -2000000 and gl("6423") == 1000000, f"tháng 9: khấu hao 2tr Nợ 6274, phân bổ 1tr Nợ 6423 ({gl('6274')}, {gl('2141')}, {gl('6423')})")

    # ---- 4. Điều chuyển từ tháng 10: TS1 sang văn phòng (6424); CCDC 4 bộ sang kho (6411)
    call("POST", f"/assets/{ts}/transfer", {"date": "2026-10-01", "department": "Văn phòng", "expense_account": "6424", "job_id": None, "reason": "Chuyển máy lên văn phòng"})
    sp = call("POST", f"/assets/{cc}/transfer", {"date": "2026-10-01", "department": "Kho", "expense_account": "6411", "job_id": None, "reason": "Cấp cho kho",
                                                 "quantity": 4, "new_code": "CC1-KHO"})
    cc2 = sp.get("split_id") or sp.get("id") if isinstance(sp, dict) else sp
    print("    tách CCDC:", sp)
    row = sql(f"select string_agg(code || '|' || quantity::int || '|' || original_cost::bigint || '|' || coalesce(department, '-'), ' ' order by code) from fixed_assets where company_id = {cid} and kind = 'tool'")
    check(row == "CC1|6|3600000|Văn phòng CC1-KHO|4|2400000|Kho", f"tách CCDC: 6 bộ 3,6tr ở văn phòng, 4 bộ 2,4tr ở kho ({row})")
    dep(10); alloc(10)
    oct_ = lambda a: gl(a, frm="2026-10-01", to="2026-10-31")
    check(oct_("6274") == 0 and oct_("6424") == 2000000, f"tháng 10: khấu hao TS1 vào 6424 theo bộ phận mới ({oct_('6274')}, {oct_('6424')})")
    check(oct_("6423") == 600000 and oct_("6411") == 400000, f"tháng 10: phân bổ CCDC 600k văn phòng, 400k kho ({oct_('6423')}, {oct_('6411')})")

    # ---- 5. Thanh lý TS1 15/11: hao mòn luỹ kế 4tr (tháng 9, 10), còn lại 116tr vào 811; bán 100tr + thuế 10%
    pv = call("POST", f"/assets/{ts}/disposal/preview", {"date": "2026-11-15", "loss_account": None, "description": None})
    print("    xem trước thanh lý:", {k: pv.get(k) for k in ("accumulated", "residual", "notes")})
    gg = call("POST", f"/assets/{ts}/disposal", {"date": "2026-11-15", "loss_account": None, "description": None})
    ggid = gg["voucher_id"] if isinstance(gg, dict) else gg
    check(postings(ggid) == "2141/2112:4000000 811/2112:116000000", f"ghi giảm: Nợ 2141 4tr, Nợ 811 116tr / Có 2112 ({postings(ggid)})")
    gv("PK", "2026-11-15", [("131", "711", 100000000), ("131", "33311", 10000000, 10, 100000000)], "Bán thanh lý máy TS1", partner=kh)
    call("POST", f"/assets/{ts}/disposal", {"date": "2026-11-20", "loss_account": None, "description": None}, expect=409)
    # CCDC: 2 bộ ở văn phòng hỏng 15/11 → ghi giảm, giá trị chưa phân bổ vào chi phí
    cg = call("POST", f"/assets/{cc}/disposal", {"date": "2026-11-15", "loss_account": None, "description": None, "quantity": 2})
    cgid = cg["voucher_id"] if isinstance(cg, dict) else cg
    print("    ghi giảm CCDC 2 bộ:", postings(cgid))
    check(postings(cgid) == "6423/242:800000", f"CCDC 2 bộ × 600k, đã phân bổ 2 tháng × 200k → còn 800k vào 6423 ({postings(cgid)})")

    # ---- 6. Tháng 11: không còn khấu hao TS1; phân bổ CCDC còn 4 bộ văn phòng + 4 bộ kho; không huỷ ghi giảm được nữa
    dep(11); alloc(11)
    nov = lambda a: gl(a, frm="2026-11-01", to="2026-11-30")
    check(nov("2141") == 4000000 and gl("2141") == 0 and gl("2112") == 0, f"tháng 11 không khấu hao TS1; 2112, 2141 về 0 ({nov('2141')}, {gl('2112')}, {gl('2141')})")
    check(nov("6411") == 400000 and nov("6423") == 800000 + 400000, f"tháng 11 phân bổ: kho 400k, văn phòng 4 bộ × 100k = 400k (+ 800k ghi giảm) ({nov('6411')}, {nov('6423')})")
    # Huỷ ghi giảm sau khi đã chạy khấu hao tháng 11 (lượt đó không có TS1): được, màn cuối kỳ báo khấu hao tháng 11 cần chạy lại; ghi giảm lại thì hết báo.
    stale = lambda: [(j["stale"], round(float(j["fresh_total"] or 0))) for j in call("GET", "/period-end/status?year=2026&month=11")["jobs"] if j["job"] == "depreciation"][0]
    check(stale() == (False, 0), f"khấu hao tháng 11 đã chạy, khớp ({stale()})")
    call("DELETE", f"/assets/{ts}/disposal")
    check(gl("2112") == 120000000 and stale() == (True, 2000000), f"huỷ ghi giảm: xoá GG, khấu hao tháng 11 cần chạy lại (2tr) ({gl('2112')}, {stale()})")
    gg = call("POST", f"/assets/{ts}/disposal", {"date": "2026-11-15", "loss_account": None, "description": None})
    ggid = gg["voucher_id"] if isinstance(gg, dict) else gg
    check(postings(ggid) == "2141/2112:4000000 811/2112:116000000" and stale() == (False, 0), f"ghi giảm lại: hết báo chạy lại ({postings(ggid)}, {stale()})")
    check(gl("811") == 116000000 and gl("711") == -100000000 and gl("242") == 6000000 - 1000000 - 1000000 - 800000 - 800000,
          f"811 116tr, 711 100tr, 242 còn 2,4tr ({gl('811')}, {gl('711')}, {gl('242')})")

    # ---- 7. Báo cáo: khấu hao theo bộ phận, sổ TSCĐ, bảng cân đối
    dd = call("GET", "/reports/depreciation-by-department?kind=fixed&from=2026-09-01&to=2026-11-30")
    rows = dd["rows"] if isinstance(dd, dict) else dd
    byd = {}
    for r in rows:
        byd[(r.get("department"), r.get("expense_account"))] = byd.get((r.get("department"), r.get("expense_account")), 0) + round(float(r.get("amount") or 0))
    check(byd == {("Phân xưởng", "6274"): 2000000, ("Văn phòng", "6424"): 2000000}, f"khấu hao theo bộ phận: tháng 9 phân xưởng, tháng 10 văn phòng ({byd})")
    reg = call("GET", "/reports/asset-register?year=2026")
    r1 = [x for x in reg if x["code"] == "TS1"][0]
    check((r1["increase_no"][:2], round(float(r1["original_cost"])), round(float(r1["accumulated_at_disposal"])), r1["disposal_date"][:10]) == ("TS", 120000000, 4000000, "2026-11-15"),
          f"sổ TSCĐ: số ghi tăng, nguyên giá, hao mòn đến khi ghi giảm, ngày ghi giảm ({r1})")
    mv = [x for x in call("GET", "/reports/asset-movement?kind=fixed&from=2026-01-01&to=2026-12-31") if x["code"] == "TS1"][0]
    check((round(float(mv["increase_cost"])), round(float(mv["decrease_cost"])), round(float(mv["close_cost"])), round(float(mv["depreciation"]))) == (120000000, 120000000, 0, 4000000),
          f"tăng giảm TSCĐ: tăng 120tr, giảm 120tr, cuối kỳ 0, khấu hao 4tr ({mv})")
    tb = call("GET", "/reports/trial-balance?from=2026-09-01&to=2026-12-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; update fixed_assets set split_from_id = null where company_id = {cid}; "
                  f"delete from depreciation_lines where asset_id in (select id from fixed_assets where company_id = {cid}); "
                  f"delete from asset_transfers where asset_id in (select id from fixed_assets where company_id = {cid}); "
                  f"delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); "
                  f"delete from fixed_assets where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "partners", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T367'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
