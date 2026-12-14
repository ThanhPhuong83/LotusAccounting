# Thử live: đăng nhập bằng passkey (216) — cấu hình (kiểm nhập), thêm passkey (phiên mới, thử thách một lần, trùng, sai origin, thiếu xác minh người dùng),
# đăng nhập không mật khẩu (phiên 'passkey'), passkey lạ, chữ ký sai (đếm sai + đăng nhập sai), bộ đếm lùi (nghi sao chép), dùng lại thử thách,
# trang giả mạo, tài khoản khoá / ngừng hoạt động, passkey không tính là 2 lớp → hỏi mã (bước 1 = passkey), đổi tên / xoá, quản trị thu hồi, tắt.
# Thiết bị giả viết bằng Python thuần (ECDSA P-256 + CBOR) — không cần thư viện ngoài.
# Chạy: python -I tests/live/t257.py run | clean.
import base64, hashlib, json, os, secrets, struct, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state257.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
RP = "localhost"
ORIGIN = "http://localhost:5180"
DEFAULT_MFA = {"mode": "off", "role_ids": [], "admins": True, "allow_totp": True, "allow_email": True, "trusted_days": 30, "mail_company_id": None}
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None):
    headers = {"User-Agent": "t257-script", "X-Company-Id": "1"}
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


def login(u, p, expect=200):
    return call("POST", "/auth/login", {"username": u, "password": p}, expect=expect)


# ---------------- thiết bị passkey giả: ECDSA P-256 (Python thuần) ----------------
P = 0xffffffff00000001000000000000000000000000ffffffffffffffffffffffff
N = 0xffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551
A_ = P - 3
G = (0x6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296, 0x4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5)


def padd(p1, p2):
    if p1 is None:
        return p2
    if p2 is None:
        return p1
    if p1[0] == p2[0] and (p1[1] + p2[1]) % P == 0:
        return None
    if p1 == p2:
        l = (3 * p1[0] * p1[0] + A_) * pow(2 * p1[1], -1, P) % P
    else:
        l = (p2[1] - p1[1]) * pow(p2[0] - p1[0], -1, P) % P
    x = (l * l - p1[0] - p2[0]) % P
    return x, (l * (p1[0] - x) - p1[1]) % P


def pmul(k, pt):
    r = None
    while k:
        if k & 1:
            r = padd(r, pt)
        pt = padd(pt, pt)
        k >>= 1
    return r


