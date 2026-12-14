# Thử live: CRM — chiến dịch email / SMS và đồng ý nhận quảng cáo (232), theo Nghị định 91/2020/NĐ-CP. Đơn vị thử riêng T273 (xoá khi clean).
# Cần API chạy với App__PublicBaseUrl=http://localhost:5190 (liên kết từ chối) và CrmCampaign__Enabled=false (tác vụ nền không tranh lượt gửi với lệnh gửi tay). Tự chạy smtp_sink.py (cổng 2538, C:/temp/smtp273) và fake_sms.py (cổng 2561, C:/temp/sms273).
# Kiểm: cấu hình mặc định + quyền; ghi đồng ý (cách Đ11.2 + căn cứ); lập danh sách theo nguồn / nhóm; chỉ gửi người đã đồng ý, bỏ qua người từ chối / chưa đồng ý;
# nhãn [QC] đầu chủ đề / đầu SMS, thông tin người quảng cáo + phần từ chối cuối thư; giới hạn thư / 24 giờ; khung giờ SMS; tên định danh bắt buộc;
# liên kết từ chối (GET chỉ hiện nút, POST ghi + thư xác nhận không quảng cáo); xuất dữ liệu cá nhân; tác vụ nền. Chạy: python -I tests/live/t273.py run | clean.
import json, os, subprocess, sys, time, shutil, email, urllib.request, urllib.error
from email.header import decode_header, make_header
from datetime import date, datetime, timedelta
sys.stdout.reconfigure(encoding="utf-8")
HERE = os.path.dirname(os.path.abspath(__file__))
SMTP_DIR, SMTP_PORT, SMS_DIR, SMS_PORT = "C:/temp/smtp273", 2538, "C:/temp/sms273", 2561

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state273.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t273-script", "X-Company-Id": str(company or st.get("cid") or 1)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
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


def mails():
    out = []
    for fn in sorted(os.listdir(SMTP_DIR)):
        m = email.message_from_bytes(open(os.path.join(SMTP_DIR, fn), "rb").read())
        part = next((p for p in m.walk() if p.get_content_type() == "text/html"), m)
        out.append({"to": m["To"], "subject": str(make_header(decode_header(m["Subject"]))), "html": part.get_payload(decode=True).decode(part.get_content_charset() or "utf-8")})
    return out


def smss():
    return [json.load(open(os.path.join(SMS_DIR, f), encoding="utf-8"))["body"] for f in sorted(os.listdir(SMS_DIR))]


def run_send(tok):
    for _ in range(10):
        try:
            return call("POST", "/crm/marketing/campaigns/run", {}, token=tok, expect=200)["sent"]
        except SystemExit:
            raise
    return None


def settings(**kw):
    b = {"label": "[QC]", "sms_from_hour": 0, "sms_to_hour": 24, "max_sms_per_day": 3, "max_email_per_day": 3, "sender_name": "Cong ty Thu 273",
         "sender_phone": "0281234273", "sender_email": "mk@t273.vn", "sender_address": "273 Duong Thu, Ha Noi", "sender_website": None,
         "sms_optout_text": "Tu choi: soan TC gui 8x77", "legal_basis": None}
    b.update(kw)
    return b


def campaign(name, channel="email", **aud):
    a = {"contacts": True, "partners": False, "leads": False, "partner_group_id": None, "segment": None}
    a.update(aud)
    return {"code": None, "name": name, "channel": channel, "subject": "Uu dai thang 12" if channel == "email" else None,
            "body": "Kinh gui {ten} ({khach}): uu dai 10%." if channel == "email" else "Chao {ten}, uu dai 10% thang nay.", "audience": a}


def consent(addr, status="opt_in", method="form", ev="Phieu dang ky so 1", channel="email", **kw):
    return dict({"channel": channel, "address": addr, "status": status, "method": method, "evidence": ev}, **kw)


def rstat(cid):
    return {r["address"]: (r["status"], r["reason"] or "") for r in call("GET", f"/crm/marketing/campaigns/{cid}", token=BOSS)["recipients"]}


