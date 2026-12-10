import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state068.json")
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



def tpl(name, vtype, lines, cur="VND", mode=None, fixed=None, day=0, start="2026-10-01", auto=False, bank=None, header=None, desc="{ky}"):
    return {"name": name, "voucher_type": vtype, "partner_id": None, "contact_person": None, "description": desc, "header_account": header, "bank_account_id": bank,
            "frequency": "monthly", "day_of_month": day, "start_date": start, "end_date": None, "auto_post": True, "is_active": True, "lines": lines,
            "auto_generate": auto, "currency": cur, "rate_mode": mode, "fixed_rate": fixed}


def ln(d, c, a, desc=None):
    return {"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": None, "job_id": None}


def vrow(vid):
    return sql(f"select voucher_type||'|'||voucher_date||'|'||trim(currency)||'|'||exchange_rate||'|'||total_amount||'|'||total_amount_vnd||'|'||status from vouchers where id = {vid}")


def runs(tid):
    return {r["period"]: r for r in call("GET", f"/voucher-templates/{tid}")["runs"]}


import datetime as _dt
D = _dt.date.today().day   # kịch bản viết ngày 09/12/2026: mẫu "ngày 9" = hôm nay → ngày D (chạy trong tháng 12/2026, ngày 6–28)
TODAY = f"2026-12-{D:02d}"
TODAY_VN = f"{D:02d}/12/2026"
DUE30 = (_dt.date(2026, 12, D) + _dt.timedelta(days=30)).isoformat()

