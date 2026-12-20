import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state071.json")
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

MAILDIR = os.path.join(os.path.dirname(SP), "mail071")


def mails():
    out = []
    for f in sorted(glob.glob(os.path.join(MAILDIR, "*.eml"))):
        m = email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default)
        if not str(m["X-To"]).rstrip(">").endswith("@test071.vn"):
            continue   # thư tới quản trị có sẵn của CSDL thử (vd admin có email)
        body = m.get_body(preferencelist=("html", "plain"))
        out.append({"to": m["X-To"], "subject": str(m["Subject"]), "html": body.get_content() if body else ""})
    return out


def as_user(token):
    H["Authorization"] = "Bearer " + token



import time


def mail_settings(digest=False, hour=7, enabled=True):
    call("PUT", "/mail/settings", {"enabled": enabled, "host": "localhost", "port": 2528, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "ketoan@test071.vn", "from_name": "Ke toan", "remind_overdue": False, "remind_debt": False,
                                   "remind_debt_days": 7, "notify_recurring": True, "todo_digest": digest, "todo_digest_hour": hour})


def user(name, email, role, admin=False, active=True):
    return call("POST", "/users", {"must_change_password": False, "username": name, "full_name": name.upper(), "email": email, "password": "T071@pass1", "role_id": role,
                                   "is_admin": admin, "is_active": active, "company_ids": [st["cid"]]})["id"]


def login(name):
    return call("POST", "/auth/login", {"username": name, "password": "T071@pass1"})["token"]


