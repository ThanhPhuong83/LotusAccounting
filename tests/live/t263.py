# Thử live: báo kết quả lịch hỏi trợ lý (222) — email cho người đặt lịch (không gửi / khi có đề xuất / mỗi lần), tài khoản chưa có email, đơn vị chưa bật thư,
# số đề xuất chờ duyệt trên trạng thái trợ lý. Tự chạy máy AI giả cổng 9564 + SMTP giả (tests/live/smtp_sink.py) cổng 2563; đơn vị thử T263 (xoá khi clean).
# Chạy: python -I tests/live/t263.py run | clean.
import email, email.header, email.policy, glob, http.client, json, os, shutil, subprocess, sys, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state263.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9564, "sk-test-263-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_263.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}
PERMS = ["voucher.view", "voucher.edit", "cat.view", "report.view", "ai.use", "ai.agent"]


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t263-script", "X-Company-Id": str(company or st.get("cid") or 1)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req, timeout=90) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p}, company=1)["token"]


def fake_log():
    if not os.path.exists(LOG):
        return []
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()]


def sched(name="Cong no sang", prompt="Tóm tắt công nợ phải thu", notify="actions"):
    return {"name": name, "prompt": prompt, "frequency": "daily", "weekday": None, "month_day": None, "hour": 8, "active": True, "notify": notify}


MAILDIR = os.path.join(HERE, "smtp263")
LAP = "LẬP: " + json.dumps({"voucher_type": "PC", "description": "Chi dinh ky", "lines": [{"debit_account": "6427", "amount": 100000}]})


def mails():
    out = []
    for f in sorted(glob.glob(os.path.join(MAILDIR, "*.eml"))):
        m = email.message_from_bytes(open(f, "rb").read(), policy=email.policy.default)
        body = m.get_body(("html", "plain"))
        out.append({"to": str(m["To"]), "subject": str(m["Subject"]), "body": body.get_content() if body else ""})
    return out


def run(token, sid):
    return call("POST", f"/assistant/schedules/{sid}/run", token=token)


def last_mail(sid):
    return sql(f"select coalesce(last_mail, '') from ai_schedules where id = {sid}")


