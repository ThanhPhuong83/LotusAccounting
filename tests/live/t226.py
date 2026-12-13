# Thử live: xác thực 2 lớp (182) — chính sách (tắt / tự bật / theo vai trò / tất cả), mã email (máy chủ SMTP giả trong script), cài ứng dụng xác thực
# (TOTP RFC 6238) ở màn cá nhân và ngay bước đăng nhập, chống dùng lại mã, mã khôi phục dùng một lần, thiết bị tin cậy, mã sai cộng vào khoá tài khoản,
# thử thách hết hạn, quản trị đặt lại 2 lớp, tắt 2 lớp, chặn chính sách làm quản trị tự khoá mình.
# Chạy: python -I tests/live/t226.py run | clean.  (đổi chính sách chung + cấu hình thư đơn vị 1 — run tự trả về cuối kịch bản, clean cũng trả)
import base64, datetime, email, email.policy, hashlib, hmac, json, os, re, socket, struct, subprocess, sys, threading, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state226.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
SMTP_PORT = 2526
st = json.load(open(SP)) if os.path.exists(SP) else {"users": []}
DEFAULT_POLICY = {"single_session": True, "session_hours": 10, "idle_minutes": 0, "max_failed": 5, "lock_minutes": 10, "history_days": 180}
DEFAULT_MFA = {"mode": "off", "role_ids": [], "admins": True, "allow_totp": True, "allow_email": True, "trusted_days": 30, "mail_company_id": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, ua="t226-script"):
    headers = {"User-Agent": ua}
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


def totp(secret, offset=0):
    key = base64.b32decode(secret + "=" * (-len(secret) % 8))
    step = int(time.time()) // 30 + offset
    h = hmac.new(key, struct.pack(">Q", step), hashlib.sha1).digest()
    o = h[-1] & 15
    return "%06d" % ((struct.unpack(">I", h[o:o + 4])[0] & 0x7FFFFFFF) % 1000000)


def safe_totp(secret):
    """Mã của bước hiện tại, tránh sát ranh giới 30 giây (bước sau khi kiểm có thể đã sang)."""
    if int(time.time()) % 30 > 26:
        time.sleep(4)
    return totp(secret)


# Máy chủ SMTP giả: nhận thư, lưu nội dung đã giải mã.
mails = []


def smtp_session(conn):
    f = conn.makefile("rb")
    send = lambda s: conn.sendall((s + "\r\n").encode())
    send("220 fake-smtp")
    while True:
        line = f.readline()
        if not line:
            break
        cmd = line.decode("utf-8", "replace").strip()
        up = cmd.upper()
        if up.startswith("EHLO") or up.startswith("HELO"):
            send("250 fake-smtp")
        elif up.startswith("DATA"):
            send("354 go")
            buf = b""
            while True:
                l = f.readline()
                if l in (b".\r\n", b".\n", b""):
                    break
                buf += l
            msg = email.message_from_bytes(buf, policy=email.policy.default)
            body = msg.get_body(("html", "plain"))
            mails.append({"to": str(msg["To"]), "subject": str(msg["Subject"]), "body": body.get_content() if body else ""})
            send("250 ok")
        elif up.startswith("QUIT"):
            send("221 bye")
            break
        else:
            send("250 ok")
    conn.close()


def smtp_server():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind(("127.0.0.1", SMTP_PORT))
    srv.listen(5)
    while True:
        c, _ = srv.accept()
        threading.Thread(target=smtp_session, args=(c,), daemon=True).start()


def login(u, p, expect=200, ua="t226-script", device=None):
    return call("POST", "/auth/login", {"username": u, "password": p, "device_token": device}, expect=expect, ua=ua)


def verify(ch, method, code, expect=200, trust=False, ua="t226-script"):
    return call("POST", "/auth/mfa/verify", {"challenge": ch, "method": method, "code": code, "trust_device": trust}, expect=expect, ua=ua)


def restore(A):
    call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)
    if st.get("mail_created"):
        sql("delete from mail_settings where company_id = 1")
        st["mail_created"] = False
    if st.get("admin_email"):
        sql(f"update users set email = '{st['admin_email']}' where username = 'admin'")
    save()


