# Thử live: giới hạn IP (188) — dải chung, miễn quản trị, vai trò miễn / dải riêng; kiểm tra nhập, không cho quản trị tự khoá mình, thử địa chỉ,
# chặn đăng nhập ngoài dải (ghi "Đăng nhập sai" lý do ip), phiên đang dùng ra ngoài dải → kết thúc (lý do ip), nhật ký.
# Địa chỉ giả bằng X-Forwarded-For (API tin máy chủ web cùng máy — script chạy trên localhost). Văn phòng 203.0.113.0/24, nhà 198.51.100.7.
# Chạy: python -I tests/live/t232.py run | clean.  (run luôn trả chính sách IP về tắt ở cuối / khi lỗi; clean cũng trả)
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state232.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}
OFFICE, HOME, OTHER = "203.0.113.9", "198.51.100.7", "192.0.2.1"


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


class Stop(Exception):
    pass


def call(method, path, body=None, expect=200, token=None, ip=None):
    headers = {"User-Agent": "t232-script", "X-Company-Id": "1"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if ip:
        headers["X-Forwarded-For"] = ip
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path}{' @' + ip if ip else ''} -> {code} {txt[:220] if not ok or code >= 400 else ''}")
    if not ok:
        raise Stop()
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        raise Stop()


def login(u, p, expect=200, ip=None):
    r = call("POST", "/auth/login", {"username": u, "password": p}, expect=expect, ip=ip)
    return r["token"] if expect == 200 else r


def pol(enabled=True, admins=False, ranges=None, roles=None):
    return {"enabled": enabled, "admins_exempt": admins, "ranges": ranges if ranges is not None else [{"range": "203.0.113.0/24", "note": "Văn phòng"}],
            "roles": roles or []}


def off():
    # Tắt bằng SQL (không phụ thuộc địa chỉ / phiên) — dùng khi dọn.
    sql("update login_policy set ip_enabled = false, ip_ranges = '[]'::jsonb, ip_admins_exempt = false where id = 1; "
        "update roles set ip_exempt = false, ip_ranges = '[]'::jsonb")


