# Thử live: đăng nhập LDAP / Active Directory (189) — cấu hình + kiểm tra nhập, mật khẩu bind mã hoá (không trả ra), kiểm tra kết nối / tìm thử,
# đăng nhập bằng mật khẩu công ty (phiên 'ldap', không bắt đổi mật khẩu ERP, không nhắc hết hạn), mật khẩu ERP không dùng được cho người có trên thư mục,
# chưa có tài khoản ERP / vô hiệu trên AD / khoá ERP (không gửi mật khẩu lên AD), thoát ký tự bộ lọc, 2 lớp sau LDAP, máy chủ sập (quản trị vẫn vào,
# dự phòng mật khẩu ERP), đồng bộ (khoá tài khoản vô hiệu trên AD), khớp theo email. Tự chạy máy chủ LDAP giả (tests/live/fake_ldap.py) cổng 3899.
# Chạy: python -I tests/live/t233.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state233.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT = 3899
DIRF = os.path.join(HERE, "fake_ldap_233.json")
LOG = os.path.join(HERE, "fake_ldap_233.jsonl")
BASE = "dc=lotus,dc=test"
SVC = "cn=svc-erp,ou=service," + BASE
DEFAULT_MFA = {"mode": "off", "role_ids": [], "admins": True, "allow_totp": True, "allow_email": True, "trusted_days": 30, "mail_company_id": None}
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None):
    headers = {"User-Agent": "t233-script", "X-Company-Id": "1"}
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:220] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p, expect=200):
    return call("POST", "/auth/login", {"username": u, "password": p}, expect=expect)


def flog():
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()] if os.path.exists(LOG) else []


def entry(cn, sam, mail, uac=512, pw="Ad@pass1"):
    return {"dn": f"cn={cn},ou=staff,{BASE}", "password": pw,
            "attrs": {"objectClass": ["top", "person", "user"], "cn": cn, "displayName": cn.title(), "sAMAccountName": sam, "mail": mail, "userAccountControl": str(uac)}}


def write_dir(disable_a=False):
    json.dump({"base": BASE, "service": {"dn": SVC, "password": "Svc@pass1"}, "entries": [
        entry("t233a", "t233a", "t233a@lotus.test", 514 if disable_a else 512),
        entry("nguyen m", "nguyen.m", "t233m@lotus.test"),
        entry("t233x", "t233x", "t233x@lotus.test"),
        entry("t233d", "t233d", "t233d@lotus.test", 514),
    ]}, open(DIRF, "w", encoding="utf-8"), ensure_ascii=False)


def cfg(**kw):
    return dict({"enabled": True, "host": "127.0.0.1", "port": PORT, "use_ssl": False, "bind_dn": SVC, "bind_password": None, "clear_bind_password": False,
                 "base_dn": BASE, "user_filter": None, "username_attr": None, "email_attr": None, "match_by": "username", "allow_local_fallback": False}, **kw)


def reset_ldap():
    sql("update ldap_settings set enabled = false, host = null, port = 389, use_ssl = false, bind_dn = null, bind_password_enc = null, base_dn = null, "
        "user_filter = null, username_attr = null, email_attr = null, match_by = 'username', allow_local_fallback = false, updated_at = null, updated_by = null, "
        "last_sync_at = null where id = 1")