step = sys.argv[1]
if step == "run":
    threading.Thread(target=smtp_server, daemon=True).start()
    A = login("admin", "Admin@123")["token"]
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)
    call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)
    # Cấu hình thư đơn vị 1 trỏ máy chủ SMTP giả (tắt mọi nhắc việc tự động để không gửi thư khác).
    if sql("select count(*) from mail_settings where company_id = 1") == "0":
        sql(f"""insert into mail_settings(company_id, enabled, host, port, use_tls, from_address, from_name, remind_overdue, notify_recurring, todo_digest)
                values (1, true, '127.0.0.1', {SMTP_PORT}, false, 'erp@test.local', 'ERP thu', false, false, false)""")
        st["mail_created"] = True; save()
    roles = call("GET", "/roles", token=A)
    rid = next(r["id"] for r in roles if "sys.admin" not in r["permissions"])
    others = sql(f"select count(*) from users where role_id = {rid} and is_active")
    uid = call("POST", "/users", {"must_change_password": False, "username": "t226u", "full_name": "Nguoi dung thu 226", "email": "t226u@example.test", "password": "T226@pass1",
                                  "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
    st["users"].append(uid); save()

    # 1. Chính sách tắt: đăng nhập một bước.
    r = login("t226u", "T226@pass1")
    check("token" in r and "mfa" not in r, "chính sách tắt: đăng nhập bằng mật khẩu")
    T0 = r["token"]
    me = call("GET", "/auth/me/mfa", token=T0)
    check(me["mode"] == "off" and not me["required"] and not me["enrolled"], "màn cá nhân: chưa bật")
    call("POST", "/auth/me/mfa/setup", token=T0, expect=400)

    # 2. Kiểm chính sách.
    call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="all"), token=A, expect=400)                        # email mà chưa chọn đơn vị thư
    call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="roles", admins=False, mail_company_id=1), token=A, expect=400)  # không chọn ai
    call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="all", allow_totp=False, allow_email=False), token=A, expect=400)
    call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="roles", role_ids=[999999], admins=False, mail_company_id=1), token=A, expect=400)
    st["admin_email"] = sql("select email from users where username = 'admin'"); save()
    sql("update users set email = null where username = 'admin'")
    r = call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="all", allow_totp=False, mail_company_id=1), token=A, expect=400)
    check("chính bạn" in r["message"], "chặn chính sách làm quản trị tự khoá mình (không email, không cho ứng dụng)")
    sql(f"update users set email = '{st['admin_email']}' where username = 'admin'")

    POL = dict(DEFAULT_MFA, mode="roles", role_ids=[rid], admins=False, mail_company_id=1)
    call("PUT", "/admin/login-security/mfa-policy", POL, token=A)
    pol = call("GET", "/admin/login-security/mfa-policy", token=A)
    check(pol["mode"] == "roles" and pol["role_ids"] == [rid] and pol["mail_company_id"] == 1, "lưu chính sách theo vai trò")
    call("GET", "/auth/me", token=A)                                               # phiên quản trị không bị ảnh hưởng
    r = login("admin", "Admin@123")
    check("token" in r, "quản trị (không thuộc vai trò) vẫn đăng nhập một bước")
    A = r["token"]

    # 3. Vai trò bắt buộc, chưa cài: thử thách với mã email (+ cho cài ứng dụng).
    nsess = sql(f"select count(*) from login_sessions where user_id = {uid}")
    r = login("t226u", "T226@pass1")
    m = r["mfa"]
    check(m["methods"] == ["email"] and m["can_enroll"] and not m["must_enroll"] and m["email_masked"] == "t***@e***.test" and m["trusted_days"] == 30,
          f"thử thách: {m['methods']} email {m['email_masked']}")
    check(sql(f"select count(*) from login_sessions where user_id = {uid}") == nsess, "chưa cấp phiên khi chờ mã")
    x = call("POST", "/auth/mfa/send-email", {"challenge": m["challenge"]})
    check("t***@e***.test" in x["message"], "đã gửi mã email")
    time.sleep(0.5)
    check(len(mails) == 1 and mails[0]["to"] == "t226u@example.test", f"máy chủ thư nhận 1 thư ({len(mails)})")
    code = re.search(r"\b(\d{6})\b", mails[0]["body"]).group(1)
    check(code in mails[0]["subject"], "mã trong tiêu đề và nội dung thư")
    call("POST", "/auth/mfa/send-email", {"challenge": m["challenge"]}, expect=429)   # gửi lại ngay: chờ 60 giây
    wrong = "000000" if code != "000000" else "111111"
    r = verify(m["challenge"], "email", wrong, expect=400)
    check("Còn 4 lần" in r["message"], "mã sai: còn 4 lần")
    check(sql(f"select failed_count from users where id = {uid}") == "1", "mã sai cộng số lần sai liên tiếp")
    verify(m["challenge"], "totp", code, expect=400)                               # chưa cài ứng dụng: không nhận totp
    r = verify(m["challenge"], "email", code)
    T1 = r["token"]
    check(r["device_token"] is None and r["recovery_codes"] is None, "qua lớp 2 bằng email")
    check(sql(f"select method from login_sessions where user_id = {uid} order by id desc limit 1") == "mfa-email", "phiên ghi cách đăng nhập mfa-email")
    check(sql(f"select failed_count from users where id = {uid}") == "0", "cấp phiên: xoá đếm sai")
    verify(m["challenge"], "email", code, expect=410)                              # thử thách đã dùng

    # 4. Tự cài ứng dụng xác thực ở màn cá nhân.
    me = call("GET", "/auth/me/mfa", token=T1)
    check(me["mandatory"] and me["required"] and not me["enrolled"] and not me["can_disable"], "màn cá nhân: bắt buộc, chưa cài")
    en = call("POST", "/auth/me/mfa/setup", token=T1)
    check(en["qr"].startswith("data:image/png;base64,") and base64.b64decode(en["qr"].split(",", 1)[1])[:4] == b"\x89PNG", "mã QR PNG")
    check(en["otpauth_uri"].startswith("otpauth://totp/") and f"secret={en['secret']}" in en["otpauth_uri"] and "t226u" in en["otpauth_uri"], "otpauth URI")
    call("POST", "/auth/me/mfa/confirm", {"code": "123456" if totp(en["secret"]) != "123456" else "654321"}, token=T1, expect=400)
    SECRET = en["secret"]
    r = call("POST", "/auth/me/mfa/confirm", {"code": safe_totp(SECRET)}, token=T1)
    codes = r["recovery_codes"]
    check(len(codes) == 10 and all(re.fullmatch(r"[a-z2-9]{5}-[a-z2-9]{5}", c) for c in codes), "10 mã khôi phục")
    check(sql(f"select totp_secret_enc like 'CfDJ8%' and totp_secret_enc not like '%{SECRET}%' from user_mfa where user_id = {uid}") == "t", "bí mật lưu mã hoá")
    check(sql(f"select count(*) from user_mfa where user_id = {uid} and recovery_hashes[1] ~ '^[0-9a-f]{{64}}$'") == "1", "mã khôi phục lưu băm")
    call("POST", "/auth/me/mfa/setup", token=T1, expect=409)

    # 5. Đăng nhập bằng ứng dụng + tin cậy thiết bị; chống dùng lại mã.
    sql(f"update user_mfa set last_step = 0 where user_id = {uid}")
    UA_PC = "Mozilla/5.0 (Windows NT 10.0) Chrome/140.0"
    m = login("t226u", "T226@pass1", ua=UA_PC)["mfa"]
    check(m["methods"] == ["totp", "email", "recovery"] and not m["can_enroll"], f"đã cài: {m['methods']}")
    c1 = safe_totp(SECRET)
    r = verify(m["challenge"], "totp", c1, trust=True, ua=UA_PC)
    DEV = r["device_token"]
    check(DEV and len(DEV) >= 40, "tin cậy thiết bị: trả mã thiết bị")
    check(sql(f"select method from login_sessions where user_id = {uid} order by id desc limit 1") == "mfa-totp", "phiên mfa-totp")
    m = login("t226u", "T226@pass1")["mfa"]
    verify(m["challenge"], "totp", c1, expect=400)                                 # cùng mã: đã dùng
    r = verify(m["challenge"], "totp", totp(SECRET, 1))                            # mã bước kế tiếp (lệch 30 giây) vẫn nhận
    check("token" in r, "mã lệch +30 giây được nhận; mã đã dùng bị từ chối")
    r = login("t226u", "T226@pass1", ua=UA_PC, device=DEV)
    check("token" in r and "mfa" not in r, "thiết bị tin cậy: không hỏi mã")
    check(sql(f"select method from login_sessions where user_id = {uid} order by id desc limit 1") == "trusted-device", "phiên trusted-device")
    r = login("t226u", "T226@pass1", device="ma-sai-" + "x" * 40)
    check("mfa" in r, "mã thiết bị sai: vẫn hỏi mã")
    r = login("t226u", "sai-mat-khau", device=DEV, expect=401)                      # thiết bị tin cậy không bỏ qua mật khẩu

    # 6. Mã khôi phục dùng một lần.
    m = login("t226u", "T226@pass1")["mfa"]
    r = verify(m["challenge"], "recovery", codes[0].upper().replace("-", " "))
    T2 = r["token"]
    check(call("GET", "/auth/me/mfa", token=T2)["recovery_left"] == 9, "dùng 1 mã khôi phục: còn 9")
    m = login("t226u", "T226@pass1")["mfa"]
    verify(m["challenge"], "recovery", codes[0], expect=400)
    r = verify(m["challenge"], "recovery", codes[1])
    T2 = r["token"]
    sql(f"update user_mfa set last_step = 0 where user_id = {uid}")
    call("POST", "/auth/me/mfa/recovery-codes", {"code": "000000" if totp(SECRET) != "000000" else "111111"}, token=T2, expect=400)
    r = call("POST", "/auth/me/mfa/recovery-codes", {"code": safe_totp(SECRET)}, token=T2)
    check(len(r["recovery_codes"]) == 10 and codes[2] not in r["recovery_codes"], "tạo lại 10 mã khôi phục")
    m = login("t226u", "T226@pass1")["mfa"]
    verify(m["challenge"], "recovery", codes[2], expect=400)                       # mã cũ hết hiệu lực
    codes = r["recovery_codes"]

    # 7. Mã sai liên tiếp → khoá tài khoản (cùng ngưỡng chính sách phiên); ghi đăng nhập sai lý do mfa.
    for i in range(3):
        verify(m["challenge"], "totp", "000000" if totp(SECRET) != "000000" else "111111", expect=400)
    # đã sai 4 lần trên thử thách này (1 mã khôi phục cũ + 3 mã) → lần thứ 5 khoá tài khoản (đếm 5 = ngưỡng)
    r = verify(m["challenge"], "totp", "000000" if totp(SECRET) != "000000" else "111111", expect=423)
    check("khoá" in r["message"], "sai mã 5 lần: khoá tài khoản")
    login("t226u", "T226@pass1", expect=423)
    today = datetime.date.today().isoformat()
    fl = call("GET", f"/admin/login-security/failures?from={today}&to={today}", token=A)
    check(any(f["user_id"] == uid and f["reason"] == "mfa" and f["reason_label"] == "Sai mã xác thực 2 lớp" for f in fl), "đăng nhập sai: lý do mã 2 lớp")
    call("POST", f"/admin/login-security/users/{uid}/unlock", token=A)

    # 8. Thử thách hết hạn / sai quá số lần.
    m = login("t226u", "T226@pass1")["mfa"]
    sql(f"update mfa_challenges set expires_at = now() - interval '1 second' where user_id = {uid} and used_at is null")
    r = verify(m["challenge"], "totp", safe_totp(SECRET), expect=410)
    check("hết hạn" in r["message"], "thử thách hết hạn")
    call("POST", "/auth/mfa/send-email", {"challenge": "khong-co"}, expect=410)

    # 9. Quản trị: danh sách, thiết bị, đặt lại 2 lớp (mất điện thoại) → lần sau cài lại ngay ở bước đăng nhập.
    us = call("GET", "/admin/login-security/mfa/users", token=A)
    me_row = next(u for u in us if u["id"] == uid)
    check(me_row["enrolled"] and me_row["mandatory"] and me_row["required"] and me_row["devices"] == 1 and me_row["recovery_left"] == 10,
          "quản trị: tài khoản đã cài, bắt buộc, 1 thiết bị, 10 mã")
    dv = call("GET", "/admin/login-security/mfa/devices", token=A)
    check(any(d["user_id"] == uid and "Windows" in (d["user_agent"] or "") for d in dv), "quản trị: danh sách thiết bị tin cậy")
    T3 = login("t226u", "T226@pass1", device=DEV, ua=UA_PC)["token"]
    call("GET", "/admin/login-security/mfa/users", token=T3, expect=403)
    call("POST", f"/admin/login-security/mfa/users/{uid}/reset", token=A)
    call("POST", f"/admin/login-security/mfa/users/{uid}/reset", token=A, expect=409)
    r = login("t226u", "T226@pass1", device=DEV, ua=UA_PC)
    check("mfa" in r, "đặt lại: thiết bị tin cậy hết hiệu lực")
    call("PUT", "/admin/login-security/mfa-policy", dict(POL, allow_email=False), token=A)
    m = login("t226u", "T226@pass1")["mfa"]
    check(m["methods"] == [] and m["can_enroll"] and m["must_enroll"] and m["email_masked"] is None, "chỉ cho ứng dụng, chưa cài: phải cài ngay khi đăng nhập")
    verify(m["challenge"], "email", "123456", expect=400)
    en = call("POST", "/auth/mfa/enroll", {"challenge": m["challenge"]})
    check(en["qr"].startswith("data:image/png;base64,"), "bước đăng nhập: mã QR cài ứng dụng")
    SECRET = en["secret"]
    r = verify(m["challenge"], "enroll", safe_totp(SECRET), trust=True)
    check(len(r["recovery_codes"]) == 10 and r["device_token"], "cài xong: vào phần mềm + 10 mã khôi phục + tin cậy thiết bị")
    check(sql(f"select method from login_sessions where user_id = {uid} order by id desc limit 1") == "mfa-enroll", "phiên mfa-enroll")
    T4 = r["token"]
    DEV2 = r["device_token"]

    # 10. Tắt ứng dụng: bắt buộc mà không còn email → không tắt được; chính sách tự bật → tắt được (cần mật khẩu).
    me = call("GET", "/auth/me/mfa", token=T4)
    check(me["enrolled"] and not me["can_disable"] and len(me["devices"]) == 1, "bắt buộc, chỉ ứng dụng: không tắt được")
    call("POST", "/auth/me/mfa/disable", {"password": "T226@pass1"}, token=T4, expect=400)
    call("PUT", "/admin/login-security/mfa-policy", dict(POL, mode="optional"), token=A)
    me = call("GET", "/auth/me/mfa", token=T4)
    check(me["can_disable"] and me["required"] and not me["mandatory"], "tự bật: tắt được")
    m = login("t226u", "T226@pass1")["mfa"]                                        # tự bật vẫn hỏi mã
    call("POST", "/auth/me/mfa/devices/revoke-all", token=T4)
    r = login("t226u", "T226@pass1", device=DEV2)
    check("mfa" in r, "tự bỏ tin cậy thiết bị")
    call("POST", "/auth/me/mfa/disable", {"password": "sai"}, token=T4, expect=400)
    call("POST", "/auth/me/mfa/disable", {"password": "T226@pass1"}, token=T4)
    r = login("t226u", "T226@pass1")
    check("token" in r, "đã tắt (tự bật): đăng nhập một bước")

    # 11. Ghi nhớ 0 ngày: bỏ tin cậy mọi thiết bị, không cho tin cậy.
    call("PUT", "/admin/login-security/mfa-policy", dict(POL, trusted_days=0), token=A)
    m = login("t226u", "T226@pass1")["mfa"]
    check(m["trusted_days"] == 0, "ghi nhớ 0 ngày")
    x = call("POST", "/auth/mfa/send-email", {"challenge": m["challenge"]})
    time.sleep(0.5)
    code = re.search(r"\b(\d{6})\b", mails[-1]["body"]).group(1)
    r = verify(m["challenge"], "email", code, trust=True)
    check(r["device_token"] is None, "ghi nhớ 0 ngày: không cấp mã thiết bị")
    check(sql(f"select count(*) from mfa_trusted_devices where user_id = {uid} and revoked_at is null") == "0", "không còn thiết bị tin cậy")

    # 12. Lịch sử phiên ghi cách đăng nhập; quản trị đặt lại mật khẩu bỏ tin cậy thiết bị.
    hist = call("GET", f"/admin/login-security/history?from={today}&to={today}&userId={uid}", token=A)
    methods = {h["method"] for h in hist}
    check({"password", "mfa-email", "mfa-totp", "mfa-recovery", "mfa-enroll", "trusted-device"} <= methods, f"lịch sử: {sorted(methods)}")
    check(sql(f"select count(*) from audit_log where entity_id = '{uid}' and action in ('mfa_enable', 'mfa_reset', 'mfa_disable', 'mfa_recovery_codes')") == "5",
          "nhật ký: bật (màn cá nhân + khi đăng nhập) / tạo lại mã / đặt lại / tắt")
    check(sql(f"select count(*) from users where role_id = {rid} and is_active") == str(int(others) + 1), "không đổi tài khoản khác")
    restore(A)
    r = login("t226u", "T226@pass1")
    check("token" in r, "trả chính sách mặc định (tắt)")
    print("TẤT CẢ OK")
elif step == "clean":
    A = login("admin", "Admin@123")["token"]
    restore(A)
    for uid in st.get("users", []):
        print(sql(f"delete from login_failures where user_id = {uid}; delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    print(sql("delete from mail_log where kind = 'mfa-code' and to_address = 't226u@example.test'"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select mfa_mode from login_policy"), sql("select count(*) from mail_settings where company_id = 1"))
    if os.path.exists(SP):
        os.remove(SP)
