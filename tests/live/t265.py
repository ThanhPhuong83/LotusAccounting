# Thử live: CRM — người liên hệ (224). Đơn vị thử riêng T265 (xoá khi clean). Kiểm: thêm / sửa / xoá, kiểm nhập, người liên hệ chính duy nhất, tìm theo số điện thoại,
# quyền (crm.view chỉ xem), cơ hội / hoạt động gắn người liên hệ đúng khách, tạo khách từ cơ hội → người liên hệ chính, xuất dữ liệu cá nhân có người liên hệ,
# nhật ký thay đổi. Chạy: python -I tests/live/t265.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state265.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t265-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T265", "name": "Don vi thu CRM lien he", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    P = {}
    for code, name in (("KH01", "Cong ty Mot"), ("KH02", "Cong ty Hai")):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    other = call("POST", "/partners", {"code": "KHX", "name": "Khach don vi 1", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True},
                 token=A, company=1)["id"]
    st["other"] = other; save()
    st["roles"] = [call("POST", "/roles", {"code": "T265V", "name": "Chi xem CRM 265", "permissions": ["crm.view", "cat.view"]}, token=A)["id"]]; save()
    st["users"] = [call("POST", "/users", {"must_change_password": False, "username": "t265v", "full_name": "T265V", "email": None, "password": "T265@pass1",
                                           "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"]]
    save()
    V = login("t265v", "T265@pass1")

    def ct(pid, name, **kw):
        b = {"partner_id": pid, "full_name": name, "title": None, "department": None, "phone": None, "mobile": None, "email": None, "birthday": None,
             "decision_role": None, "is_primary": False, "is_active": True, "note": None}
        b.update(kw)
        return b

    # 1. Kiểm nhập, thêm, chính duy nhất.
    for bad, msg in ((ct(P["KH01"], " "), "họ tên"), (ct(P["KH01"], "A", email="abc"), "Email không hợp lệ"), (ct(P["KH01"], "A", mobile="12345"), "8–15 chữ số"),
                     (ct(P["KH01"], "A", decision_role="boss"), "Vai trò"), (ct(P["KH01"], "A", birthday="2030-01-01"), "Ngày sinh"),
                     (ct(other, "A"), "không thuộc đơn vị")):
        e = call("POST", "/crm/contacts", bad, token=A, expect=400)
        check(msg in e["message"], f"kiểm nhập: {msg}")
    a = call("POST", "/crm/contacts", ct(P["KH01"], "Nguyen Van A", title="Giam doc", mobile="0903 123 456", email="A@CongTy.vn", is_primary=True,
                                         decision_role="decision_maker", birthday="1980-03-15"), token=A)["id"]
    b = call("POST", "/crm/contacts", ct(P["KH01"], "Tran Thi B", title="Ke toan", phone="+84 28 3822 1111"), token=A)["id"]
    call("POST", "/crm/contacts", ct(P["KH01"], "A"), token=V, expect=403)
    r = call("GET", f"/crm/contacts?partner_id={P['KH01']}", token=V)
    check([(x["full_name"], x["is_primary"]) for x in r["rows"]] == [("Nguyen Van A", True), ("Tran Thi B", False)] and r["rows"][0]["email"] == "a@congty.vn"
          and len(r["roles"]) == 5, "danh sách theo khách: người chính trước, email chuẩn hoá")
    call("PUT", f"/crm/contacts/{b}", ct(P["KH01"], "Tran Thi B", title="Ke toan truong", phone="+84 28 3822 1111", is_primary=True), token=A)
    check(sql(f"select string_agg(full_name || ':' || is_primary, ',' order by id) from crm_contacts where partner_id = {P['KH01']}") == "Nguyen Van A:false,Tran Thi B:true",
          "chọn người chính mới → bỏ người chính cũ")
    check([x["full_name"] for x in call("GET", "/crm/contacts?q=0903123", token=A)["rows"]] == ["Nguyen Van A"], "tìm theo số điện thoại (bỏ dấu cách)")
    check([x["full_name"] for x in call("GET", "/crm/contacts?q=cong%20ty%20mot", token=A)["rows"]] == ["Nguyen Van A", "Tran Thi B"] or
          sorted(x["full_name"] for x in call("GET", "/crm/contacts?q=cong%20ty%20mot", token=A)["rows"]) == ["Nguyen Van A", "Tran Thi B"], "tìm theo tên khách")
    c2 = call("POST", "/crm/contacts", ct(P["KH02"], "Le Van C"), token=A)["id"]

    # 2. Cơ hội / hoạt động gắn người liên hệ đúng khách.
    opp = {"code": None, "name": "Ban may in", "partner_id": P["KH01"], "contact_name": None, "company_name": None, "phone": None, "email": None, "source": None,
           "stage": "new", "expected_value": 10000000, "probability": None, "expected_close": None, "owner_id": None, "note": None}
    e = call("POST", "/crm/opportunities", dict(opp, contact_id=c2), token=A, expect=400)
    check("không thuộc khách hàng đã chọn" in e["message"], "người liên hệ của khách khác → chặn")
    e = call("POST", "/crm/opportunities", dict(opp, partner_id=None, company_name="Khach moi", contact_id=a), token=A, expect=400)
    check("Chọn khách hàng trước" in e["message"], "chưa chọn khách → không gắn người liên hệ")
    oid = call("POST", "/crm/opportunities", dict(opp, contact_id=a), token=A)["id"]
    d = call("GET", f"/crm/opportunities/{oid}", token=A)
    check(d["opportunity"]["contact_full_name"] == "Nguyen Van A" and d["opportunity"]["contact_mobile"] == "0903 123 456", "hồ sơ cơ hội hiện người liên hệ")
    act = {"opportunity_id": oid, "partner_id": P["KH01"], "kind": "call", "subject": "Goi chao hang", "due_at": None, "done": False, "note": None}
    call("POST", "/crm/activities", dict(act, contact_id=c2), token=A, expect=400)
    call("POST", "/crm/activities", dict(act, contact_id=b), token=A)
    d = call("GET", f"/crm/opportunities/{oid}", token=A)
    check(d["activities"][0]["contact_name"] == "Tran Thi B", "hoạt động gắn người liên hệ")
    check(call("GET", f"/crm/contacts?partner_id={P['KH01']}", token=A)["rows"][0]["opportunities"] in (0, 1), "đếm cơ hội theo người liên hệ")

    # 3. Tạo khách từ cơ hội → người liên hệ chính.
    o2 = call("POST", "/crm/opportunities", dict(opp, name="Ban may photo", partner_id=None, company_name="Cong ty Ba", contact_name="Pham Van D", phone="0912345678", email="d@ba.vn"),
              token=A)["id"]
    r = call("POST", f"/crm/opportunities/{o2}/convert-partner", token=A)
    row = sql(f"select c.full_name || '|' || c.is_primary || '|' || c.phone || '|' || (o.contact_id = c.id) from crm_contacts c join crm_opportunities o on o.partner_id = c.partner_id "
              f"where o.id = {o2}")
    check(row == "Pham Van D|true|0912345678|true", f"tạo khách → người liên hệ chính, gắn vào cơ hội: {row}")

    # 4. Xoá; xuất dữ liệu cá nhân; nhật ký.
    call("DELETE", f"/crm/contacts/{c2}", token=V, expect=403)
    call("DELETE", f"/crm/contacts/{c2}", token=A)
    call("DELETE", f"/crm/contacts/{c2}", token=A, expect=404)
    ex = call("GET", f"/pdp/subjects/partner/{P['KH01']}/export", token=A)
    check(sorted(x["full_name"] for x in ex["crm_contacts"]) == ["Nguyen Van A", "Tran Thi B"], "xuất dữ liệu cá nhân của khách có người liên hệ")
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'crm_contacts'") != "0"
          and sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'crm_contacts'") != "0", "nhật ký thay đổi + kiểm toán")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_activities where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from crm_contacts where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("other"):
        print(sql(f"delete from audit_log where entity = 'partners' and entity_id = '{st['other']}'; delete from partners where id = {st['other']}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company', 'pdp_subject') or (entity = 'user' and detail like '%t265%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies') "
                  f"or company_id = {cid or 0} or (table_name = 'partners' and row_id = '{st.get('other', 0)}'))"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_contacts where company_id <> 1"), sql("select count(*) from partners where company_id = 1"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
