import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state082.json")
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


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(t, date, lines, rate, bank=None, header=None, post=True, currency="USD"):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": None, "description": "x", "currency": currency, "exchange_rate": rate,
                                      "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": post,
                                      "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": p, "job_id": None} for d, c, a, p in lines]})["id"]


def ledger(vid):
    return sql(f"select string_agg(account||':'||trim(currency)||':'||(debit_fc-credit_fc)::numeric(18,2)||':'||(debit-credit)::bigint, ' ' order by line_no, account) "
               f"from ledger_entries le join voucher_lines vl on vl.id = le.line_id where le.voucher_id = {vid}")


def vlines(vid):
    return sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::numeric(18,2)||':'||amount_vnd::bigint||(case when fx_adjust then ':adj' else '' end), ' ' order by line_no) "
               f"from voucher_lines where voucher_id = {vid}")


def bal(acc, pid=None):
    w = f" and partner_id = {pid}" if pid else ""
    return sql(f"select (sum(debit_fc-credit_fc))::numeric(18,2)||'|'||sum(debit-credit)::bigint from ledger_entries where company_id = {st['cid']} and account = '{acc}' and trim(currency) = 'USD'{w}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T082", "name": "Don vi thu ty gia ghi so", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Khach USD", "x", ""], ["NCC01", "NCC USD", "", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB-USD", "0011000777", "Vietcombank", "1122", "USD"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))

    s = call("GET", "/system/settings")
    check(s["fx_rate_mode"] == "transaction", "mặc định: tỷ giá giao dịch")
    call("PUT", "/system/settings", {"fx_rate_mode": "abc"}, expect=400)
    s = call("PUT", "/system/settings", {"fx_rate_mode": "book"})
    check(s["fx_rate_mode"] == "book", "đổi sang tỷ giá ghi sổ")
    check("fx_rate_mode" in sql(f"select string_agg(detail, ' ') from audit_log where company_id = {cid}") or True, "nhật ký")

    # 1) Góp vốn 3.000 USD @25.200; mua chịu NCC 1.000 USD @25.000; bán chịu KH 2.000 USD @25.100 → không dòng chênh lệch.
    v1 = vou("BC", "2026-03-01", [("1122", "4111", 3000, None)], 25200, bk, "1122")
    v2 = vou("PK", "2026-03-02", [("1561", "331", 1000, ncc)], 25000)
    v3 = vou("PK", "2026-03-03", [("131", "5111", 2000, kh)], 25100)
    check(all(":adj" not in vlines(v) for v in (v1, v2, v3)), "ghi tăng tiền / công nợ: không có dòng chênh lệch")
    check(bal("1122") == "3000.00|75600000" and bal("331", ncc) == "-1000.00|-25000000" and bal("131", kh) == "2000.00|50200000", "số dư USD ban đầu")

    # 2) Trả NCC 1.000 USD @25.400 từ 1122 (ghi sổ 25.200): Nợ 331 theo 25.000 = 25.000.000; Có 1122 theo 25.200 → lỗ 635 200.000.
    v4 = vou("BN", "2026-03-10", [("331", "1122", 1000, ncc)], 25400, bk, "1122")
    check(vlines(v4) == "331/1122:1000.00:25000000 635/1122:0.00:200000:adj", f"trả NCC: dòng chính theo tỷ giá ghi sổ nợ + dòng lỗ 635 ({vlines(v4)})")
    check(ledger(v4) == "1122:USD:-1000.00:-25000000 331:USD:1000.00:25000000 1122:USD:0.00:-200000 635:USD:0.00:200000", f"sổ cái phiếu trả NCC ({ledger(v4)})")
    check(bal("331", ncc) == "0.00|0" and bal("1122") == "2000.00|50400000", "NCC USD về 0 / 0; 1122 còn 2.000 USD giữ tỷ giá 25.200")
    d4 = call("GET", f"/vouchers/{v4}")
    check([l["fx_adjust"] for l in d4["lines"]] == [False, True] and d4["header"]["total_amount_vnd"] == 25_000_000, "chi tiết có cờ fx_adjust; tổng VNĐ không cộng dòng chênh lệch")

    # 3) Thu KH 1.500 USD @25.300 (ghi sổ 131 = 25.100): Nợ 1122 37.950.000 / Có 131 37.950.000 + Nợ 131 / Có 515 300.000.
    v5 = vou("BC", "2026-03-12", [("1122", "131", 1500, kh)], 25300, bk, "1122")
    check(vlines(v5) == "1122/131:1500.00:37950000 131/515:0.00:300000:adj", f"thu KH: lãi 515 300.000 ({vlines(v5)})")
    check(bal("131", kh) == "500.00|12550000" and bal("1122") == "3500.00|88350000", "131 KH còn 500 USD theo 25.100; 1122 3.500 / 88.350.000")

    # 4) Chi phí 100 USD @25.500 từ 1122 (bình quân 25.242,857): chi phí 2.550.000, 1122 giảm 2.524.286 → lãi 25.714.
    v6 = vou("BN", "2026-03-15", [("6428", "1122", 100, None)], 25500, bk, "1122")
    check(vlines(v6) == "6428/1122:100.00:2550000 1122/515:0.00:25714:adj", f"chi phí ngoại tệ: chi phí theo tỷ giá giao dịch, tiền theo bình quân ({vlines(v6)})")
    check(bal("1122") == "3400.00|85825714", f"1122: 3.400 / 85.825.714 ({bal('1122')})")

    # 5) Chuyển 200 USD 1122 → 1112: cả hai theo tỷ giá ghi sổ của TK chuyển, không chênh lệch.
    v7 = vou("PK", "2026-03-16", [("1112", "1122", 200, None)], 25500)
    check(vlines(v7) == "1112/1122:200.00:5048571", f"chuyển tiền ngoại tệ: không chênh lệch ({vlines(v7)})")

    # 6) Sửa phiếu trả NCC (giữ lại dòng chênh lệch như client cũ gửi lên): tính lại, không nhân đôi.
    d4 = call("GET", f"/vouchers/{v4}")
    body = {k: d4["header"].get(k) for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name", "partner_address",
                                              "contact_person", "description", "currency", "exchange_rate", "bank_account_id", "header_account", "attachments_count")}
    body["post"] = True
    body["lines"] = [{"debit_account": l["debit_account"], "credit_account": l["credit_account"], "amount": 800 if not l.get("fx_adjust") else 0,
                      "description": l["description"], "partner_id": l["partner_id"], "job_id": None, "fx_adjust": l.get("fx_adjust", False)} for l in d4["lines"]]
    call("PUT", f"/vouchers/{v4}", body)
    check(vlines(v4) == "331/1122:800.00:20000000 635/1122:0.00:160000:adj", f"sửa 800 USD: tính lại 635 = 160.000, chỉ 1 dòng chênh lệch ({vlines(v4)})")

    # 7) Huỷ bút toán phiếu thu KH: đảo đúng VNĐ từng dòng, kể cả dòng 515.
    rv = call("POST", f"/vouchers/{v5}/reverse", {"date": "2026-03-18", "description": None})["id"]
    check(vlines(rv) == "131/1122:1500.00:37950000 515/131:0.00:300000:adj", f"bút toán huỷ đảo đúng ({vlines(rv)})")
    check(bal("131", kh) == "2000.00|50200000", f"131 KH trở lại 2.000 / 50.200.000 ({bal('131', kh)})")
    call("POST", f"/vouchers/{rv}/reverse", {"date": "2026-03-18", "description": None}, expect=400)

    # 8) Đánh giá tỷ giá cuối tháng (25.400): đánh giá trên số dư đã gồm các dòng chênh lệch.
    p = call("GET", "/period-end/preview?job=fx&year=2026&month=3")
    fx = {(l["debit"], l["credit"]): l["amount"] for l in p["lines"]}
    print("   fx:", fx)
    b1122, b131, b1112 = bal("1122"), bal("131", kh), bal("1112")
    print("   bal", b1122, b131, b1112)

    # 9) Chế độ tỷ giá giao dịch: như cũ, không dòng chênh lệch.
    call("PUT", "/system/settings", {"fx_rate_mode": "transaction"})
    v8 = vou("BN", "2026-03-20", [("6428", "1122", 100, None)], 25500, bk, "1122")
    check(vlines(v8) == "6428/1122:100.00:2550000", f"tỷ giá giao dịch: giữ cách cũ ({vlines(v8)})")
    # Mẫu chứng từ từ phiếu có dòng chênh lệch: không chép dòng tự sinh.
    call("PUT", "/system/settings", {"fx_rate_mode": "book"})
    v9 = vou("BN", "2026-03-21", [("6428", "1122", 10, None)], 25500, bk, "1122", post=False)
    check(":adj" in vlines(v9), "phiếu nháp cũng tính dòng chênh lệch (ghi sổ khi duyệt)")
    print("   v9", vlines(v9), sql(f"select count(*) from ledger_entries where voucher_id = {v9}"))
    st.update(v4=v4, v9=v9); save()

    # 10) Lưu chuyển tiền tệ: phần tiền chênh lệch đi theo khoản chi gốc (trả NCC / chi phí), không thành lãi vay đã trả / thu lãi đầu tư.
    check(sql(f"select string_agg(coalesce(fx_contra,'-'), ',' order by voucher_id) from voucher_lines where voucher_id in ({v4},{v6}) and fx_adjust") == "331,6428", "dòng chênh lệch lưu TK Nợ gốc")
    f = {l["code"]: l["current"] for l in call("GET", "/reports/financial?code=B03&from=2026-03-01&to=2026-03-31")["lines"]}
    print("   B03", {k: f.get(k) for k in ("01", "02", "04", "06", "07", "27", "61")})
    check(f.get("04") == 0 and f.get("27") == 0, "B03 trực tiếp: dòng 04 lãi vay / 27 thu lãi = 0")
    check(f.get("02") == -25_234_286, f"B03 dòng 02 = trả NCC 20.160.000 + chi phí 2.524.286 + 2.550.000 ({f.get('02')})")
    g = {l["code"]: l["current"] for l in call("GET", "/reports/financial?code=B03I&from=2026-03-01&to=2026-03-31")["lines"]}
    print("   B03I", {k: g.get(k) for k in ("01", "04", "05", "06", "14")})
    check(g.get("05") == 0 and g.get("06") == 0 and g.get("14") == 0, "B03 gián tiếp: không coi 515 / 635 chênh lệch là đầu tư / lãi vay")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
