# Thử live: đăng nhập SAML 2.0 (217) — IdP giả tests/live/fake_saml.py (cổng 9558, tự ký bằng openssl): kiểm nhập cấu hình, đọc metadata IdP,
# metadata của phần mềm, đăng nhập (ký assertion / ký response, NameID email / persistent + thuộc tính email), phiên 'sso' + liên kết,
# dùng lại phản hồi, sửa sau khi ký, khoá khác, không ký, SHA-1, bọc chữ ký (XSW), Audience / Recipient / InResponseTo / Issuer / hết hạn / mã hoá / IdP từ chối,
# đăng nhập IdP tự gửi tới, tên miền không cho phép, không có tài khoản, tắt nhà cung cấp.
# Chạy: python -I tests/live/t258.py run | clean.
import html, json, os, re, shutil, subprocess, sys, urllib.request, urllib.error, urllib.parse
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state258.json")
WORK = os.path.join(HERE, "saml258")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT = 9558
IDP = f"http://127.0.0.1:{PORT}"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a, **k):
        return None


opener = urllib.request.build_opener(NoRedirect)


def raw(method, url, data=None, headers=None):
    req = urllib.request.Request(url, method=method, headers=headers or {}, data=data)
    try:
        r = opener.open(req)
        return r.status, r.headers, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, e.headers, e.read().decode("utf-8", "replace")


def call(method, path, body=None, expect=200, token=None):
    headers = {"User-Agent": "t258-script", "X-Company-Id": "1"}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    code, _, txt = raw(method, B + path, data, headers)
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else txt


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})


def mode(**m):
    json.dump(m, open(os.path.join(WORK, "mode.json"), "w", encoding="utf-8"))


def idp_form(pid):
    """Bấm nút SAML: phần mềm → IdP (HTTP-Redirect) → trang biểu mẫu của IdP. Trả (action, SAMLResponse, RelayState)."""
    code, h, _ = raw("GET", f"{B}/auth/sso/{pid}/start", headers={"User-Agent": "t258-script"})
    assert code == 302, code
    loc = h["Location"]
    assert loc.startswith(IDP + "/sso?SAMLRequest="), loc
    code, _, page = raw("GET", loc)
    action = html.unescape(re.search(r'action="([^"]+)"', page).group(1))
    resp = re.search(r'name="SAMLResponse" value="([^"]+)"', page).group(1)
    relay = html.unescape(re.search(r'name="RelayState" value="([^"]*)"', page).group(1))
    return action, resp, relay


def post_acs(action, resp, relay):
    code, h, _ = raw("POST", action, urllib.parse.urlencode({"SAMLResponse": resp, "RelayState": relay}).encode(),
                     {"Content-Type": "application/x-www-form-urlencoded", "User-Agent": "t258-script"})
    assert code == 302, code
    t = re.search(r"#/sso\?ticket=([A-Za-z0-9_-]+)", h["Location"]).group(1)
    return t


def complete(ticket, expect=200):
    return call("POST", "/auth/sso/complete", {"ticket": ticket}, expect=expect)


def saml(pid, expect=200, **m):
    mode(**m)
    a, r, rs = idp_form(pid)
    return complete(post_acs(a, r, rs), expect)