step = sys.argv[1]
if step == "run":
    for d in (SMTP_DIR, SMS_DIR):
        shutil.rmtree(d, ignore_errors=True); os.makedirs(d)
    procs = [subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "smtp_sink.py"), SMTP_DIR, str(SMTP_PORT)]),
             subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_sms.py"), SMS_DIR, str(SMS_PORT)])]
    try:
        time.sleep(0.8)
        A = login("admin", "Admin@123")
        st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
        save()
        cid = call("POST", "/companies", {"code": "T273", "name": "Don vi thu chien dich", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        g1 = call("POST", "/partner-groups", {"code": "G1", "name": "Khach lon"}, token=A)["id"]
        kh1 = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, "group_id": g1}, token=A)["id"]
        kh2 = call("POST", "/partners", {"code": "KH02", "name": "Cong ty Hai", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True,
                                         "email": "c@t273.vn"}, token=A)["id"]
        for name, em, mob in (("Anh An", "a@t273.vn", "0901000001"), ("Chi Binh", "b@t273.vn", "0901000002")):
            call("POST", "/crm/contacts", {"partner_id": kh1, "full_name": name, "title": None, "department": None, "phone": None, "mobile": mob, "email": em,
                                           "birthday": None, "decision_role": None, "is_primary": name == "Anh An", "is_active": True, "note": None}, token=A)
        base = ["crm.view", "crm.edit", "cat.view"]
        st["roles"] = [call("POST", "/roles", {"code": "T273S", "name": "Nhan vien 273", "permissions": base}, token=A)["id"],
                       call("POST", "/roles", {"code": "T273B", "name": "Truong phong 273", "permissions": base + ["crm.all"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u, r in (("t273s1", 0), ("t273boss", 1)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T273@pass1",
                                                       "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        S1, BOSS = login("t273s1", "T273@pass1"), login("t273boss", "T273@pass1")
        call("POST", "/crm/leads", {"code": None, "full_name": "Ong Dung", "title": None, "company_name": "Cong ty Bon", "tax_code": None, "phone": None, "email": "d@t273.vn",
                                    "address": None, "source": None, "interest": None, "expected_value": None, "owner_id": None, "note": None}, token=BOSS)

        # 1. Cấu hình.
        m = call("GET", "/crm/marketing/settings", token=S1)
        s = m["settings"]
        check((s["label"], s["sms_from_hour"], s["sms_to_hour"], s["max_sms_per_day"], s["max_email_per_day"]) == ("[QC]", 7, 22, 3, 3) and "91/2020" in s["legal_basis"]
              and m["public_url_set"] and len(m["problems"]["email"]) == 1 and len(m["problems"]["sms"]) == 2, f"mặc định NĐ 91/2020: {m['problems']}")
        call("PUT", "/crm/marketing/settings", settings(), token=BOSS, expect=403)
        call("PUT", "/crm/marketing/settings", settings(label="[ADV]"), token=A, expect=400)
        call("PUT", "/crm/marketing/settings", settings(), token=A)

        # 2. Đồng ý.
        e = call("POST", "/crm/marketing/consents", consent("a@t273.vn", ev=" "), token=S1, expect=400)
        check("căn cứ" in e["message"].lower(), "đồng ý phải có căn cứ (Đ11.4)")
        call("POST", "/crm/marketing/consents", consent("a@t273.vn", method="link"), token=S1, expect=400)
        call("POST", "/crm/marketing/consents", consent(" A@T273.vn "), token=S1)
        call("POST", "/crm/marketing/consents", consent("c@t273.vn", status="opt_out", method="phone", ev=None), token=S1)
        call("POST", "/crm/marketing/consents", consent("+84 901 000 001", method="hotline", ev="Cuoc goi 10:05", channel="sms"), token=S1)
        cs = {(c["channel"], c["address"]): c["status"] for c in call("GET", "/crm/marketing/consents", token=S1)}
        check(cs == {("email", "a@t273.vn"): "opt_in", ("email", "c@t273.vn"): "opt_out", ("sms", "0901000001"): "opt_in"}, f"đồng ý chuẩn hoá địa chỉ: {cs}")

        # 3. Chiến dịch email theo nhóm G1.
        call("POST", "/crm/marketing/campaigns", campaign("X"), token=S1, expect=403)
        c1 = call("POST", "/crm/marketing/campaigns", campaign("Thang 12 G1", partners=True, leads=True, partner_group_id=g1), token=BOSS)["id"]
        p = call("POST", f"/crm/marketing/campaigns/{c1}/prepare", {}, token=BOSS)
        check(p == {"total": 2, "opt_in": 1, "opt_out": 0, "no_consent": 1, "invalid": 0}, f"danh sách nhóm G1 (không gồm lead khi lọc): {p}")
        e = call("POST", f"/crm/marketing/campaigns/{c1}/start", {}, token=BOSS, expect=400)
        check("gửi thư" in e["message"], f"chưa cấu hình thư → không gửi: {e['message'][:80]}")
        call("PUT", "/mail/settings", {"enabled": True, "host": "localhost", "port": SMTP_PORT, "use_tls": False, "username": None, "password_env": None,
                                       "from_address": "erp@t273.vn", "from_name": "ERP 273", "remind_overdue": False, "remind_debt": False, "notify_recurring": False,
                                       "todo_digest": False, "remind_advance": False, "remind_other": False, "remind_prepay": False}, token=A)
        call("POST", f"/crm/marketing/campaigns/{c1}/start", {}, token=BOSS)
        call("PUT", f"/crm/marketing/campaigns/{c1}", campaign("Sua"), token=BOSS, expect=400)
        check(run_send(BOSS) == 1, "gửi 1 thư (người đã đồng ý)")
        r = rstat(c1)
        check(r["a@t273.vn"][0] == "sent" and r["b@t273.vn"][0] == "skipped" and "Đ11" in r["b@t273.vn"][1], f"chưa đồng ý → bỏ qua: {r}")
        check(call("GET", f"/crm/marketing/campaigns/{c1}", token=BOSS)["campaign"]["status"] == "done", "hết người chờ → xong")
        mm = mails()
        html = mm[0]["html"]
        check(len(mm) == 1 and mm[0]["subject"] == "[QC] Uu dai thang 12" and "Kinh gui Anh An (Cong ty Mot)" in html, f"nhãn [QC] đầu chủ đề, cá nhân hoá: {mm[0]['subject']}")
        check(html.index("Người quảng cáo:") < html.index("quyền từ chối nhận tất cả") and "0281234273" in html and "mk@t273.vn" in html
              and "/api/public/unsubscribe/" in html, "thông tin người quảng cáo liền trước phần từ chối, đủ 3 cách từ chối")
        link = html.split('href="')[1].split('"')[0]

        # 4. Giới hạn thư / 24 giờ, người từ chối, lead.
        call("PUT", "/crm/marketing/settings", settings(max_email_per_day=1), token=A)
        c2 = call("POST", "/crm/marketing/campaigns", campaign("Tat ca", partners=True, leads=True), token=BOSS)["id"]
        p = call("POST", f"/crm/marketing/campaigns/{c2}/prepare", {}, token=BOSS)
        check(p["total"] == 4 and p["opt_out"] == 1, f"danh sách đủ nguồn: {p}")
        call("POST", f"/crm/marketing/campaigns/{c2}/start", {}, token=BOSS)
        check(run_send(BOSS) == 0, "a@ đã đủ 1 thư / 24 giờ → chờ")
        r = rstat(c2)
        check(r["a@t273.vn"][0] == "pending" and r["c@t273.vn"][0] == "skipped" and "từ chối" in r["c@t273.vn"][1] and r["d@t273.vn"][0] == "skipped", f"giới hạn / từ chối: {r}")
        call("PUT", "/crm/marketing/settings", settings(), token=A)
        check(run_send(BOSS) == 1 and call("GET", f"/crm/marketing/campaigns/{c2}", token=BOSS)["campaign"]["status"] == "done", "nâng giới hạn → gửi nốt")

        # 5. Từ chối qua liên kết.
        page = urllib.request.urlopen(link).read().decode("utf-8")
        check("Từ chối nhận thư quảng cáo" in page and "<form" in page and sql(f"select status from crm_consents where company_id = {cid} and address = 'a@t273.vn'") == "opt_in",
              "GET liên kết: chỉ hiện nút, chưa ghi")
        n_before = len(mails())
        page = urllib.request.urlopen(urllib.request.Request(link, data=b"", method="POST")).read().decode("utf-8")
        check("Đã nhận yêu cầu từ chối" in page and sql(f"select status || '|' || method from crm_consents where company_id = {cid} and address = 'a@t273.vn'") == "opt_out|link",
              "POST liên kết: ghi từ chối ngay")
        conf = mails()[n_before:]
        check(len(conf) == 1 and conf[0]["to"] == "a@t273.vn" and conf[0]["subject"].startswith("Xác nhận") and "[QC]" not in conf[0]["subject"], "thư xác nhận từ chối không quảng cáo")
        hist = call("GET", "/crm/marketing/consents/history?channel=email&address=a@t273.vn", token=S1)
        check([h["status"] for h in hist] == ["opt_out", "opt_in"] and hist[0]["source"] == "unsubscribe", "lịch sử đăng ký / từ chối")
        try:
            urllib.request.urlopen(link.rsplit("/", 1)[0] + "/00000000-0000-0000-0000-000000000000")
            check(False, "token sai → 404")
        except urllib.error.HTTPError as ex:
            check(ex.code == 404, "token sai → 404")
        c3 = call("POST", "/crm/marketing/campaigns", campaign("Sau tu choi"), token=BOSS)["id"]
        call("POST", f"/crm/marketing/campaigns/{c3}/prepare", {}, token=BOSS)
        call("POST", f"/crm/marketing/campaigns/{c3}/start", {}, token=BOSS)
        check(run_send(BOSS) == 0 and "từ chối" in rstat(c3)["a@t273.vn"][1], "đã từ chối → không gửi nữa")

        # 6. SMS: tên định danh bắt buộc, khung giờ, nhãn đầu tin + hướng dẫn từ chối cuối tin.
        c4 = call("POST", "/crm/marketing/campaigns", campaign("SMS thang 12", channel="sms"), token=BOSS)["id"]
        p = call("POST", f"/crm/marketing/campaigns/{c4}/prepare", {}, token=BOSS)
        check(p["total"] == 2 and p["opt_in"] == 1, f"danh sách SMS: {p}")
        e = call("POST", f"/crm/marketing/campaigns/{c4}/start", {}, token=BOSS, expect=400)
        check("tên định danh" in e["message"] and "Chưa bật kênh SMS" in e["message"], f"SMS chưa cấu hình: {e['message'][:90]}")
        sms_base = {"enabled": True, "provider": "http", "endpoint": f"http://localhost:{SMS_PORT}/sms", "token_env": None, "auth_header": "Authorization", "auth_scheme": "Bearer",
                    "sender": None, "phone_format": "84", "body_template": None, "zns_debt_template": None, "send_from_hour": 0, "send_to_hour": 24, "daily_limit": 50,
                    "remind_debt": False, "remind_debt_days": 7, "debt_text": None}
        call("PUT", "/sms/settings", sms_base, token=A)
        e = call("POST", f"/crm/marketing/campaigns/{c4}/start", {}, token=BOSS, expect=400)
        check("Đ13.8" in e["message"], "không có tên định danh → không gửi (Đ13.8)")
        call("PUT", "/sms/settings", dict(sms_base, sender="T273BRAND"), token=A)
        h = (datetime.utcnow() + timedelta(hours=7)).hour
        win = (0, h) if h >= 1 else (1, 2)
        call("PUT", "/crm/marketing/settings", settings(sms_from_hour=win[0], sms_to_hour=win[1]), token=A)
        call("POST", f"/crm/marketing/campaigns/{c4}/start", {}, token=BOSS)
        check(run_send(BOSS) == 0 and smss() == [] and rstat(c4)["0901000001"][0] == "pending", "ngoài khung giờ SMS → chờ")
        call("PUT", "/crm/marketing/settings", settings(), token=A)
        check(run_send(BOSS) == 1, "trong khung giờ → gửi")
        sm = smss()
        check(len(sm) == 1 and sm[0]["to"] == "84901000001" and sm[0]["from"] == "T273BRAND"
              and sm[0]["text"] == "[QC] Chao Anh An, uu dai 10% thang nay. Tu choi: soan TC gui 8x77", f"SMS: nhãn đầu, từ chối cuối, tên định danh: {sm}")
        check(rstat(c4)["0901000002"][0] == "skipped", "SMS chưa đồng ý → bỏ qua")

        # 7. Tạm dừng / huỷ.
        c5 = call("POST", "/crm/marketing/campaigns", campaign("Huy"), token=BOSS)["id"]
        call("POST", f"/crm/marketing/campaigns/{c5}/pause", {}, token=BOSS, expect=400)
        call("POST", f"/crm/marketing/campaigns/{c5}/cancel", {}, token=BOSS)
        call("POST", f"/crm/marketing/campaigns/{c5}/start", {}, token=BOSS, expect=400)

        # 8. Dữ liệu cá nhân, nhật ký, tác vụ nền.
        ex = call("GET", f"/pdp/subjects/partner/{kh1}/export", token=A)
        got = {(c["channel"], c["address"]): c["status"] for c in ex["crm_consents"]}
        check(got == {("email", "a@t273.vn"): "opt_out"} or got.get(("email", "a@t273.vn")) == "opt_out", f"xuất dữ liệu cá nhân có đồng ý / từ chối: {got}")
        check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name in ('crm_campaigns', 'crm_consents', 'crm_marketing_settings')") != "0", "nhật ký thay đổi")
        check(any(j["key"] == "crm-campaigns" for j in call("GET", "/admin/ops/status", token=A, company=1)["jobs"]), "tác vụ nền crm-campaigns")
        print("TẤT CẢ OK")
    finally:
        for pr in procs:
            pr.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_campaigns where company_id = {cid}; delete from crm_consent_events where company_id = {cid}; delete from crm_consents where company_id = {cid}; "
                  f"delete from crm_marketing_settings where company_id = {cid}; delete from mail_log where company_id = {cid}; delete from mail_settings where company_id = {cid}; "
                  f"delete from sms_log where company_id = {cid}; delete from sms_settings where company_id = {cid}; delete from crm_activities where company_id = {cid}; "
                  f"delete from crm_leads where company_id = {cid}; delete from crm_contacts where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; "
                  f"delete from pdp_requests where company_id = {cid}; delete from partners where company_id = {cid}; delete from partner_groups where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company', 'pdp_subject') or (entity = 'user' and detail like '%t273%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'crm_pipelines', 'crm_stages') "
                  f"or company_id = {cid or 0})"))
    for d in (SMTP_DIR, SMS_DIR):
        shutil.rmtree(d, ignore_errors=True)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_campaigns"), sql("select count(*) from mail_settings"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
