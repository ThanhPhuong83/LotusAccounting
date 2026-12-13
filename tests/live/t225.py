# Thử live: phiên đăng nhập (181) — phiên trong token, một phiên mỗi tài khoản, quản trị kết thúc phiên, khoá tài khoản sau N lần sai + mở khoá,
# không thao tác quá giới hạn, khoá tài khoản / đặt lại mật khẩu / tự đổi mật khẩu kết thúc phiên, đăng xuất, lịch sử, đăng nhập sai, chính sách.
# Chạy: python -I tests/live/t225.py run | clean.  (đổi chính sách đăng nhập chung — run tự trả về mặc định cuối kịch bản, clean cũng trả)
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state225.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"users": []}
DEFAULT_POLICY = {"single_session": True, "session_hours": 10, "idle_minutes": 0, "max_failed": 5, "lock_minutes": 10, "history_days": 180}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, ua="t225-script"):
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


def login(u, p, expect=200, ua="t225-script"):
    r = call("POST", "/auth/login", {"username": u, "password": p}, expect=expect, ua=ua)
    return r["token"] if expect == 200 else r


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)
    roles = call("GET", "/roles", token=A)
    rid = next(r["id"] for r in roles if "sys.admin" not in r["permissions"])
    uid = call("POST", "/users", {"must_change_password": False, "username": "t225u", "full_name": "Nguoi dung thu 225", "email": None, "password": "T225@pass1", "role_id": rid,
                                  "is_admin": False, "is_active": True, "company_ids": []}, token=A)["id"]
    st["users"].append(uid); save()
    U = lambda: dict(must_change_password=False, username="t225u", full_name="Nguoi dung thu 225", email=None, password=None, role_id=rid, is_admin=False, is_active=True, company_ids=[])

    # 1. Một phiên mỗi tài khoản: đăng nhập lần 2 kết thúc phiên 1 (401 kèm lý do).
    t1 = login("t225u", "T225@pass1", ua="Mozilla/5.0 (Windows NT 10.0) Chrome/140.0")
    call("GET", "/auth/me", token=t1)
    t2 = login("t225u", "T225@pass1", ua="Mozilla/5.0 (Linux; Android 15) Chrome/140.0 Mobile")
    r = call("GET", "/auth/me", token=t1, expect=401)
    check(r["code"] == "session_ended" and "nơi khác" in r["message"], f"phiên 1 bị kết thúc do đăng nhập nơi khác: {r['message']}")
    call("GET", "/auth/me", token=t2)
    act = call("GET", "/admin/login-security/sessions", token=A)
    mine = [s for s in act if s["user_id"] == uid]
    check(len(mine) == 1 and mine[0]["online"] and mine[0]["ip"], f"đang hoạt động: một phiên online ({len(mine)})")

    # 2. Chính sách cho nhiều phiên; tự kết thúc các phiên khác.
    call("PUT", "/admin/login-security/policy", dict(DEFAULT_POLICY, single_session=False), token=A)
    t3 = login("t225u", "T225@pass1")
    call("GET", "/auth/me", token=t2)
    ms = call("GET", "/auth/me/sessions", token=t3)
    check(sum(1 for s in ms if s["active"]) == 2 and sum(1 for s in ms if s["current"]) == 1 and any(s["end_reason"] == "new-login" for s in ms),
          "phiên của tôi: 2 còn hiệu lực, 1 đã kết thúc do đăng nhập nơi khác")
    x = call("POST", "/auth/me/sessions/revoke-others", token=t3)
    check(x["revoked"] == 1, "tự kết thúc 1 phiên khác")
    call("GET", "/auth/me", token=t2, expect=401)
    call("GET", "/auth/me", token=t3)

    # 3. Quản trị kết thúc một phiên.
    sid3 = [s for s in call("GET", "/admin/login-security/sessions", token=A) if s["user_id"] == uid][0]["id"]
    call("POST", f"/admin/login-security/sessions/{sid3}/revoke", token=A)
    r = call("GET", "/auth/me", token=t3, expect=401)
    check("quản trị" in r["message"], "phiên bị quản trị kết thúc")
    call("POST", f"/admin/login-security/sessions/{sid3}/revoke", token=A, expect=409)
    # Không có quyền quản trị → không xem được phiên.
    t4 = login("t225u", "T225@pass1")
    call("GET", "/admin/login-security/sessions", token=t4, expect=403)

    # 4. Đăng xuất.
    call("POST", "/auth/logout", token=t4)
    call("GET", "/auth/me", token=t4, expect=401)

    # 5. Khoá sau 5 lần sai (khoá đến khi quản trị mở): mật khẩu đúng cũng không vào được; mở khoá.
    call("PUT", "/admin/login-security/policy", dict(DEFAULT_POLICY, lock_minutes=0), token=A)
    for i in range(4):
        login("t225u", "sai-mat-khau", expect=401)
    r = login("t225u", "sai-mat-khau", expect=423)
    check("liên hệ quản trị" in r["message"], "lần sai thứ 5: khoá tài khoản")
    login("t225u", "T225@pass1", expect=423)
    lk = call("GET", "/admin/login-security/locked", token=A)
    check(any(l["id"] == uid and l["locked_until"] is None and l["failed_count"] == 5 for l in lk), "danh sách tài khoản bị khoá")
    users = call("GET", "/users", token=A)
    check(next(u for u in users if u["id"] == uid)["locked"], "danh sách người dùng: đang khoá")
    call("POST", f"/admin/login-security/users/{uid}/unlock", token=A)
    call("POST", f"/admin/login-security/users/{uid}/unlock", token=A, expect=409)
    t5 = login("t225u", "T225@pass1")
    check(sql(f"select failed_count from users where id = {uid}") == "0", "đăng nhập đúng: đếm lại số lần sai")
    # Khoá có thời hạn: hết hạn thì vào lại được.
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)
    for i in range(4):
        login("t225u", "sai", expect=401)
    r = login("t225u", "sai", expect=423)
    check("thử lại sau" in r["message"], "khoá 10 phút")
    sql(f"update users set locked_until = now() - interval '1 minute' where id = {uid}")
    login("t225u", "T225@pass1")
    login("khong-ton-tai-225", "x", expect=401)
    import datetime
    today = datetime.date.today().isoformat()
    fl = call("GET", f"/admin/login-security/failures?from={today}&to={today}", token=A)
    reasons = {f["reason"] for f in fl if f["username"] in ("t225u", "khong-ton-tai-225")}
    check(reasons >= {"password", "locked", "unknown"}, f"đăng nhập sai: lý do {sorted(reasons)}")

    # 6. Không thao tác quá giới hạn.
    call("PUT", "/admin/login-security/policy", dict(DEFAULT_POLICY, idle_minutes=4), token=A, expect=400)
    call("PUT", "/admin/login-security/policy", dict(DEFAULT_POLICY, idle_minutes=30), token=A)
    t6 = login("t225u", "T225@pass1")
    sid6 = sql(f"select sid from login_sessions where user_id = {uid} order by id desc limit 1")
    sql(f"update login_sessions set last_seen_at = now() - interval '31 minutes' where sid = '{sid6}'")
    r = call("GET", "/auth/me", token=t6, expect=401)
    check("30 phút" in r["message"], "không thao tác 31 phút: kết thúc phiên")
    check(sql(f"select revoked_reason from login_sessions where sid = '{sid6}'") == "idle", "ghi lý do idle")
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)

    # 7. Tự đổi mật khẩu: kết thúc phiên khác, giữ phiên đang dùng.
    call("PUT", "/admin/login-security/policy", dict(DEFAULT_POLICY, single_session=False), token=A)
    t7 = login("t225u", "T225@pass1")
    t8 = login("t225u", "T225@pass1")
    call("POST", "/auth/change-password", {"current_password": "T225@pass1", "new_password": "T225@pass2"}, token=t8)
    r = call("GET", "/auth/me", token=t7, expect=401)
    check("Mật khẩu" in r["message"], "đổi mật khẩu: phiên khác kết thúc")
    call("GET", "/auth/me", token=t8)
    # Quản trị đặt lại mật khẩu → kết thúc mọi phiên.
    call("PUT", f"/users/{uid}", dict(U(), password="T225@pass3"), token=A)
    call("GET", "/auth/me", token=t8, expect=401)
    # Khoá tài khoản → kết thúc mọi phiên; đăng nhập bị chặn.
    t9 = login("t225u", "T225@pass3")
    call("PUT", f"/users/{uid}", dict(U(), is_active=False), token=A)
    r = call("GET", "/auth/me", token=t9, expect=401)
    check("bị khoá" in r["message"], "khoá tài khoản: phiên kết thúc")
    login("t225u", "T225@pass3", expect=403)
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)

    # 8. Lịch sử đăng nhập: các phiên với lý do kết thúc.
    hist = [h for h in call("GET", f"/admin/login-security/history?from={today}&to={today}&userId={uid}", token=A)]
    labels = {h["end_reason"] for h in hist}
    check({"new-login", "self", "admin", "logout", "idle", "password-change", "password-reset", "disabled"} <= labels, f"lịch sử: lý do {sorted(l for l in labels if l)}")
    check(any("Android" in (h["user_agent"] or "") for h in hist), "lịch sử ghi thiết bị")
    call("GET", "/auth/me", token=A)
    print("TẤT CẢ OK")
elif step == "clean":
    A = login("admin", "Admin@123")
    call("PUT", "/admin/login-security/policy", DEFAULT_POLICY, token=A)
    for uid in st.get("users", []):
        print(sql(f"delete from login_failures where user_id = {uid}; delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    print(sql("delete from login_failures where username = 'khong-ton-tai-225'"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if os.path.exists(SP):
        os.remove(SP)