step = sys.argv[1]
if step == "run":
    if not shutil.which("openssl"):
        print("BỎ QUA: máy không có openssl"); sys.exit(0)
    os.makedirs(WORK, exist_ok=True)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_saml.py"), str(PORT), WORK], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")["token"]
        for k, q in (("audit_from", "audit_log"), ("cl_from", "change_log"), ("fail_from", "login_failures")):
            st[k] = int(sql(f"select coalesce(max(id), 0) from {q}"))
        save()
        st["role"] = call("POST", "/roles", {"code": "T258R", "name": "Thu SAML 258", "permissions": ["voucher.view"]}, token=A)["id"]; save()
        users = {}
        for name in ("t258a", "t258b"):
            users[name] = call("POST", "/users", {"must_change_password": False, "username": name, "full_name": name, "email": f"{name}@lotus.test", "password": "Erp@pass1",
                                                  "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = list(users.values()); save()

        # 1. Cấu hình: đọc metadata IdP, kiểm nhập.
        _, _, md = raw("GET", IDP + "/metadata")
        m = call("POST", "/admin/login-security/sso/saml/parse-metadata", {"xml": md}, token=A)
        check(m["entity_id"] == IDP + "/idp" and m["sso_url"] == IDP + "/sso" and "BEGIN CERTIFICATE" in m["cert_pem"] and not m["warning"], "đọc metadata IdP")
        call("POST", "/admin/login-security/sso/saml/parse-metadata", {"xml": "<x/>"}, token=A, expect=400)
        base = {"kind": "saml", "name": "Cong ty SAML", "allowed_domains": "lotus.test", "match_by": "email", "enabled": True, "sort_order": 9,
                "saml_idp_entity_id": m["entity_id"], "saml_sso_url": m["sso_url"], "saml_cert_pem": m["cert_pem"]}
        r = call("POST", "/admin/login-security/sso", dict(base, saml_cert_pem="abc"), token=A, expect=400)
        check("Chứng chỉ" in r["message"], "chứng chỉ sai → 400")
        call("POST", "/admin/login-security/sso", dict(base, saml_sso_url="http://idp.lotus.test/sso"), token=A, expect=400)
        call("POST", "/admin/login-security/sso", dict(base, saml_idp_entity_id=""), token=A, expect=400)
        pid = call("POST", "/admin/login-security/sso", dict(base, end_session=True), token=A)["id"]
        st["provider"] = pid; save()
        g = call("GET", "/admin/login-security/sso", token=A)
        p = next(x for x in g["providers"] if x["id"] == pid)
        check(p["kind"] == "saml" and p["client_id"] == "" and not p["has_secret"] and not p["end_session"], "lưu SAML: không client id / secret, không đăng xuất IdP")
        check(p["saml"]["sp_entity_id"].endswith(f"/api/auth/sso/saml/{pid}/metadata") and p["saml"]["certs"][0]["subject"] == "CN=Fake IdP idp", "SP Entity ID mặc định + chứng chỉ")
        check(g["acs_url"].endswith("/api/auth/sso/saml/acs"), "ACS URL")
        code, h, spmd = raw("GET", f"{B}/auth/sso/saml/{pid}/metadata")
        check(code == 200 and "samlmetadata" in h["Content-Type"] and 'Location="http://localhost:5190/api/auth/sso/saml/acs"' in spmd
              and f'entityID="http://localhost:5190/api/auth/sso/saml/{pid}/metadata"' in spmd, "metadata của phần mềm")
        r = call("POST", f"/admin/login-security/sso/{pid}/test", token=A)
        check(r["ok"] and "Fake IdP idp" in r["message"], "kiểm tra: " + r["message"][:90])
        check(any(x["id"] == pid and x["kind"] == "saml" for x in call("GET", "/auth/sso/providers")), "nút SAML trên trang đăng nhập")

        # 2. Đăng nhập.
        mode(nameid="t258a@lotus.test")
        action, resp, relay = idp_form(pid)
        req = json.loads(open(os.path.join(WORK, "requests.jsonl"), encoding="utf-8").read().splitlines()[-1])
        check(req["acs"] == "http://localhost:5190/api/auth/sso/saml/acs" and req["sp"].endswith(f"/saml/{pid}/metadata") and req["relay"] == req["id"]
              and 'ProtocolBinding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST"' in req["xml"], "AuthnRequest: ACS, Issuer, RelayState = ID")
        r = complete(post_acs(action, resp, relay))
        check(r["user"]["username"] == "t258a", "đăng nhập SAML (ký assertion) → t258a")
        check(sql(f"select method || '/' || sso_provider_id from login_sessions where user_id = {users['t258a']} order by id desc limit 1") == f"sso/{pid}", "phiên 'sso' + nhà cung cấp")
        check(sql(f"select subject from sso_links where provider_id = {pid} and user_id = {users['t258a']}") == "t258a@lotus.test", "gắn liên kết theo NameID")
        r = complete(post_acs(action, resp, relay), expect=403)
        check("đã dùng" in r["message"], "dùng lại phản hồi → từ chối")
        r = saml(pid, nameid="t258a@lotus.test", sign="response")
        check(r["user"]["username"] == "t258a", "ký response (không ký assertion) → được")

        # 3. Phản hồi bị sửa / không tin.
        for m_, want, label in (
            (dict(nameid="t258a@lotus.test", tamper=True), "không khớp chứng chỉ", "sửa sau khi ký"),
            (dict(nameid="t258a@lotus.test", sign="other-key"), "không khớp chứng chỉ", "ký bằng khoá khác"),
            (dict(nameid="t258a@lotus.test", sign="none"), "không có chữ ký", "không ký"),
            (dict(nameid="t258a@lotus.test", sha1=True), "SHA-1", "SHA-1"),
            (dict(nameid="t258a@lotus.test", wrap=True), "đúng một Assertion", "bọc chữ ký (XSW)"),
            (dict(nameid="t258a@lotus.test", audience="https://app-khac.test"), "Audience", "Audience khác"),
            (dict(nameid="t258a@lotus.test", recipient="https://gia-mao.test/acs"), "bearer", "Recipient khác"),
            (dict(nameid="t258a@lotus.test", in_response_to="_khac"), "InResponseTo", "InResponseTo khác"),
            (dict(nameid="t258a@lotus.test", issuer="https://idp-khac.test"), "IdP khác", "Issuer khác"),
            (dict(nameid="t258a@lotus.test", expired=True), "bearer", "hết hạn"),
            (dict(nameid="t258a@lotus.test", encrypted=True), "mã hoá", "assertion mã hoá"),
            (dict(status="urn:oasis:names:tc:SAML:2.0:status:Responder"), "từ chối", "IdP từ chối"),
            (dict(nameid="nguoi.la@lotus.test"), "Không có tài khoản", "không có tài khoản ERP"),
            (dict(nameid="t258a@khac.test"), "@khac.test", "tên miền không cho phép"),
            (dict(nameid="S-1-5-21-258", nameid_format="urn:oasis:names:tc:SAML:2.0:nameid-format:persistent"), "không gửi email", "không có email"),
        ):
            r = saml(pid, expect=403, **m_)
            check(want in r["message"], f"{label} → {r['message'][:90]}")
        check(int(sql(f"select count(*) from login_failures where id > {st['fail_from']} and reason in ('sso_error', 'sso_unlinked')")) >= 15, "ghi đăng nhập sai")

        # 4. NameID persistent + thuộc tính email (Microsoft / ADFS) → liên kết theo NameID.
        r = saml(pid, nameid="S-1-5-21-258b", nameid_format="urn:oasis:names:tc:SAML:2.0:nameid-format:persistent",
                 email_attr={"http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress": "T258B@Lotus.Test"})
        check(r["user"]["username"] == "t258b" and sql(f"select subject from sso_links where provider_id = {pid} and user_id = {users['t258b']}") == "S-1-5-21-258b",
              "NameID persistent + email thuộc tính → t258b, liên kết theo NameID")

        # 5. IdP tự gửi tới (không có yêu cầu của phần mềm) / RelayState lạ.
        mode(nameid="t258a@lotus.test")
        action, resp, relay = idp_form(pid)
        r = complete(post_acs(action, resp, ""), expect=403)
        check("bắt đầu từ nút" in r["message"], "không RelayState → từ chối (IdP tự gửi)")
        r = complete(post_acs(action, resp, "_khong_co"), expect=403)
        check("hết hạn" in r["message"], "RelayState lạ → từ chối")
        code, h, _ = raw("GET", B + "/auth/sso/saml/acs")
        check(code == 405, "ACS chỉ nhận POST")

        # 6. Tắt nhà cung cấp.
        call("PUT", f"/admin/login-security/sso/{pid}", dict(base, enabled=False), token=A)
        mode(nameid="t258a@lotus.test")
        code, h, _ = raw("GET", f"{B}/auth/sso/{pid}/start")
        t = re.search(r"ticket=([A-Za-z0-9_-]+)", h["Location"]).group(1)
        r = complete(t, expect=403)
        check("tắt" in r["message"], "tắt nhà cung cấp → nút không dùng được")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'sso_provider' and entity_id = '{pid}'") == "2", "kiểm toán tạo / sửa")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    if st.get("provider"):
        pid = st["provider"]
        print(sql(f"delete from audit_log where entity = 'sso_provider' and entity_id = '{pid}'; delete from sso_providers where id = {pid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    if st.get("role"):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and action in ('login_failed', 'login_blocked') and (detail like '%Cong ty SAML%' or detail like '(sso) — %')"))
        us = ",".join(f"'{u}'" for u in st.get("users", [])) or "''"
        print(sql(f"delete from change_log where id > {st['cl_from']} and ((table_name = 'users' and row_id in ({us})) "
                  f"or (table_name = 'user_companies' and split_part(row_id, ',', 1) in ({us})) or (table_name = 'roles' and row_id = '{st.get('role') or ''}') "
                  f"or (table_name = 'sso_providers' and row_id = '{st.get('provider') or ''}'))"))
        print(sql(f"delete from login_failures where id > {st['fail_from']}"))
    shutil.rmtree(WORK, ignore_errors=True)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from sso_providers"), sql("select count(*) from saml_requests"))
    if os.path.exists(SP):
        os.remove(SP)
