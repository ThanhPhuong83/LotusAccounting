import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state059.json")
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



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
MEM = [{"name": "Nguyen Van Ke Toan", "position": "Kế toán trưởng", "represent": "Kế toán"}, {"name": "Tran Thi Quy", "position": "Thủ quỹ", "represent": "Thủ quỹ"},
       {"name": "", "position": "", "represent": ""}]

if step == "run":
    cid = call("POST", "/companies", {"code": "T059", "name": "Don vi thu kiem ke quy", "tax_code": None, "address": "Ha Noi", "phone": None, "email": None,
                                      "director": "Le Giam Doc", "chief_accountant": "Nguyen Van Ke Toan", "cashier": "Tran Thi Quy", "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 50_000_000, ""], ["4111", "", 50_000_000]]))
    call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-10", "posting_date": "2026-03-10", "partner_id": None, "partner_name": None,
                               "partner_address": None, "contact_person": None, "description": "Chi tiep khach", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                               "header_account": "1111", "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "6428", "credit_account": None, "amount": 2_345_000, "description": None, "partner_id": None, "job_id": None}]})
    call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-30", "posting_date": "2026-03-30", "partner_id": None, "partner_name": None,
                               "partner_address": None, "contact_person": None, "description": "Chi chua ghi so", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                               "header_account": "1111", "attachments_count": 0, "post": False,
                               "lines": [{"debit_account": "6428", "credit_account": None, "amount": 100_000, "description": None, "partner_id": None, "job_id": None}]})
    b = call("GET", "/cash-counts/book-balance?date=2026-03-31")
    check((b["account"], b["balance"], b["drafts"]) == ("1111", 47_655_000, 1), "sổ quỹ 31/03: 50 tr − 2,345 tr = 47,655 tr; 1 phiếu chưa ghi sổ")
    call("GET", "/cash-counts/book-balance?account=112&date=2026-03-31", expect=400)
    call("GET", "/cash-counts/book-balance?account=111&date=2026-03-31", expect=400)

    den = [{"value": 500_000, "count": 95}, {"value": 100_000, "count": 1}, {"value": 50_000, "count": 1}, {"value": 2_000, "count": 1}, {"value": 1_000, "count": 1}]
    body = {"count_date": "2026-03-31", "count_time": "16:30", "account": None, "members": MEM, "denominations": den, "reason": "Chua ro nguyen nhan", "conclusion": None}
    call("POST", "/cash-counts", {**body, "denominations": [{"value": 1000, "count": -1}]}, expect=400)
    call("POST", "/cash-counts", {**body, "denominations": [{"value": 1000, "count": 1}, {"value": 1000, "count": 2}]}, expect=400)
    r = call("POST", "/cash-counts", body)
    kid = r["id"]
    check((r["count_no"], r["book_balance"]) == ("KKQ2603001", 47_655_000), "số KKQ2603001, sổ quỹ 47,655 tr")
    d = call("GET", f"/cash-counts/{kid}")
    exp = 95 * 500_000 + 100_000 + 50_000 + 2_000 + 1_000
    check((d["counted_amount"], d["difference"]) == (exp, 47_655_000 - exp), f"thực tế {exp:,}, chênh lệch thiếu {47_655_000 - exp:,}")
    check(len(d["denominations"]) == 11 and d["denominations"][0] == {"value": 500000, "count": 95}, "bảng 11 mệnh giá chuẩn, 500k × 95")
    check(len(d["members"]) == 2, "bỏ dòng thành viên trống")

    code, pdf = raw_get(f"/cash-counts/{kid}/pdf")
    check(code == 200 and pdf[:4] == b"%PDF" and len(pdf) > 3000, f"in bảng kiểm kê 08a-TT PDF ({len(pdf):,} byte)")
    open("w60-kiem-ke-quy.pdf", "wb").write(pdf)

    s = call("POST", f"/cash-counts/{kid}/settle", {"post": True})
    check(s["voucher_type"] == "PC" and s["amount"] == 47_655_000 - exp, f"lập phiếu chi {s['voucher_no']} số thiếu {s['amount']:,}")
    check(sql(f"select l.debit_account||'/'||l.credit_account||' '||v.status||' '||v.contact_person from voucher_lines l join vouchers v on v.id = l.voucher_id where v.id = {s['voucher_id']}")
          == "1381/1111 posted Tran Thi Quy", "Nợ 1381 / Có 1111, đã ghi sổ, người nhận = thủ quỹ")
    call("POST", f"/cash-counts/{kid}/settle", {"post": True}, expect=400)
    call("PUT", f"/cash-counts/{kid}", body, expect=400)
    call("DELETE", f"/cash-counts/{kid}", expect=400)
    b2 = call("GET", "/cash-counts/book-balance?date=2026-03-31")
    check(b2["balance"] == exp, "sau phiếu chi, sổ quỹ = số đếm thực tế")
    L = call("GET", "/cash-counts")
    check(L[0]["voucher_no"] == s["voucher_no"] and L[0]["difference"] == 47_655_000 - exp, "danh sách có phiếu xử lý")

    # Xoá phiếu chi → bảng kiểm kê mở lại để sửa / xoá.
    call("DELETE", f"/vouchers/{s['voucher_id']}")
    check(sql(f"select coalesce(voucher_id::text, '-') from cash_counts where id = {kid}") == "-", "xoá phiếu chi → bảng kiểm kê bỏ liên kết")
    # Thừa tiền: đếm thêm 1 tờ 500k → phiếu thu Có 3381.
    r2 = call("POST", "/cash-counts", {**body, "count_date": "2026-03-31", "denominations": den + [{"value": 200_000, "count": 3}]})
    d2 = call("GET", f"/cash-counts/{r2['id']}")
    check(r2["count_no"] == "KKQ2603002" and d2["difference"] == 47_655_000 - exp - 600_000, "bảng 2: thừa")
    s2 = call("POST", f"/cash-counts/{r2['id']}/settle", {"post": False})
    check(s2["voucher_type"] == "PT" and sql(f"select l.debit_account||'/'||l.credit_account||' '||v.status from voucher_lines l join vouchers v on v.id = l.voucher_id where v.id = {s2['voucher_id']}")
          == "1111/3381 draft", f"lập phiếu thu {s2['voucher_no']} Nợ 1111 / Có 3381 (chưa ghi sổ)")
    r3 = call("POST", "/cash-counts", {**body, "count_date": "2026-03-31", "denominations": [{"value": 500_000, "count": 95}, {"value": 155_000, "count": 1}]})
    d3 = call("GET", f"/cash-counts/{r3['id']}")
    check(d3["difference"] == 0, "bảng 3 khớp sổ (có mệnh giá tự thêm 155.000)")
    call("POST", f"/cash-counts/{r3['id']}/settle", {"post": True}, expect=400)
    call("DELETE", f"/cash-counts/{r3['id']}")
    st["kid"] = kid; save()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from cash_counts where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from cash_counts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
