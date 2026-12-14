# Thử live: CRM — quy tắc chăm sóc tự động (230). Đơn vị thử riêng T271 (xoá khi clean). Kiểm: kiểm nhập, quyền quản lý (crm.edit + crm.all),
# 5 sự kiện (không mua N ngày, sau hoá đơn, trước sinh nhật — cả sang năm sau, sau khi giải quyết phiếu, hợp đồng bán sắp hết hạn), ngày áp dụng (không tạo dồn
# dữ liệu cũ), lọc nhóm khách, giao người phụ trách / người nhận cố định, nội dung có biến, hạn + giờ hẹn, xem trước không tạo, chạy lại không tạo trùng,
# quy tắc tắt không chạy, xoá quy tắc giữ việc, tác vụ nền đã đăng ký, nhật ký. Chạy: python -I tests/live/t271.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
from datetime import date, timedelta
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state271.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t271-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


T = date.today()


def D(n):
    return (T + timedelta(days=n)).isoformat()


def hd(partner, d, token):
    return call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner,
        "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Ban {d}", "header_account": None, "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 1, "unit_price": 1000000}]}, token=token)["id"]


def rule(name, trigger, days, **kw):
    b = {"name": name, "trigger": trigger, "days": days, "partner_group_id": None, "activity_kind": "call", "subject": "Goi {khach}", "assign_mode": "fixed",
         "user_id": st["users"][1], "due_days": 0, "due_hour": 9, "start_date": D(-60), "is_active": True}
    b.update(kw)
    return b


