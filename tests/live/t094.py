import email, email.policy, glob, io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live A5 (ERP-GAPS): nhắc nợ quá hạn TK 136 / 138 (1388) và nhắc nhà cung cấp giao hàng / hoá đơn cho khoản đã trả trước (dư Nợ 331) quá hạn.
# Cần máy chủ SMTP thử: python tests/live/smtp_sink.py tests/live/mail094 2594
# Dọn: xoá dữ liệu công ty thử, KHÔNG xoá audit_log.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state094.json")
MAILDIR = os.path.join(os.path.dirname(SP), "mail094")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
TODAY = "2026-12-09"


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


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content))


def mails():
    out = []
    for f in sorted(glob.glob(os.path.join(MAILDIR, "*.eml"))):
        m = email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default)
        body = m.get_body(preferencelist=("html", "plain"))
        out.append({"to": m["X-To"], "subject": str(m["Subject"]), "html": body.get_content() if body else "",
                    "files": [p.get_filename() for p in m.iter_attachments()]})
    return out


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(t, date, lines, partner, header=None, bank=None, due=None, expect=200, desc="Chung tu thu"):
    r = call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                                   "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1,
                                   "bank_account_id": bank, "header_account": header, "attachments_count": 0, "post": True, "due_date": due,
                                   "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": "x", "partner_id": partner, "job_id": None}
                                             for d, c, a in lines]}, expect=expect)
    return r["id"] if r and "id" in r else None


def aging(acc, pid=None, date=TODAY):
    q = f"/reports/debt-aging?account={acc}&date={date}" + (f"&partnerId={pid}" if pid else "")
    r = call("GET", q)
    return r, {x["partner_code"]: x for x in r["rows"]}


def todo():
    return {i["key"]: i for i in call("GET", "/todo")["items"]}


def mail_settings(**kw):
    body = {"enabled": True, "host": "localhost", "port": 2594, "use_tls": False, "username": None, "password_env": None,
            "from_address": "ketoan@test094.vn", "from_name": "Ke toan", "remind_overdue": False, "remind_debt": False,
            "remind_debt_days": 7, "notify_recurring": False, "todo_digest": False, "remind_advance": False, "remind_advance_days": 7,
            "remind_other": False, "remind_prepay": False, "remind_prepay_days": 7}
    body.update(kw)
    return body


