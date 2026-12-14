# Thử live: CRM — phiếu yêu cầu / khiếu nại có hạn xử lý (228). Đơn vị thử riêng T269 (xoá khi clean). Kiểm: chính sách SLA mặc định + quản trị sửa,
# hạn phản hồi / giải quyết chốt lúc tiếp nhận, phát hiện quá hạn, phản hồi đầu tiên (trao đổi với khách, không tính ghi chú nội bộ), chuyển trạng thái (giải quyết
# cần cách giải quyết, huỷ cần lý do, đóng là cuối), mức hài lòng, khách lẻ, phạm vi xem (227), người liên hệ đúng khách, xuất dữ liệu cá nhân.
# Chạy: python -I tests/live/t269.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state269.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t269-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


def case(**kw):
    b = {"code": None, "partner_id": st["kh"], "contact_id": None, "requester_name": None, "requester_phone": None, "requester_email": None, "subject": "May in loi",
         "description": "Khong in duoc", "category": "Khiếu nại", "priority": "normal", "channel": "phone", "owner_id": None}
    b.update(kw)
    return b


def hours(cid, col):
    return sql(f"select round(extract(epoch from {col} - received_at) / 3600) from crm_cases where id = {cid}")


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T269", "name": "Don vi thu phieu yeu cau", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    st["kh"] = call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    kh2 = call("POST", "/partners", {"code": "KH02", "name": "Khach hai", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    ct = call("POST", "/crm/contacts", {"partner_id": st["kh"], "full_name": "Anh Ba", "title": None, "department": None, "phone": None, "mobile": "0903 222 333",
                                        "email": None, "birthday": None, "decision_role": None, "is_primary": True, "is_active": True, "note": None}, token=A)["id"]
    st["roles"] = [call("POST", "/roles", {"code": "T269S", "name": "CSKH 269", "permissions": ["crm.view", "crm.edit", "cat.view"]}, token=A)["id"]]; save()
    st["users"] = []
    for u in ("t269s1", "t269s2"):
        st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T269@pass1",
                                                   "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
        save()
    s1, s2 = st["users"]
    S1, S2 = login("t269s1", "T269@pass1"), login("t269s2", "T269@pass1")

    # 1. Chính sách mặc định, kiểm nhập.
    meta = call("GET", "/crm/cases/meta", token=S1)
    check({p["code"]: (p["first_response_hours"], p["resolve_hours"]) for p in meta["priorities"]} == {"low": (24, 168), "normal": (8, 72), "high": (4, 24), "urgent": (1, 8)},
          "chính sách SLA khởi tạo cho đơn vị")
    for bad, msg in ((case(subject=" "), "tiêu đề"), (case(partner_id=None), "khách hàng hoặc nhập tên"), (case(priority="max"), "ưu tiên"),
                     (case(contact_id=ct, partner_id=kh2), "không thuộc khách hàng"), (case(owner_id=s2), "thành viên nhóm")):
        e = call("POST", "/crm/cases", bad, token=S1, expect=(400, 403))
        check(msg in e["message"], f"kiểm nhập: {msg}")
    call("PUT", "/crm/cases/sla", [{"priority": "normal", "first_response_hours": 2, "resolve_hours": 10}], token=S1, expect=403)

    # 2. Tạo phiếu — hạn chốt theo chính sách.
    c1 = call("POST", "/crm/cases", case(contact_id=ct, priority="high"), token=S1)["id"]
    check(hours(c1, "first_response_due") == "4" and hours(c1, "resolve_due") == "24", "phiếu ưu tiên cao: phản hồi 4h, giải quyết 24h")
    d = call("GET", f"/crm/cases/{c1}", token=S1)
    check(d["case"]["code"].startswith("YC") and d["case"]["status"] == "new" and d["case"]["contact_name"] == "Anh Ba" and d["case"]["owner_id"] == s1
          and [e["kind"] for e in d["events"]] == ["status"], "phiếu mới: mã YC, người xử lý = người tạo, lịch sử tiếp nhận")
    c2 = call("POST", "/crm/cases", case(partner_id=None, requester_name="Khach le", requester_phone="0912 345 678", priority="low"), token=S1)["id"]
    check(call("GET", f"/crm/cases/{c2}", token=S1)["case"]["customer"] == "Khach le", "khách lẻ không có trong danh mục")
    call("PUT", "/crm/cases/sla", [{"priority": "normal", "first_response_hours": 2, "resolve_hours": 10}], token=A)
    c3 = call("POST", "/crm/cases", case(subject="Hoi gia"), token=S1)["id"]
    check(hours(c3, "first_response_due") == "2" and hours(c3, "resolve_due") == "10", "quản trị sửa chính sách → phiếu mới theo chính sách mới")
    call("PUT", f"/crm/cases/{c3}", case(subject="Hoi gia", priority="urgent"), token=S1)
    check(hours(c3, "resolve_due") == "10", "đổi mức ưu tiên không dời hạn đã chốt")

    # 3. Quá hạn, phản hồi đầu.
    sql(f"update crm_cases set received_at = now() - interval '30 hours', first_response_due = now() - interval '26 hours', resolve_due = now() - interval '6 hours' where id = {c1}")
    br = call("GET", "/crm/cases?breached=true", token=S1)
    check([x["id"] for x in br] == [c1] and br[0]["response_state"] == "breached" and br[0]["resolve_state"] == "breached", "lọc phiếu quá hạn")
    s = call("GET", "/crm/cases/summary", token=S1)
    check(s["open"] == 3 and s["response_breached"] == 1 and s["resolve_breached"] == 1, f"tổng hợp: {s}")
    call("POST", f"/crm/cases/{c1}/comment", {"body": "Kiem tra noi bo", "internal": True}, token=S1)
    check(sql(f"select coalesce(first_responded_at::text, '-') || '|' || status from crm_cases where id = {c1}") == "-|new", "ghi chú nội bộ không tính phản hồi")
    call("POST", f"/crm/cases/{c1}/comment", {"body": "Da nhan, se cu ky thuat", "internal": False}, token=S1)
    d = call("GET", f"/crm/cases/{c1}", token=S1)["case"]
    check(d["first_responded_at"] and d["status"] == "in_progress" and d["response_state"] == "late", "trao đổi với khách = phản hồi đầu (trễ), sang đang xử lý")

    # 4. Trạng thái, hài lòng.
    e = call("POST", f"/crm/cases/{c1}/status", {"status": "resolved", "note": " "}, token=S1, expect=400)
    check("cách giải quyết" in e["message"], "giải quyết cần ghi cách giải quyết")
    call("POST", f"/crm/cases/{c1}/satisfaction", {"score": 5, "note": None}, token=S1, expect=400)
    call("POST", f"/crm/cases/{c1}/status", {"status": "waiting_customer", "note": None}, token=S1)
    call("POST", f"/crm/cases/{c1}/status", {"status": "resolved", "note": "Thay cum sấy"}, token=S1)
    call("POST", f"/crm/cases/{c1}/satisfaction", {"score": 4, "note": "Hoi cham"}, token=S1)
    call("POST", f"/crm/cases/{c1}/status", {"status": "closed", "note": None}, token=S1)
    e = call("POST", f"/crm/cases/{c1}/status", {"status": "in_progress", "note": None}, token=S1, expect=400)
    check("Không chuyển được" in e["message"], "phiếu đã đóng không mở lại")
    call("POST", f"/crm/cases/{c1}/comment", {"body": "x", "internal": False}, token=S1, expect=400)
    call("PUT", f"/crm/cases/{c1}", case(), token=S1, expect=400)
    d = call("GET", f"/crm/cases/{c1}", token=S1)
    check(d["case"]["resolve_state"] == "late" and d["case"]["satisfaction"] == 4 and d["case"]["resolution"] == "Thay cum sấy"
          and [e["to_value"] for e in d["events"] if e["kind"] == "status"] == ["new", "in_progress", "waiting_customer", "resolved", "closed"], "dòng thời gian trạng thái")
    e = call("POST", f"/crm/cases/{c2}/status", {"status": "cancelled", "note": None}, token=S1, expect=400)
    check("lý do huỷ" in e["message"], "huỷ cần lý do")
    call("POST", f"/crm/cases/{c2}/status", {"status": "cancelled", "note": "Khach goi nham"}, token=S1)

    # 5. Phạm vi xem; dữ liệu cá nhân; nhật ký.
    call("GET", f"/crm/cases/{c3}", token=S2, expect=404)
    call("POST", f"/crm/cases/{c3}/comment", {"body": "x", "internal": True}, token=S2, expect=404)
    check(call("GET", "/crm/cases?status=", token=S2) == [], "nhân viên khác không thấy phiếu")
    check(len(call("GET", "/crm/cases?status=", token=A)) == 3, "quản trị thấy tất cả")
    ex = call("GET", f"/pdp/subjects/partner/{st['kh']}/export", token=A)
    check(len(ex["crm_cases"]) == 2, "xuất dữ liệu cá nhân của khách có phiếu yêu cầu")
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name in ('crm_cases', 'crm_sla_policies')") != "0", "nhật ký thay đổi")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_cases where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; delete from crm_contacts where company_id = {cid}; "
                  f"delete from crm_pipelines where company_id = {cid}; delete from partners where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company', 'pdp_subject') or (entity = 'user' and detail like '%t269%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies') or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_cases"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
