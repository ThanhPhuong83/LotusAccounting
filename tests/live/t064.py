import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state064.json")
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


import pypdf

H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(vtype, date, header, contra, amount, desc, currency="VND", rate=1, post=True):
    line = {"debit_account": None if vtype == "PT" else contra, "credit_account": contra if vtype == "PT" else None, "amount": amount,
            "description": desc, "partner_id": None, "job_id": None}
    return call("POST", "/vouchers", {"voucher_type": vtype, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": "Nguoi nop", "description": desc, "currency": currency, "exchange_rate": rate,
                                      "bank_account_id": None, "header_account": header, "attachments_count": 0, "post": post, "lines": [line]})


def body(account, denoms, currency=None, rate=None, date="2026-12-08"):
    return {"count_date": date, "count_time": "16:30", "account": account, "currency": currency, "rate": rate,
            "members": [{"name": "Tran Ke Toan", "position": "Kế toán", "represent": "Kế toán"}, {"name": "Le Thu Quy", "position": "Thủ quỹ", "represent": "Thủ quỹ"}],
            "denominations": [{"value": v, "count": c} for v, c in denoms], "reason": None, "conclusion": None}


def ledger(vid):
    return sql(f"select string_agg(account||':'||trim(currency)||':'||debit_fc||'/'||credit_fc||':'||debit||'/'||credit, ';' order by account) from ledger_entries where voucher_id = {vid}")


def book(cid, acc, cur):
    return sql(f"select sum(debit_fc-credit_fc)||'|'||sum(debit-credit) from ledger_entries where company_id = {cid} and account = '{acc}' and currency = '{cur}'")