if step == "run":
    os.makedirs(MAILDIR, exist_ok=True)
    for f in glob.glob(os.path.join(MAILDIR, "*.eml")):
        os.remove(f)
    cid = call("POST", "/companies", {"code": "T094", "name": "Don vi thu nhac no khac", "tax_code": "0109400094", "address": "So 94 Ha Noi", "phone": "0240094",
                                      "email": "ketoan@test094.vn", "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    ip = imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Email", "Khách hàng", "Nhà cung cấp"],
                         [["KH01", "Khach hang 094", "kh01@test094.vn", "x", ""], ["NB01", "Chi nhanh noi bo 094", "nb01@test094.vn", "x", ""],
                          ["DT01", "Doi tac phai thu khac", "dt01@test094.vn", "x", ""], ["DT02", "Doi tac khong email", "", "x", ""],
                          ["NCC1", "Nha cung cap tra truoc 1", "ncc1@test094.vn", "", "x"], ["NCC2", "Nha cung cap tra truoc 2", "ncc2@test094.vn", "", "x"],
                          ["NCC3", "Nha cung cap ghi no", "ncc3@test094.vn", "", "x"]]))
    check(ip["errors"] == 0 and ip["applied"], "nhập 7 đối tượng")
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"], [["VCB", "0011000094", "Vietcombank", "1121", "VND"]]))
    bk = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st.update(pid=pid); save()

    # 0) Tuỳ chọn đơn vị: số ngày giao hàng / hoá đơn cho khoản trả trước.
    s = call("GET", "/system/settings")
    check(s["prepay_days"] == 30, "mặc định hạn giao hàng cho khoản trả trước 30 ngày")
    call("PUT", "/system/settings", {"prepay_days": 0}, expect=400)
    call("PUT", "/system/settings", {"prepay_days": 366}, expect=400)

    # 1) Chứng từ.
    vou("PT", "2026-01-05", [("1111", "4111", 500_000_000)], None, "1111")
    vou("BC", "2026-01-05", [("1121", "4111", 200_000_000)], None, "1121", bk)
    vou("PK", "2026-09-01", [("131", "5111", 7_000_000)], pid["KH01"])                                       # 131 quá hạn
    d1 = vou("PK", "2026-10-01", [("1388", "711", 20_000_000)], pid["DT01"], due="2026-10-31")             # 1388 hạn 31/10
    vou("PT", "2026-11-10", [("1111", "1388", 8_000_000)], pid["DT01"], "1111")                             # thu một phần → còn 12tr
    vou("PK", "2026-11-01", [("1388", "711", 5_000_000)], pid["DT02"])                                       # 1388 không email
    nb = vou("PC", "2026-11-15", [("1368", "1111", 15_000_000)], pid["NB01"], "1111", due="2026-11-30")     # 136 hạn 30/11
    p1 = vou("BN", "2026-09-15", [("331", "1121", 50_000_000)], pid["NCC1"], "1121", bk, desc="Tra truoc tien hang hop dong 01")
    vou("PK", "2026-10-20", [("1561", "331", 30_000_000)], pid["NCC1"])                                      # nhận hàng 30tr
    p2 = vou("PC", "2026-11-25", [("331", "1111", 10_000_000)], pid["NCC1"], "1111", desc="Tra truoc dot 2")
    q1 = vou("PC", "2026-11-20", [("331", "1111", 12_000_000)], pid["NCC2"], "1111", desc="Dat coc NCC2")
    vou("PK", "2026-11-01", [("1561", "331", 9_000_000)], pid["NCC3"])                                       # nợ NCC3, không trả trước
    st.update(d1=d1, nb=nb, p1=p1, p2=p2, q1=q1); save()

    # 2) Tuổi nợ 331: số trả trước gán cho lần trả mới nhất trước.
    r, rows = aging("331", pid["NCC1"])
    check(rows["NCC1"]["advance"] == 30_000_000 and r["prepay_days"] == 30, f"NCC1 trả trước còn 30tr ({rows['NCC1']['advance']})")
    pp = r["prepaid"]
    check([(x["voucher_id"], x["amount"], x["days_overdue"]) for x in pp] == [(p1, 20_000_000, 55), (p2, 10_000_000, 0)],
          f"NCC1: BN 15/09 còn 20tr quá 55 ngày (hạn 15/10), PC 25/11 10tr chưa đến hạn ({[(x['doc_no'], x['amount'], x['days_overdue']) for x in pp]})")
    check(pp[0]["due_date"][:10] == "2026-10-15" and pp[1]["due_date"][:10] == "2026-12-25" and not pp[0]["due_set"], "hạn = ngày trả + 30")
    _, rows = aging("331")
    check(rows["NCC3"]["advance"] == 0 and rows["NCC2"]["advance"] == 12_000_000, "NCC3 không trả trước, NCC2 trả trước 12tr")
    r, _ = aging("331", pid["NCC2"])
    check(r["prepaid"][0]["days_overdue"] == 0, "NCC2: trả 20/11 + 30 ngày — chưa quá hạn")
    r, _ = aging("131", pid["KH01"])
    check(r["prepaid"] == [], "131 không có số nhận trước")

    t = todo()
    check("prepay-overdue" in t and t["prepay-overdue"]["count"] == 1 and t["prepay-overdue"]["amount"] == 20_000_000 and t["prepay-overdue"]["route"] == "ap/aging",
          f"việc cần làm: 1 NCC trả trước quá hạn 20tr ({t.get('prepay-overdue')})")
    o = t.get("other-overdue")
    check(o is not None and o["count"] == 3 and o["amount"] == 32_000_000 and o["route"] == "ar/aging-other",
          f"việc cần làm: 3 khoản phải thu khác / nội bộ quá hạn 32tr ({o})")
    check("Chi nhanh noi bo 094" in o["detail"] and "TK 136" in o["detail"], f"nhiều nhất NB01 TK 136 ({o['detail']})")
    _, r138 = aging("138")
    check(r138["DT01"]["overdue"] == 12_000_000 and r138["DT01"]["max_days_overdue"] == 39 and r138["DT02"]["overdue"] == 5_000_000,
          "tuổi nợ 138: DT01 quá 12tr (39 ngày), DT02 quá 5tr")

    # Việc cần làm / thư tính theo ngày chạy thật: đặt hạn xa cho đợt 2 của NCC1 để kết quả không đổi theo ngày chạy kịch bản.
    call("POST", "/ap/prepayment-due", {"voucher_id": p2, "due_date": "2099-12-31"})
    # 3) Đổi số ngày trả trước = 15 → NCC2 (trả 20/11) quá hạn từ 05/12.
    s = call("PUT", "/system/settings", {"prepay_days": 15})
    check(s["prepay_days"] == 15, "đổi hạn trả trước = 15 ngày")
    s = call("PUT", "/system/settings", {"fx_rate_mode": "transaction"})
    check(s["prepay_days"] == 15 and s["advance_days"] == 30, "lưu thiết lập khác giữ số ngày trả trước / hoàn ứng")
    check("trả trước 15 ngày" in sql(f"select string_agg(detail, ' ') from audit_log where company_id = {cid}"), "nhật ký thiết lập ghi số ngày trả trước")
    r, _ = aging("331", pid["NCC2"])
    check(r["prepaid"][0]["days_overdue"] == 4 and r["prepaid"][0]["due_date"][:10] == "2026-12-05", f"NCC2 quá 4 ngày ({r['prepaid'][0]})")
    t = todo()
    check(t["prepay-overdue"]["count"] == 2 and t["prepay-overdue"]["amount"] == 32_000_000, f"việc cần làm: 2 NCC, 32tr ({t['prepay-overdue']})")

    # 4) Hạn riêng cho chứng từ trả trước.
    call("POST", "/ap/prepayment-due", {"voucher_id": d1, "due_date": "2026-12-31"}, expect=404)          # không có Nợ 331
    call("POST", "/ap/prepayment-due", {"voucher_id": q1, "due_date": "2026-11-01"}, expect=400)          # trước ngày trả
    call("POST", "/ap/prepayment-due", {"voucher_id": q1, "due_date": "2026-12-31"})
    r, _ = aging("331", pid["NCC2"])
    check(r["prepaid"][0]["due_set"] and r["prepaid"][0]["days_overdue"] == 0, "đặt hạn riêng 31/12: NCC2 hết quá hạn")
    check(call("GET", f"/vouchers/{q1}")["header"]["due_date"][:10] == "2026-12-31", "hạn lưu trên chứng từ trả tiền")
    check("prepay-due" in sql(f"select string_agg(action, ' ') from audit_log where company_id = {cid}"), "nhật ký đặt hạn trả trước")
    call("POST", "/ap/prepayment-due", {"voucher_id": q1, "due_date": None})
    r, _ = aging("331", pid["NCC2"])
    check(not r["prepaid"][0]["due_set"] and r["prepaid"][0]["days_overdue"] == 4, "bỏ hạn riêng: về mặc định, quá hạn lại")

    # 5) Cấu hình thư.
    call("PUT", "/mail/settings", mail_settings(remind_prepay_days=0), expect=400)
    call("PUT", "/mail/settings", mail_settings())
    ms = call("GET", "/mail/settings")
    check(ms["remind_other"] is False and ms["remind_prepay"] is False and ms["remind_prepay_days"] == 7, "thiết lập thư: cờ mới mặc định tắt, nhắc lại 7 ngày")

    # 6) Xem trước / gửi tay.
    call("GET", f"/debt-reminders/preview?partnerId={pid['DT01']}&account=141", expect=400)
    call("GET", f"/debt-reminders/preview?partnerId={pid['DT01']}&account=3331", expect=400)
    pv = call("GET", f"/debt-reminders/preview?partnerId={pid['DT01']}&account=1388&date={TODAY}")
    check(pv["account"] == "1388" and not pv["prepay"] and pv["invoices"] == 1 and pv["overdue"] == 12_000_000 and pv["to"] == "dt01@test094.vn",
          f"xem trước 1388 DT01: 1 khoản quá hạn 12tr ({pv['invoices']}, {pv['overdue']})")
    # Từ 079: 136 / 138 dùng mẫu riêng (phải thu nội bộ / phải thu khác).
    check("Doi tac phai thu khac" in pv["html"] and "12.000.000" in pv["html"] and pv["template_min_days"] == 0 and "phải thu khác" in pv["subject"],
          "thư 1388 dùng mẫu phải thu khác")
    pv = call("GET", f"/debt-reminders/preview?partnerId={pid['NB01']}&account=136")
    check(pv["invoices"] == 1 and pv["overdue"] == 15_000_000, "xem trước 136 NB01: 15tr")
    pv = call("GET", f"/debt-reminders/preview?partnerId={pid['NCC1']}&account=331")
    check(pv["prepay"] and pv["invoices"] == 1 and pv["overdue"] == 20_000_000 and pv["template_min_days"] == 0 and pv["to"] == "ncc1@test094.vn",
          f"xem trước 331 NCC1: 1 khoản trả trước quá hạn 20tr ({pv['invoices']}, {pv['overdue']})")
    check("Tra truoc tien hang hop dong 01" in pv["html"] and "30/09/2026" in pv["html"] and "30.000.000" in pv["html"] and "giao hàng" in pv["subject"],
          "thư trả trước: nội dung chứng từ, hạn 30/09 (15 ngày), tổng trả trước 30tr (gồm chưa đến hạn)")
    pv = call("GET", f"/debt-reminders/preview?partnerId={pid['NCC3']}&account=331")
    check(pv["invoices"] == 0, "NCC3 không có khoản trả trước")
    call("POST", "/debt-reminders/send", {"partner_id": pid["NCC3"], "to": None, "account": "331"}, expect=400)
    call("POST", "/debt-reminders/send", {"partner_id": pid["DT02"], "to": None, "account": "1388"}, expect=400)    # không email
    s1 = call("POST", "/debt-reminders/send", {"partner_id": pid["DT02"], "to": "ketoan@dt02.vn", "account": "1388", "attach": False})
    check(s1["invoices"] == 1 and len(mails()) == 1 and mails()[0]["to"] == "<ketoan@dt02.vn>" and mails()[0]["files"] == [],
          "gửi tay 1388 DT02 tới địa chỉ nhập, không kèm biên bản")
    s2 = call("POST", "/debt-reminders/send", {"partner_id": pid["NCC1"], "to": None, "account": "331"})
    m2 = [m for m in mails() if m["to"] == "<ncc1@test094.vn>"]
    check(s2["overdue"] == 20_000_000 and len(m2) == 1 and len(m2[0]["files"]) == 1 and m2[0]["files"][0].endswith(".pdf"),
          f"gửi tay 331 NCC1 kèm biên bản đối chiếu ({m2[0]['files'] if m2 else None})")
    check(sql(f"select string_agg(kind, ',' order by id) from mail_log where company_id = {cid} and status = 'sent'") == "debt-reminder,prepay-reminder",
          "nhật ký gửi thư: debt-reminder + prepay-reminder")
    log331 = call("GET", "/debt-reminders?account=331")
    log138 = call("GET", "/debt-reminders?account=138")
    log131 = call("GET", "/debt-reminders")
    check(len(log331) == 1 and log331[0]["account"] == "331" and len(log138) == 1 and log138[0]["account"] == "1388" and log131 == [],
          "thư đã gửi tách theo TK (331 / 138x / 131)")

    # 7) Lượt tự động: bật nhắc nợ 131 + phải thu khác + trả trước.
    call("PUT", "/mail/settings", mail_settings(remind_debt=True, remind_other=True, remind_prepay=True))
    ms = call("GET", "/mail/settings")
    check(ms["remind_other"] and ms["remind_prepay"], "bật tự nhắc phải thu khác + trả trước")
    run = call("POST", "/debt-reminders/run")
    to = sorted(m["to"] for m in mails())
    check(run["sent"] == 4 and to == sorted(["<ketoan@dt02.vn>", "<ncc1@test094.vn>", "<kh01@test094.vn>", "<nb01@test094.vn>", "<dt01@test094.vn>",
                                             "<ncc2@test094.vn>"]),
          f"tự động: KH01 (131), NB01 (136), DT01 (138), NCC2 (331); NCC1 vừa nhắc, DT02 không email ({run['sent']}, {to})")
    accs = sql(f"select string_agg(account, ',' order by account) from debt_reminders where company_id = {cid} and sent_by is null")
    check(accs == "131,136,138,331", f"tự động ghi TK nhóm (131, 136, 138, 331) ({accs})")
    check(call("POST", "/debt-reminders/run")["sent"] == 0, "chạy lại trong 7 ngày: không gửi lại")
    call("PUT", "/mail/settings", mail_settings(remind_debt=True))
    check(sql(f"select count(*) from debt_reminders where company_id = {cid}") == "6", "6 thư nhắc đã ghi")
    print("ALL OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        # Không xoá audit_log (giữ dấu vết); xoá dữ liệu nghiệp vụ của công ty thử rồi xoá công ty.
        print(sql(f"delete from debt_reminders where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from mail_settings where company_id = {cid}; "
                  f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
    for f in glob.glob(os.path.join(MAILDIR, "*.eml")):
        os.remove(f)
    if os.path.isdir(MAILDIR) and not os.listdir(MAILDIR):
        os.rmdir(MAILDIR)
