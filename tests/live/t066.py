import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state066.json")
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



def pdftext(path):
    pdf = urllib.request.urlopen(urllib.request.Request(B + path, headers=H)).read()
    return pdf, "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages)



def bvou(vtype, date, bank, contra, amount, desc, currency="VND", rate=1, post=True):
    line = {"debit_account": None if vtype == "BC" else contra, "credit_account": contra if vtype == "BC" else None, "amount": amount,
            "description": desc, "partner_id": None, "job_id": None}
    return {"voucher_type": vtype, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": currency, "exchange_rate": rate,
            "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": post, "lines": [line]}


def pk(date, debit, credit, amount, desc, currency="VND", rate=1):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": currency, "exchange_rate": rate, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": None, "job_id": None}]}


def bank(code, gl, cur, expect=200):
    return call("POST", "/bank-accounts", {"code": code, "account_no": "00" + code, "bank_name": "Ngan hang " + code, "branch": None, "gl_account": gl,
                                            "currency": cur, "is_active": True}, expect=expect)


def confirm(bank_id, confirmed, rate=None, date="2026-12-09", ref="Thu xac nhan 125/NH", expect=200):
    return call("POST", "/bank-confirmations", {"confirm_date": date, "bank_account_id": bank_id, "confirmed": confirmed, "rate": rate, "reference": ref,
                                                 "reason": None, "conclusion": None}, expect=expect)