if step == "run":
    cid = call("POST", "/companies", {"code": "T064", "name": "Don vi thu kiem ke quy ngoai te", "tax_code": "0101010101", "address": "Ha Noi", "phone": None, "email": None,
                                      "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": "Thu Quy A", "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)

    # Quỹ USD: thu 1.000 @25.300, thu 500 @25.450, chi 250 @25.350 → 1.250 USD / 31.687.500 đ (ghi sổ bình quân 25.350).
    vou("PT", "2026-12-01", "1112", "711", 1000, "Thu USD 1", "USD", 25300)
    vou("PT", "2026-12-03", "1112", "711", 500, "Thu USD 2", "USD", 25450)
    vou("PC", "2026-12-05", "1112", "6428", 250, "Chi USD", "USD", 25350)
    vou("PT", "2026-12-02", "1112", "711", 200, "Thu EUR", "EUR", 27000)
    draft = vou("PT", "2026-12-06", "1112", "711", 10, "Thu USD chua ghi so", "USD", 25400, post=False)["id"]
    vou("PT", "2026-12-06", "1111", "711", 1, "VND nhap", post=False)
    vou("PT", "2026-12-01", "1111", "711", 5_000_000, "Thu VND")

    b = call("GET", "/cash-counts/book-balance?account=1112&date=2026-12-08")
    check(b["currency"] == "USD" and b["foreign"] and b["decimals"] == 2, "TK 1112 chưa chọn loại tiền → tự chọn USD (số dư lớn nhất)")
    check((b["balance_fc"], b["balance"], b["book_rate"], b["day_rate"]) == (1250, 31_687_500, 25350, 25400), "USD: 1.250 / 31.687.500, ghi sổ 25.350, danh mục 25.400")
    check(b["drafts"] == 1, "nhắc 1 chứng từ USD chưa ghi sổ (không tính phiếu VND nháp)")
    check([c["currency"] for c in b["currencies"]] == ["EUR", "USD"], "danh sách loại tiền trong quỹ: EUR, USD")
    check(b["standard"] == [100, 50, 20, 10, 5, 2, 1], "mệnh giá USD sẵn")
    e = call("GET", "/cash-counts/book-balance?account=1112&currency=eur&date=2026-12-08")
    check((e["currency"], e["balance_fc"], e["balance"], e["book_rate"], e["day_rate"], e["drafts"]) == ("EUR", 200, 5_400_000, 27000, None, 0), "EUR: 200 / 5.400.000, chưa có tỷ giá danh mục")
    v = call("GET", "/cash-counts/book-balance?account=1111&date=2026-12-08")
    check((v["currency"], v["foreign"], v["balance"], v["drafts"]) == ("VND", False, 5_000_000, 1), "TK 1111 vẫn là quỹ VND như cũ")

    # Kiểm tra dữ liệu vào.
    call("POST", "/cash-counts", body("1112", [(100, 1)], "VND"), expect=400)
    call("POST", "/cash-counts", body("1112", [(100, 1)]), expect=400)
    call("POST", "/cash-counts", body("1111", [(100000, 1)], "USD"), expect=400)
    call("POST", "/cash-counts", body("1113", [(1, 1)], "USD"), expect=400)
    call("POST", "/cash-counts", body("1112", [(0.255, 1)], "USD"), expect=400)
    call("POST", "/cash-counts", body("1112", [(100, 1)], "USD", -5), expect=400)
    call("POST", "/cash-counts", body("1112", [(100, 1)], "USD", 25350.12345), expect=400)
    call("POST", "/cash-counts", body("1112", [(100, 1)], "XYZ"), expect=400)

    # Bảng USD: đếm 12 tờ 100 = 1.200 → thiếu 50 USD × 25.350 = 1.267.500.
    r = call("POST", "/cash-counts", body("1112", [(100, 12)], "USD"))
    us = r["id"]; st["us"] = us; save()
    check((r["book_fc"], r["book_balance"], r["rate"]) == (1250, 31_687_500, 25350), "lưu: sổ 1.250 USD / 31.687.500, tỷ giá mặc định = ghi sổ 25.350")
    d = call("GET", f"/cash-counts/{us}")
    check((d["currency"], d["foreign"], d["counted_fc"], d["difference_fc"], d["difference"], d["counted_amount"]) == ("USD", True, 1200, 50, 1_267_500, 30_420_000),
          "chi tiết: thiếu 50 USD = 1.267.500, thực tế quy VNĐ 30.420.000")
    check(len(d["denominations"]) == 7 and d["denominations"][0] == {"value": 100, "count": 12} and not d["stale"], "bảng mệnh giá USD đủ 7 loại, chưa cũ")
    lst = {x["id"]: x for x in call("GET", "/cash-counts")}
    check((lst[us]["currency"], lst[us]["counted_fc"], lst[us]["difference_fc"], lst[us]["decimals"]) == ("USD", 1200, 50, 2), "danh sách có loại tiền + nguyên tệ")

    # Ghi sổ phiếu nháp 10 USD → bảng cũ: không cho lập phiếu xử lý tới khi Lưu lại.
    call("POST", f"/vouchers/{draft}/post", {})
    d = call("GET", f"/cash-counts/{us}")
    check(d["stale"] and d["current_book_fc"] == 1260 and d["current_book"] == 31_941_500, "sổ quỹ đổi sau khi lập bảng → báo cũ (1.260 USD / 31.941.500)")
    call("POST", f"/cash-counts/{us}/settle", {"post": True}, expect=400)
    r = call("PUT", f"/cash-counts/{us}", body("1112", [(100, 12)], "USD", 25350))
    check((r["book_fc"], r["book_balance"], r["rate"]) == (1260, 31_941_500, 25350), "Lưu lại: cập nhật sổ 1.260 USD, giữ tỷ giá đã chọn 25.350")
    d = call("GET", f"/cash-counts/{us}")
    check((d["difference_fc"], d["difference"], d["counted_amount"], d["stale"]) == (60, 1_521_000, 30_420_500, False), "thiếu 60 USD = 1.521.000")

    pdf = urllib.request.urlopen(urllib.request.Request(B + f"/cash-counts/{us}/pdf", headers=H)).read()
    txt = "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages)
    open(os.path.join(os.path.dirname(SP), "w65-08b.pdf"), "wb").write(pdf)
    for s in ["08b - TT", "(Dùng cho ngoại tệ, vàng tiền tệ)", "kiểm kê quỹ ngoại tệ USD (TK 1112)", "1.260,00", "1.200,00", "60,00", "25.350", "1.521.000",
              "30.420.500", "31.941.500", "Loại 100 USD", "THỦ QUỸ", "Thu Quy A", "Ke Toan Truong"]:
        check(s in txt, f"PDF 08b có: {s}")

    # Lập phiếu chi xử lý thiếu: bằng USD, tỷ giá 25.350; sổ quỹ sau phiếu = đúng số thực tế.
    r = call("POST", f"/cash-counts/{us}/settle", {"post": True})
    st["v1"] = r["voucher_id"]; save()
    check((r["voucher_type"], r["amount"], r["amount_vnd"], r["currency"]) == ("PC", 60, 1_521_000, "USD"), "phiếu chi 60 USD = 1.521.000")
    check(sql(f"select trim(currency)||'|'||exchange_rate||'|'||status||'|'||contact_person from vouchers where id = {r['voucher_id']}") == "USD|25350.0000|posted|Thu Quy A", "phiếu USD, tỷ giá 25.350, đã ghi sổ, người nhận = thủ quỹ")
    check(ledger(r["voucher_id"]) == "1112:USD:0.00/60.00:0.00/1521000.00;1381:USD:60.00/0.00:1521000.00/0.00", "sổ cái: Nợ 1381 / Có 1112 60 USD = 1.521.000")
    check(book(cid, "1112", "USD") == "1200.00|30420500.00", "quỹ USD sau xử lý = 1.200 USD / 30.420.500 (đúng dòng II)")
    call("PUT", f"/cash-counts/{us}", body("1112", [(100, 12)], "USD", 25350), expect=400)
    call("DELETE", f"/cash-counts/{us}", expect=400)
    call("POST", f"/cash-counts/{us}/settle", {"post": True}, expect=400)
    pdf = urllib.request.urlopen(urllib.request.Request(B + f"/cash-counts/{us}/pdf", headers=H)).read()
    txt = "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages)
    check(f"theo phiếu {r['voucher_no']}" in txt, "PDF ghi số phiếu xử lý")
    d = call("GET", f"/cash-counts/{us}")
    check(not d["stale"] and d["drafts"] == 0, "sau khi lập phiếu: không báo sổ quỹ đổi (do chính phiếu xử lý)")

    # EUR thừa 5 (đếm 100×2 + 5×1), tỷ giá gõ tay 27.100 → phiếu thu nháp 5 EUR = 135.500, Có 3381.
    r = call("POST", "/cash-counts", body("1112", [(100, 2), (5, 1)], "EUR", 27100))
    eu = r["id"]
    d = call("GET", f"/cash-counts/{eu}")
    check((d["difference_fc"], d["difference"], d["counted_amount"], d["rate"], d["book_rate"]) == (-5, -135_500, 5_535_500, 27100, 27000), "EUR thừa 5 = 135.500 theo tỷ giá gõ tay")
    r = call("POST", f"/cash-counts/{eu}/settle", {"post": False})
    check(sql(f"select voucher_type||'|'||trim(currency)||'|'||exchange_rate||'|'||status||'|'||total_amount||'|'||total_amount_vnd from vouchers where id = {r['voucher_id']}")
          == "PT|EUR|27100.0000|draft|5.00|135500.00", "phiếu thu nháp 5 EUR × 27.100 = 135.500")
    check(sql(f"select debit_account||'/'||credit_account from voucher_lines where voucher_id = {r['voucher_id']}") == "1112/3381", "Nợ 1112 / Có 3381")
    check(sql(f"select description from vouchers where id = {r['voucher_id']}").startswith("Ngoại tệ EUR thừa khi kiểm kê quỹ"), "diễn giải: Ngoại tệ EUR thừa…")
    d = call("GET", f"/cash-counts/{eu}")
    check(not d["stale"] and d["drafts"] == 0, "phiếu thu nháp của chính bảng không bị đếm là chứng từ chưa ghi sổ")

    # JPY: quỹ không có, chưa có tỷ giá → đếm khớp (0) vẫn lưu được; có số đếm mà không tỷ giá → báo nhập tỷ giá.
    r = call("POST", "/cash-counts", body("1112", [], "JPY"))
    check(r["rate"] is None and r["book_fc"] == 0, "JPY trống: lưu được, không cần tỷ giá")
    call("POST", f"/cash-counts/{r['id']}/settle", {"post": True}, expect=400)
    call("POST", "/cash-counts", body("1112", [(1000, 1)], "JPY"), expect=400)
    r = call("POST", "/cash-counts", body("1112", [(1000, 1)], "JPY", 170))
    d = call("GET", f"/cash-counts/{r['id']}")
    check((d["decimals"], d["difference_fc"], d["difference"], d["counted_amount"]) == (0, -1000, -170_000, 170_000), "JPY thừa 1.000 × 170 = 170.000")

    # VND như cũ: đếm 4.900.000 / sổ 5.000.000 → phiếu chi 100.000 Nợ 1381.
    r = call("POST", "/cash-counts", body("1111", [(500000, 9), (200000, 2)]))
    d = call("GET", f"/cash-counts/{r['id']}")
    check((d["currency"], d["foreign"], d["difference"], d["book_fc"], d["rate"]) == ("VND", False, 100_000, 0, None), "bảng VND: thiếu 100.000")
    s = call("POST", f"/cash-counts/{r['id']}/settle", {"post": True})
    check(ledger(s["voucher_id"]) == "1111:VND:0.00/0.00:0.00/100000.00;1381:VND:0.00/0.00:100000.00/0.00", "phiếu chi VND: Nợ 1381 / Có 1111 100.000")
    pdf = urllib.request.urlopen(urllib.request.Request(B + f"/cash-counts/{r['id']}/pdf", headers=H)).read()
    txt = "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages)
    check("08a - TT" in txt and "(Dùng cho VND)" in txt and "Loại 500.000 đ" in txt, "PDF VND vẫn là 08a-TT")
    open(os.path.join(os.path.dirname(SP), "w65-08a.pdf"), "wb").write(pdf)

    # Đánh giá tỷ giá cuối tháng 12: 1112 USD được đánh giá lại; 1381 (60 USD chờ xử lý) thì không.
    p = call("GET", "/period-end/preview?job=fx&year=2026&month=12")
    accs = sorted({a for l in p["lines"] for a in (l["debit"], l["credit"])})
    print("   fx lines:", [(l["debit"], l["credit"], l["amount"], l.get("description")) for l in p["lines"]])
    check("1112" in accs and "1381" not in accs and "3381" not in accs, "đánh giá tỷ giá: có 1112, không có 1381 / 3381")
    usd = [l for l in p["lines"] if "1112" in (l["debit"], l["credit"]) and l.get("currency") == "USD"]
    # 1.200 USD × 25.400 = 30.480.000 − 30.420.500 = 59.500 lãi.
    check(len(usd) == 1 and usd[0]["debit"] == "1112" and usd[0]["credit"] == "515" and usd[0]["amount"] == 59_500, "1112 USD: lãi tỷ giá 59.500 (1.200 × 25.400 − 30.420.500)")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'cash-count'") == "9", "nhật ký: 5 lần lập + 1 sửa + 3 lập phiếu")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from cash_counts where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from cash_counts"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