if step == "run":
    for f in glob.glob(os.path.join(MAILDIR, "*.eml")):
        os.remove(f)
    ADMIN_TOKEN = H["Authorization"][7:]
    cid = call("POST", "/companies", {"code": "T071", "name": "Don vi thu viec can lam", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    rk = call("POST", "/roles", {"code": "T071K", "name": "Ke toan 071", "permissions": ["voucher.view", "voucher.edit", "cat.view"]})["id"]
    rx = call("POST", "/roles", {"code": "T071X", "name": "Chi xem 071", "permissions": ["voucher.view", "report.view"]})["id"]
    st["roles"] = [rk, rx]; save()
    admin_role = int(sql("select id from roles where code = 'ADMIN'"))
    st["users"] = []
    for args in [("t071kt", "kt071@test071.vn", rk), ("t071qt", "qt071@test071.vn", admin_role), ("t071xem", "xem071@test071.vn", rx),
                 ("t071tat", "tat071@test071.vn", rk), ("t071khoa", "khoa071@test071.vn", rk, False, False), ("t071noemail", None, rk)]:
        st["users"].append(user(*args)); save()
    # Có việc: 1 chứng từ nháp + quỹ tiền mặt chưa kiểm kê.
    call("POST", "/opening-balances", {"account": "1111", "partner_id": None, "debit": 5_000_000, "credit": 0, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})
    call("POST", "/opening-balances", {"account": "4111", "partner_id": None, "debit": 0, "credit": 5_000_000, "debit_fc": 0, "credit_fc": 0, "currency": "VND"})
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-12-05", "posting_date": "2026-12-05", "partner_id": None, "partner_name": None,
                               "partner_address": None, "contact_person": None, "description": "Nhap", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                               "header_account": None, "attachments_count": 0, "post": False,
                               "lines": [{"debit_account": "6428", "credit_account": "1111", "amount": 100_000, "description": None, "partner_id": None, "job_id": None}]})
    todo = call("GET", "/todo")["items"]
    keys = [t["key"] for t in todo]
    check("drafts" in keys and "cash-count" in keys, f"Việc cần làm có: {keys}")

    # Tuỳ chọn cá nhân: t071tat tự tắt.
    as_user(login("t071tat"))
    check(call("GET", "/auth/me/preferences")["todo_digest"] is True, "mặc định nhận email việc cần làm")
    call("PUT", "/auth/me/preferences", {"todo_digest": False})
    check(call("GET", "/auth/me/preferences")["todo_digest"] is False, "tự tắt được")
    as_user(ADMIN_TOKEN)

    call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": 2528, "use_tls": False, "username": None, "password_env": None,
                                   "from_address": "a@b.vn", "from_name": None, "remind_overdue": False, "remind_debt": False, "remind_debt_days": 7,
                                   "notify_recurring": True, "todo_digest": True, "todo_digest_hour": 12}, expect=400)
    mail_settings(digest=False)
    s = call("GET", "/mail/settings")
    check((s["todo_digest"], s["todo_digest_hour"], s["todo_digest_last"]) == (False, 7, None), "cấu hình: tắt, 7 giờ, chưa gửi")

    # Gửi thử tới một địa chỉ.
    r = call("POST", "/mail/todo-digest/test", {"to": "thu071@test071.vn"})
    m = mails()
    check(r["sent"] == 1 and len(m) == 1 and m[0]["to"] == "<thu071@test071.vn>", "gửi thử: 1 thư tới địa chỉ thử")
    n = len(todo)
    import datetime
    check(m[0]["subject"].startswith(f"Việc cần làm {datetime.date.today():%d/%m} — Don vi thu viec can lam: ") and f"{n} việc" in m[0]["subject"], "tiêu đề: " + m[0]["subject"])
    for s_ in ["Chào bạn", "chứng từ chưa ghi sổ", "Cần chú ý", "Để biết", "Tổng quan › Việc cần làm", "Nhận email việc cần làm mỗi sáng"]:
        check(s_ in m[0]["html"], f"nội dung có: {s_}")
    check(sql(f"select count(*) from todo_digest_runs where company_id = {cid}") == "0", "gửi thử không ghi ngày đã gửi")

    # Gửi ngay: chỉ kế toán + quản trị còn hoạt động, có email, không tự tắt.
    r = call("POST", "/mail/todo-digest/send-now")
    m = mails()
    tos = sorted(x["to"] for x in m[1:])
    extra = int(sql("select count(*) from users where is_admin and is_active and email <> '' and email not like '%@test071.vn'"))   # quản trị có sẵn của CSDL thử
    check((r["recipients"], r["sent"]) == (2 + extra, 2 + extra) and tos == ["<kt071@test071.vn>", "<qt071@test071.vn>"], f"gửi ngay: kế toán + quản trị ({tos})")
    check("Chào T071KT" in [x for x in m if x["to"] == "<kt071@test071.vn>"][0]["html"], "thư gọi đúng tên người nhận")
    TODAY = datetime.date.today().isoformat()   # thư tóm tắt gửi theo ngày chạy (trước ghi cứng 09/12)
    check(sql(f"select run_date||'|'||sent from todo_digest_runs where company_id = {cid}") == f"{TODAY}|{2 + extra}", "ghi ngày đã gửi: hôm nay, 2 thư")
    check(sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'todo-digest' and status = 'sent'") == str(3 + extra), "nhật ký: 3 thư việc cần làm")
    check(call("GET", "/mail/settings")["todo_digest_last"].startswith(TODAY), "cấu hình hiện ngày gửi gần nhất")

    # Job nền: hôm nay đã gửi (Gửi ngay) → bật tóm tắt cũng không gửi lại.
    mail_settings(digest=True, hour=5)
    time.sleep(75)
    check(len(mails()) == 3, "job nền: hôm nay đã gửi → không gửi lại")
    # Xoá ngày đã gửi → job nền gửi (đã tới 5 giờ, trước 12 giờ, không phải Chủ nhật), đúng một lần. Ngoài khung giờ đó job nền không gửi (đúng thiết kế)
    # → bỏ qua bước này (chạy lại buổi sáng để thử).
    now = datetime.datetime.now()
    if 5 <= now.hour < 12 and now.weekday() != 6:
        sql(f"delete from todo_digest_runs where company_id = {cid}")
        deadline = time.time() + 90
        while time.time() < deadline and len(mails()) < 5:
            time.sleep(5)
        m = mails()
        check(len(m) == 5 and sorted(x["to"] for x in m[3:]) == ["<kt071@test071.vn>", "<qt071@test071.vn>"], f"job nền tự gửi 2 thư ({len(m)})")
        check(sql(f"select sent from todo_digest_runs where company_id = {cid} and run_date = '{TODAY}'") == str(2 + extra), "job nền ghi ngày đã gửi")
        time.sleep(70)
        check(len(mails()) == 5, "lượt sau trong ngày: không gửi lại")
    else:
        print(f"SKIP job nền tự gửi: {now:%H:%M} ngoài khung 5–12 giờ (chạy lại buổi sáng để thử bước này)")

    # Tắt gửi thư: Gửi ngay báo lỗi cấu hình.
    mail_settings(digest=True, enabled=False)
    call("POST", "/mail/todo-digest/send-now", expect=400)
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from todo_digest_runs where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from user_companies where user_id = {u}; delete from audit_log where user_id = {u}; delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from roles where id = {r}"))
    print(sql("delete from audit_log where entity in ('user', 'role') and (detail like 't071%' or detail like 'T071%')"))
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select count(*) from roles"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select count(*) from mail_log"), sql("select count(*) from todo_digest_runs"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
