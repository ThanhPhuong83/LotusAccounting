import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông CÔNG NỢ (docs/CHAY_THONG_QUY_TRINH_20261218.md): đối tượng vừa mua vừa bán → bù trừ công nợ 131 / 331 → biên bản đối chiếu công nợ (PDF)
# → khoản phải thu quá hạn nhiều năm (hoá đơn đầu kỳ) → trích lập dự phòng nợ khó đòi 30 / 50 / 100% theo TT 48/2019 → xoá nợ không thu hồi được
# (Nợ 2293 / Có 131) → thu được một khoản đã trích (đối trừ đích danh) → hoàn nhập dự phòng cuối năm → tuổi nợ, B01. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t371.py run | clean. Đơn vị T371.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state371.json")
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
    cid = call("POST", "/companies", {"code": "T371", "name": "Đơn vị thử chạy thông công nợ", "tax_code": "0109876571", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002271", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    ab = P("AB", "Công ty vừa mua vừa bán", is_customer=True, is_supplier=True)
    k2, k3 = P("KH2", "Khách nợ lâu", is_customer=True), P("KH3", "Khách nợ mới", is_customer=True)

    def gl(acc, partner=None, to=None):
        p = f" and partner_id = {partner}" if partner else ""
        d = f" and posting_date <= '{to}'" if to else ""
        led = float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}{d}") or 0)
        opn = float(sql(f"select coalesce(sum(debit - credit), 0) from opening_balances where company_id = {cid} and account like '{acc}%'{p}") or 0)
        return round(led + opn)

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": partner, "job_id": None,
                                                     "vat_rate": x[3] if len(x) > 3 else None, "vat_base": x[4] if len(x) > 4 else None} for x in lines]})["id"]

    O = lambda acc, debit=0, credit=0, partner=None: call("POST", "/opening-balances", {"account": acc, "partner_id": partner, "debit": debit, "credit": credit,
                                                                                         "debit_fc": 0, "credit_fc": 0, "currency": None})
    OI = lambda p, no, d, due, amt: call("POST", "/opening-invoices", {"id": None, "account": "131", "partner_id": p, "invoice_no": no, "invoice_date": d, "due_date": due,
                                                                       "amount": amt, "note": None})

    # ---- 0. Số dư đầu năm: KH2 nợ 3 hoá đơn cũ (100% / 50% / 30% khi đến 30/11), KH3 nợ hoá đơn mới
    O("131", 56000000, partner=k2); O("131", 15000000, partner=k3); O("1121", 200000000); O("4111", credit=271000000)
    OI(k2, "0000001", "2023-05-01", "2023-06-01", 6000000)
    OI(k2, "0000002", "2025-02-01", "2025-03-01", 40000000)
    OI(k2, "0000003", "2025-12-01", "2026-05-01", 10000000)
    OI(k3, "0000009", "2025-12-15", "2026-11-01", 15000000)

    # ---- 1. Bù trừ công nợ AB: bán 50tr (131), mua 30tr (331) → bù trừ tối đa 30tr
    gv("PK", "2026-03-10", [("131", "5113", 50000000)], "Bán dịch vụ cho AB", partner=ab)
    gv("PK", "2026-04-10", [("6427", "331", 30000000)], "Mua dịch vụ của AB", partner=ab)
    cand = [(c["partner_id"], round(float(c["ar"])), round(float(c["ap"]))) for c in call("GET", "/ar/offset/candidates")]
    check(cand == [(ab, 50000000, 30000000)], f"đối tượng bù trừ được: AB phải thu 50tr, phải trả 30tr ({cand})")
    call("POST", "/ar/offset", {"partner_id": ab, "amount": 35000000, "date": "2026-04-30", "description": None, "ar_account": None, "ap_account": None}, expect=400)
    off = call("POST", "/ar/offset", {"partner_id": ab, "amount": 30000000, "date": "2026-04-30", "description": None, "ar_account": None, "ap_account": None})
    check(postings(off["id"]) == "331/131:30000000" and round(float(off["settled"])) == 60000000, f"bù trừ: Nợ 331 / Có 131 30tr, đối trừ cả hai bên ({postings(off['id'])}, {off['settled']})")
    check(gl("131", ab) == 20000000 and gl("331", ab) == 0 and call("GET", "/ar/offset/candidates") == [], f"sau bù trừ: 131 AB 20tr, 331 AB 0, hết đối tượng bù trừ ({gl('131', ab)}, {gl('331', ab)})")
    call("GET", f"/reports/debt-confirmation/pdf?account=131&partnerId={ab}&from=2026-01-01&to=2026-04-30")
    print("OK  biên bản đối chiếu công nợ AB (PDF)")

    # ---- 2. Dự phòng 30/11: 0000001 quá hạn > 3 năm 100% = 6tr, 0000002 > 1 năm 50% = 20tr, 0000003 > 6 tháng 30% = 3tr; KH3 chưa đủ 6 tháng
    pv = call("GET", "/ar/provision?date=2026-11-30")
    print("    dự phòng 30/11:", {k: pv[k] for k in pv if k not in ("docs", "rows")})
    D = lambda d: (d.get("partner_code"), d.get("doc_no") or d.get("invoice_no"), round(float(d["rate"])), round(float(d.get("provision", d.get("amount_provision", 0)) or 0)))
    docs = sorted(D(d) for d in pv["docs"])
    check([x[:3] for x in docs] == [("AB", None, 30), ("KH2", "0000001", 100), ("KH2", "0000002", 50), ("KH2", "0000003", 30)] or
          sorted((x[0], x[2]) for x in docs) == [("AB", 30), ("KH2", 30), ("KH2", 50), ("KH2", 100)],
          f"mức trích theo thời gian quá hạn: AB 20tr từ 10/03 (30%), KH2 100% / 50% / 30% ({docs})")
    check(round(float(pv["required"])) == 6000000 + 6000000 + 20000000 + 3000000, f"cần trích 35tr ({pv['required']})")
    r = call("POST", "/ar/provision", {"date": "2026-11-30", "expense_account": None, "provision_account": None})
    check(postings(r["id"]) == "6426/2293:35000000", f"trích lập: Nợ 6426 / Có 2293 35tr ({postings(r['id'])})")
    call("POST", "/ar/provision", {"date": "2026-11-30", "expense_account": None, "provision_account": None}, expect=400)

    # ---- 3. Tháng 12: xoá nợ 0000001 (đã trích đủ 100%), thu được 0000003 (đối trừ đích danh), hoàn nhập dự phòng 31/12
    wo = gv("PK", "2026-12-10", [("2293", "131", 6000000)], "Xoá nợ không có khả năng thu hồi hoá đơn 0000001", partner=k2)
    bc = gv("BC", "2026-12-15", [("1121", "131", 10000000)], "KH2 trả hoá đơn 0000003", partner=k2, bank_id=bank, header="1121")
    ws = call("GET", f"/debt-settlements/workspace?account=131&partnerId={k2}")
    invs = {(i.get("invoice_no") or i.get("doc_no")): i for i in ws["invoices"]}
    print("    đối trừ KH2:", {k: (v.get("opening_invoice_id"), v.get("remaining")) for k, v in invs.items()})
    pays = {p["voucher_id"]: p for p in ws["payments"]}
    # Đối trừ đích danh: phiếu xoá nợ ↔ 0000001, tiền thu ↔ 0000003 (chưa đối trừ thì tuổi nợ, dự phòng trừ vào hoá đơn cũ nhất).
    call("POST", "/debt-settlements", {"account": "131", "partner_id": k2, "items": [
        {"payment_voucher_id": wo, "invoice_voucher_id": None, "opening_invoice_id": invs["0000001"]["opening_invoice_id"], "amount": 6000000},
        {"payment_voucher_id": bc, "invoice_voucher_id": None, "opening_invoice_id": invs["0000003"]["opening_invoice_id"], "amount": 10000000}]})
    ws = call("GET", f"/debt-settlements/workspace?account=131&partnerId={k2}")
    rem = {(i.get("invoice_no") or i.get("doc_no")): round(float(i["remaining"])) for i in ws["invoices"]}
    check(rem.get("0000001", 0) == 0 and rem.get("0000003", 0) == 0 and rem.get("0000002") == 40000000, f"KH2 còn đúng hoá đơn 0000002 40tr ({rem})")
    pv = call("GET", "/ar/provision?date=2026-12-31")
    check(round(float(pv["required"])) == 26000000 and round(float(pv["existing"])) == 29000000,
          f"dự phòng cần có 31/12: 0000002 50% 20tr + AB 30% 6tr = 26tr; đang có 35 − 6 (xoá nợ) = 29tr ({pv['required']}, {pv['existing']})")
    r2 = call("POST", "/ar/provision", {"date": "2026-12-31", "expense_account": None, "provision_account": None})
    check(r2["direction"] == "down" and postings(r2["id"]) == "2293/6426:3000000", f"hoàn nhập: Nợ 2293 / Có 6426 3tr (29tr − 26tr) ({postings(r2['id'])})")
    check(gl("2293") == -26000000 and gl("6426") == 32000000 and gl("131", k2) == 40000000, f"2293 26tr, chi phí dự phòng cả năm 32tr, KH2 còn 40tr ({gl('2293')}, {gl('6426')}, {gl('131', k2)})")

    # ---- 4. Tuổi nợ, B01 (phải thu trừ dự phòng)
    ag = call("GET", "/reports/debt-aging?account=131&date=2026-12-31")
    rows = {r["partner_code"]: (round(float(r["balance"])), round(float(r["over_180"])) if "over_180" in r else None) for r in ag["rows"]}
    print("    tuổi nợ 31/12:", rows)
    check(rows.get("KH2", (0,))[0] == 40000000 and rows.get("KH3", (0,))[0] == 15000000 and rows.get("AB", (0,))[0] == 20000000, f"tuổi nợ: KH2 40tr, KH3 15tr, AB 20tr ({rows})")
    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}
    b01 = fin("B01", "2026-01-01", "2026-12-31")
    print("    B01:", {k: b01.get(k) for k in ("130", "131", "137", "270", "440")})
    check(b01.get("137") == -26000000 and b01.get("270") == b01.get("440"), f"B01: dự phòng phải thu khó đòi [137] (26tr), cân ({b01.get('137')})")
    tb = call("GET", "/reports/trial-balance?from=2026-01-01&to=2026-12-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "opening_invoices", "opening_balances", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T371'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
