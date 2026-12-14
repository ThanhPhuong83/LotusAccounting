# Thử live: CRM — khách tiềm năng (225). Đơn vị thử riêng T266 (xoá khi clean). Kiểm: kiểm nhập, mã tự cấp, phát hiện trùng (điện thoại dạng +84 / email
# hoa thường / MST với người liên hệ, khách hàng, lead khác — cảnh báo không chặn), trạng thái (loại cần lý do, không tự sang "đã chuyển"), hoạt động gắn lead,
# phân bổ hàng loạt, chuyển thành khách (khách mới / khách có sẵn, MST trùng → 409, người liên hệ, cơ hội, hoạt động đi theo), khoá sau khi chuyển, quyền.
# Chạy: python -I tests/live/t266.py run | clean.
import json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state266.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t266-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


def lead(**kw):
    b = {"code": None, "full_name": None, "title": None, "company_name": None, "tax_code": None, "phone": None, "email": None, "address": None, "source": "Website",
         "interest": None, "expected_value": None, "owner_id": None, "note": None}
    b.update(kw)
    return b


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T266", "name": "Don vi thu khach tiem nang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Co San", "tax_code": "0312345678", "phone": "028 3822 1111", "is_customer": True,
                                    "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    call("POST", "/crm/contacts", {"partner_id": kh, "full_name": "Ong Co San", "title": None, "department": None, "phone": None, "mobile": "0903 111 222",
                                   "email": "a@cosan.vn", "birthday": None, "decision_role": None, "is_primary": True, "is_active": True, "note": None}, token=A)
    perms = ["crm.view", "crm.edit", "cat.view", "crm.all"]   # crm.all: kịch bản phân bổ cho người khác (quyền theo nhóm kiểm ở t268)
    st["roles"] = [call("POST", "/roles", {"code": "T266R", "name": "Ban hang 266", "permissions": perms}, token=A)["id"],
                   call("POST", "/roles", {"code": "T266V", "name": "Xem 266", "permissions": ["crm.view"]}, token=A)["id"]]
    save()
    st["users"] = []
    for u, r in (("t266a", 0), ("t266b", 0), ("t266v", 1)):
        st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T266@pass1",
                                                   "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
        save()
    ua, ub, uv = st["users"]
    U = login("t266a", "T266@pass1")
    V = login("t266v", "T266@pass1")

    # 1. Kiểm nhập, mã tự cấp, quyền.
    for bad, msg in ((lead(), "họ tên người liên hệ hoặc tên công ty"), (lead(company_name="X", tax_code="123"), "Mã số thuế"),
                     (lead(company_name="X", phone="0903"), "8–15 chữ số"), (lead(company_name="X", expected_value=-1), "không được âm"),
                     (lead(company_name="X", owner_id=999999), "Người phụ trách")):
        e = call("POST", "/crm/leads", bad, token=U, expect=400)
        check(msg in e["message"], f"kiểm nhập: {msg}")
    call("POST", "/crm/leads", lead(company_name="X"), token=V, expect=403)
    nc = call("GET", "/crm/leads/next-code", token=U)["code"]
    check(nc.startswith("LD") and nc.endswith("001"), f"mã tự cấp: {nc}")

    # 2. Phát hiện trùng (cảnh báo, vẫn lưu).
    r1 = call("POST", "/crm/leads", lead(company_name="Cong ty Moi", full_name="Nguyen Van A", title="Giam doc", phone="+84 903 111 222", interest="May in van phong",
                                         expected_value=20000000), token=U)
    l1 = r1["id"]
    check([(d["kind"], d["match"]) for d in r1["duplicates"]] == [("contact", "điện thoại")], f"trùng điện thoại +84 với người liên hệ: {r1['duplicates']}")
    r2 = call("POST", "/crm/leads", lead(full_name="Tran Thi B", email="A@COSAN.VN"), token=U)
    l2 = r2["id"]
    check(("contact", "email") in [(d["kind"], d["match"]) for d in r2["duplicates"]], "trùng email (hoa thường)")
    r3 = call("POST", "/crm/leads", lead(company_name="Cong ty Co San CN", tax_code="0312345678", full_name="Le Van C", phone="0912 000 333"), token=U)
    l3 = r3["id"]
    check(("partner", "MST") in [(d["kind"], d["match"]) for d in r3["duplicates"]], "trùng MST với khách hàng")
    d = call("GET", "/crm/leads/duplicates?phone=" + urllib.parse.quote("0903111222"), token=U)
    check({x["kind"] for x in d} == {"lead", "contact"}, f"kiểm trùng trước khi lưu: lead + người liên hệ {d}")
    d = call("GET", f"/crm/leads/duplicates?phone=0903111222&exclude_id={l1}", token=U)
    check({x["kind"] for x in d} == {"contact"}, "bỏ chính lead đang sửa")
    check(call("GET", f"/crm/leads/{l1}", token=U)["lead"]["owner_id"] == ua, "người phụ trách mặc định: người tạo")

    # 3. Trạng thái.
    call("POST", f"/crm/leads/{l1}/status", {"status": "contacted", "reason": None}, token=U)
    e = call("POST", f"/crm/leads/{l1}/status", {"status": "converted", "reason": None}, token=U, expect=400)
    check("Chuyển thành khách hàng" in e["message"], "không tự sang đã chuyển")
    e = call("POST", f"/crm/leads/{l2}/status", {"status": "disqualified", "reason": " "}, token=U, expect=400)
    check("lý do" in e["message"], "loại cần lý do")
    call("POST", f"/crm/leads/{l2}/status", {"status": "disqualified", "reason": "Khong co nhu cau"}, token=U)
    e = call("POST", f"/crm/leads/{l2}/convert", {"partner_id": None}, token=U, expect=400)
    check("đang bị loại" in e["message"], "lead bị loại không chuyển được")
    check([x["code"] for x in call("GET", "/crm/leads?status=open", token=U)["rows"]] == [call("GET", f"/crm/leads/{l3}", token=U)["lead"]["code"],
          call("GET", f"/crm/leads/{l1}", token=U)["lead"]["code"]], "lọc đang xử lý (bỏ lead bị loại)")

    # 4. Hoạt động gắn lead; phân bổ hàng loạt.
    act = call("POST", "/crm/activities", {"lead_id": l1, "opportunity_id": None, "partner_id": None, "kind": "call", "subject": "Goi lan dau", "due_at": None,
                                          "done": False, "note": None}, token=U)["id"]
    check(sql(f"select user_id from crm_activities where id = {act}") == str(ua), "hoạt động: người thực hiện = người phụ trách lead")
    r = call("POST", "/crm/leads/assign", {"ids": [l1, l3], "owner_id": ub}, token=U)
    check(r["assigned"] == 2 and sql(f"select count(*) from crm_leads where id in ({l1}, {l3}) and owner_id = {ub}") == "2", "phân bổ hàng loạt")
    call("POST", "/crm/leads/assign", {"ids": [l1], "owner_id": 999999}, token=U, expect=400)

    # 5. Chuyển: MST trùng → chọn khách có sẵn; khách mới + cơ hội.
    e = call("POST", f"/crm/leads/{l3}/convert", {"partner_id": None, "create_contact": True}, token=U, expect=409)
    check("đã có ở khách KH01" in e["message"], "MST đã có → phải chọn khách có sẵn")
    r = call("POST", f"/crm/leads/{l3}/convert", {"partner_id": kh, "create_contact": True, "create_opportunity": False}, token=U)
    check(r["partner_code"] == "KH01" and r["opportunity_id"] is None
          and sql(f"select full_name || '|' || is_primary from crm_contacts where id = {r['contact_id']}") == "Le Van C|false", "gắn khách có sẵn: người liên hệ phụ")
    r = call("POST", f"/crm/leads/{l1}/convert", {"partner_id": None, "create_contact": True, "create_opportunity": True, "opportunity_name": "Ban may in",
                                                   "expected_value": None, "expected_close": "2026-12-31"}, token=U)
    pid, oid = r["partner_id"], r["opportunity_id"]
    check(sql(f"select code || '|' || name || '|' || is_customer || '|' || coalesce(phone, '') from partners where id = {pid}") == f"{r['partner_code']}|Cong ty Moi|true|+84 903 111 222",
          "tạo khách mới từ lead")
    check(sql(f"select name || '|' || source || '|' || expected_value::bigint || '|' || owner_id || '|' || lead_id || '|' || (contact_id = {r['contact_id']}) "
              f"from crm_opportunities where id = {oid}") == f"Ban may in|Website|20000000|{ub}|{l1}|true", "cơ hội: nguồn, giá trị của lead, người phụ trách, người liên hệ")
    check(sql(f"select partner_id || '|' || opportunity_id || '|' || contact_id from crm_activities where id = {act}") == f"{pid}|{oid}|{r['contact_id']}",
          "hoạt động của lead đi theo khách / cơ hội / người liên hệ")
    l = call("GET", f"/crm/leads/{l1}", token=U)["lead"]
    check(l["status"] == "converted" and l["converted_partner_code"] == r["partner_code"] and l["converted_opportunity_code"] == r["opportunity_code"], "lead ghi kết quả chuyển")

    # 6. Khoá sau khi chuyển; xoá.
    e = call("PUT", f"/crm/leads/{l1}", lead(company_name="Doi ten"), token=U, expect=400)
    check("đã chuyển" in e["message"], "đã chuyển → không sửa")
    call("POST", f"/crm/leads/{l1}/convert", {"partner_id": None}, token=U, expect=409)
    call("POST", f"/crm/leads/{l1}/status", {"status": "new", "reason": None}, token=U, expect=400)
    call("DELETE", f"/crm/leads/{l1}", token=U, expect=409)
    call("DELETE", f"/crm/leads/{l2}", token=V, expect=403)
    call("DELETE", f"/crm/leads/{l2}", token=U)
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'crm_leads'") != "0"
          and sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'crm_leads' and action = 'convert'") == "2", "nhật ký thay đổi + kiểm toán chuyển")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_activities where company_id = {cid}; delete from crm_leads where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; "
                  f"delete from crm_contacts where company_id = {cid}; delete from partners where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company') or (entity = 'user' and detail like '%t266%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies') or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_leads"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
