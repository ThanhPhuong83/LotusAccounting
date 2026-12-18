import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông VAY NGÂN HÀNG (docs/CHAY_THONG_QUY_TRINH_20261218.md): khế ước vay 600tr, 9%/năm, 12 tháng, trả gốc đều → giải ngân → lịch trả nợ
# → trích lãi vay cuối tháng (dư nợ từng ngày × lãi suất / 365) → trả gốc + lãi đã trích → trích tháng sau trên dư nợ mới → báo cáo tiền vay,
# B01 (vay ngắn hạn). Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t373.py run | clean. Đơn vị T373.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state373.json")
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
    cid = call("POST", "/companies", {"code": "T373", "name": "Đơn vị thử chạy thông vay", "tax_code": "0109876573", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002273", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    nh = call("POST", "/partners", {"code": "BIDV", "name": "Ngân hàng cho vay", "is_supplier": True, "is_active": True})["id"]

    def gl(acc, to=None, loan=None):
        d = (f" and posting_date <= '{to}'" if to else "") + (f" and loan_id = {loan}" if loan else "")
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{d}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None, loan=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": a, "credit_account": b, "amount": amt, "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": None, "vat_base": None, "loan_id": loan} for a, b, amt in lines]})["id"]

    intr = lambda bal, days: round(bal * 9 / 100 * days / 365)
    gv("BC", "2026-08-01", [("1121", "4111", 100000000)], "Góp vốn", bank_id=bank, header="1121")

    # ---- 1. Khế ước, giải ngân 01/09
    L = {"code": "KU01", "contract_no": "HDTD-2026/09", "lender_id": nh, "account": "3411", "currency": "VND", "amount": 600000000, "interest_rate": 9,
         "overdue_rate": 13.5, "late_interest_rate": None, "start_date": "2026-09-01", "end_date": "2027-08-31", "opening_balance": 0, "repayment_method": "equal_principal",
         "term_months": 12, "payment_day": 1, "accrue_interest": True, "note": None, "is_active": True}
    call("POST", "/loans", dict(L, code="KU02", repayment_method="monthly"), expect=400)
    ku = call("POST", "/loans", L)["id"]
    gn = gv("BC", "2026-09-01", [("1121", "3411", 600000000)], "Giải ngân khế ước KU01", partner=nh, bank_id=bank, header="1121", loan=ku)
    check(gl("3411", loan=ku) == -600000000, f"giải ngân: 3411 khế ước KU01 600tr ({gl('3411', loan=ku)})")
    sc = call("GET", f"/loans/{ku}/schedule?asOf=2026-09-30")
    rows = sc.get("rows") or sc.get("schedule") or []
    print("    lịch trả nợ (3 kỳ đầu):", [(r["due_date"][:10], r["principal"], r["interest"]) for r in rows[:3]], "| cảnh báo", sc.get("warnings"))
    check(len(rows) == 12 and all(round(float(r["principal"])) == 50000000 for r in rows) and rows[0]["due_date"][:10] == "2026-10-01",
          f"lịch trả gốc đều 12 kỳ × 50tr, kỳ đầu 01/10/2026 ({len(rows)})")

    # ---- 2. Trích lãi tháng 9: 600tr × 9% × 30 / 365
    i9 = intr(600000000, 30)
    pv = call("GET", "/period-end/preview?job=loan-interest&year=2026&month=9")
    print("    xem trước lãi tháng 9:", [(l["debit"], l["credit"], l["amount"]) for l in pv["lines"]], pv.get("notes"))
    call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 9})
    check(gl("635") == i9 and gl("335") == -i9 and gl("335", loan=ku) == -i9, f"trích lãi tháng 9: Nợ 635 / Có 335 {i9:,} gắn khế ước ({gl('635')}, {gl('335')})")

    # ---- 3. Trả kỳ 1 ngày 01/10: gốc 50tr + lãi tháng 9 (trừ vào lãi đã trích)
    rp = call("POST", f"/loans/{ku}/repay", {"date": "2026-10-01", "principal": 50000000, "interest": i9, "cash_account": "1121", "bank_account_id": bank, "description": None})
    rid = (rp or {}).get("voucher_id") or (rp or {}).get("id")
    check(postings(rid) == f"335/1121:{i9} 3411/1121:50000000", f"trả kỳ 1: Nợ 3411 50tr, Nợ 335 lãi đã trích / Có 1121 ({postings(rid)})")
    check(gl("3411") == -550000000 and gl("335") == 0 and gl("635") == i9, f"trả kỳ 1: dư nợ 550tr, 335 về 0, chi phí lãi không ghi trùng ({gl('3411')}, {gl('335')}, {gl('635')})")

    # ---- 4. Tháng 10: lãi trên dư nợ 550tr × 31 ngày; trả kỳ 2 ngày 01/11
    i10 = intr(550000000, 31)
    call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 10})
    oct_ = round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '635%' and posting_date between '2026-10-01' and '2026-10-31'")))
    check(abs(oct_ - i10) <= 1, f"lãi tháng 10 = 550tr × 9% × 31 / 365 ≈ {i10:,} ({oct_:,})")
    call("POST", f"/loans/{ku}/repay", {"date": "2026-11-01", "principal": 50000000, "interest": oct_, "cash_account": "1121", "bank_account_id": bank, "description": None})
    check(gl("3411") == -500000000 and gl("335") == 0, f"trả kỳ 2: dư nợ 500tr, 335 về 0 ({gl('3411')}, {gl('335')})")
    call("POST", "/period-end/run", {"job": "loan-interest", "year": 2026, "month": 10})
    check(gl("635") == i9 + oct_, f"chạy lại trích lãi tháng 10 không ghi trùng ({gl('635')})")

    # ---- 5. Báo cáo tiền vay, B01
    rl = call("GET", "/reports/loans?from=2026-09-01&to=2026-11-30")
    r0 = [r for r in (rl if isinstance(rl, list) else rl.get("rows", [])) if r.get("code") == "KU01"]
    if r0:
        r0 = r0[0]
        check(round(float(r0.get("drawn") or 0)) == 600000000 and round(float(r0.get("repaid") or 0)) == 100000000 and round(float(r0.get("closing") or r0.get("balance") or 0)) == 500000000,
              f"báo cáo tiền vay KU01: vay 600tr, trả 100tr, còn 500tr ({r0})")
    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}
    b01 = fin("B01", "2026-01-01", "2026-11-30")
    print("    B01:", {k: b01.get(k) for k in ("310", "320", "330", "338", "440")})
    check(b01.get("320") == 500000000 and b01.get("270") == b01.get("440"), f"B01: vay ngắn hạn [320] 500tr (đáo hạn trong 12 tháng), cân ({b01.get('320')}, {b01.get('338')})")
    tb = call("GET", "/reports/trial-balance?from=2026-08-01&to=2026-11-30&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "loan_contracts", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T373'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
