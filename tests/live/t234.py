# Thử live: đăng nhập một lần SSO OpenID Connect (190) — cấu hình + kiểm nhập (tenant chung, http ngoài máy, Google không tên miền, bật thiếu secret),
# client secret mã hoá (không trả ra), kiểm tra cấu hình OpenID, luồng code + PKCE với nhà cung cấp giả (tests/live/fake_oidc.py cổng 3901):
# phiên 'sso', không hỏi 2 lớp ERP, không bắt đổi mật khẩu, gắn sub ở lần đầu (đổi email ERP vẫn vào; sub khác cùng email bị từ chối; gỡ gắn → gắn lại),
# không khớp / tên miền ngoài danh sách, id_token sai chữ ký / audience / issuer / hết hạn / nonce, thiếu cookie gắn trình duyệt, state bị sửa, người dùng huỷ,
# nhà cung cấp từ chối đổi mã, mã dùng một lần (dùng lại / khác IP), tài khoản ngừng / đang khoá, giới hạn IP, khớp theo phần trước @, tắt nhà cung cấp.
# Chạy: python -I tests/live/t234.py run | clean.
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state234.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT = 3901
CTRL = os.path.join(HERE, "fake_oidc_234.json")
LOG = os.path.join(HERE, "fake_oidc_234.jsonl")
ISS = f"http://127.0.0.1:{PORT}"
CLIENT, SECRET = "t234-client", "T234-secret-xyz"
DEFAULT_MFA = {"mode": "off", "role_ids": [], "admins": True, "allow_totp": True, "allow_email": True, "trusted_days": 30, "mail_company_id": None}
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, xff=None):
    headers = {"User-Agent": "t234-script", "X-Company-Id": "1"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if xff:
        headers["X-Forwarded-For"] = xff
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


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k):
        return None


OPENER = urllib.request.build_opener(NoRedirect)


def get_redirect(url, headers=None):
    req = urllib.request.Request(url, headers=dict({"User-Agent": "t234-browser"}, **(headers or {})))
    try:
        with OPENER.open(req) as r:
            return r.status, r.headers
    except urllib.error.HTTPError as e:
        return e.code, e.headers


def write_ctrl(claims, mode=None):
    json.dump({"client_id": CLIENT, "client_secret": SECRET, "claims": claims, "mode": mode}, open(CTRL, "w", encoding="utf-8"), ensure_ascii=False)


def flog():
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()] if os.path.exists(LOG) else []


def ticket_of(loc):
    check(loc is not None and "/#/sso?ticket=" in loc, f"quay về trang web kèm mã: {(loc or '')[:80]}")
    return loc.split("ticket=", 1)[1]


def sso(pid, claims, mode=None, xff=None, xff_callback="same", drop_cookie=False, tamper_state=False):
    """Chạy luồng trình duyệt: start → authorize (giả) → callback. Trả mã dùng một lần."""
    write_ctrl(claims, mode)
    h = {"X-Forwarded-For": xff} if xff else {}
    code, hd = get_redirect(f"{B}/auth/sso/{pid}/start", h)
    check(code == 302, f"start → 302 ({code})")
    loc = hd["Location"]
    if "/#/sso?" in loc:
        return ticket_of(loc)
    check(loc.startswith(ISS + "/authorize?"), "chuyển sang nhà cung cấp")
    cookie = hd.get("Set-Cookie", "")
    check("erp_sso=" in cookie and "httponly" in cookie.lower() and "path=/api/auth/sso" in cookie.lower(), "cookie gắn trình duyệt HttpOnly, path /api/auth/sso")
    cookie = cookie.split(";", 1)[0]
    code, hd = get_redirect(loc)
    check(code == 302, "nhà cung cấp trả về")
    cb = hd["Location"]
    check(cb.startswith("http://localhost:5190/api/auth/sso/callback?"), f"redirect_uri đúng: {cb[:60]}")
    if tamper_state:
        u = urllib.parse.urlparse(cb)
        q = dict(urllib.parse.parse_qsl(u.query))
        q["state"] = q["state"][:-4] + ("AAAA" if not q["state"].endswith("AAAA") else "BBBB")
        cb = cb.split("?", 1)[0] + "?" + urllib.parse.urlencode(q)
    h2 = {} if drop_cookie else {"Cookie": cookie}
    x2 = xff if xff_callback == "same" else xff_callback
    if x2:
        h2["X-Forwarded-For"] = x2
    code, hd = get_redirect(cb, h2)
    check(code == 302, "callback → 302")
    check("erp_sso=;" in (hd.get("Set-Cookie") or "") or "expires=Thu, 01 Jan 1970" in (hd.get("Set-Cookie") or ""), "xoá cookie gắn trình duyệt")
    return ticket_of(hd["Location"])


