import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông CUỐI NĂM (docs/CHAY_THONG_QUY_TRINH_20261218.md): doanh thu, chi phí, tiền phạt (chi phí không được trừ) quý 1 → thuế TNDN tạm tính quý 1
# (gợi ý điều chỉnh từ sổ sách) → kết chuyển → nộp thuế → quý 4 → tạm tính luỹ kế → nộp trước hạn 30/01 → quyết toán năm 03/TNDN (thêm điều chỉnh
# cuối năm → bút toán chênh lệch) → kết chuyển lại tháng 12 → B02 → khoá sổ năm → tháng 01/2027 chuyển 4212 sang 4211 → số dư đầu năm mới.
# Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t369.py run | clean. Đơn vị T369.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state369.json")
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

if step == "run":
    cid = call("POST", "/companies", {"code": "T369", "name": "Đơn vị thử chạy thông cuối năm", "tax_code": "0109876569", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    s = call("GET", "/system/settings")
    rate = float(s["cit_rate"])
    check(rate == 20, f"thuế suất TNDN mặc định 20% ({rate})")
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002299", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH1", "name": "Khách hàng", "is_customer": True, "is_active": True})["id"]

    def gl(acc, to=None, frm=None):
        d = (f" and posting_date <= '{to}'" if to else "") + (f" and posting_date >= '{frm}'" if frm else "")
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{d}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": x[3] if len(x) > 3 else None, "vat_base": x[4] if len(x) > 4 else None} for x in lines]})["id"]

    def close(y, m, expect=200):
        return call("POST", "/period-end/run", {"job": "closing", "year": y, "month": m}, expect=expect)

    # ---- 1. Quý 1: vốn, doanh thu dịch vụ 100tr, chi phí 40tr, phạt chậm nộp thuế 5tr → lợi nhuận 55tr
    gv("BC", "2026-01-05", [("1121", "4111", 500000000)], "Góp vốn", bank_id=bank, header="1121")
    gv("PK", "2026-03-10", [("131", "5113", 100000000), ("131", "33311", 10000000, 10, 100000000)], "Doanh thu dịch vụ quý 1", partner=kh)
    gv("BN", "2026-03-15", [("6427", "1121", 40000000)], "Chi phí dịch vụ mua ngoài", bank_id=bank, header="1121")
    gv("BN", "2026-03-20", [("811", "1121", 5000000)], "Phạt chậm nộp thuế", bank_id=bank, header="1121")

    # ---- 2. Thuế TNDN tạm tính quý 1: gợi ý khoản phạt không được trừ → (55 + 5) × 20% = 12tr
    sg = call("GET", "/tax/cit-adjustments/suggest?year=2026&quarter=1")
    sg = sg["rows"] if isinstance(sg, dict) and "rows" in sg else sg
    print("    gợi ý điều chỉnh:", [(x["kind"], x["account"], x["amount"]) for x in sg])
    check([(x["kind"], round(float(x["amount"]))) for x in sg] == [("nondeductible", 5000000)], "gợi ý: tiền phạt 811 5tr là chi phí không được trừ")
    x = sg[0]
    call("POST", "/tax/cit-adjustments", {"year": 2026, "quarter": 1, "kind": "nondeductible", "description": x["description"], "amount": x["amount"],
                                          "account": x["account"], "source": x["source"]})
    q1 = call("GET", "/tax/cit?year=2026&quarter=1")
    print("    TNDN quý 1:", {k: q1[k] for k in ("ytd_profit", "taxable_income", "ytd_tax", "recorded", "to_record") if k in q1})
    check(round(float(q1["to_record"])) == 12000000, f"quý 1: cần ghi nhận 12tr ({q1['to_record']})")
    r = call("POST", "/tax/cit", {"year": 2026, "quarter": 1, "rate": None})
    check(postings(r["id"]) == "8211/3334:12000000" and sql(f"select voucher_date from vouchers where id = {r['id']}") == "2026-03-31",
          f"bút toán Nợ 8211 / Có 3334 12tr ngày 31/03 ({postings(r['id'])})")
    call("POST", "/tax/cit", {"year": 2026, "quarter": 1, "rate": None}, expect=400)   # không còn chênh lệch
    close(2026, 3)
    check(gl("4212") == -(55000000 - 12000000) and gl("911") == 0 and gl("8211") == 0, f"kết chuyển tháng 3: 4212 lãi sau thuế 43tr ({gl('4212')})")
    gv("BN", "2026-04-20", [("3334", "1121", 12000000)], "Nộp thuế TNDN tạm tính quý 1/2026", bank_id=bank, header="1121")

    # ---- 3. Quý 4: doanh thu 50tr, chi phí 30tr → luỹ kế 75tr (+ 5tr không được trừ) × 20% = 16tr, đã ghi 12tr → thêm 4tr
    gv("PK", "2026-12-05", [("131", "5113", 50000000), ("131", "33311", 5000000, 10, 50000000)], "Doanh thu dịch vụ quý 4", partner=kh)
    gv("BN", "2026-12-10", [("6427", "1121", 30000000)], "Chi phí quý 4", bank_id=bank, header="1121")
    gv("BC", "2026-12-20", [("1121", "131", 165000000)], "Khách trả tiền", partner=kh, bank_id=bank, header="1121")
    q4 = call("GET", "/tax/cit?year=2026&quarter=4")
    check((round(float(q4["ytd_profit"])), round(float(q4["ytd_tax"])), round(float(q4["recorded"])), round(float(q4["to_record"]))) == (75000000, 16000000, 12000000, 4000000),
          f"quý 4 luỹ kế: lợi nhuận 75tr, thuế 16tr, đã ghi 12tr, thêm 4tr ({q4.get('ytd_profit')}, {q4.get('ytd_tax')}, {q4.get('recorded')}, {q4.get('to_record')})")
    r4 = call("POST", "/tax/cit", {"year": 2026, "quarter": 4, "rate": None})
    check(postings(r4["id"]) == "8211/3334:4000000", f"quý 4: Nợ 8211 / Có 3334 4tr ({postings(r4['id'])})")
    gv("BN", "2027-01-20", [("3334", "1121", 4000000)], "Nộp thuế TNDN tạm tính quý 4/2026", bank_id=bank, header="1121")

    # ---- 4. Quyết toán năm: thêm 10tr chi phí không được trừ (soát cuối năm) → D = 90tr × 20% = 18tr; đã ghi 16tr → chênh lệch 2tr
    call("POST", "/tax/cit-adjustments", {"year": 2026, "quarter": 4, "kind": "nondeductible", "description": "Chi phí không có hồ sơ hợp lệ (soát quyết toán)",
                                          "amount": 10000000, "account": "6427", "source": None})
    an = call("GET", "/tax/cit-annual?year=2026")
    L = {l["code"]: l.get("value") for l in an["lines"] if isinstance(l, dict) and l.get("code")}
    print("    03/TNDN:", {k: L.get(k) for k in ("A1", "B1", "C4", "D", "E", "G", "I")}, "| tạm nộp", an.get("prepaid"), "| đã ghi", an.get("recorded"), "| cảnh báo", an.get("warnings"))
    v = lambda k: round(float(L.get(k) or 0))
    check((v("A1"), v("D"), round(float(an["prepaid"])), round(float(an["recorded"]))) == (75000000, 18000000, 16000000, 16000000),
          f"03/TNDN: A1 75tr, D 18tr, tạm nộp E 16tr (gồm nộp quý 4 ngày 20/01/2027), đã ghi 8211 16tr")
    check(v("G") == 2000000 and v("I") <= 0, f"G = D − E = 2tr còn phải nộp; tạm nộp đủ 80% (I {v('I')}) ({v('G')})")
    st_ = call("POST", "/tax/cit-annual/settle", {"year": 2026})
    sid = st_.get("id") or st_.get("voucher_id")
    check(postings(sid) == "8211/3334:2000000" and sql(f"select voucher_date from vouchers where id = {sid}") == "2026-12-31", f"bút toán chênh lệch quyết toán 2tr ngày 31/12 ({postings(sid)})")
    call("POST", "/tax/cit-annual/settle", {"year": 2026}, expect=(400, 409))

    # ---- 5. Kết chuyển tháng 12, B02 năm, khoá sổ
    close(2026, 12)
    check(gl("4212", to="2026-12-31") == -(75000000 - 18000000) and gl("911") == 0 and gl("8211") == 0, f"kết chuyển cả năm: 4212 = lãi sau thuế 57tr ({gl('4212', to='2026-12-31')})")
    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}
    B2 = fin("B02", "2026-01-01", "2026-12-31")
    check((B2.get("50"), B2.get("51"), B2.get("60")) == (75000000, 18000000, 57000000), f"B02 năm: [50] 75tr, [51] 18tr, [60] 57tr ({B2.get("50")}, {B2.get("51")}, {B2.get("60")})")
    for m in range(1, 13):
        call("PUT", f"/periods/2026/{m}", {"locked": True})
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-12-31", "posting_date": "2026-12-31", "partner_id": None, "partner_name": None,
                               "partner_address": None, "contact_person": None, "description": "Ghi sau khoá sổ", "currency": None, "exchange_rate": None,
                               "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "6427", "credit_account": "1121", "amount": 1000, "description": "x", "partner_id": None, "job_id": None,
                                          "vat_rate": None, "vat_base": None}]}, expect=(400, 409, 423))

    # ---- 6. Tháng 01/2027: chuyển lợi nhuận năm trước 4212 → 4211; số dư đầu năm
    pv = call("GET", "/period-end/preview?job=retained&year=2027&month=1")
    print("    chuyển lợi nhuận:", [(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]], pv.get("notes"))
    rr = call("POST", "/period-end/run", {"job": "retained", "year": 2027, "month": 1})
    check(gl("4212") == 0 and gl("4211") == -57000000, f"01/2027: 4212 về 0, 4211 lãi chưa phân phối năm trước 57tr ({gl('4212')}, {gl('4211')})")
    tb = call("GET", "/reports/trial-balance?from=2027-01-01&to=2027-01-31&level=99")
    T_ = {r["code"]: r for r in tb["rows"]}
    op = lambda a: round(float(T_[a]["opening_debit"]) - float(T_[a]["opening_credit"])) if a in T_ else None
    check(op("1121") == gl("1121", to="2026-12-31") and op("4212") == -57000000 and op("3334") == -2000000 - 4000000,
          f"số dư đầu 2027 = cuối 2026: 1121, 4212 57tr, 3334 6tr (quý 4 + quyết toán) ({op('1121')}, {op('4212')}, {op('3334')})")
    check(round(float(tb["total"]["closing_debit"])) == round(float(tb["total"]["closing_credit"])), "bảng cân đối tài khoản tháng 01/2027 cân")
    b01 = fin("B01", "2027-01-01", "2027-01-31")
    check(b01.get("270") == b01.get("440") and b01.get("421") == 57000000,
          f"B01 31/01/2027 cân; [421] lợi nhuận chưa phân phối 57tr ({b01.get('270')}, {b01.get('440')}, 421 {b01.get('421')}, 421a {b01.get('421a')}, 421b {b01.get('421b')})")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from cit_settlements where company_id = {cid}; "
                  f"delete from cit_adjustments where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "partners", "bank_accounts", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T369'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