def der_int(v):
    b = v.to_bytes((v.bit_length() + 8) // 8, "big")
    return b"\x02" + bytes([len(b)]) + b


def sign(d, msg):
    h = int.from_bytes(hashlib.sha256(msg).digest(), "big")
    while True:
        k = secrets.randbelow(N - 1) + 1
        r = pmul(k, G)[0] % N
        s = pow(k, -1, N) * (h + r * d) % N
        if r and s:
            body = der_int(r) + der_int(s)
            return b"\x30" + bytes([len(body)]) + body


def cbor(v):
    def head(major, n):
        if n < 24:
            return bytes([major << 5 | n])
        if n < 256:
            return bytes([major << 5 | 24, n])
        if n < 65536:
            return bytes([major << 5 | 25]) + n.to_bytes(2, "big")
        return bytes([major << 5 | 26]) + n.to_bytes(4, "big")
    if isinstance(v, bool):
        return b"\xf5" if v else b"\xf4"
    if isinstance(v, int):
        return head(0, v) if v >= 0 else head(1, -1 - v)
    if isinstance(v, bytes):
        return head(2, len(v)) + v
    if isinstance(v, str):
        e = v.encode()
        return head(3, len(e)) + e
    if isinstance(v, dict):
        return head(5, len(v)) + b"".join(cbor(k) + cbor(x) for k, x in v.items())
    raise TypeError(v)


def b64u(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode()


def ub64(s):
    return base64.urlsafe_b64decode(s + "=" * (-len(s) % 4))


class Key:
    def __init__(self):
        self.d = secrets.randbelow(N - 1) + 1
        self.q = pmul(self.d, G)
        self.cred = secrets.token_bytes(32)
        self.count = 0
        self.handle = None

    def cose(self):
        return cbor({1: 2, 3: -7, -1: 1, -2: self.q[0].to_bytes(32, "big"), -3: self.q[1].to_bytes(32, "big")})

    def auth_data(self, flags, with_cred=False, rp=RP):
        a = hashlib.sha256(rp.encode()).digest() + bytes([flags]) + struct.pack(">I", self.count)
        if with_cred:
            a += b"\x00" * 16 + struct.pack(">H", len(self.cred)) + self.cred + self.cose()
        return a

    def create(self, opts, origin=ORIGIN, flags=0x45):
        pk = opts["public_key"]
        self.handle = ub64(pk["user"]["id"])
        cdj = json.dumps({"type": "webauthn.create", "challenge": pk["challenge"], "origin": origin}).encode()
        att = cbor({"fmt": "none", "attStmt": {}, "authData": self.auth_data(flags, True)})
        return {"client_data_json": b64u(cdj), "attestation_object": b64u(att), "transports": ["internal"]}

    def get(self, opts, origin=ORIGIN, flags=0x05, bump=1, bad_sig=False, rp=RP):
        self.count += bump
        cdj = json.dumps({"type": "webauthn.get", "challenge": opts["public_key"]["challenge"], "origin": origin}).encode()
        ad = self.auth_data(flags, rp=rp)
        sig = sign(self.d if not bad_sig else self.d + 1, ad + hashlib.sha256(cdj).digest())
        return {"id": b64u(self.cred), "client_data_json": b64u(cdj), "authenticator_data": b64u(ad), "signature": b64u(sig),
                "user_handle": b64u(self.handle) if self.handle else None}


def settings(**kw):
    s = {"enabled": True, "rp_id": RP, "rp_name": "ERP thu 257", "origins": [ORIGIN], "counts_as_mfa": True, "fresh_minutes": 15}
    s.update(kw)
    return s


def pk_login(key, expect=200, **kw):
    o = call("POST", "/auth/passkey/options")
    return call("POST", "/auth/passkey/login", key.get(o, **kw), expect=expect)


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")["token"]
    st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log"))
    st["cl_from"] = int(sql("select coalesce(max(id), 0) from change_log"))
    st["fail_from"] = int(sql("select coalesce(max(id), 0) from login_failures"))
    st["ch_from"] = int(sql("select coalesce(max(id), 0) from passkey_challenges")); save()
    g = call("GET", "/admin/login-security/passkeys", token=A)
    check(not g["settings"]["Enabled"] and g["settings"]["CountsAsMfa"] and g["settings"]["FreshMinutes"] == 15, "mặc định tắt, tính là 2 lớp, 15 phút")
    st["role"] = call("POST", "/roles", {"code": "T257R", "name": "Thu passkey 257", "permissions": ["voucher.view"]}, token=A)["id"]; save()
    uid = call("POST", "/users", {"must_change_password": False, "username": "t257u", "full_name": "Thu Passkey 257", "email": "t257u@lotus.test", "password": "Erp@pass1",
                                  "role_id": st["role"], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
    st["users"] = [uid]; save()

    # 1. Cấu hình.
    call("POST", "/auth/passkey/options", expect=404)
    check(call("GET", "/auth/passkey/config")["enabled"] is False, "trang đăng nhập: chưa bật")
    call("PUT", "/admin/login-security/passkeys/settings", settings(rp_id=None), token=A, expect=400)
    call("PUT", "/admin/login-security/passkeys/settings", settings(origins=[]), token=A, expect=400)
    r = call("PUT", "/admin/login-security/passkeys/settings", settings(origins=["http://erp.lotus.test"]), token=A, expect=400)
    check("https" in r["message"], "http ngoài localhost → 400")
    call("PUT", "/admin/login-security/passkeys/settings", settings(rp_id="https://localhost"), token=A, expect=400)
    call("PUT", "/admin/login-security/passkeys/settings", settings(origins=["https://khac.test"]), token=A, expect=400)
    call("PUT", "/admin/login-security/passkeys/settings", settings(origins=[ORIGIN + "/"]), token=A, expect=400)
    call("PUT", "/admin/login-security/passkeys/settings", settings(), token=A)
    check(call("GET", "/auth/passkey/config")["enabled"] is True, "bật: trang đăng nhập hiện nút passkey")

    # 2. Thêm passkey.
    U = login("t257u", "Erp@pass1")["token"]
    me = call("GET", "/auth/me/passkeys", token=U)
    check(me["enabled"] and me["fresh"] and me["passkeys"] == [], "phiên mới: được thêm, chưa có passkey")
    k = Key()
    o = call("POST", "/auth/me/passkeys/options", token=U)
    pk = o["public_key"]
    check(pk["rp"]["id"] == RP and pk["authenticatorSelection"]["userVerification"] == "required" and pk["authenticatorSelection"]["residentKey"] == "required"
          and pk["attestation"] == "none" and [p["alg"] for p in pk["pubKeyCredParams"]] == [-7, -257] and pk["user"]["name"] == "t257u", "tuỳ chọn đăng ký đúng chuẩn")
    check(len(ub64(pk["user"]["id"])) == 32 and str(uid) not in pk["user"]["id"], "user handle ngẫu nhiên 32 byte (không lộ id)")
    call("POST", "/auth/me/passkeys", dict(k.create(o), name=""), token=U, expect=400)
    r = call("POST", "/auth/me/passkeys", dict(k.create(o, origin="https://gia-mao.test"), name="Laptop"), token=U, expect=(400, 410))
    o = call("POST", "/auth/me/passkeys/options", token=U)
    r = call("POST", "/auth/me/passkeys", dict(k.create(o, origin="https://gia-mao.test"), name="Laptop"), token=U, expect=400)
    check("chưa được khai báo" in r["message"], "đăng ký từ trang lạ → từ chối")
    o = call("POST", "/auth/me/passkeys/options", token=U)
    r = call("POST", "/auth/me/passkeys", dict(k.create(o, flags=0x41), name="Laptop"), token=U, expect=400)
    check("xác minh người dùng" in r["message"], "thiết bị không xác minh người dùng → từ chối")
    o = call("POST", "/auth/me/passkeys/options", token=U)
    body = dict(k.create(o), name="Laptop t257")
    pid = call("POST", "/auth/me/passkeys", body, token=U)["id"]
    call("POST", "/auth/me/passkeys", body, token=U, expect=410)
    o = call("POST", "/auth/me/passkeys/options", token=U)
    check([e["id"] for e in o["public_key"]["excludeCredentials"]] == [b64u(k.cred)], "lần sau: loại trừ passkey đã có")
    call("POST", "/auth/me/passkeys", dict(k.create(o), name="Trung"), token=U, expect=409)
    check(sql(f"select alg || '/' || sign_count || '/' || name from user_passkeys where user_id = {uid}") == "-7/0/Laptop t257", "lưu khoá ES256")
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'passkey_add' and entity_id = '{uid}'") == "1", "kiểm toán thêm passkey")

    # 3. Đăng nhập không mật khẩu.
    r = pk_login(k)
    check(r["user"]["username"] == "t257u" and r["token"], "đăng nhập bằng passkey → vào t257u")
    check(sql(f"select method from login_sessions where user_id = {uid} order by id desc limit 1") == "passkey", "phiên ghi 'passkey'")
    check(sql(f"select sign_count || '/' || (last_used_at is not null) from user_passkeys where id = {pid}") == "1/true", "cập nhật bộ đếm + lần dùng")
    o = call("POST", "/auth/passkey/options")
    check(o["public_key"]["userVerification"] == "required" and o["public_key"]["allowCredentials"] == [] and o["public_key"]["rpId"] == RP, "tuỳ chọn đăng nhập: không lộ tài khoản")
    body = k.get(o)
    call("POST", "/auth/passkey/login", body)
    call("POST", "/auth/passkey/login", body, expect=410)
    stranger = Key(); stranger.handle = secrets.token_bytes(32)
    r = pk_login(stranger, expect=401)
    check("không còn trên hệ thống" in r["message"], "passkey lạ → 401")
    before = int(sql(f"select failed_count from users where id = {uid}"))
    r = pk_login(k, expect=401, bad_sig=True)
    check("Chữ ký" in r["message"] and int(sql(f"select failed_count from users where id = {uid}")) == before + 1, "chữ ký sai → 401, cộng đếm sai")
    r = pk_login(k, expect=401, origin="https://gia-mao.test")
    check("chưa được khai báo" in r["message"], "trang giả mạo → 401")
    r = pk_login(k, expect=401, flags=0x01)
    check("xác minh người dùng" in r["message"], "thiếu xác minh người dùng → 401")
    r = pk_login(k, expect=401, rp="lotus.test")
    check("RP ID" in r["message"], "khác RP ID → 401")
    pk_login(k)
    check(sql(f"select failed_count from users where id = {uid}") == "0", "đăng nhập đúng: xoá đếm sai")
    r = pk_login(k, expect=401, bump=-3)
    check("sao chép" in r["message"], "bộ đếm lùi → 401 (nghi sao chép)")
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'passkey_clone_suspected'") == "1", "kiểm toán nghi sao chép")
    k.count += 10
    h = k.handle; k.handle = secrets.token_bytes(32)
    r = pk_login(k, expect=401)
    check("không khớp tài khoản" in r["message"], "user handle khác → 401")
    k.handle = h
    check(int(sql(f"select count(*) from login_failures where id > {st['fail_from']} and reason = 'passkey'")) >= 7, "ghi đăng nhập sai lý do passkey")

    # 4. Khoá / ngừng hoạt động.
    sql(f"update users set locked_at = now(), locked_until = now() + interval '30 minutes', failed_count = 5 where id = {uid}")
    pk_login(k, expect=423)
    sql(f"update users set locked_at = null, locked_until = null, failed_count = 0, is_active = false where id = {uid}")
    pk_login(k, expect=403)
    sql(f"update users set is_active = true where id = {uid}")

    # 5. Không tính là 2 lớp: chính sách bắt buộc 2 lớp → hỏi mã sau passkey.
    call("PUT", "/admin/login-security/passkeys/settings", settings(counts_as_mfa=False), token=A)
    call("PUT", "/admin/login-security/mfa-policy", dict(DEFAULT_MFA, mode="all", admins=False, allow_email=False), token=A)
    r = pk_login(k)
    check("mfa" in r and r["mfa"]["can_enroll"], "passkey không tính 2 lớp → hỏi lớp 2")
    check(sql(f"select first_factor from mfa_challenges where user_id = {uid} order by id desc limit 1") == "passkey", "thử thách nhớ bước 1 = passkey")
    call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)
    call("PUT", "/admin/login-security/passkeys/settings", settings(), token=A)

    # 6. Phiên cũ không thêm được passkey.
    U = login("t257u", "Erp@pass1")["token"]   # một phiên mỗi tài khoản: các lần đăng nhập passkey ở trên đã kết thúc phiên cũ
    call("PUT", "/admin/login-security/passkeys/settings", settings(fresh_minutes=1), token=A)
    sql(f"update login_sessions set login_at = now() - interval '5 minutes' where user_id = {uid}")
    check(call("GET", "/auth/me/passkeys", token=U)["fresh"] is False, "phiên quá 1 phút: không còn mới")
    r = call("POST", "/auth/me/passkeys/options", token=U, expect=403)
    check("đăng nhập lại" in r["message"], "phiên cũ → 403")
    call("PUT", "/admin/login-security/passkeys/settings", settings(), token=A)

    # 7. Đổi tên, quản trị xem / thu hồi, đổi RP ID cảnh báo, tắt.
    call("PUT", f"/auth/me/passkeys/{pid}", {"name": "Laptop mới"}, token=U)
    call("PUT", f"/auth/me/passkeys/{pid}", {"name": "x" * 101}, token=U, expect=400)
    call("PUT", f"/auth/me/passkeys/{pid}", {"name": "Lấy của người khác"}, token=A, expect=404)
    g = call("GET", "/admin/login-security/passkeys", token=A)
    check(any(p["username"] == "t257u" and p["name"] == "Laptop mới" for p in g["passkeys"]), "quản trị thấy passkey")
    r = call("PUT", "/admin/login-security/passkeys/settings", settings(rp_id="lotus.test", origins=["https://erp.lotus.test"]), token=A)
    check(r["rp_changed_warning"] and "thêm lại" in r["rp_changed_warning"], "đổi RP ID → cảnh báo passkey cũ hết dùng")
    r = pk_login(k, expect=401)
    call("PUT", "/admin/login-security/passkeys/settings", settings(), token=A)
    call("DELETE", f"/admin/login-security/passkeys/{pid}", token=A)
    pk_login(k, expect=401)
    call("DELETE", f"/auth/me/passkeys/{pid}", token=U, expect=404)
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'passkey_remove' and entity_id = '{uid}'") == "1", "kiểm toán thu hồi")
    call("PUT", "/admin/login-security/passkeys/settings", settings(enabled=False), token=A)
    call("POST", "/auth/passkey/options", expect=404)
    call("POST", "/auth/me/passkeys/options", token=U, expect=400)
    print("TẤT CẢ OK")

elif step == "clean":
    sql("update passkey_settings set enabled = false, rp_id = null, rp_name = null, origins = '{}', counts_as_mfa = true, fresh_minutes = 15, updated_at = null, updated_by = null where id = 1")
    if st.get("audit_from") is not None:
        A = login("admin", "Admin@123")["token"]
        call("PUT", "/admin/login-security/mfa-policy", DEFAULT_MFA, token=A)
        us = ",".join(f"'{u}'" for u in st.get("users", [])) or "''"
        for uid in st.get("users", []):
            print(sql(f"delete from login_sessions where user_id = {uid}; delete from login_failures where user_id = {uid}; delete from mfa_challenges where user_id = {uid}; "
                      f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
        if st.get("role"):
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st['role']}'; delete from roles where id = {st['role']}"))
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('passkey_settings', 'mfa_policy', 'login_policy')"))
        print(sql(f"delete from audit_log where id > {st['audit_from']} and action = 'login_failed' and detail like '(passkey)%'"))
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name = 'passkey_settings' or (table_name = 'users' and row_id in ({us})) "
                  f"or (table_name = 'user_companies' and split_part(row_id, ',', 1) in ({us})) or table_name = 'login_policy' "
                  f"or (table_name = 'roles' and row_id = '{st.get('role') or ''}'))"))
        print(sql(f"delete from login_failures where id > {st['fail_from']}"))
        print(sql(f"delete from passkey_challenges where id > {st['ch_from']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select enabled from passkey_settings"), sql("select count(*) from user_passkeys"), sql("select mfa_mode from login_policy"))
    if os.path.exists(SP):
        os.remove(SP)