def complete(ticket, expect=200, xff=None):
    return call("POST", "/auth/sso/complete", {"ticket": ticket}, expect=expect, xff=xff)


def fails(reason):
    return int(sql(f"select count(*) from login_failures where id > {st['fail_from']} and reason = '{reason}'"))


def prov(**kw):
    return dict({"kind": "oidc", "name": "Đăng nhập công ty", "tenant": None, "authority": ISS, "client_id": CLIENT, "client_secret": None, "scopes": None,
                 "allowed_domains": "lotus.test", "match_by": "email", "enabled": True, "sort_order": 0}, **kw)


step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    write_ctrl({})
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_oidc.py"), str(PORT), CTRL, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")["token"]
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log"))
        st["fail_from"] = int(sql("select coalesce(max(id), 0) from login_failures")); save()
        st["role"] = call("POST", "/roles", {"code": "T234R", "name": "Thu SSO 234", "permissions": ["voucher.view"]}, token=A)["id"]; save()
        users = {}
        for name, mail, must in (("t234a", "t234a@lotus.test", True), ("t234b", "t234b@lotus.test", False), ("t234u", None, False)):
            users[name] = call("POST", "/users", {"must_change_password": must, "username": name, "full_name": name, "email": mail, "password": "Erp@pass1",
                                                  "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = list(users.values()); save()

        # 1. Kiểm tra nhập.
        g = call("GET", "/admin/login-security/sso", token=A)
        check(g["providers"] == [] and g["redirect_uri"] == "http://localhost:5190/api/auth/sso/callback" and len(g["kinds"]) == 4, "chưa có nhà cung cấp, hiện Redirect URI")
        call("POST", "/admin/login-security/sso", prov(kind="microsoft", authority=None, tenant="common", client_secret="x"), token=A, expect=400)
        call("POST", "/admin/login-security/sso", prov(kind="microsoft", authority=None, tenant="", client_secret="x"), token=A, expect=400)
        call("POST", "/admin/login-security/sso", prov(authority="http://idp.example.com", client_secret="x"), token=A, expect=400)
        call("POST", "/admin/login-security/sso", prov(kind="google", authority=None, allowed_domains="", client_secret="x"), token=A, expect=400)
        call("POST", "/admin/login-security/sso", prov(client_secret=None), token=A, expect=400)
        call("POST", "/admin/login-security/sso", prov(client_secret="x", match_by="sdt"), token=A, expect=400)
        call("POST", "/admin/login-security/sso", prov(client_secret="x", allowed_domains="lotus"), token=A, expect=400)
        check(sql("select count(*) from sso_providers") == "0", "không lưu cấu hình sai")

        # 2. Tạo nhà cung cấp, secret mã hoá.
        pid = call("POST", "/admin/login-security/sso", prov(client_secret=SECRET, allowed_domains="@Lotus.test; lotus.test"), token=A)["id"]
        st["pid"] = pid; save()
        g = call("GET", "/admin/login-security/sso", token=A)
        p = g["providers"][0]
        check(p["has_secret"] and "client_secret" not in p and "client_secret_enc" not in p and p["allowed_domains"] == "lotus.test", "không trả secret, chuẩn hoá tên miền")
        enc = sql(f"select client_secret_enc from sso_providers where id = {pid}")
        check(enc and SECRET not in enc, "client secret lưu mã hoá")
        # Sửa không nhập secret → giữ secret cũ.
        call("PUT", f"/admin/login-security/sso/{pid}", prov(name="Lotus ID"), token=A)
        check(sql(f"select client_secret_enc from sso_providers where id = {pid}") == enc, "để trống secret = giữ")
        t = call("POST", f"/admin/login-security/sso/{pid}/test", token=A)
        check(t["ok"] and t["issuer"] == ISS, f"kiểm tra cấu hình OpenID: {t['message']}")
        pub = call("GET", "/auth/sso/providers")
        check(pub == [{"id": pid, "kind": "oidc", "name": "Lotus ID"}], "trang đăng nhập thấy nút (không lộ cấu hình)")

        # 3. Đăng nhập SSO: 2 lớp bắt buộc cho vai trò + phải đổi mật khẩu → vẫn vào thẳng, phiên 'sso'.
        call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="roles", role_ids=[st["role"]], allow_email=False), token=A)
        r = complete(sso(pid, {"sub": "sub-a", "email": "T234a@Lotus.test", "email_verified": True}))
        check("token" in r and r["user"]["username"] == "t234a", "đăng nhập SSO → phiên (không hỏi 2 lớp, không bắt đổi mật khẩu)")
        tokA = r["token"]
        call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)   # chính sách trên cũng bắt quản trị qua 2 lớp — trả về mặc định
        check(sql(f"select method from login_sessions where user_id = {users['t234a']} order by id desc limit 1") == "sso", "phiên ghi phương thức sso")
        au = [x for x in flog() if x["op"] == "authorize"][-1]["q"]
        tk = [x for x in flog() if x["op"] == "token"][-1]["form"]
        check(au["code_challenge_method"] == "S256" and au["scope"] == "openid email profile" and au["prompt"] == "select_account" and au["client_id"] == CLIENT,
              "authorize: PKCE S256, scope mặc định")
        check(tk["grant_type"] == "authorization_code" and tk["client_secret"] == "***" and len(tk["code_verifier"]) >= 43, "đổi mã có client secret + code_verifier")
        check(sql(f"select subject || '|' || email from sso_links where provider_id = {pid} and user_id = {users['t234a']}") == "sub-a|t234a@lotus.test", "gắn sub lần đầu")
        me = call("GET", "/auth/me/password", token=tokA)
        check(me["external"] == "sso" and me["status"] == "ok", "phiên SSO không nhắc mật khẩu ERP")
        check(sql(f"select last_login_at is not null from sso_providers where id = {pid}") == "t", "ghi lần đăng nhập cuối")

        # 4. Đổi email ERP → vẫn vào theo sub; sub khác cùng email → từ chối; gỡ gắn → gắn lại sub mới.
        sql(f"update users set email = 't234a-new@lotus.test' where id = {users['t234a']}")
        r = complete(sso(pid, {"sub": "sub-a", "email": "t234a@lotus.test", "email_verified": True}))
        check(r["user"]["username"] == "t234a", "đã gắn: nhận theo sub, không theo email")
        sql(f"update users set email = 't234a@lotus.test' where id = {users['t234a']}")
        n0 = fails("sso_unlinked")
        r = complete(sso(pid, {"sub": "sub-z", "email": "t234a@lotus.test", "email_verified": True}), expect=403)
        check("đã gắn với một tài khoản Lotus ID khác" in r["message"] and fails("sso_unlinked") == n0 + 1, "sub khác cùng email bị từ chối, ghi đăng nhập sai")
        links = call("GET", "/admin/login-security/sso/links", token=A)
        check(any(l["username"] == "t234a" and l["email"] == "t234a@lotus.test" for l in links), "danh sách liên kết")
        call("DELETE", f"/admin/login-security/sso/links/{pid}/{users['t234a']}", token=A)
        r = complete(sso(pid, {"sub": "sub-z", "email": "t234a@lotus.test", "email_verified": True}))
        check(r["user"]["username"] == "t234a" and sql(f"select subject from sso_links where user_id = {users['t234a']}") == "sub-z", "gỡ gắn → gắn lại sub mới")

        # 5. Không khớp / tên miền / email chưa xác minh.
        r = complete(sso(pid, {"sub": "sub-x", "email": "nobody@lotus.test"}), expect=403)
        check("Không có tài khoản phần mềm nào khớp nobody@lotus.test" in r["message"], "không có tài khoản khớp")
        r = complete(sso(pid, {"sub": "sub-e", "email": "t234b@evil.test"}), expect=403)
        check("@evil.test không được phép" in r["message"], "tên miền ngoài danh sách")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test", "email_verified": False}), expect=403)
        check("không trả email (đã xác minh)" in r["message"], "email_verified = false không nhận")
        check(sql(f"select count(*) from sso_links where user_id = {users['t234b']}") == "0", "lỗi thì không gắn")

        # 6. id_token giả / sai.
        n0 = fails("sso_error")
        for mode in ("bad_sig", "wrong_aud", "wrong_iss", "expired"):
            r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, mode=mode), expect=403)
            check("Không xác thực được thông tin đăng nhập" in r["message"], f"id_token {mode} bị từ chối")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, mode="bad_nonce"), expect=403)
        check("nonce" in r["message"], "nonce sai bị từ chối")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, mode="token_error"), expect=403)
        check("từ chối đăng nhập" in r["message"], "nhà cung cấp từ chối đổi mã")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, mode="no_id_token"), expect=403)
        check("không trả id_token" in r["message"], "không có id_token")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, drop_cookie=True), expect=403)
        check("không khớp trình duyệt" in r["message"], "thiếu cookie gắn trình duyệt (đăng nhập hộ) bị từ chối")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, tamper_state=True), expect=403)
        check("hết hạn hoặc không hợp lệ" in r["message"], "state bị sửa")
        check(fails("sso_error") == n0 + 9, "ghi 9 lần đăng nhập SSO lỗi")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, mode="deny"), expect=403)
        check(r["message"] == "Bạn đã huỷ đăng nhập." and fails("sso_error") == n0 + 9, "người dùng huỷ: báo, không tính đăng nhập sai")
        check(sql(f"select count(*) from sso_links where user_id = {users['t234b']}") == "0", "vẫn chưa gắn t234b")

        # 7. Mã dùng một lần.
        tk1 = sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"})
        complete(tk1)
        r = complete(tk1, expect=410)
        check("đã dùng" in r["message"], "mã dùng lại → 410")
        complete("khong-co-ma", expect=410)
        tk2 = sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"})
        r = complete(tk2, expect=410, xff="198.51.100.77")
        check("không dùng được từ địa chỉ này" in r["message"], "mã đổi từ IP khác → 410")
        sql("update sso_tickets set expires_at = now() - interval '1 second' where consumed_at is null")
        complete(tk2, expect=410)

        # 8. Tài khoản ngừng / đang khoá.
        sql(f"update users set is_active = false where id = {users['t234b']}")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}), expect=403)
        check(r["message"] == "Tài khoản đã bị khoá." and fails("disabled") >= 1, "tài khoản ngừng → 403")
        sql(f"update users set is_active = true, locked_at = now(), locked_until = now() + interval '10 minutes' where id = {users['t234b']}")
        complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}), expect=423)
        sql(f"update users set locked_at = null, locked_until = null, failed_count = 0 where id = {users['t234b']}")

        # 9. Giới hạn IP: ngoài dải → 403 khi đổi mã (IssueSessionAsync).
        A = login("admin", "Admin@123")["token"]
        call("PUT", "/admin/login-security/ip-policy", {"enabled": True, "admins_exempt": True, "ranges": [{"range": "127.0.0.1", "note": None}, {"range": "::1", "note": None}],
                                                       "roles": []}, token=A)
        n0 = fails("ip")
        r = complete(sso(pid, {"sub": "sub-b", "email": "t234b@lotus.test"}, xff="198.51.100.5"), expect=403, xff="198.51.100.5")
        check("198.51.100.5" in r["message"] and fails("ip") == n0 + 1, "ngoài dải IP → 403, ghi đăng nhập sai 'ip'")
        call("PUT", "/admin/login-security/ip-policy", {"enabled": False, "admins_exempt": False, "ranges": [], "roles": []}, token=A)

        # 10. Khớp theo phần trước @ của email; scope tuỳ chỉnh thêm openid.
        call("PUT", f"/admin/login-security/sso/{pid}", prov(name="Lotus ID", match_by="username-local", scopes="email profile"), token=A)
        r = complete(sso(pid, {"sub": "sub-u", "email": "T234u@lotus.test"}))
        check(r["user"]["username"] == "t234u", "khớp tên đăng nhập = phần trước @")
        au = [x for x in flog() if x["op"] == "authorize"][-1]["q"]
        check(au["scope"] == "openid email profile", "scope luôn có openid")

        # 10b. SSO bắt buộc + đăng xuất cả nhà cung cấp (214): t234u đã gắn (sub-u) → mật khẩu bị chặn (ghi 'sso_only'), SSO vẫn vào;
        # t234a (chưa gắn) vẫn dùng mật khẩu; phiên SSO đăng xuất → địa chỉ end_session khi nhà cung cấp bật tuỳ chọn; phiên mật khẩu → không.
        A = login("admin", "Admin@123")["token"]
        r = call("PUT", "/admin/login-security/sso/options", {"sso_only": True, "sso_only_admins": False}, token=A)
        g = call("GET", "/admin/login-security/sso", token=A)
        check(r["affected"] >= 1 and g["options"]["sso_only"] and not g["options"]["sso_only_admins"], f"bắt buộc SSO: {r['affected']} tài khoản đã gắn")
        n0 = fails("sso_only")
        r = login("t234u", "Erp@pass1", expect=403)
        check("SSO" in r["message"] and "Lotus ID" in r["message"] and fails("sso_only") == n0 + 1, f"đã gắn SSO → mật khẩu bị chặn: {r['message'][:70]}")
        login("t234u", "sai-mat-khau", expect=401)
        users["t234c"] = call("POST", "/users", {"must_change_password": False, "username": "t234c", "full_name": "t234c", "email": None, "password": "Erp@pass1",
                                                 "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"].append(users["t234c"]); save()
        login("t234c", "Erp@pass1")
        r = complete(sso(pid, {"sub": "sub-u", "email": "t234u@lotus.test"}))
        sid_pid = sql(f"select sso_provider_id from login_sessions where user_id = {users['t234u']} order by id desc limit 1")
        check(r["user"]["username"] == "t234u" and sid_pid == str(pid), "SSO vẫn vào, phiên ghi nhà cung cấp")
        out = call("POST", "/auth/logout", {}, token=r["token"])
        check(out["logout_url"] is None, "nhà cung cấp chưa bật đăng xuất cả nhà cung cấp → chỉ đăng xuất phần mềm")
        call("PUT", f"/admin/login-security/sso/{pid}", prov(name="Lotus ID", match_by="username-local", end_session=True), token=A)
        g = call("GET", "/admin/login-security/sso", token=A)
        check(g["providers"][0]["end_session"] and g["post_logout_uri"].endswith("/"), f"bật đăng xuất cả nhà cung cấp; post logout URI {g['post_logout_uri']}")
        r = complete(sso(pid, {"sub": "sub-u", "email": "t234u@lotus.test"}))
        out = call("POST", "/auth/logout", {}, token=r["token"])
        u = urllib.parse.urlparse(out["logout_url"] or "")
        q = dict(urllib.parse.parse_qsl(u.query))
        check(out["logout_url"].startswith(ISS + "/logout?") and q.get("client_id") == CLIENT and q.get("post_logout_redirect_uri") == g["post_logout_uri"],
              f"đăng xuất phiên SSO → trang đăng xuất nhà cung cấp: {out['logout_url'][:90]}")
        out = call("POST", "/auth/logout", {}, token=login("t234c", "Erp@pass1")["token"])
        check(out["logout_url"] is None, "chưa gắn SSO → vẫn dùng mật khẩu; phiên mật khẩu đăng xuất → không chuyển nhà cung cấp")
        call("PUT", "/admin/login-security/sso/options", {"sso_only": False, "sso_only_admins": False}, token=login("t234c", "Erp@pass1")["token"], expect=403)

        # 11. Tắt nhà cung cấp: không còn nút, bắt đầu → báo lỗi.
        A = login("admin", "Admin@123")["token"]
        call("PUT", f"/admin/login-security/sso/{pid}", prov(name="Lotus ID", enabled=False), token=A)
        check(call("GET", "/auth/sso/providers") == [], "tắt: trang đăng nhập không còn nút")
        r = complete(sso(pid, {"sub": "sub-u", "email": "t234u@lotus.test"}), expect=403)
        check("không tồn tại hoặc đang tắt" in r["message"], "tắt: bắt đầu → báo lỗi")
        login("t234u", "Erp@pass1")
        check(True, "nhà cung cấp tắt → tài khoản đã gắn dùng lại mật khẩu (dù đang bắt buộc SSO)")
        call("PUT", "/admin/login-security/sso/options", {"sso_only": False, "sso_only_admins": False}, token=A)
        r = call("PUT", "/admin/login-security/sso/options", {"sso_only": True, "sso_only_admins": False}, token=A, expect=400)
        check("Chưa có nhà cung cấp SSO nào đang bật" in r["message"], "không có nhà cung cấp đang bật → không bật bắt buộc SSO")

        # 12. Nhật ký.
        n = sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'sso_provider'")
        check(n == "6", f"nhật ký sso_provider: tạo, 4 lần sửa, gỡ gắn ({n})")
        print("TẤT CẢ OK")
    finally:
        srv.terminate()
        save()

elif step == "clean":
    A = login("admin", "Admin@123")["token"]
    call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)
    call("PUT", "/admin/login-security/ip-policy", {"enabled": False, "admins_exempt": False, "ranges": [], "roles": []}, token=A)
    sql("update login_policy set sso_only = false, sso_only_admins = false where id = 1")
    if st.get("pid"):
        sql(f"delete from sso_providers where id = {st['pid']}")
    sql("delete from sso_tickets")
    for uid in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {uid}; delete from login_failures where user_id = {uid}; delete from mfa_challenges where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('sso_provider', 'login_policy', 'mfa_policy', 'ip_policy')"))
    if "fail_from" in st:
        print(sql(f"delete from login_failures where id > {st['fail_from']}"))
    for f in (LOG, CTRL):
        if os.path.exists(f):
            os.remove(f)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from sso_providers"), sql("select mfa_mode from login_policy"))
    if os.path.exists(SP):
        os.remove(SP)
