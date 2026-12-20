import datetime, json, os, subprocess, sys, threading, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Đánh dấu chức năng thuộc phân hệ lớn (319): lưu phần khác mặc định, ghép thay đổi (không đè phần người khác vừa sửa), về mặc định, mã sai, quyền, nhật ký, riêng từng đơn vị,
# không đụng bật / tắt nhóm chức năng. `run` giữ dữ liệu cho ui/erp-389-shot.js <cid>.
# Chạy: python tests/live/t389.py run | clean. Đơn vị T389.
B = os.environ.get("ERP_API", "http://localhost:5190") + "/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state389.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []
TODAY = datetime.date.today()
USERS = ("t389kho",)
PW = "T389@pass1x"


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-At", "-q"], input=q, capture_output=True, text=True, encoding="utf-8",
                       env={**os.environ, "PGCLIENTENCODING": "UTF8"})
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, tok=None):
    data, hd = None, dict(H)
    if tok:
        hd["Authorization"] = "Bearer " + tok
    if body is not None:
        data = json.dumps(body).encode()
        hd["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=hd, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, b = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, b = e.code, e.read()
    txt = b.decode("utf-8", "replace")
    good = code in expect if isinstance(expect, tuple) else code == expect or (expect == 200 and code == 204)
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
if step == "run":
    cid = call("POST", "/companies", {"code": "T389", "name": "Đơn vị thử phân hệ", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": TODAY.replace(month=1, day=1).isoformat(), "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    put = lambda ch, expect=200, tok=None: call("PUT", "/system/modules/suites", {"changes": ch}, expect=expect, tok=tok)
    got = lambda: call("GET", "/system/modules")["suites"]
    mine = lambda: call("GET", "/data-scope/me")["screen_suites"]
    m = call("GET", "/system/modules")
    check(m["suites"] == {} and mine() is None, "đơn vị mới: theo mặc định, không lưu gì")
    check("sales/dms-visits" in next(x for x in m["modules"] if x["code"] == "dms")["screens"], "trả mã màn của từng nhóm chức năng")
    put({"inventory/items": ["wms", "acc", "dms"], "sales/quotes": []})
    check(got() == {"inventory/items": ["acc", "dms", "wms"], "sales/quotes": []} == mine(), "lưu theo thứ tự phân hệ, mảng rỗng giữ nguyên")
    put({"sales/contracts": ["dms"]})
    check(sorted(got()) == ["inventory/items", "sales/contracts", "sales/quotes"], "chỉ gửi phần đổi: phần đã lưu không mất")
    ts = [threading.Thread(target=put, args=({f"gl/{k}": ["mes"]},)) for k in ("opening", "jobs", "accounts", "periods")]
    [t.start() for t in ts]; [t.join() for t in ts]
    check(len(got()) == 7, "bốn lần lưu cùng lúc: đủ cả bốn")
    put({k: None for k in got()})
    check(got() == {} and sql(f"select screen_suites is null from companies where id = {cid}") == "t", "về mặc định hết: CSDL để trống")
    for bad_ch in ({"inventory/items": ["erp"]}, {"x": ["acc"]}, {"a/" + "b" * 100: ["acc"]}, {}):
        put(bad_ch, expect=400)
    check(got() == {}, "mã sai: không lưu gì")
    check(call("GET", "/system/modules")["all"], "đánh dấu không đổi bật / tắt")
    check(int(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'company_modules' and detail like 'Đánh dấu phân hệ%'")) == 7, "nhật ký ghi mỗi lần đổi")
    H["X-Company-Id"] = "1"; other = mine(); H["X-Company-Id"] = str(cid)
    put({"sales/quotes": ["dms"]}); H["X-Company-Id"] = "1"
    check(mine() == other, "đơn vị khác không đổi"); H["X-Company-Id"] = str(cid); put({"sales/quotes": None})
    rid = call("POST", "/roles", {"code": "T389KHO", "name": "T389KHO", "permissions": ["voucher.view", "cat.view"]})["id"]
    call("POST", "/users", {"must_change_password": False, "username": "t389kho", "full_name": "Thủ kho t389", "email": None, "password": PW, "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [cid]})
    tok = call("POST", "/auth/login", {"username": "t389kho", "password": PW})["token"]
    put({"sales/quotes": ["dms"]}, expect=403, tok=tok); check(got() == {}, "người không phải quản trị: không sửa được")
    check("screen_suites" in call("GET", "/data-scope/me", tok=tok), "người dùng thường nhận được đánh dấu của đơn vị")
    print("CID", cid)
elif step == "clean":
    cid = st.get("cid") or sql("select id from companies where code = 'T389'") or None
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("audit_log",))
                  + f"delete from companies where id = {cid}"))
    for u in USERS:
        uid = sql(f"select id from users where username = '{u}'")
        if uid:
            print(sql(f"delete from audit_log where user_id = {uid}; delete from user_companies where user_id = {uid}; delete from users where id = {uid}"))
        rid = sql(f"select id from roles where code = '{u.upper()}'")
        if rid:
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    if sql("select count(*) from companies where code = 'T389'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
print(f"{len(bad)} không đạt"); sys.exit(1 if bad else 0)