if step == "run":
    check(sql("select count(*) from exchange_rates where currency = 'EUR' or (currency = 'USD' and rate_date <> '2026-01-01')") == "0", "tỷ giá thử chưa có (sẽ dọn sau test)")
    cid = call("POST", "/companies", {"code": "T068", "name": "Don vi thu dinh ky ngoai te", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/exchange-rates", {"currency": "USD", "rate_date": "2026-11-30", "rate": 25_300})
    usd = bank("VCBU", "1122", "USD")["id"]
    call("POST", "/opening-balances", {"account": "1122", "partner_id": None, "debit": 254_000_000, "credit": 0, "debit_fc": 10_000, "credit_fc": 0, "currency": "USD"})
    call("POST", "/opening-balances", {"account": "4111", "partner_id": None, "debit": 0, "credit": 254_000_000, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})

    # Kiểm mẫu.
    call("POST", "/voucher-templates", tpl("Sai TK NH", "BN", [ln("6427", None, 100)], "VND", bank=usd), expect=400)
    call("POST", "/voucher-templates", tpl("Sai cach ty gia", "PT", [ln(None, "711", 100)], "USD", "book", header="1112"), expect=400)
    call("POST", "/voucher-templates", tpl("Thieu ty gia co dinh", "PK", [ln("6428", "3388", 100)], "USD", "fixed"), expect=400)
    call("POST", "/voucher-templates", tpl("Vang", "PK", [ln("6428", "3388", 1)], "XAU"), expect=400)
    call("POST", "/voucher-templates", tpl("Tien la", "PK", [ln("6428", "3388", 1)], "ABC"), expect=400)
    call("POST", "/voucher-templates", tpl("VND so le", "PK", [ln("6428", "3388", 100.5)]), expect=400)
    call("POST", "/voucher-templates", tpl("USD 3 so le", "PK", [ln("6428", "3388", 1.005)], "USD", "day"), expect=400)

    # A. Phiếu kế toán USD cuối tháng, tỷ giá danh mục ngày lập, lập tay: 31/10 → 25.400 (01/01), 30/11 → 25.300.
    a = call("POST", "/voucher-templates", tpl("Phi ban quyen USD", "PK", [ln("6428", "3388", 1_000, "Phi ban quyen {ky}")], "USD", "day"))["id"]
    lst = {t["id"]: t for t in call("GET", "/voucher-templates")}
    check((lst[a]["currency"], lst[a]["rate_mode"], lst[a]["amount"], lst[a]["due"]) == ("USD", "day", 1_000, 2), "danh sách: mẫu USD 1.000, 2 kỳ đến hạn")
    due = [d for d in call("GET", "/voucher-templates/due") if d["template_id"] == a]
    check([(d["period"], d["currency"], d["amount"]) for d in due] == [("2026-10", "USD", 1_000), ("2026-11", "USD", 1_000)], "đến hạn: tháng 10, 11 bằng USD")
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": a, "period": "2026-10"}, {"template_id": a, "period": "2026-11"}]})
    check(r["created"] == 2 and all("Tỷ giá USD" in x["message"] for x in r["results"]), "lập 2 kỳ, báo tỷ giá: " + " | ".join(x["message"] for x in r["results"]))
    rr = runs(a)
    check(vrow(rr["2026-10"]["voucher_id"]) == "PK|2026-10-31|USD|25400.0000|1000.00|25400000.00|posted", "tháng 10: 1.000 USD × 25.400 (tỷ giá đến 31/10)")
    check(vrow(rr["2026-11"]["voucher_id"]) == "PK|2026-11-30|USD|25300.0000|1000.00|25300000.00|posted", "tháng 11: 1.000 USD × 25.300 (tỷ giá 30/11)")
    check((rr["2026-11"]["exchange_rate"], rr["2026-11"]["total_amount_vnd"], rr["2026-11"]["currency"]) == (25_300, 25_300_000, "USD"), "lịch sử kỳ có tỷ giá + VNĐ")

    # B. Giấy báo nợ TK USD ngày 9, tỷ giá ghi sổ bình quân, tự lập: lưu xong lập kỳ 12 = 1.200 USD × 25.400 (10.000 USD / 254.000.000).
    call("POST", "/voucher-templates", tpl("Thue kho tra USD", "BN", [ln("6427", None, 1_200)], "VND", bank=usd, day=D, start="2026-12-01", auto=True), expect=400)
    r = call("POST", "/voucher-templates", tpl("Thue kho tra USD", "BN", [ln("6427", None, 1_200, "Thue kho {ky}")], "USD", "book", bank=usd, day=D, start="2026-12-01", auto=True))
    b = r["id"]; st["b"] = b; save()
    check(len(r["auto"]) == 1 and r["auto"][0]["ok"] and "25.400" in r["auto"][0]["message"], "B tự lập kỳ 12 khi lưu: " + r["auto"][0]["message"])
    vb = runs(b)["2026-12"]["voucher_id"]
    check(vrow(vb) == f"BN|{TODAY}|USD|25400.0000|1200.00|30480000.00|posted", "BN 1.200 USD × 25.400 = 30.480.000 (ghi sổ bình quân)")
    check(ledger(vb) == "1122:USD:0.00/1200.00:0.00/30480000.00;6427:USD:1200.00/0.00:30480000.00/0.00", "sổ cái: Có 1122 1.200 USD")
    check(sql(f"select bank_account_id from vouchers where id = {vb}") == str(usd), "gắn tài khoản USD")

    # C. Phiếu kế toán EUR tự lập, chưa có tỷ giá EUR → lỗi lên mẫu; thêm tỷ giá → chạy lại lập được, hết lỗi.
    r = call("POST", "/voucher-templates", tpl("Phi dich vu EUR", "PK", [ln("6428", "3388", 250)], "EUR", "day", day=D, start="2026-12-01", auto=True))
    c = r["id"]
    check(len(r["auto"]) == 1 and not r["auto"][0]["ok"] and f"Chưa có tỷ giá EUR đến ngày {TODAY_VN}" in r["auto"][0]["message"], "C: chưa có tỷ giá EUR → kỳ báo lỗi")
    t = {x["id"]: x for x in call("GET", "/voucher-templates")}[c]
    check(t["auto_error"] and "tỷ giá EUR" in t["auto_error"], "lỗi ghi lên mẫu: " + (t["auto_error"] or ""))
    todo = [x for x in call("GET", "/todo")["items"] if x["key"] == "recurring-auto"]
    check(len(todo) == 1 and todo[0]["severity"] == "high", "Việc cần làm báo mẫu không tự lập được")
    call("POST", "/exchange-rates", {"currency": "EUR", "rate_date": "2026-12-05", "rate": 27_500})
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 1, "thêm tỷ giá EUR → tự lập được")
    check(vrow(runs(c)["2026-12"]["voucher_id"]) == f"PK|{TODAY}|EUR|27500.0000|250.00|6875000.00|posted", "250 EUR × 27.500 = 6.875.000")
    check({x["id"]: x for x in call("GET", "/voucher-templates")}[c]["auto_error"] is None, "hết lỗi trên mẫu")

    # D. Phiếu chi quỹ USD tỷ giá cố định 24.000.
    d = call("POST", "/voucher-templates", tpl("Luong chuyen gia USD", "PC", [ln("6421", None, 500)], "USD", "fixed", 24_000, day=5, start="2026-12-01", header="1112"))["id"]
    det = call("GET", f"/voucher-templates/{d}")
    check((det["currency"], det["rate_mode"], det["fixed_rate"], det["header_account"]) == ("USD", "fixed", 24_000, "1112"), "chi tiết mẫu: USD, cố định 24.000, TK 1112")
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": d, "period": "2026-12"}]})
    check(r["created"] == 1 and vrow(runs(d)["2026-12"]["voucher_id"]) == "PC|2026-12-05|USD|24000.0000|500.00|12000000.00|posted", "PC 500 USD × 24.000 cố định")

    # Tạo mẫu từ chứng từ USD: lấy loại tiền, giấy báo nợ → ghi sổ bình quân.
    no = sql(f"select voucher_no from vouchers where id = {vb}")
    f = call("POST", "/voucher-templates/from-voucher", {"voucher_no": no, "name": None})["id"]
    det = call("GET", f"/voucher-templates/{f}")
    check((det["currency"], det["rate_mode"], det["lines"][0]["amount"]) == ("USD", "book", 1_200), "tạo từ BN USD: mẫu USD, ghi sổ bình quân, 1.200")
    # Đổi mẫu A sang tỷ giá cố định rồi lại về VND: mẫu VND bỏ cách lấy tỷ giá.
    det = call("GET", f"/voucher-templates/{a}")
    body = tpl("Phi ban quyen USD", "PK", [ln("6428", "3388", 25_000_000)], "VND", "fixed", 24_000)
    call("PUT", f"/voucher-templates/{a}", body)
    check(sql(f"select trim(currency)||'|'||rate_mode||'|'||coalesce(fixed_rate::text, '-') from voucher_templates where id = {a}") == "VND|day|-", "mẫu VND: day, không giữ tỷ giá cố định")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from voucher_templates where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("delete from exchange_rates where currency = 'EUR' or (currency = 'USD' and rate_date <> '2026-01-01')"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from voucher_templates"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from bank_accounts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
