import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state022.json")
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def pk(date, dr, cr, amt, partner, desc="Thu 022"):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                   "partner_name": None, "partner_address": None, "contact_person": None, "description": desc,
                                   "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                   "attachments_count": 0, "post": True,
                                   "lines": [{"debit_account": dr, "credit_account": cr, "amount": amt, "description": desc, "partner_id": partner,
                                              "job_id": None, "vat_rate": None, "vat_base": None}]})
    return r["id"]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
SMTP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "smtp22")

if step == "run":
    cid = call("POST", "/companies", {"code": "T022", "name": "Don vi thu doi tru", "tax_code": "0101112223", "address": None, "phone": "024 1234 5678", "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    r = imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Hạn thanh toán (ngày)", "Email"],
                             [["KH01", "Khách A", "x", "", 30, "kh01@test.vn"], ["KH02", "Khách B", "x", "", 10, "kh02@test.vn"],
                              ["KH03", "Khách không email", "x", "", 10, ""], ["NCC01", "NCC B", "", "x", "", ""]]), True)
    check(r["created"] == 4, "4 đối tượng")
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["131", "KH01", 100_000_000, ""], ["4111", "", "", 100_000_000]]), True)
    imp("opening-invoices", xlsx(["Tài khoản", "Mã đối tượng", "Số hoá đơn", "Ngày hoá đơn", "Hạn thanh toán", "Số còn nợ"],
                                 [["131", "KH01", "OI-1", "01/12/2025", "31/12/2025", 100_000_000]]), True)
    a = pk("2026-01-10", "131", "5111", 50_000_000, pid["KH01"], "Bán A")
    b = pk("2026-02-01", "131", "5111", 30_000_000, pid["KH01"], "Bán B")
    pay = pk("2026-02-15", "1111", "131", 60_000_000, pid["KH01"], "Thu KH01")
    other = pk("2026-02-16", "1111", "131", 5_000_000, pid["KH02"], "Thu KH02")
    pk("2026-01-05", "131", "5111", 20_000_000, pid["KH02"], "Bán KH02")
    pk("2026-01-05", "131", "5111", 7_000_000, pid["KH03"], "Bán KH03")
    oi = int(sql(f"select id from opening_invoices where company_id = {cid}"))

    w = call("GET", f"/debt-settlements/workspace?account=131&partnerId={pid['KH01']}")
    print("   HĐ:", [(i["doc_no"], i["remaining"]) for i in w["invoices"]], "| TT:", [(p["voucher_no"], p["available"]) for p in w["payments"]])
    check(len(w["invoices"]) == 3 and len(w["payments"]) == 1 and w["payments"][0]["available"] == 60_000_000, "màn đối trừ: 3 hoá đơn, 1 chứng từ thu 60tr")
    it = lambda inv, amt, p=pay, o=None: {"payment_voucher_id": p, "invoice_voucher_id": inv, "opening_invoice_id": o, "amount": amt}
    body = lambda items, acc="131", partner=pid["KH01"]: {"account": acc, "partner_id": partner, "items": items}
    call("POST", "/debt-settlements", body([it(b, 30_000_000), it(a, 40_000_000)]), expect=400)       # vượt 60tr của phiếu thu
    call("POST", "/debt-settlements", body([it(b, 31_000_000)]), expect=400)                          # vượt hoá đơn 30tr
    call("POST", "/debt-settlements", body([it(b, 1, p=other)]), expect=400)                          # phiếu của KH02
    call("POST", "/debt-settlements", body([it(b, 1)], acc="1111"), expect=400)                       # TK không theo đối tượng
    call("POST", "/debt-settlements", body([it(None, 1)]), expect=400)                                # thiếu hoá đơn
    call("POST", "/debt-settlements", body([it(b, 30_000_000), it(a, 30_000_000)]))
    check(sql(f"select count(*)||'/'||sum(amount) from debt_settlements where company_id={cid}") == "2/60000000.00", "lưu 2 dòng đối trừ")

    ag = call("GET", f"/reports/debt-aging?account=131&date=2026-03-31&partnerId={pid['KH01']}")
    docs = {d["doc_no"]: d for d in ag["docs"]}
    print("   tuổi nợ:", [(d["doc_no"], d["settled"], d["auto_paid"], d["remaining"], d["days_overdue"]) for d in ag["docs"]])
    row = ag["rows"][0]
    check(row["balance"] == 120_000_000 and "OI-1" in docs and docs["OI-1"]["remaining"] == 100_000_000, "đích danh: OI-1 vẫn nợ đủ 100tr (không bị tự trừ)")
    check(len(docs) == 2 and row["d61_90"] == 100_000_000 and row["d31_60"] == 20_000_000, "HĐ B trả hết, HĐ A còn 20tr quá 50 ngày")

    # Bỏ đối trừ, gợi ý tự động = theo hạn → trả OI-1 trước
    for sid in sql(f"select id from debt_settlements where company_id={cid}").splitlines():
        call("DELETE", f"/debt-settlements/{sid}")
    call("DELETE", "/debt-settlements/99999999", expect=404)
    sug = call("POST", "/debt-settlements/auto", {"account": "131", "partner_id": pid["KH01"], "apply": False})
    print("   gợi ý:", [(x["payment_no"], x["invoice_doc_no"], x["amount"]) for x in sug["items"]])
    check(not sug["applied"] and len(sug["items"]) == 1 and sug["items"][0]["invoice_doc_no"] == "OI-1" and sug["items"][0]["opening_invoice_id"] == oi,
          "gợi ý tự động: 60tr vào OI-1 (hạn sớm nhất), chưa lưu")
    check(sql(f"select count(*) from debt_settlements where company_id={cid}") == "0", "xem gợi ý không ghi")
    call("POST", "/debt-settlements/auto", {"account": "131", "partner_id": pid["KH01"], "apply": True})
    w = call("GET", f"/debt-settlements/workspace?account=131&partnerId={pid['KH01']}")
    check(w["payments"][0]["available"] == 0 and len(w["settlements"]) == 1, "đã đối trừ tự động, phiếu thu hết số còn lại")

    rp = call("GET", "/reports/invoice-payments?account=131&from=2025-01-01&to=2026-03-31")
    print("   sổ:", [(r["partner_code"], r["doc_no"], r["paid"], r["remaining"], r["status"], r["payments"]) for r in rp])
    k1 = {r["doc_no"]: r for r in rp if r["partner_code"] == "KH01"}
    check(k1["OI-1"]["settled"] == 60_000_000 and k1["OI-1"]["status"] == "overdue" and "PK" in k1["OI-1"]["payments"], "sổ theo dõi: OI-1 trả đích danh 60tr, ghi số phiếu")
    rp2 = call("GET", "/reports/invoice-payments?account=131&from=2026-01-01&to=2026-03-31&status=overdue")
    check(all(r["status"] == "overdue" for r in rp2) and len(rp2) >= 3, "lọc quá hạn")

    # Nhắc nợ
    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2526, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "ketoan@test.vn", "from_name": "Phòng kế toán", "remind_overdue": False, "remind_debt": True, "remind_debt_days": 7})
    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2526, "use_tls": False, "from_address": "ketoan@test.vn",
                                   "remind_overdue": False, "remind_debt": True, "remind_debt_days": 0}, expect=400)
    ms = call("GET", "/mail/settings")
    check(ms["remind_debt"] and ms["remind_debt_days"] == 7, "cấu hình nhắc nợ lưu được")
    pv = call("GET", f"/debt-reminders/preview?partnerId={pid['KH01']}")
    print("   thư:", pv["to"], "|", pv["subject"], "|", pv["invoices"], pv["overdue"])
    check(pv["to"] == "kh01@test.vn" and pv["invoices"] == 3 and "OI-1" in pv["html"] and "0101112223" in pv["html"], "xem trước thư nhắc nợ")
    call("POST", "/debt-reminders/send", {"partner_id": pid["KH01"], "to": "sai-dia-chi"}, expect=400)
    call("POST", "/debt-reminders/send", {"partner_id": pid["KH03"], "to": None}, expect=400)           # không có email
    call("POST", "/debt-reminders/send", {"partner_id": pid["KH01"], "to": None})
    emls = sorted(os.listdir(SMTP))
    check(len(emls) == 1, "SMTP nhận 1 thư")
    raw = open(os.path.join(SMTP, emls[0]), "rb").read().decode("utf-8", "replace")
    check("X-To: <kh01@test.vn>" in raw, "thư gửi đúng địa chỉ khách")
    r = call("POST", "/debt-reminders/run", {})
    print("   tự động:", r)
    check(r["sent"] == 1 and len(os.listdir(SMTP)) == 2, "tự động: chỉ gửi KH02 (KH01 vừa nhắc, KH03 không email)")
    r = call("POST", "/debt-reminders/run", {})
    check(r["sent"] == 0, "chạy lại không gửi trùng trong 7 ngày")
    log = call("GET", "/debt-reminders")
    check(len([x for x in log if x["status"] == "sent"]) == 2 and any(x["sent_by_name"] == "Tự động" for x in log), "nhật ký nhắc nợ")
    call("PUT", "/mail/settings", {"enabled": False, "host": None, "port": 587, "use_tls": True, "from_address": None, "remind_overdue": True, "remind_debt": False, "remind_debt_days": 7})
    call("POST", "/debt-reminders/send", {"partner_id": pid["KH01"], "to": None}, expect=400)          # chưa bật gửi thư

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from debt_settlements"), sql("select count(*) from debt_reminders"),
          sql("select count(*) from mail_settings"))
    if st.get("cid") and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