step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    shutil.rmtree(MAILDIR, ignore_errors=True)
    os.makedirs(MAILDIR)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    smtp = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), MAILDIR, "2563"])
    time.sleep(1)
    try:
        A = login("admin", "Admin@123")
        st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"), ("usage_from", "ai_usage"))})
        save()
        cid = call("POST", "/companies", {"code": "T263", "name": "Don vi thu thu bao lich", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t263"}, token=A)
        mail_on = {"enabled": True, "host": "localhost", "port": 2563, "use_tls": False, "username": None, "password_env": None, "from_address": "erp.t263@congty.vn",
                   "from_name": "ERP 263", "remind_overdue": False, "remind_debt": False, "notify_recurring": False, "todo_digest": False, "remind_advance": False,
                   "remind_other": False, "remind_prepay": False}
        call("PUT", "/mail/settings", mail_on, token=A)
        st["roles"] = [call("POST", "/roles", {"code": "T263R", "name": "Thu bao 263", "permissions": PERMS}, token=A)["id"]]; save()
        st["users"] = []
        for u, mail in (("t263a", "t263a@t263.vn"), ("t263b", None)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": mail, "password": "T263@pass1",
                                                       "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"])
            save()
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["voucher_draft"], "voucher_types": ["PC"], "max_amount": None, "pending_hours": 24,
                                               "schedules": True}, token=A)
        U = login("t263a", "T263@pass1")
        Ub = login("t263b", "T263@pass1")

        # 1. Kiểm nhập; mặc định gửi khi có đề xuất.
        e = call("POST", "/assistant/schedules", sched(notify="sms"), token=U, expect=400)
        check("Gửi email kết quả" in e["message"], "cách gửi thư sai bị chặn")
        r = call("GET", "/assistant/schedules", token=U)
        check([o["code"] for o in r["notify_options"]] == ["none", "actions", "always"], "3 lựa chọn gửi thư")
        s1 = call("POST", "/assistant/schedules", sched(name="Phieu chi <dinh ky>", prompt=LAP), token=U)["id"]
        check(call("GET", "/assistant/schedules", token=U)["rows"][0]["notify"] == "actions", "mặc định: gửi khi có đề xuất")

        # 2. Có đề xuất → gửi thư; trạng thái trợ lý báo số đề xuất chờ.
        check(call("GET", "/assistant/status", token=U)["agent"]["pending"] == 0, "chưa có đề xuất chờ")
        r = run(U, s1)
        m = mails()
        check(r["status"] == "ok" and r["actions"] == 1 and last_mail(s1) == "Đã gửi thư tới t263a@t263.vn", f"có đề xuất → gửi thư: {last_mail(s1)}")
        check(len(m) == 1 and m[0]["to"] == "t263a@t263.vn" and m[0]["subject"] == "[Lịch hỏi trợ lý] Phieu chi <dinh ky> — 1 đề xuất chờ bạn duyệt"
              and "1 đề xuất</b> của trợ lý đang chờ bạn duyệt" in m[0]["body"] and "Phieu chi &lt;dinh ky&gt;" in m[0]["body"], f"thư: {m[0]['subject'] if m else None}")
        check(sql(f"select count(*) from mail_log where company_id = {cid} and kind = 'ai-schedule' and status = 'sent'") == "1", "ghi nhật ký thư")
        check(call("GET", "/assistant/status", token=U)["agent"]["pending"] == 1, "trạng thái: 1 đề xuất chờ duyệt")
        pend = call("GET", "/assistant/actions?status=pending", token=U)
        check(len(pend) == 1 and pend[0]["status"] == "pending", "danh sách đề xuất chờ")

        # 3. Không có đề xuất → không gửi (mặc định); "mỗi lần chạy" → gửi.
        s2 = call("POST", "/assistant/schedules", sched(name="Hoi tai khoan", prompt="Có những tài khoản nào?"), token=U)["id"]
        run(U, s2)
        check(len(mails()) == 1 and last_mail(s2) == "", "không có đề xuất → không gửi")
        call("PUT", f"/assistant/schedules/{s2}", sched(name="Hoi tai khoan", prompt="Có những tài khoản nào?", notify="always"), token=U)
        run(U, s2)
        m = mails()
        check(len(m) == 2 and m[1]["subject"] == "[Lịch hỏi trợ lý] Hoi tai khoan" and "Tìm được" in m[1]["body"], "mỗi lần chạy → gửi, kèm câu trả lời")

        # 4. Không gửi.
        call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi <dinh ky>", prompt=LAP, notify="none"), token=U)
        run(U, s1)
        check(len(mails()) == 2 and last_mail(s1) == "", "không gửi email")
        check(call("GET", "/assistant/status", token=U)["agent"]["pending"] == 2, "trạng thái: 2 đề xuất chờ")
        call("POST", f"/assistant/actions/{pend[0]['id']}/reject", token=U)
        check(call("GET", "/assistant/status", token=U)["agent"]["pending"] == 1, "từ chối → còn 1")

        # 5. Tài khoản chưa có email; đơn vị chưa bật thư.
        s3 = call("POST", "/assistant/schedules", sched(name="Cua B", prompt="Có những tài khoản nào?", notify="always"), token=Ub)["id"]
        run(Ub, s3)
        check(last_mail(s3) == "Không gửi thư: tài khoản chưa có email." and len(mails()) == 2, "chưa có email → ghi lý do, không gửi")
        call("PUT", "/mail/settings", dict(mail_on, enabled=False), token=A)
        run(U, s2)
        check(last_mail(s2).startswith("Không gửi thư: Chưa bật gửi thư") and len(mails()) == 2, f"đơn vị chưa bật thư → ghi lý do: {last_mail(s2)}")
        check(sql(f"select last_status from ai_schedules where id = {s2}") == "ok", "lỗi gửi thư không làm hỏng lần chạy")

        # 6. Quản trị không đổi cách gửi thư của người khác.
        e = call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi <dinh ky>", prompt=LAP, notify="always"), token=A, expect=403)
        check("chỉ tạm dừng" in e["message"], "quản trị không đổi cách gửi thư của người khác")
        print("TẤT CẢ OK")
    finally:
        srv.kill()
        smtp.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_schedules where company_id = {cid}; delete from ai_actions where company_id = {cid}; delete from mail_log where company_id = {cid}; "
                  f"delete from mail_settings where company_id = {cid}; "
                  f"delete from ai_providers where note = 't263'; delete from ai_agent_settings where company_id = {cid}; delete from ai_conversations where company_id = {cid}; "
                  f"delete from ai_usage where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {u}; delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'ai_agent_settings', 'role', 'company', 'mail_settings') "
                  f"or (entity = 'user' and detail like '%t263%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_agent_settings', 'ai_providers', "
                  f"'mail_settings') or company_id = {cid or 0})"))
    shutil.rmtree(MAILDIR, ignore_errors=True)
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"), sql("select count(*) from ai_actions"), sql("select count(*) from ai_schedules"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