def acts(rid):
    return sql(f"select coalesce(string_agg(p.code || '|' || a.subject || '|' || u.username, ';' order by p.code, a.subject), '') from crm_care_log l "
               f"join crm_activities a on a.id = l.activity_id join partners p on p.id = a.partner_id join users u on u.id = a.user_id where l.rule_id = {rid}")


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T271", "name": "Don vi thu cham soc tu dong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    g1 = call("POST", "/partner-groups", {"code": "G1", "name": "Khach lon"}, token=A)["id"]
    P = {}
    for code, grp in (("KH01", g1), ("KH02", None), ("KH03", g1)):
        P[code] = call("POST", "/partners", {"code": code, "name": f"Khach {code[-1]}", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True,
                                             "group_id": grp}, token=A)["id"]
    st["dv"] = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 10, "is_active": True, "cost_method": "average"}, token=A)["id"]
    save()
    base = ["crm.view", "crm.edit", "cat.view"]
    st["roles"] = [call("POST", "/roles", {"code": "T271S", "name": "Nhan vien 271", "permissions": base}, token=A)["id"],
                   call("POST", "/roles", {"code": "T271B", "name": "Truong phong 271", "permissions": base + ["crm.all"]}, token=A)["id"]]
    save()
    st["users"] = []
    for u, r in (("t271s1", 0), ("t271boss", 1)):
        st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T271@pass1",
                                                   "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
        save()
    s1, boss = st["users"]
    S1, BOSS = login("t271s1", "T271@pass1"), login("t271boss", "T271@pass1")

    # Dữ liệu: KH01 mua lần cuối 100 ngày trước; KH03 mua 100 ngày trước và hôm qua; KH02 mua 4 ngày trước.
    hd(P["KH01"], D(-100), A)
    hd(P["KH03"], D(-100), A)
    hd(P["KH03"], D(-1), A)
    hd(P["KH02"], D(-4), A)
    call("POST", "/crm/opportunities", {"code": None, "name": "Co hoi KH01", "partner_id": P["KH01"], "contact_name": None, "company_name": None, "phone": None, "email": None,
                                        "source": None, "stage": "new", "expected_value": 0, "probability": None, "expected_close": None, "owner_id": s1, "note": None}, token=BOSS)
    def contact(name, bday):
        return call("POST", "/crm/contacts", {"partner_id": P["KH01"], "full_name": name, "title": None, "department": None, "phone": None, "mobile": None, "email": None,
                                              "birthday": bday, "decision_role": None, "is_primary": False, "is_active": True, "note": None}, token=A)["id"]
    bd1 = (T + timedelta(days=5)).replace(year=1990)
    contact("Chi Nam", bd1.isoformat())                                    # sinh nhật sau 5 ngày
    contact("Anh Qua", (T - timedelta(days=3)).replace(year=1985).isoformat())   # đã qua
    case = call("POST", "/crm/cases", {"code": None, "partner_id": P["KH02"], "contact_id": None, "requester_name": None, "requester_phone": None, "requester_email": None,
                                       "subject": "Loi phan mem", "description": None, "category": None, "priority": "normal", "channel": "phone", "owner_id": s1}, token=BOSS)["id"]
    call("POST", f"/crm/cases/{case}/status", {"status": "resolved", "note": "Da sua"}, token=S1)
    call("POST", "/contracts", {"kind": "sale", "code": "HDB01", "name": "Hop dong bao tri", "partner_id": P["KH03"], "sign_date": "2026-01-02", "start_date": None,
                                "end_date": D(20), "value": 1000000, "prior_invoiced": 0, "prior_paid": 0, "status": "active", "job_id": None, "payment_terms": None, "note": None}, token=A)

    # 1. Kiểm nhập, quyền.
    meta = call("GET", "/crm/care-rules", token=S1)
    check(len(meta["triggers"]) == 5 and "{khach}" in meta["placeholders"] and meta["rules"] == [], "danh sách sự kiện / biến")
    call("POST", "/crm/care-rules", rule("X", "no_purchase", 90), token=S1, expect=403)
    for bad, msg in ((rule("X", "no_purchase", 0), "từ 1 đến 3650"), (rule("X", "birthday", 61), "từ 0 đến 60"), (rule(" ", "no_purchase", 9), "Tên quy tắc"),
                     (rule("X", "no_purchase", 9, user_id=1 if sql("select is_admin::text from users where id = 1") == "false" else 0), "người nhận"),
                     (rule("X", "no_purchase", 9, partner_group_id=999999999), "Nhóm khách hàng")):
        e = call("POST", "/crm/care-rules", bad, token=BOSS, expect=400)
        check(msg.lower() in e["message"].lower(), f"kiểm nhập: {msg} ({e['message']})")

    # 2. Quy tắc.
    r_np = call("POST", "/crm/care-rules", rule("Khong mua 90 ngay", "no_purchase", 90, assign_mode="owner", subject="Goi {khach} ({ma_khach}) — mua cuoi {ngay}",
                                                 due_days=2, due_hour=14), token=BOSS)["id"]
    r_np_new = call("POST", "/crm/care-rules", rule("Khong mua - ap dung tu hom nay", "no_purchase", 90, start_date=None), token=BOSS)["id"]
    r_inv = call("POST", "/crm/care-rules", rule("Sau hoa don 3 ngay", "after_invoice", 3, subject="Hoi tham sau {chung_tu}"), token=BOSS)["id"]
    r_inv_g = call("POST", "/crm/care-rules", rule("Sau hoa don - nhom G1", "after_invoice", 3, partner_group_id=g1), token=BOSS)["id"]
    r_bd = call("POST", "/crm/care-rules", rule("Sinh nhat", "birthday", 7, activity_kind="task", subject="Chuc mung sinh nhat {lien_he} ({khach}) ngay {ngay}"), token=BOSS)["id"]
    r_case = call("POST", "/crm/care-rules", rule("Sau phieu", "case_resolved", 0, assign_mode="owner", subject="Hoi y kien phieu {chung_tu}"), token=BOSS)["id"]
    r_ct = call("POST", "/crm/care-rules", rule("Het han hop dong", "contract_end", 30, subject="Gia han {chung_tu}"), token=BOSS)["id"]
    r_off = call("POST", "/crm/care-rules", rule("Tat", "after_invoice", 0, is_active=False), token=BOSS)["id"]

    pv = call("GET", f"/crm/care-rules/{r_np}/preview", token=S1)
    check([x["partner_code"] for x in pv] == ["KH01"] and pv[0]["assignee_id"] == s1 and sql(f"select count(*) from crm_care_log where rule_id = {r_np}") == "0",
          "xem trước: KH01 (KH03 đã mua lại), giao người phụ trách, chưa tạo")
    check(call("GET", f"/crm/care-rules/{r_np_new}/preview", token=S1) == [], "ngày áp dụng hôm nay: không tạo dồn sự kiện cũ")

    r = call("POST", "/crm/care-rules/run", {}, token=BOSS)
    check(r["created"] == 5 and r["notes"] == [], f"chạy: tạo 5 việc ({r})")
    last = (T - timedelta(days=100)).strftime("%d/%m/%Y")
    check(acts(r_np) == f"KH01|Goi Khach 1 (KH01) — mua cuoi {last}|t271s1", "không mua 90 ngày: nội dung có biến, giao người phụ trách cơ hội")
    check(sql(f"select to_char(a.due_at, 'YYYY-MM-DD HH24:MI') || '|' || a.kind || '|' || a.done::text from crm_care_log l join crm_activities a on a.id = l.activity_id where l.rule_id = {r_np}")
          == f"{D(2)} 14:00|call|false", "hạn = hôm nay + 2 ngày lúc 14:00")
    check(acts(r_inv).startswith("KH02|Hoi tham sau HD") and acts(r_inv).endswith("|t271boss") and acts(r_inv_g) == "", "sau hoá đơn 3 ngày: KH02; nhóm G1 không có")
    check(acts(r_bd) == f"KH01|Chuc mung sinh nhat Chi Nam (Khach 1) ngay {bd1.replace(year=(T + timedelta(days=5)).year).strftime('%d/%m/%Y')}|t271boss"
          and sql(f"select c.full_name from crm_care_log l join crm_activities a on a.id = l.activity_id join crm_contacts c on c.id = a.contact_id where l.rule_id = {r_bd}") == "Chi Nam",
          "sinh nhật: người liên hệ sắp sinh nhật, gắn người liên hệ")
    check(acts(r_case).startswith("KH02|Hoi y kien phieu YC") and acts(r_case).endswith("|t271s1"), "sau giải quyết phiếu: giao người xử lý phiếu")
    check(acts(r_ct) == "KH03|Gia han HDB01|t271boss", "hợp đồng bán sắp hết hạn")
    check(sql(f"select count(*) from crm_care_log where rule_id in ({r_off}, {r_np_new})") == "0", "quy tắc tắt / áp dụng từ hôm nay không tạo")

    r = call("POST", "/crm/care-rules/run", {}, token=BOSS)
    check(r["created"] == 0, "chạy lại không tạo trùng")
    call("POST", f"/crm/care-rules/run?ruleId={r_off}", {}, token=BOSS, expect=404)
    lst = {x["id"]: x for x in call("GET", "/crm/care-rules", token=S1)["rules"]}
    check(lst[r_np]["created_total"] == 1 and lst[r_np]["last_created_at"] and len(call("GET", "/crm/care-rules/log", token=S1)) == 5, "đếm việc đã tạo / nhật ký")

    # 3. Sửa / xoá; người nhận ngừng hoạt động; tác vụ nền.
    call("PUT", f"/crm/care-rules/{r_inv}", rule("Sau hoa don 3 ngay", "after_invoice", 3, user_id=s1), token=S1, expect=403)
    call("DELETE", f"/crm/care-rules/{r_ct}", token=BOSS)
    check(sql(f"select count(*) from crm_activities where company_id = {cid} and subject = 'Gia han HDB01'") == "1", "xoá quy tắc giữ việc đã tạo")
    check(any(j["key"] == "crm-care-rules" for j in call("GET", "/admin/ops/status", token=A, company=1)["jobs"]), "tác vụ nền crm-care-rules")
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'crm_care_rules'") != "0", "nhật ký thay đổi quy tắc")
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'crm-care-rule' and action = 'run'") == "5", "nhật ký kiểm toán lần chạy")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_care_rules where company_id = {cid}; delete from crm_cases where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; "
                  f"delete from crm_activities where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from crm_contacts where company_id = {cid}; "
                  f"delete from crm_pipelines where company_id = {cid}; delete from contracts where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from partner_groups where company_id = {cid}; delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company') or (entity = 'user' and detail like '%t271%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'crm_pipelines', 'crm_stages') "
                  f"or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_care_rules"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
