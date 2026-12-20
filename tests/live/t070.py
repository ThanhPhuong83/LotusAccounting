import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state070.json")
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



import email, email.policy, glob

MAILDIR = os.path.join(os.path.dirname(SP), "mail070")


def mails():
    out = []
    for f in sorted(glob.glob(os.path.join(MAILDIR, "*.eml"))):
        m = email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default)
        if not str(m["X-To"]).rstrip(">").endswith("@test070.vn"):
            continue   # thư tới quản trị có sẵn của CSDL thử (vd admin có email)
        body = m.get_body(preferencelist=("html", "plain"))
        out.append({"to": m["X-To"], "subject": str(m["Subject"]), "html": body.get_content() if body else ""})
    return out


def as_user(token):
    H["Authorization"] = "Bearer " + token


def mail_settings(enabled=True, notify=True):
    call("PUT", "/mail/settings", {"enabled": enabled, "host": "localhost", "port": 2527, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "ketoan@test070.vn", "from_name": "Ke toan", "remind_overdue": False, "remind_debt": False,
                                   "remind_debt_days": 7, "notify_recurring": notify})


if step == "run":
    for f in glob.glob(os.path.join(MAILDIR, "*.eml")):
        os.remove(f)
    ADMIN_TOKEN = H["Authorization"][7:]
    cid = call("POST", "/companies", {"code": "T070", "name": "Don vi thu email dinh ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    rid = call("POST", "/roles", {"code": "T070R", "name": "Ke toan thu 070", "permissions": ["voucher.view", "voucher.edit", "voucher.post", "cat.view"]})["id"]
    st["rid"] = rid; save()
    kt = call("POST", "/users", {"must_change_password": False, "username": "t070kt", "full_name": "Ke Toan 070", "email": "kt070@test070.vn", "password": "T070@pass1", "role_id": rid,
                                 "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    admin_role = int(sql("select id from roles where code = 'ADMIN'"))
    qt = call("POST", "/users", {"must_change_password": False, "username": "t070qt", "full_name": "Quan Tri 070", "email": "qt070@test070.vn", "password": "T070@pass1", "role_id": admin_role,
                                 "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]
    st["users"] = [kt, qt]; save()
    mail_settings()
    s = call("GET", "/mail/settings")
    check(s["notify_recurring"] is True, "cấu hình thư có công tắc báo lỗi định kỳ (bật)")

    # Mẫu do kế toán lưu (người lưu = kt). Chưa có tỷ giá EUR → kỳ 09/12 sẽ lỗi.
    as_user(call("POST", "/auth/login", {"username": "t070kt", "password": "T070@pass1"})["token"])
    a = call("POST", "/voucher-templates", tpl("Phi dich vu EUR", "PK", [ln("6428", "3388", 250)], "EUR", "day", day=9, start="2026-12-01", auto=False))["id"]
    b = call("POST", "/voucher-templates", tpl("Phi ban quyen EUR", "PK", [ln("6428", "3388", 100)], "EUR", "day", day=9, start="2026-12-01", auto=False))["id"]
    as_user(ADMIN_TOKEN)
    # Lưu mẫu (bật tự lập) không gửi thư — người lưu đã thấy lỗi trên màn hình.
    check(len(mails()) == 0, "lưu mẫu: chưa gửi thư")

    # Bật tự lập cho mẫu A như đã bật từ trước (mốc hôm qua) rồi chạy lượt như chạy nền.
    sql(f"update voucher_templates set auto_generate = true, auto_after = '2026-12-08' where id = {a}")
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 0 and not r["results"][0]["ok"], "lượt tự lập: mẫu A lỗi thiếu tỷ giá EUR")
    m = mails()
    check(len(m) == 1 and m[0]["to"] == "<kt070@test070.vn>", f"gửi 1 thư cho người lưu mẫu: {[x['to'] for x in m]}")
    check(m[0]["subject"] == "Chứng từ định kỳ không tự lập được: Phi dich vu EUR", "tiêu đề: " + m[0]["subject"])
    for s_ in ["Chào Ke Toan 070", "Don vi thu email dinh ky", "Phi dich vu EUR", "Phiếu kế toán", "Chưa có tỷ giá EUR đến ngày 09/12/2026", "Tổng hợp › Chứng từ định kỳ"]:
        check(s_ in m[0]["html"], f"nội dung thư có: {s_}")
    check("Thư gửi quản trị" not in m[0]["html"], "không phải thư gửi thay quản trị")
    check(sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'recurring-error' and status = 'sent'") == "1", "nhật ký gửi thư: 1 thư recurring-error")

    # Chạy lại: lỗi không đổi → không gửi lại.
    call("POST", "/voucher-templates/auto-run")
    check(len(mails()) == 1, "chạy lại cùng lỗi: không gửi lại")

    # Mẫu B cũng lỗi: chỉ thư cho lỗi mới (1 mẫu).
    sql(f"update voucher_templates set auto_generate = true, auto_after = '2026-12-08' where id = {b}")
    call("POST", "/voucher-templates/auto-run")
    m = mails()
    check(len(m) == 2 and m[1]["subject"] == "Chứng từ định kỳ không tự lập được: Phi ban quyen EUR", "lỗi mới của mẫu B: thêm 1 thư riêng mẫu B")

    # Người lưu mẫu bị khoá → lỗi đổi ("đã bị khoá") → thư gộp 2 mẫu gửi quản trị đơn vị.
    sql(f"update users set is_active = false where id = {kt}")
    call("POST", "/voucher-templates/auto-run")
    m = mails()
    check(len(m) == 3 and m[2]["to"] == "<qt070@test070.vn>", f"người lưu bị khoá → thư gửi quản trị: {m[-1]['to'] if m else None}")
    check(m[2]["subject"] == "2 mẫu chứng từ định kỳ không tự lập được" and "Thư gửi quản trị" in m[2]["html"] and "đã bị khoá" in m[2]["html"],
          "thư quản trị gộp 2 mẫu, có câu giải thích")

    # Tắt công tắc: lỗi đổi (mở khoá → lại thiếu tỷ giá) nhưng không gửi thư.
    mail_settings(notify=False)
    sql(f"update users set is_active = true where id = {kt}")
    call("POST", "/voucher-templates/auto-run")
    check(len(mails()) == 3, "tắt báo lỗi định kỳ: không gửi")
    check("tỷ giá EUR" in (sql(f"select auto_error from voucher_templates where id = {a}") or ""), "lỗi trên mẫu vẫn cập nhật")

    # Bật lại nhưng tắt hẳn gửi thư (enabled = false): không gửi, không lỗi lượt chạy.
    mail_settings(enabled=False, notify=True)
    sql(f"update voucher_templates set auto_error = null where id in ({a}, {b})")
    r = call("POST", "/voucher-templates/auto-run")
    check(len(mails()) == 3 and len(r["results"]) == 2, "chưa bật gửi thư: lượt chạy vẫn bình thường, không gửi")

    # Cấu hình trỏ tới máy chủ thư không chạy: gửi lỗi chỉ ghi log, lượt tự lập vẫn xong.
    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2599, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "ketoan@test070.vn", "from_name": None, "remind_overdue": False, "remind_debt": False, "remind_debt_days": 7,
                                   "notify_recurring": True})
    sql(f"update voucher_templates set auto_error = null where id in ({a}, {b})")
    r = call("POST", "/voucher-templates/auto-run")
    check(len(r["results"]) == 2, "máy chủ thư hỏng: lượt tự lập vẫn trả kết quả")
    check(sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'recurring-error' and status = 'failed'") == "1", "nhật ký: 1 thư gửi lỗi")

    # Có tỷ giá → tự lập được, hết lỗi, không gửi thư.
    call("POST", "/exchange-rates", {"currency": "EUR", "rate_date": "2026-12-05", "rate": 27_500})
    mail_settings()
    r = call("POST", "/voucher-templates/auto-run")
    check(r["created"] == 2 and len(mails()) == 3, "có tỷ giá: lập được 2, không gửi thư")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from voucher_templates where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from user_companies where user_id = {u}; delete from audit_log where user_id = {u}; delete from users where id = {u}"))
    if st.get("rid"):
        print(sql(f"delete from roles where id = {st['rid']}"))
    print(sql("delete from audit_log where entity in ('user', 'role') and detail in ('t070kt', 't070qt', 'T070R')"))
    print(sql("delete from exchange_rates where currency = 'EUR'"))
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select count(*) from roles"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from mail_log"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
