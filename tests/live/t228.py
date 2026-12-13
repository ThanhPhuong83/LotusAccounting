# Thử live: chính sách mật khẩu (184) — mặc định giữ quy tắc cũ, mật khẩu do quản trị đặt bắt đổi ở lần đăng nhập đầu (thử thách, chưa cấp phiên),
# nhóm ký tự / độ dài / mật khẩu phổ biến / không dùng lại, hết hạn + nhắc (chỉ nhắc, vẫn cho vào), không đạt chính sách hiện hành → nhắc,
# quản trị yêu cầu đổi / đặt lại, tình trạng từng tài khoản, nhật ký.
# Chạy: python -I tests/live/t228.py run | clean.  (đổi chính sách mật khẩu chung — run tự trả mặc định cuối kịch bản, clean cũng trả)
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state228.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}
DEFAULT = {"min_length": 8, "require_letter": True, "require_upper": False, "require_lower": False, "require_digit": True, "require_special": False,
           "expire_days": 0, "remind_days": 7, "history": 0, "block_common": False, "force_change": True}
STRICT = dict(DEFAULT, min_length=12, require_upper=True, require_lower=True, require_special=True, expire_days=30, remind_days=7, history=3,
              block_common=True)


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None):
    headers = {"User-Agent": "t228-script", "X-Company-Id": "1"}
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


def sessions(uid):
    return int(sql(f"select count(*) from login_sessions where user_id = {uid}"))