step = sys.argv[1]
if step == "run":
    try:
        A = login("admin", "Admin@123")
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log"))
        st["fail_from"] = int(sql("select coalesce(max(id), 0) from login_failures")); save()
        g = call("GET", "/admin/login-security/ip-policy", token=A)
        check(not g["enabled"] and g["ranges"] == [] and g["current_ip"] in ("127.0.0.1", "::1") and not g["emergency_disabled"], f"mặc định tắt, IP hiện tại {g['current_ip']}")
        roles, users = {}, {}
        for code in ("T232R", "T232X", "T232E"):
            roles[code] = call("POST", "/roles", {"code": code, "name": "Thu IP " + code, "permissions": ["voucher.view"]}, token=A)["id"]
        st["roles"] = list(roles.values()); save()
        for name, code in (("t232a", "T232R"), ("t232b", "T232X"), ("t232c", "T232E")):
            users[name] = call("POST", "/users", {"must_change_password": False, "username": name, "full_name": name, "email": None, "password": "T232@pass1",
                                                  "role_id": roles[code], "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = list(users.values()); save()

        # 1. Kiểm tra nhập.
        call("PUT", "/admin/login-security/ip-policy", pol(ranges=[]), token=A, expect=400)
        r = call("PUT", "/admin/login-security/ip-policy", pol(ranges=[{"range": "10.0.0.5/24", "note": None}]), token=A, expect=400)
        call("PUT", "/admin/login-security/ip-policy", pol(ranges=[{"range": "10.1", "note": None}]), token=A, expect=400)
        call("PUT", "/admin/login-security/ip-policy", pol(roles=[{"role_id": 999999, "exempt": True, "ranges": []}]), token=A, expect=400)
        call("PUT", "/admin/login-security/ip-policy", pol(), token=login("t232a", "T232@pass1"), expect=403)
        # 2. Không cho tự khoá: quản trị đang ở 127.0.0.1, chính sách chỉ cho văn phòng → 400.
        r = call("PUT", "/admin/login-security/ip-policy", pol(), token=A, expect=400)
        # 3. Thử địa chỉ với bản nháp.
        draft = pol(roles=[{"role_id": roles["T232X"], "exempt": True, "ranges": []},
                           {"role_id": roles["T232E"], "exempt": False, "ranges": [{"range": "198.51.100.0/24", "note": None}]}])
        t = call("POST", "/admin/login-security/ip-policy/test", {"ip": HOME, "policy": draft}, token=A)
        rr = {x["id"]: x["allowed"] for x in t["roles"]}
        check(not t["common"] and not t["admins"] and rr[roles["T232R"]] is False and rr[roles["T232X"]] and rr[roles["T232E"]], "thử 198.51.100.7: chung chặn, vai trò miễn / dải riêng được")
        call("POST", "/admin/login-security/ip-policy/test", {"ip": "x", "policy": draft}, token=A, expect=400)

        # 4. Bật từ văn phòng (quản trị được vì đang ở văn phòng).
        A = login("admin", "Admin@123", ip=OFFICE)
        call("PUT", "/admin/login-security/ip-policy", draft, token=A, ip=OFFICE)
        g = call("GET", "/admin/login-security/ip-policy", token=A, ip=OFFICE)
        check(g["enabled"] and g["ranges"] == [{"range": "203.0.113.0/24", "note": "Văn phòng"}] and g["current_ip"] == OFFICE
              and next(x for x in g["roles"] if x["code"] == "T232E")["ranges"][0]["range"] == "198.51.100.0/24", "đã lưu chính sách")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ip_policy' and detail like '%203.0.113.0/24%'") == "1", "nhật ký kiểm toán")

        # 5. Đăng nhập.
        U = login("t232a", "T232@pass1", ip=OFFICE)
        r = login("t232a", "T232@pass1", expect=403, ip=HOME)
        check(HOME in r["message"], f"ngoài dải: {r['message']}")
        check(sql(f"select count(*) from login_failures where id > {st['fail_from']} and reason = 'ip' and user_id = {users['t232a']} and ip = '{HOME}'") == "1",
              "ghi đăng nhập bị chặn (lý do ip)")
        login("t232a", "sai-mat-khau", expect=401, ip=HOME)   # sai mật khẩu vẫn báo sai mật khẩu (không lộ chính sách IP)
        login("t232b", "T232@pass1", ip=HOME)                 # vai trò miễn
        login("t232c", "T232@pass1", ip=HOME)                 # dải riêng
        login("t232c", "T232@pass1", expect=403, ip=OTHER)
        login("admin", "Admin@123", expect=403, ip=HOME)      # quản trị cũng bị giới hạn

        # 6. Phiên đang dùng ra ngoài dải → kết thúc.
        call("GET", "/auth/me", token=U, ip=OFFICE)
        r = call("GET", "/auth/me", token=U, ip=HOME, expect=401)
        check(r["code"] == "session_ended" and HOME in r["message"], f"phiên ngoài dải: {r['message']}")
        check(sql(f"select revoked_reason from login_sessions where user_id = {users['t232a']} order by id desc limit 1") == "ip", "phiên kết thúc lý do ip")
        r = call("GET", "/auth/me", token=U, ip=OFFICE, expect=401)
        check("địa chỉ IP" in r["message"], "quay lại văn phòng: phiên đã kết thúc, phải đăng nhập lại")

        # 7. Miễn quản trị.
        A = login("admin", "Admin@123", ip=OFFICE)
        call("PUT", "/admin/login-security/ip-policy", dict(draft, admins_exempt=True), token=A, ip=OFFICE)
        A2 = login("admin", "Admin@123", ip=HOME)
        call("GET", "/admin/login-security/ip-policy", token=A2, ip=HOME)

        # 8. Tắt: dùng được từ mọi nơi.
        call("PUT", "/admin/login-security/ip-policy", dict(draft, enabled=False), token=A2, ip=HOME)
        login("t232a", "T232@pass1", ip=OTHER)
        login("t232a", "T232@pass1")
        print("TẤT CẢ OK")
    except Stop:
        save()
        off()
        sys.exit(1)
    finally:
        off()
elif step == "clean":
    off()
    for uid in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ip_policy')"))
    if "fail_from" in st:
        print(sql(f"delete from login_failures where id > {st['fail_from']} and reason = 'ip'"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select ip_enabled from login_policy"))
    if os.path.exists(SP):
        os.remove(SP)
