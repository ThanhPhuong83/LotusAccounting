import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình TIỀN (docs/CHAY_THONG_QUY_TRINH_20261218.md): đề nghị chi tạm ứng → duyệt → phiếu chi → giấy thanh toán tạm ứng (chi không hết
# thu hồi / chi quá chi bù / trừ lương, có hoá đơn GTGT) → thu tiền khách, trả tiền NCC qua ngân hàng → nhập sao kê, tự khớp, lập chứng từ phí / lãi
# từ sao kê, đối chiếu (uỷ nhiệm chi chưa qua ngân hàng) → kiểm kê quỹ thiếu → số dư tiền = sổ cái, sổ quỹ. Các phép kiểm không dừng ở lỗi đầu.
# Chạy: python tests/live/t365.py run | clean. Đơn vị T365.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state365.json")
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

def xlsx(headers, rows):
    wb = openpyxl.Workbook(); ws = wb.active; ws.append(headers)
    for r in rows: ws.append(r)
    b = io.BytesIO(); wb.save(b); return b.getvalue()


if step == "run":
    cid = call("POST", "/companies", {"code": "T365", "name": "Đơn vị thử chạy thông tiền", "tax_code": "0109876565", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002255", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    nv1, nv2, nv3 = P("NV01", "Nguyễn Văn Mua", is_employee=True), P("NV02", "Trần Thị Đi", is_employee=True), P("NV03", "Lê Văn Vật", is_employee=True)
    kh = P("KH01", "Công ty Khách Hàng Một", is_customer=True)
    ncc = P("NCC01", "Công ty Cung Ứng Một", is_supplier=True)

    def gl(acc, partner=None, to=None):
        p = f" and partner_id = {partner}" if partner else ""
        d = f" and posting_date <= '{to}'" if to else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}{d}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": a, "credit_account": b, "amount": amt, "description": desc, "partner_id": partner,
                                                     "job_id": None, "vat_rate": x[3] if len(x) > 3 else None, "vat_base": x[4] if len(x) > 4 else None}
                                                    for x in lines for a, b, amt in [x[:3]]]})["id"]

    # ---- 0. Góp vốn vào ngân hàng, rút về quỹ; công nợ khách / NCC
    gv("BC", "2026-11-01", [("1121", "4111", 500000000)], "Góp vốn", bank_id=bank, header="1121")
    gv("BN", "2026-11-03", [("1111", "1121", 50000000)], "Rút tiền về quỹ", bank_id=bank, header="1121")
    gv("PK", "2026-11-04", [("131", "5113", 20000000), ("131", "33311", 2000000, 10, 20000000)], "Doanh thu dịch vụ", partner=kh)
    gv("PK", "2026-11-04", [("6427", "331", 10000000), ("1331", "331", 1000000, 10, 10000000), ("6427", "331", 3000000)], "Dịch vụ mua ngoài", partner=ncc)
    check(gl("1111") == 50000000 and gl("1121") == 450000000, f"quỹ 50tr, ngân hàng 450tr ({gl('1111')}, {gl('1121')})")

    # ---- 1. Đề nghị chi tạm ứng → gửi → duyệt → phiếu chi
    r = call("POST", "/cash-requests", {"id": None, "kind": "payment", "request_date": "2026-11-05", "due_date": "2026-11-20", "partner_id": nv1, "requester": "Nguyễn Văn Mua",
                                         "account": "141", "amount": 5000000, "reason": "Tạm ứng mua vật tư sửa chữa"})
    rid = r["id"]
    call("POST", "/cash-requests", {"id": None, "kind": "payment", "request_date": "2026-11-05", "due_date": None, "partner_id": None, "requester": "x",
                                    "account": "141", "amount": 1000000, "reason": "Thiếu đối tượng"}, expect=400)
    call("POST", f"/cash-requests/{rid}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-11-05"}, expect=400)   # chưa duyệt
    call("POST", f"/cash-requests/{rid}/submit", {"budget_override_reason": None})
    call("POST", f"/cash-requests/{rid}/approve", {"note": "Đồng ý"})
    pv = call("POST", f"/cash-requests/{rid}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-11-05"})
    check(pv["voucher_type"] == "PC" and postings(pv["voucher_id"]) == "141/1111:5000000", f"phiếu chi từ đề nghị: Nợ 141 / Có 1111 5tr ({pv['voucher_type']}, {postings(pv['voucher_id'])})")
    s = sql(f"select status || '|' || (voucher_id = {pv['voucher_id']}) from cash_requests where id = {rid}")
    check(s == "done|true", f"đề nghị chuyển Đã lập phiếu, gắn phiếu chi ({s})")
    call("POST", f"/cash-requests/{rid}/voucher", {"cash_account": "1111", "bank_account_id": None, "date": "2026-11-05"}, expect=400)   # lập lần hai
    gv("PC", "2026-11-06", [("141", "1111", 2000000)], "Tạm ứng công tác phí", partner=nv2)
    gv("PC", "2026-11-07", [("141", "1111", 1000000)], "Tạm ứng mua văn phòng phẩm", partner=nv3)
    adv = call("GET", "/advances?date=2026-11-10")
    owe = {x["partner_id"]: round(float(x["balance"])) for x in adv["rows"]}
    check(owe == {nv1: 5000000, nv2: 2000000, nv3: 1000000}, f"tạm ứng còn phải hoàn ứng theo người ({owe})")
    # "Cần chi trước ngày" của đề nghị là hạn chi tiền, không phải hạn hoàn ứng → hạn hoàn ứng theo mặc định (30 ngày), gia hạn / đặt hạn ở Tạm ứng.
    od = call("GET", "/advances?date=2026-11-25")
    over = {x["partner_id"]: round(float(x["overdue"])) for x in od["rows"]}
    check(set(over.values()) == {0} and od["advance_days"] == 30, f"25/11 chưa ai quá hạn hoàn ứng (mặc định {od['advance_days']} ngày) ({over})")
    call("POST", "/advances/due", {"voucher_id": pv["voucher_id"], "due_date": "2026-11-04"}, expect=400)
    call("POST", "/advances/due", {"voucher_id": pv["voucher_id"], "due_date": "2026-11-20"})
    od = call("GET", "/advances?date=2026-11-25")
    over = {x["partner_id"]: (round(float(x["overdue"])), x["max_days_overdue"]) for x in od["rows"]}
    check(over[nv1] == (5000000, 5) and over[nv2][0] == 0, f"đặt hạn hoàn ứng NV01 20/11 → 25/11 quá hạn 5 ngày 5tr ({over})")

    # ---- 2. Thanh toán tạm ứng: chi không hết → thu hồi; chi quá → chi bù; chi không hết → trừ lương
    exp = lambda acc, amt, **k: {"account": acc, "amount": amt, "vat_rate": None, "vat": None, "description": "Chi theo hoá đơn", "job_id": None, **k}
    s1 = call("POST", "/advances/settle", {"partner_id": nv1, "account": None, "date": "2026-11-12", "description": None, "advances": None, "diff_action": "refund",
                                           "cash_account": "1111", "bank_account_id": None, "payroll_account": None, "attachments": 2,
                                           "lines": [exp("6427", 3000000, vat_rate=10, vat=300000, invoice_series="1C26TAA", invoice_no="123", invoice_date="2026-11-11",
                                                         invoice_partner_name="Cửa hàng Vật Tư", invoice_tax_code="0101234567")]})
    print("    thanh toán NV01:", s1)
    check((round(float(s1["spent"])), s1["diff_kind"], round(float(s1["diff_amount"])), s1["diff_voucher_type"]) == (3300000, "refund", 1700000, "PT"),
          f"NV01 chi 3,3tr / ứng 5tr → phiếu thu thu hồi 1,7tr")
    check(postings(s1["voucher_id"]) == "1331/141:300000 6427/141:3000000" and postings(s1["diff_voucher_id"]) == "1111/141:1700000",
          f"bút toán: Nợ 6427 / 1331, Có 141; Nợ 1111 / Có 141 ({postings(s1['voucher_id'])}; {postings(s1['diff_voucher_id'])})")
    s2 = call("POST", "/advances/settle", {"partner_id": nv2, "account": None, "date": "2026-11-13", "description": None, "advances": None, "diff_action": "pay",
                                           "cash_account": "1111", "bank_account_id": None, "payroll_account": None, "attachments": 1, "lines": [exp("6428", 2500000)]})
    check((s2["diff_kind"], round(float(s2["diff_amount"])), s2["diff_voucher_type"]) == ("pay", 500000, "PC") and postings(s2["diff_voucher_id"]) == "141/1111:500000",
          f"NV02 chi 2,5tr / ứng 2tr → phiếu chi bù 500k ({s2['diff_kind']}, {s2['diff_amount']}, {postings(s2['diff_voucher_id'])})")
    call("POST", "/advances/settle", {"partner_id": nv3, "account": None, "date": "2026-11-14", "description": None, "advances": None, "diff_action": "refund",
                                      "cash_account": "6427", "bank_account_id": None, "payroll_account": None, "attachments": 0, "lines": [exp("6427", 600000)]}, expect=400)
    s3 = call("POST", "/advances/settle", {"partner_id": nv3, "account": None, "date": "2026-11-14", "description": None, "advances": None, "diff_action": "payroll",
                                           "cash_account": None, "bank_account_id": None, "payroll_account": None, "attachments": 0, "lines": [exp("6427", 600000)]})
    check(postings(s3["diff_voucher_id"]) == "3341/141:400000", f"NV03 chi 600k / ứng 1tr → trừ lương 400k: Nợ 3341 / Có 141 ({postings(s3['diff_voucher_id'])})")
    check(gl("141") == 0 and gl("141", nv1) == 0 and gl("141", nv2) == 0 and gl("141", nv3) == 0, f"141 từng người về 0 ({gl('141')})")
    check(gl("3341", nv3) == 400000, f"3341 NV03 dư Nợ 400k chờ trừ lương ({gl('3341', nv3)})")
    adv = call("GET", "/advances?date=2026-11-30")
    check(adv["rows"] == [], f"danh sách tạm ứng không còn ai ({[x['partner_code'] for x in adv['rows']]})")
    sl = call("GET", "/advances/settlements?from=2026-11-01&to=2026-11-30")
    sl = sl["rows"] if isinstance(sl, dict) else sl
    check(len(sl) == 3, f"sổ giấy thanh toán tạm ứng 3 giấy ({len(sl)})")
    pdf = call("GET", f"/advances/settlements/{s1['id']}/pdf")
    vin = sql(f"select string_agg(coalesce(invoice_no, '-') || '|' || coalesce(invoice_tax_code, '-') || '|' || coalesce(vat_base, 0)::bigint || '|' || amount::bigint, ' ') "
              f"from voucher_lines where voucher_id = {s1['voucher_id']} and debit_account like '133%'")
    check(vin == "123|0101234567|3000000|300000", f"dòng thuế 1331 mang hoá đơn, MST, giá chưa thuế (cho bảng kê đầu vào) ({vin})")

    # ---- 3. Ngân hàng: thu khách, trả NCC, uỷ nhiệm chi cuối tháng chưa qua ngân hàng
    gv("BC", "2026-11-10", [("1121", "131", 22000000)], "Công ty Khách Hàng Một thanh toán", partner=kh, bank_id=bank, header="1121")
    gv("BN", "2026-11-15", [("331", "1121", 11000000)], "Trả tiền Công ty Cung Ứng Một", partner=ncc, bank_id=bank, header="1121")
    unc = gv("BN", "2026-11-29", [("331", "1121", 3000000)], "Trả tiền Công ty Cung Ứng Một đợt 2", partner=ncc, bank_id=bank, header="1121")
    check(gl("131", kh) == 0 and gl("331", ncc) == 0, f"công nợ khách, NCC về 0 ({gl('131', kh)}, {gl('331', ncc)})")
    rows = [["01/11/2026", "FT001", "GOP VON", "", 500000000, 500000000],
            ["03/11/2026", "FT002", "RUT TIEN MAT", 50000000, "", 450000000],
            ["10/11/2026", "FT003", "CONG TY KHACH HANG MOT THANH TOAN", "", 22000000, 472000000],
            ["15/11/2026", "FT004", "TRA TIEN CONG TY CUNG UNG MOT", 11000000, "", 461000000],
            ["20/11/2026", "FT005", "PHI CHUYEN TIEN", 11000, "", 460989000],
            ["30/11/2026", "FT006", "TRA LAI TIEN GUI", "", 50000, 461039000]]
    imp = call("POST", f"/bank-statements/import?bankAccountId={bank}", files=("saoke_t11.xlsx", xlsx(["Ngày giao dịch", "Số tham chiếu", "Diễn giải", "Ghi nợ", "Ghi có", "Số dư"], rows)))
    print("    nhập sao kê:", {k: imp[k] for k in ("lines", "matched", "opening", "closing", "warnings")})
    check(imp["lines"] == 6 and imp["matched"] == 4, f"nhập sao kê 6 dòng, tự khớp 4 dòng đã có chứng từ ({imp['lines']}, {imp['matched']})")
    sid = imp["id"]
    d = call("GET", f"/bank-statements/{sid}")
    open_lines = [l for l in d["lines"] if l["voucher_id"] is None]
    print("    gợi ý:", [(l["description"], l["suggest_account"]) for l in open_lines])
    check(sorted(round(float(l["amount"])) for l in open_lines) == [-11000, 50000], f"2 dòng chưa có chứng từ: phí, lãi ({[l['amount'] for l in open_lines]})")
    check([round(float(b["amount"])) for b in d["book_unmatched"]] == [-3000000], f"sổ có, ngân hàng chưa có: uỷ nhiệm chi 3tr ({[b['amount'] for b in d['book_unmatched']]})")
    cr = call("POST", f"/bank-statements/{sid}/create-vouchers", {"lines": [
        {"line_id": l["id"], "account": "6427" if float(l["amount"]) < 0 else "515", "partner_id": None, "description": l["description"], "rate": None} for l in open_lines]})
    kinds = sorted(c["voucher_type"] for c in cr["created"])
    posts = sorted(postings(c["voucher_id"]) for c in cr["created"])
    check(kinds == ["BC", "BN"] and posts == ["1121/515:50000", "6427/1121:11000"], f"lập BN phí, BC lãi từ sao kê ({kinds}, {posts})")
    d = call("GET", f"/bank-statements/{sid}")
    sm = d["summary"]
    print("    đối chiếu:", sm)
    check(sm["matched"] == 6 and round(float(sm["book_balance"])) == gl("1121", to="2026-11-30") == 458039000
          and round(float(sm["statement_closing"])) == 461039000 and round(float(sm["book_unmatched"])) == -3000000 and round(float(sm["difference"])) == 0,
          f"đối chiếu: sổ 458.039.000 + UNC chưa qua NH 3tr = sao kê 461.039.000, chênh 0")
    call("POST", f"/bank-statements/{sid}/match", {"line_id": d["lines"][0]["id"], "voucher_id": unc}, expect=400)   # dòng đã khớp

    # ---- 4. Kiểm kê quỹ cuối tháng: thiếu 100.000
    book_cash = gl("1111")
    check(book_cash == 50000000 - 5000000 - 2000000 - 1000000 + 1700000 - 500000, f"quỹ cuối tháng 43,2tr ({book_cash})")
    bb = call("GET", "/cash-counts/book-balance?account=1111&date=2026-11-30")
    print("    số dư sổ quỹ:", bb)
    cc = call("POST", "/cash-counts", {"count_date": "2026-11-30", "count_time": "17:00", "account": "1111",
                                        "members": [{"name": "Thủ quỹ", "position": "Thủ quỹ", "represent": None}, {"name": "Kế toán", "position": "Kế toán trưởng", "represent": None}],
                                        "denominations": [{"value": 500000, "count": 86}, {"value": 100000, "count": 1}], "reason": "Kiểm kê cuối tháng", "conclusion": "Thiếu 100.000 chưa rõ nguyên nhân"})
    ccid = cc["id"]
    row = sql(f"select book_balance::bigint || '|' || counted_amount::bigint from cash_counts where id = {ccid}")
    check(row == "43200000|43100000", f"bảng kiểm kê: sổ 43,2tr, thực tế 43,1tr ({row})")
    se = call("POST", f"/cash-counts/{ccid}/settle", {"post": True})
    vid = se.get("voucher_id") if isinstance(se, dict) else None
    check(vid and postings(vid) == "1381/1111:100000", f"phiếu chi thiếu quỹ chờ xử lý: Nợ 1381 / Có 1111 100k ({se})")
    call("POST", f"/cash-counts/{ccid}/settle", {"post": True}, expect=400)

    # ---- 5. Báo cáo tiền = sổ cái
    cb = call("GET", "/reports/cash-balances?from=2026-11-01&to=2026-11-30")
    cb = cb["rows"] if isinstance(cb, dict) else cb
    got = {r["account"]: round(float(r["closing"])) for r in cb}
    check(got.get("1111") == gl("1111") == 43100000 and got.get("1121") == gl("1121") == 458039000, f"số dư tiền theo TK = sổ cái ({got})")
    cj = call("GET", "/reports/cash-journal?kind=payment&account=1111&from=2026-11-01&to=2026-11-30")
    tot = round(float(cj["total"]))
    credit_1111 = round(float(sql(f"select coalesce(sum(credit), 0) from ledger_entries where company_id = {cid} and account like '1111%'")))
    check(tot == credit_1111 == 8600000, f"nhật ký chi tiền = phát sinh Có 1111: tạm ứng 8tr + chi bù 500k + thiếu quỹ 100k ({tot}, {credit_1111})")
    vr = call("GET", "/tax/vat-return?from=2026-11-01&to=2026-11-30")
    v = vr["values"]
    check(round(float(v.get("23") or 0)) == 3000000 + 10000000 and round(float(v.get("25") or 0)) == 300000 + 1000000,
          f"01/GTGT: hoá đơn đầu vào trên giấy thanh toán tạm ứng lên [23] / [25] ({v.get('23')}, {v.get('25')}) {vr.get('warnings')}")
    check(not vr.get("warnings"), f"tờ khai không cảnh báo ({vr.get('warnings')})")
    tb = call("GET", "/reports/trial-balance?from=2026-11-01&to=2026-12-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from bank_statements where company_id = {cid}; delete from cash_counts where company_id = {cid}; delete from advance_settlements where company_id = {cid}; "
                  f"delete from debt_settlements where company_id = {cid}; delete from cash_requests where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "partners", "bank_accounts", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T365'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