def user_input(**kw):
    return dict({"username": "t228u", "full_name": "Nguoi dung mat khau 228", "email": None, "password": None, "role_id": st["role"],
                 "is_admin": False, "is_active": True, "company_ids": [1]}, **kw)


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")["token"]
    st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log")); save()

    # 1. Mặc định: đúng quy tắc trước 184.
    g = call("GET", "/admin/login-security/password-policy", token=A)
    check(g["policy"] == dict(DEFAULT, max_length=128) and g["rules"] == "Tối thiểu 8 ký tự, gồm chữ và số." and g["common_count"] > 9000,
          "mặc định: 8 ký tự, chữ + số, không hết hạn, không cấm dùng lại, bắt đổi khi quản trị đặt; danh sách phổ biến đóng gói")
    for bad, why in ((dict(DEFAULT, min_length=6), "Độ dài tối thiểu"), (dict(DEFAULT, expire_days=7, remind_days=7), "nhỏ hơn số ngày hết hạn"),
                     (dict(DEFAULT, history=25), "không được dùng lại")):
        r = call("PUT", "/admin/login-security/password-policy", bad, token=A, expect=400)
        check(why in json.dumps(r, ensure_ascii=False), "chặn tham số: " + why)
    st["role"] = [r for r in call("GET", "/roles", token=A) if "sys.admin" not in r["permissions"]][0]["id"]; save()

    # 2. Quản trị tạo tài khoản (không gửi cờ) → theo chính sách: phải đổi ở lần đăng nhập đầu.
    call("POST", "/users", user_input(password="abc"), token=A, expect=400)
    st["uid"] = uid = call("POST", "/users", user_input(password="tam228abcd"), token=A)["id"]; save()
    check(sql(f"select must_change_password from users where id = {uid}") == "t", "tài khoản mới: phải đổi mật khẩu (mặc định chính sách)")
    n0 = sessions(uid)
    r = login("t228u", "tam228abcd")
    check("password_change" in r and "token" not in r and sessions(uid) == n0, "đăng nhập: trả bước đặt mật khẩu mới, chưa cấp phiên")
    ch = r["password_change"]
    check(ch["rules"] == "Tối thiểu 8 ký tự, gồm chữ và số." and ch["policy"]["min_length"] == 8, "bước đổi mật khẩu kèm quy tắc")
    r = call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "ngan"}, expect=400)
    r = call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "tam228abcd"}, expect=400)
    r = call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "thu228abcd"})
    check(r.get("token") and sessions(uid) == n0 + 1 and sql(f"select must_change_password from users where id = {uid}") == "f",
          "đặt mật khẩu mới → cấp phiên, bỏ cờ phải đổi")
    call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "thu228abce"}, expect=410)
    check(sql(f"select count(*) from password_history where user_id = {uid}") == "1", "mật khẩu cũ lưu băm vào lịch sử")
    T = login("t228u", "thu228abcd")["token"]
    me = call("GET", "/auth/me/password", token=T)
    check(me["status"] == "ok" and me["expires_at"] is None and me["message"] is None, "tình trạng: đạt, không hết hạn")

    # 3. Siết chính sách: mật khẩu hiện tại không đạt → chỉ nhắc, vẫn đăng nhập được.
    call("PUT", "/admin/login-security/password-policy", STRICT, token=A)
    T = login("t228u", "thu228abcd")["token"]
    me = call("GET", "/auth/me/password", token=T)
    check(me["status"] == "weak" and "không đạt chính sách" in me["message"], "mật khẩu cũ không đạt chính sách mới: nhắc, vẫn vào")
    check(me["rules"] == "Tối thiểu 12 ký tự, gồm chữ hoa, chữ thường, số và ký tự đặc biệt. Không trùng 3 mật khẩu gần nhất. "
                         "Không dùng mật khẩu phổ biến. Đổi mật khẩu sau mỗi 30 ngày.", "mô tả quy tắc: " + me["rules"])
    cp = lambda new, expect=200: call("POST", "/auth/change-password", {"current_password": cur[0], "new_password": new}, token=T, expect=expect)
    cur = ["thu228abcd"]
    cp("Ngan-228", 400)
    cp("thu228abcdefgh", 400)
    cp("Password@2026!", 400)             # phổ biến: phần chữ "password"
    cp("Qwerty#123456", 400)
    cp("Sen-Hong-228-A")
    cur[0] = "Sen-Hong-228-A"
    T = login("t228u", cur[0])["token"]
    me = call("GET", "/auth/me/password", token=T)
    check(me["status"] == "ok" and me["days_left"] == 30, "đổi mật khẩu đạt: hết hạn sau 30 ngày")
    cp("Sen-Hong-228-A", 400)             # trùng mật khẩu hiện tại
    cp("Lua-Vang-228-B")
    cur[0] = "Lua-Vang-228-B"; T = login("t228u", cur[0])["token"]
    cp("Sen-Hong-228-A", 400)             # trùng 3 mật khẩu gần nhất
    cp("Gio-Xanh-228-C")
    cur[0] = "Gio-Xanh-228-C"; T = login("t228u", cur[0])["token"]
    cp("Sen-Hong-228-A", 400)
    cp("May-Trang-228-D")
    cur[0] = "May-Trang-228-D"; T = login("t228u", cur[0])["token"]
    cp("Sen-Hong-228-A")                  # đã ra khỏi 3 mật khẩu gần nhất
    cur[0] = "Sen-Hong-228-A"
    check(sql(f"select count(*) from password_history where user_id = {uid}") == "6", "lịch sử giữ băm các lần đổi")

    # 4. Hết hạn: chỉ nhắc, vẫn cho vào.
    sql(f"update users set password_changed_at = now() - interval '25 days' where id = {uid}")
    T = login("t228u", cur[0])["token"]
    me = call("GET", "/auth/me/password", token=T)
    check(me["status"] == "expiring" and me["days_left"] == 5 and me["message"].startswith("Mật khẩu sẽ hết hạn sau 5 ngày"), "sắp hết hạn: nhắc trước 7 ngày")
    sql(f"update users set password_changed_at = now() - interval '31 days' where id = {uid}")
    r = login("t228u", cur[0])
    check("token" in r, "đã hết hạn: vẫn đăng nhập được (chỉ nhắc)")
    T = r["token"]
    me = call("GET", "/auth/me/password", token=T)
    check(me["status"] == "expired" and me["message"].startswith("Mật khẩu đã hết hạn"), "đã hết hạn: nhắc đổi")
    users = {u["username"]: u for u in call("GET", "/admin/login-security/password/users", token=A)}
    check(users["t228u"]["status"] == "expired" and users["t228u"]["status_label"] == "Đã hết hạn", "quản trị: thấy tài khoản hết hạn")
    cp("Mua-Thu-228-E")
    cur[0] = "Mua-Thu-228-E"

    # 5. Quản trị đặt lại / yêu cầu đổi.
    call("PUT", f"/users/{uid}", user_input(password="ngan1"), token=A, expect=400)
    call("PUT", f"/users/{uid}", user_input(password="Reset-Pass-228-X"), token=A)
    check(sql(f"select must_change_password from users where id = {uid}") == "t", "quản trị đặt lại mật khẩu: phải đổi (mặc định)")
    call("PUT", f"/users/{uid}", user_input(password="Reset-Pass-228-Y", must_change_password=False), token=A)
    check(sql(f"select must_change_password from users where id = {uid}") == "f", "quản trị bỏ chọn: không bắt đổi")
    r = login("t228u", "Reset-Pass-228-Y")
    check("token" in r, "đăng nhập thẳng khi không bắt đổi")
    call("POST", f"/admin/login-security/password/users/{uid}/require-change", {"require": True}, token=A)
    users = {u["username"]: u for u in call("GET", "/admin/login-security/password/users", token=A)}
    check(users["t228u"]["status"] == "must_change", "quản trị yêu cầu đổi: tình trạng phải đổi")
    ch = login("t228u", "Reset-Pass-228-Y")["password_change"]
    for i in range(5):
        call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "yeu"}, expect=400)
    call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "Dung-Roi-228-Z"}, expect=410)
    ch = login("t228u", "Reset-Pass-228-Y")["password_change"]
    r = call("POST", "/auth/password-change/complete", {"challenge": ch["challenge"], "new_password": "Dung-Roi-228-Z"})
    check(r.get("token") and r["user"]["username"] == "t228u", "đổi xong: vào phần mềm")
    # Sửa tài khoản không gửi mật khẩu, không gửi cờ: giữ nguyên.
    call("PUT", f"/users/{uid}", user_input(), token=A)
    check(sql(f"select must_change_password from users where id = {uid}") == "f", "sửa tài khoản không đặt mật khẩu: giữ nguyên cờ")
    check(login("t228u", "Dung-Roi-228-Z").get("token"), "đăng nhập bằng mật khẩu mới")

    # 6. Nhật ký.
    acts = sql(f"select string_agg(distinct action, ',' order by action) from audit_log where id > {st['audit_from']} "
               f"and (entity = 'password_policy' or entity_id = '{uid}' or action like 'login_password%')")
    check(all(a in acts for a in ("update", "change_password", "require_password_change", "login_password_change_required")), "nhật ký: " + acts)

    call("PUT", "/admin/login-security/password-policy", DEFAULT, token=A)
    print("TẤT CẢ OK")
elif step == "clean":
    A = login("admin", "Admin@123")["token"]
    call("PUT", "/admin/login-security/password-policy", DEFAULT, token=A)
    if st.get("uid"):
        uid = st["uid"]
        print(sql(f"delete from login_sessions where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity = 'password_policy'"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select pw_min_length||'/'||pw_expire_days||'/'||pw_history||'/'||pw_block_common from login_policy"),
          sql("select count(*) from password_history"))
    if os.path.exists(SP):
        os.remove(SP)
