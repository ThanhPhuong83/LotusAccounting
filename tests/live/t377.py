import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông PHÂN PHỐI LỢI NHUẬN SAU THUẾ (docs/CHAY_THONG_QUY_TRINH_20261218.md): LNST chưa phân phối năm trước → nghị quyết: trích quỹ đầu tư phát triển,
# quỹ khen thưởng, phúc lợi, chia lợi nhuận cho chủ sở hữu (tổ chức, cá nhân) → trả lợi nhuận (khấu trừ TNCN 5% của cá nhân) → nộp TNCN → chi quỹ
# → B01 (vốn chủ sở hữu, quỹ, phải trả), B03 / B03I [36]. Phải trả cổ tức, lợi nhuận ghi TK 332 (TT99/2025, migration 306); ghi kiểu cũ qua 3388 → B03 cảnh báo. Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t377.py run | clean. Đơn vị T377.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state377.json")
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
    cid = call("POST", "/companies", {"code": "T377", "name": "Đơn vị thử phân phối lợi nhuận", "tax_code": "0109876577", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002277", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    c1, c2 = P("CD1", "Công ty mẹ góp vốn", is_supplier=True, tax_code="0101111111"), P("CD2", "Ông Nguyễn Văn Cổ", is_supplier=True)

    def gl(acc, partner=None, to=None):
        p = f" and partner_id = {partner}" if partner else ""
        d = f" and posting_date <= '{to}'" if to else ""
        led = float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}{d}") or 0)
        opn = float(sql(f"select coalesce(sum(debit - credit), 0) from opening_balances where company_id = {cid} and account like '{acc}%'{p}") or 0)
        return round(led + opn)

    def gv(t, d, lines, desc, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": None, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": x[0], "credit_account": x[1], "amount": x[2], "description": desc, "partner_id": x[3] if len(x) > 3 else None,
                                                     "job_id": None, "vat_rate": None, "vat_base": None} for x in lines]})["id"]

    O = lambda acc, debit=0, credit=0: call("POST", "/opening-balances", {"account": acc, "partner_id": None, "debit": debit, "credit": credit, "debit_fc": 0, "credit_fc": 0, "currency": None})
    O("1121", 2000000000); O("4111", credit=1500000000); O("4211", credit=500000000)
    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}

    # ---- Nghị quyết 15/04: quỹ đầu tư phát triển 50tr, khen thưởng 15tr, phúc lợi 10tr, chia lợi nhuận CD1 180tr, CD2 120tr
    nq = gv("PK", "2026-04-15", [("4211", "414", 50000000), ("4211", "3531", 15000000), ("4211", "3532", 10000000),
                                 ("4211", "332", 180000000, c1), ("4211", "332", 120000000, c2)], "Phân phối lợi nhuận năm 2025 theo nghị quyết 01/NQ-ĐHĐCĐ")
    check(gl("4211") == -125000000 and gl("414") == -50000000 and gl("353") == -25000000 and gl("332", c1) == -180000000 and gl("332", c2) == -120000000,
          f"phân phối: 4211 còn 125tr, 414 50tr, 353 25tr, 332 CD1 180tr / CD2 120tr ({gl('4211')}, {gl('414')}, {gl('353')}, {gl('332', c1)}, {gl('332', c2)})")
    b = fin("B01", "2026-01-01", "2026-04-30")
    check(b.get("418") == 50000000 and b.get("322") == 25000000 and b.get("319") == 300000000 and b.get("421a") == 125000000 and b.get("270") == b.get("440"),
          f"B01 30/04: quỹ đầu tư phát triển [418] 50tr, quỹ khen thưởng phúc lợi [322] 25tr, phải trả khác [319] 300tr, [421a] 125tr, cân ({b.get('418')}, {b.get('322')}, {b.get('319')}, {b.get('421a')})")

    # ---- Trả lợi nhuận 10/05: CD1 180tr; CD2 120tr − TNCN 5% 6tr = 114tr; nộp TNCN 20/06
    gv("PK", "2026-05-10", [("332", "3335", 6000000, c2)], "Khấu trừ thuế TNCN 5% lợi nhuận được chia của CD2")
    gv("BN", "2026-05-10", [("332", "1121", 180000000, c1), ("332", "1121", 114000000, c2)], "Trả lợi nhuận được chia năm 2025", bank_id=bank, header="1121")
    gv("BN", "2026-06-20", [("3335", "1121", 6000000)], "Nộp thuế TNCN khấu trừ từ lợi nhuận được chia", bank_id=bank, header="1121")
    # ---- Chi quỹ: thưởng 10tr (3531), phúc lợi 5tr (3532)
    gv("BN", "2026-06-25", [("3531", "1121", 10000000), ("3532", "1121", 5000000)], "Chi thưởng, phúc lợi từ quỹ", bank_id=bank, header="1121")
    check(gl("332") == 0 and gl("3335") == 0 and gl("353") == -10000000 and gl("1121") == 2000000000 - 315000000,
          f"sau trả, nộp, chi quỹ: 332 0, 3335 0, 353 còn 10tr, tiền 1.685tr ({gl('332')}, {gl('3335')}, {gl('353')}, {gl('1121')})")
    b = fin("B01", "2026-01-01", "2026-06-30")
    check(b.get("319") == 0 and b.get("322") == 10000000 and b.get("418") == 50000000 and b.get("270") == b.get("440"), f"B01 30/06: [319] 0, [322] 10tr, [418] 50tr, cân ({b.get('319')}, {b.get('322')})")
    r = call("GET", "/reports/financial?code=B03&from=2026-01-01&to=2026-06-30")
    c3 = {l["code"]: round(float(l["current"] or 0)) for l in r["lines"] if l["code"]}
    print("    B03:", {k: v for k, v in c3.items() if v}, r.get("warnings"))
    check(c3.get("36") == -294000000, f"B03 [36] cổ tức, lợi nhuận đã trả cho chủ sở hữu: 294tr tiền trả qua 332 ({c3.get('36')})")
    check(c3.get("07") == -21000000, f"B03 [07] chi khác: nộp TNCN 6tr + chi quỹ 15tr = 21tr ({c3.get('07')})")
    check(not any("3388" in w for w in r.get("warnings") or []), "B03: không cảnh báo cổ tức qua 3388 khi đã dùng 332")
    check(c3.get("50") == -315000000 and c3.get("70") == 1685000000, f"B03: lưu chuyển thuần (315tr), tiền cuối kỳ 1.685tr ({c3.get('50')}, {c3.get('70')})")
    ci = fin("B03I", "2026-01-01", "2026-06-30")
    check(ci.get("36") == -294000000 and ci.get("70") == 1685000000, f"B03I: [36] 294tr, tiền cuối kỳ 1.685tr ({ci.get('36')}, {ci.get('70')})")

    # ---- Ghi kiểu cũ (TT200) tháng 7: chia thêm 20tr cho CD1 qua 3388 rồi trả → [36] không tách được, B03 cảnh báo
    gv("PK", "2026-07-05", [("4211", "3388", 20000000, c1)], "Chia thêm lợi nhuận (ghi 3388)")
    gv("BN", "2026-07-10", [("3388", "1121", 20000000, c1)], "Trả lợi nhuận chia thêm", bank_id=bank, header="1121")
    r = call("GET", "/reports/financial?code=B03&from=2026-07-01&to=2026-07-31")
    c7 = {l["code"]: round(float(l["current"] or 0)) for l in r["lines"] if l["code"]}
    check(c7.get("36", 0) == 0 and c7.get("07") == -20000000, f"B03 tháng 7: trả qua 3388 ở [07] 20tr, [36] 0 ({c7.get('07')}, {c7.get('36')})")
    check(any("3388" in w and "332" in w for w in r.get("warnings") or []), f"B03 tháng 7: cảnh báo cổ tức ghi qua 3388, hướng dẫn dùng 332 ({r.get('warnings')})")
    r = call("GET", "/reports/financial?code=B03&from=2026-08-01&to=2026-08-31")
    check(not any("3388" in w for w in r.get("warnings") or []), "B03 tháng 8 (không chi tiền qua 3388): không cảnh báo")
    tb = call("GET", "/reports/trial-balance?from=2026-01-01&to=2026-07-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b_ in bad: print("  - " + b_)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "opening_balances", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T377'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