if step == "run":
    check(sql("select count(*) from exchange_rates where currency = 'XAU'") == "0", "chưa có giá vàng XAU (sẽ dọn sau test)")
    cid = call("POST", "/companies", {"code": "T066", "name": "Don vi thu vang gui ngan hang", "tax_code": "0303030303", "address": "Ha Noi", "phone": None, "email": None,
                                      "director": "Giam Doc C", "chief_accountant": "Ke Toan Truong C", "cashier": "Thu Quy C", "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/exchange-rates", {"currency": "XAU", "rate_date": "2026-12-01", "rate": 15_250_000})

    # Tài khoản ngân hàng: TK ↔ loại tiền.
    bank("X1", "1121", "XAU", 400)
    bank("X2", "1123", "VND", 400)
    bank("X3", "1123", "USD", 400)
    bank("X4", "1122", "XAU", 400)
    vnd = bank("VCB", "1121", "VND")["id"]
    gold = bank("VCBV", "1123", "XAU")["id"]
    st["banks"] = [vnd, gold]; save()

    # Số dư đầu kỳ 1123 phải theo loại vàng, có khối lượng.
    call("POST", "/opening-balances", {"account": "1123", "partner_id": None, "debit": 150_000_000, "credit": 0, "debit_fc": 10, "credit_fc": 0, "currency": "VND"}, expect=400)
    call("POST", "/opening-balances", {"account": "1123", "partner_id": None, "debit": 150_000_000, "credit": 0, "debit_fc": 0, "credit_fc": 0, "currency": "XAU"}, expect=400)
    call("POST", "/opening-balances", {"account": "1122", "partner_id": None, "debit": 15_000_000, "credit": 0, "debit_fc": 1, "credit_fc": 0, "currency": "XAU"}, expect=400)
    call("POST", "/opening-balances", {"account": "1123", "partner_id": None, "debit": 150_000_000, "credit": 0, "debit_fc": 10, "credit_fc": 0, "currency": "XAU"})
    call("POST", "/opening-balances", {"account": "1121", "partner_id": None, "debit": 2_000_000_000, "credit": 0, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})
    call("POST", "/opening-balances", {"account": "4111", "partner_id": None, "debit": 0, "credit": 2_150_000_000, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})

    # Chứng từ: TK vàng phải ghi loại vàng; loại vàng phải có TK vàng; TK ngân hàng gửi vàng phải đúng loại vàng.
    call("POST", "/vouchers", pk("2026-12-02", "1123", "1121", 1_000_000, "Ghi VND vao 1123"), expect=400)
    call("POST", "/vouchers", pk("2026-12-02", "6428", "1121", 1, "Ghi XAU vao chi phi", "XAU", 15_000_000), expect=400)
    call("POST", "/vouchers", bvou("BC", "2026-12-02", gold, "711", 1_000_000, "BC VND vao TK vang"), expect=400)
    # Mua 20 chỉ gửi vào tài khoản vàng, trả từ tài khoản VNĐ: giấy báo nợ TK VCB, loại tiền XAU, Nợ 1123.
    r = call("POST", "/vouchers", bvou("BN", "2026-12-03", vnd, "1123", 20, "Mua vang gui ngan hang", "XAU", 15_300_000))
    check(ledger(r["id"]) == "1121:XAU:0.00/20.00:0.00/306000000.00;1123:XAU:20.00/0.00:306000000.00/0.00", "BN mua vàng: Nợ 1123 20 chỉ / Có 1121 306.000.000")
    check(book(cid, "1123", "XAU") == "20.00|306000000.00", "phát sinh 1123 XAU: 20 chỉ")

    b = call("GET", f"/bank-confirmations/book?bankAccountId={gold}&date=2026-12-09")
    check((b["bank"]["kind"], b["bank"]["unit"], b["bank"]["gl_account"], b["bank"]["shared_with"]) == ("gold", "chỉ", "1123", 0), "tài khoản vàng: kind gold, đơn vị chỉ")
    check((b["balance_fc"], b["balance"], b["book_rate"], b["day_rate"], b["drafts"]) == (30, 456_000_000, 15_200_000, 15_250_000, 0),
          "sổ 1123: 30 chỉ / 456.000.000, giá ghi sổ 15.200.000, giá danh mục 15.250.000")
    confirm(gold, -1, expect=400)
    confirm(gold, 1.255, expect=400)
    confirm(gold, 29.5, rate=0, expect=400)

    # Ngân hàng xác nhận 29,5 chỉ → sổ hơn 0,5 chỉ × 15.200.000 = 7.600.000.
    g = confirm(gold, 29.5)["id"]
    d = call("GET", f"/bank-confirmations/{g}")
    check((d["confirmed_fc"], d["difference_fc"], d["difference"], d["confirmed_amount"], d["rate"], d["stale"]) == (29.5, 0.5, 7_600_000, 448_400_000, 15_200_000, False),
          "chênh lệch 0,5 chỉ = 7.600.000; số ngân hàng quy VNĐ 448.400.000")
    pdf, t = pdftext(f"/bank-confirmations/{g}/pdf")
    open(os.path.join(os.path.dirname(SP), "w67-bank-gold.pdf"), "wb").write(pdf)
    for s in ["BẢNG ĐỐI CHIẾU SỐ DƯ VÀNG GỬI NGÂN HÀNG", "VCBV · 00VCBV · Ngan hang VCBV", "Loại vàng: Vàng miếng 99,99 (XAU)", "Thu xac nhan 125/NH",
              "30,00", "29,50", "0,50", "456.000.000", "448.400.000", "7.600.000", "sổ lớn hơn số ngân hàng 0,50 chỉ (7.600.000 đ)", "Nợ TK 1388", "Ke Toan Truong C"]:
        check(s in t, f"PDF đối chiếu vàng có: {s}")

    r = call("POST", f"/bank-confirmations/{g}/settle", {"post": True})
    check((r["voucher_type"], r["amount"], r["amount_vnd"], r["currency"]) == ("BN", 0.5, 7_600_000, "XAU"), "giấy báo nợ 0,5 chỉ = 7.600.000")
    check(ledger(r["voucher_id"]) == "1123:XAU:0.00/0.50:0.00/7600000.00;1388:XAU:0.50/0.00:7600000.00/0.00", "sổ cái: Nợ 1388 / Có 1123 0,5 chỉ")
    check(sql(f"select bank_account_id from vouchers where id = {r['voucher_id']}") == str(gold), "giấy báo nợ gắn tài khoản ngân hàng vàng")
    check(book(cid, "1123", "XAU") == "19.50|298400000.00", "phát sinh 1123 sau xử lý (+ đầu kỳ 10 chỉ) = 29,5 chỉ / 448.400.000")
    d = call("GET", f"/bank-confirmations/{g}")
    check(not d["stale"] and d["drafts"] == 0 and d["voucher_no"] == r["voucher_no"], "đã lập chứng từ: không báo sổ đổi")
    call("PUT", f"/bank-confirmations/{g}", {"confirm_date": "2026-12-09", "bank_account_id": gold, "confirmed": 29.5, "rate": None, "reference": None, "reason": None, "conclusion": None}, expect=400)
    call("DELETE", f"/bank-confirmations/{g}", expect=400)
    call("POST", f"/bank-confirmations/{g}/settle", {"post": True}, expect=400)

    # Tài khoản VNĐ: sổ 2.000.000.000 − 306.000.000 = 1.694.000.000; ngân hàng 1.694.250.000 → sổ kém 250.000.
    v = confirm(vnd, 1_694_250_000)["id"]
    d = call("GET", f"/bank-confirmations/{v}")
    check((d["bank"]["kind"], d["book_balance"], d["difference"], d["rate"]) == ("vnd", 1_694_000_000, -250_000, None), "TK VNĐ: sổ kém ngân hàng 250.000")
    fee = call("POST", "/vouchers", bvou("BN", "2026-12-08", vnd, "6428", 1_000_000, "Phi ngan hang", post=False))["id"]
    d = call("GET", f"/bank-confirmations/{v}")
    check(d["drafts"] == 1, "nhắc 1 chứng từ TK 1121 chưa ghi sổ")
    call("POST", f"/vouchers/{fee}/post", {})
    d = call("GET", f"/bank-confirmations/{v}")
    check(d["stale"] and d["current_book"] == 1_693_000_000, "ghi sổ phí → bảng cũ")
    call("POST", f"/bank-confirmations/{v}/settle", {"post": False}, expect=400)
    call("PUT", f"/bank-confirmations/{v}", {"confirm_date": "2026-12-09", "bank_account_id": vnd, "confirmed": 1_694_250_000, "rate": None, "reference": "Sao ke T12",
                                             "reason": "Lai tien gui chua hach toan", "conclusion": None})
    r = call("POST", f"/bank-confirmations/{v}/settle", {"post": False})
    check(sql(f"select voucher_type||'|'||trim(currency)||'|'||status||'|'||total_amount_vnd||'|'||bank_account_id from vouchers where id = {r['voucher_id']}")
          == f"BC|VND|draft|1250000.00|{vnd}", "giấy báo có nháp 1.250.000 (Có 3388), đúng tài khoản VNĐ")
    check(sql(f"select debit_account||'/'||credit_account from voucher_lines where voucher_id = {r['voucher_id']}") == "1121/3388", "Nợ 1121 / Có 3388")
    d = call("GET", f"/bank-confirmations/{v}")
    check(not d["stale"] and d["drafts"] == 0, "giấy báo có nháp của chính bảng không bị đếm là nháp")

    # Báo cáo số dư quỹ và ngân hàng: dòng 1123 theo XAU (chỉ), gắn đúng tài khoản vàng; dòng 1121 VNĐ không lẫn XAU.
    rows = call("GET", "/reports/cash-balances?from=2026-12-01&to=2026-12-31")
    print("   balances:", [(x["account"], x["currency"], x["unit"], x["closing"], x["closing_fc"], x["bank"]) for x in rows])
    g1 = [x for x in rows if x["account"] == "1123"]
    check(len(g1) == 1 and g1[0]["currency"] == "XAU" and g1[0]["unit"] == "chỉ" and g1[0]["closing_fc"] == 29.5 and g1[0]["closing"] == 448_400_000
          and g1[0]["bank"].startswith("VCBV"), "1123: 29,5 chỉ / 448.400.000, tài khoản VCBV")
    v1 = [x for x in rows if x["account"] == "1121"]
    check(len(v1) == 1 and v1[0]["currency"] == "VND" and v1[0]["closing_fc"] is None and v1[0]["closing"] == 1_693_000_000 and v1[0]["bank"].startswith("VCB ·"),
          "1121: một dòng VNĐ 1.693.000.000 (bên Có mua vàng không thành dòng XAU)")

    # Đánh giá cuối tháng: 1123 lãi 29,5 × 15.250.000 − 448.400.000 = 1.475.000; 1388 (0,5 chỉ đòi ngân hàng) lãi 25.000; không đánh giá 1121.
    p = call("GET", "/period-end/preview?job=fx&year=2026&month=12")
    print("   fx lines:", [(l["debit"], l["credit"], l["amount"]) for l in p["lines"]])
    check([(l["debit"], l["credit"], l["amount"]) for l in p["lines"]] == [("1123", "515", 1_475_000), ("1388", "515", 25_000)], "đánh giá: 1123 +1.475.000, 1388 +25.000")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from bank_confirmations where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("delete from exchange_rates where currency = 'XAU'"))
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from bank_confirmations"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from bank_accounts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