step = sys.argv[1]
if step == "run":
    for f in (LOG,):
        if os.path.exists(f):
            os.remove(f)
    write_dir()
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ldap.py"), str(PORT), DIRF, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")["token"]
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log"))
        st["fail_from"] = int(sql("select coalesce(max(id), 0) from login_failures")); save()
        g = call("GET", "/admin/login-security/ldap", token=A)
        check(not g["enabled"] and g["host"] is None and g["defaults"]["user_filter"] == "(&(objectClass=user)(sAMAccountName={0}))", "mặc định tắt")
        st["role"] = call("POST", "/roles", {"code": "T233R", "name": "Thu LDAP 233", "permissions": ["voucher.view"]}, token=A)["id"]; save()
        users = {}
        for name, mail, must in (("t233a", "t233a@lotus.test", True), ("t233m", "t233m@lotus.test", False), ("t233d", "t233d@lotus.test", False)):
            users[name] = call("POST", "/users", {"must_change_password": must, "username": name, "full_name": name, "email": mail, "password": "Erp@pass1",
                                                  "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = list(users.values()); save()

        # 1. Kiểm tra nhập.
        call("PUT", "/admin/login-security/ldap", cfg(host=None), token=A, expect=400)
        call("PUT", "/admin/login-security/ldap", cfg(host="ldap://dc1.lotus.test"), token=A, expect=400)
        call("PUT", "/admin/login-security/ldap", cfg(user_filter="(sAMAccountName=x)"), token=A, expect=400)
        call("PUT", "/admin/login-security/ldap", cfg(user_filter="(&(uid={0})"), token=A, expect=400)
        call("PUT", "/admin/login-security/ldap", cfg(username_attr="bad attr"), token=A, expect=400)
        call("PUT", "/admin/login-security/ldap", cfg(match_by="phone"), token=A, expect=400)
        call("PUT", "/admin/login-security/ldap", cfg(port=70000), token=A, expect=400)

        # 2. Lưu (mật khẩu bind mã hoá, không trả ra), kiểm tra kết nối.
        call("PUT", "/admin/login-security/ldap", cfg(bind_password="Sai@pass"), token=A)
        r = call("POST", "/admin/login-security/ldap/test", {"username": None}, token=A)
        check(not r["ok"] and "Invalid Credentials" in r["message"], f"sai mật khẩu bind: {r['message']}")
        call("PUT", "/admin/login-security/ldap", cfg(bind_password="Svc@pass1"), token=A)
        enc = sql("select bind_password_enc from ldap_settings")
        check(enc and "Svc@pass1" not in enc, "mật khẩu bind đã mã hoá")
        g = call("GET", "/admin/login-security/ldap", token=A)
        check(g["enabled"] and g["has_bind_password"] and "bind_password" not in g and "bind_password_enc" not in g, "không trả mật khẩu bind")
        call("PUT", "/admin/login-security/ldap", cfg(), token=A)   # để trống = giữ mật khẩu cũ
        r = call("POST", "/admin/login-security/ldap/test", {"username": None}, token=A)
        check(r["ok"] and "tài khoản dịch vụ" in r["message"], f"kết nối: {r['message']}")
        r = call("POST", "/admin/login-security/ldap/test", {"username": "t233a"}, token=A)
        check(r["ok"] and r["user"]["erp_user"] == "t233a" and r["user"]["dn"].startswith("cn=t233a"), f"tìm thử: {r['message']}")
        r = call("POST", "/admin/login-security/ldap/test", {"username": "t233x"}, token=A)
        check(r["user"]["erp_user"] is None and "chưa khớp" in r["message"], "tìm thử: chưa có tài khoản ERP")

        # 3. Đăng nhập bằng mật khẩu công ty.
        n0 = len(flog())
        r = login("t233a", "Ad@pass1")
        check("token" in r and r["user"]["username"] == "t233a", "đăng nhập LDAP (dù tài khoản ERP đang bắt đổi mật khẩu)")
        check(sql(f"select method from login_sessions where user_id = {users['t233a']} order by id desc limit 1") == "ldap", "phiên ghi 'ldap'")
        binds = [l for l in flog()[n0:] if l["op"] == "bind"]
        check([b["dn"] for b in binds] == [SVC, "cn=t233a,ou=staff," + BASE] and all(b["ok"] for b in binds), "bind dịch vụ rồi bind người dùng")
        pw = call("GET", "/auth/me/password", token=r["token"])
        check(pw["external"] == "ldap" and pw["status"] == "ok" and pw["message"] is None, "không nhắc đổi mật khẩu ERP")
        r = login("t233a", "Erp@pass1", expect=401)                        # người có trên thư mục: mật khẩu ERP không dùng được
        check(sql(f"select failed_count from users where id = {users['t233a']}") == "1", "sai mật khẩu LDAP cộng đếm sai của tài khoản ERP")
        login("t233a", "Ad@pass1")
        check(sql(f"select failed_count from users where id = {users['t233a']}") == "0", "đăng nhập đúng: xoá đếm sai")
        r = login("t233x", "Ad@pass1", expect=403)
        check("chưa có tài khoản ERP" in r["message"], "có trên thư mục, chưa có tài khoản ERP")
        r = login("t233d", "Ad@pass1", expect=403)
        check("vô hiệu" in r["message"], "vô hiệu trên AD")
        login("t233x", "sai", expect=401)
        reasons = sql(f"select string_agg(reason, ',' order by id) from login_failures where id > {st['fail_from']}")
        check(reasons == "password,ldap_unlinked,ldap_disabled,password", f"đăng nhập sai ghi lý do: {reasons}")
        A = login("admin", "Admin@123")["token"]                            # không có trên thư mục → mật khẩu ERP (một phiên: dùng token mới)

        # 4. Khoá ERP: không gửi mật khẩu lên AD.
        sql(f"update users set locked_at = now(), locked_until = now() + interval '30 minutes', failed_count = 5 where id = {users['t233a']}")
        n0 = len(flog())
        login("t233a", "Ad@pass1", expect=423)
        check(all(l["dn"] != "cn=t233a,ou=staff," + BASE for l in flog()[n0:] if l["op"] == "bind"), "tài khoản đang khoá: không bind mật khẩu người dùng lên AD")
        sql(f"update users set locked_at = null, locked_until = null, failed_count = 0 where id = {users['t233a']}")

        # 5. Thoát ký tự bộ lọc.
        n0 = len(flog())
        login("*", "x", expect=401)
        login("a)(sAMAccountName=*", "x", expect=401)
        fl = [l["filter"] for l in flog()[n0:] if l["op"] == "search"]
        check(fl == ["(&(objectClass=user)(sAMAccountName=\\2a))", "(&(objectClass=user)(sAMAccountName=a\\29\\28samaccountname=\\2a))"], f"bộ lọc đã thoát: {fl}")

        # 6. 2 lớp sau LDAP (theo chính sách ERP): vai trò bắt buộc, chưa cài → thử thách, nhớ bước 1 là ldap.
        call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="roles", role_ids=[st["role"]], allow_email=False), token=A)
        r = login("t233a", "Ad@pass1")
        check("mfa" in r and r["mfa"]["can_enroll"], "LDAP xong vẫn phải qua 2 lớp ERP")
        check(sql(f"select first_factor from mfa_challenges where user_id = {users['t233a']} order by id desc limit 1") == "ldap", "thử thách nhớ bước 1 = ldap")
        call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)

        # 7. Máy chủ sập.
        call("PUT", "/admin/login-security/ldap", cfg(port=3898), token=A)
        r = login("t233a", "Ad@pass1", expect=503)
        check("không phản hồi" in r["message"], "sập, không dự phòng: báo lỗi")
        A = login("admin", "Admin@123")["token"]                            # quản trị vẫn vào (lối thoát khẩn cấp)
        call("PUT", "/admin/login-security/ldap", cfg(port=3898, allow_local_fallback=True), token=A)
        r = login("t233m", "Erp@pass1")                                     # dự phòng: mật khẩu ERP
        check("token" in r, "sập, có dự phòng: dùng mật khẩu ERP")

        # 8. Đồng bộ.
        call("PUT", "/admin/login-security/ldap", cfg(), token=A)
        r = call("POST", "/admin/login-security/ldap/sync", token=A)
        check(r["total"] == 4 and r["linked"] == 2 and r["to_lock"] == 1 and r["locked"] == 0, f"đồng bộ thử: {r['total']} người, khớp {r['linked']}, cần khoá {r['to_lock']}")
        check(sql(f"select is_active from users where id = {users['t233d']}") == "t", "đồng bộ thử không đổi gì")
        r = call("POST", "/admin/login-security/ldap/sync?apply=true", token=A)
        check(r["locked"] == 1 and sql(f"select is_active from users where id = {users['t233d']}") == "f", "áp dụng: khoá tài khoản vô hiệu trên AD")
        check(sql("select last_sync_at is not null from ldap_settings") == "t", "ghi lần đồng bộ")

        # 9. Khớp theo email (tên trên AD khác tên ERP).
        call("PUT", "/admin/login-security/ldap", cfg(match_by="email"), token=A)
        r = login("nguyen.m", "Ad@pass1")
        check(r["user"]["username"] == "t233m", "khớp theo email: nguyen.m → t233m")

        # 10. Tắt LDAP: về mật khẩu ERP.
        call("PUT", "/admin/login-security/ldap", cfg(enabled=False), token=A)
        login("t233a", "Ad@pass1", expect=401)
        r = login("t233a", "Erp@pass1")
        check("change" in json.dumps(r) or "token" in r, "tắt LDAP: dùng mật khẩu ERP (và bị bắt đổi như cũ)")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ldap_settings'") == "9", "nhật ký kiểm toán (8 lần sửa + 1 đồng bộ)")
        print("TẤT CẢ OK")
    finally:
        srv.terminate()
elif step == "clean":
    A = login("admin", "Admin@123")["token"]
    call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)
    reset_ldap()
    for uid in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {uid}; delete from login_failures where user_id = {uid}; delete from mfa_challenges where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ldap_settings', 'login_policy', 'mfa_policy')"))
    if "fail_from" in st:
        print(sql(f"delete from login_failures where id > {st['fail_from']}"))
    for f in (LOG, DIRF):
        if os.path.exists(f):
            os.remove(f)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select enabled from ldap_settings"), sql("select mfa_mode from login_policy"))
    if os.path.exists(SP):
        os.remove(SP)
