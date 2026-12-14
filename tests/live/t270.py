# Thử live: CRM — hồ sơ khách hàng 360° (229). Đơn vị thử riêng T270 (xoá khi clean). Kiểm: chỉ số doanh số / công nợ / phân hạng khớp màn Phân hạng,
# dòng thời gian gộp chứng từ, đơn hàng, cơ hội (tạo + thắng), chăm sóc, phiếu yêu cầu, khách tiềm năng đã chuyển; lọc theo số tháng; người không có quyền
# xem chứng từ / báo cáo không thấy nguồn đó (báo trong hidden); phạm vi CRM (227) — nhân viên chỉ thấy cơ hội / phiếu của mình; khách đơn vị khác → 404.
# Chạy: python -I tests/live/t270.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state270.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t270-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


def opp(name, owner=None, **kw):
    b = {"code": None, "name": name, "partner_id": st["kh"], "contact_name": None, "company_name": None, "phone": None, "email": None, "source": "Web",
         "stage": "new", "expected_value": 10000000, "probability": None, "expected_close": None, "owner_id": owner, "note": None}
    b.update(kw)
    return b


def hd(d, price, token):
    return call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": st["kh"],
        "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Ban dich vu {d}", "header_account": None, "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 1, "unit_price": price}]}, token=token)["id"]


def c360(token, months=None, pid=None, expect=200):
    return call("GET", f"/crm/customers/{pid or st['kh']}/360" + (f"?months={months}" if months is not None else ""), token=token, expect=expect)


def kinds(d):
    out = {}
    for x in d["timeline"]:
        out[x["kind"]] = out.get(x["kind"], 0) + 1
    return out


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T270", "name": "Don vi thu ho so 360", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    st["kh"] = call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "tax_code": "0109270001", "is_customer": True, "is_supplier": False, "is_employee": False,
                                          "is_active": True}, token=A)["id"]
    st["dv"] = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 10, "is_active": True, "cost_method": "average"}, token=A)["id"]
    save()
    base = ["crm.view", "crm.edit", "cat.view"]
    st["roles"] = [call("POST", "/roles", {"code": "T270S", "name": "Nhan vien 270", "permissions": base}, token=A)["id"],
                   call("POST", "/roles", {"code": "T270B", "name": "Giam doc 270", "permissions": base + ["crm.all", "voucher.view", "voucher.edit", "voucher.post", "report.view"]}, token=A)["id"]]
    save()
    st["users"] = []
    for u, r in (("t270s1", 0), ("t270boss", 1)):
        st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T270@pass1",
                                                   "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
        save()
    s1, boss = st["users"]
    S1, BOSS = login("t270s1", "T270@pass1"), login("t270boss", "T270@pass1")

    # Dữ liệu: 2 hoá đơn (03 và 12/2026), 1 phiếu thu, 1 đơn đặt hàng; cơ hội của s1 và của giám đốc (thắng); việc chăm sóc; phiếu yêu cầu; lead đã chuyển; người liên hệ.
    hd("2026-03-02", 1000000, A)
    hd("2026-12-01", 1000000, A)
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_no": None, "voucher_date": "2026-12-10", "posting_date": "2026-12-10", "partner_id": st["kh"],
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu tien KH01", "currency": None, "exchange_rate": None,
                               "bank_account_id": None, "header_account": "1111", "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "1111", "credit_account": "131", "amount": 500000, "description": "Thu tien", "partner_id": st["kh"],
                                          "job_id": None, "vat_rate": None, "vat_base": None}]}, token=A)
    call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-12-05", "delivery_date": None, "partner_id": st["kh"], "description": "Dat them",
                             "status": "open", "currency": "VND", "exchange_rate": 1,
                             "lines": [{"item_id": st["dv"], "quantity": 2, "unit_price": 300000, "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10}]}, token=A)
    o1 = call("POST", "/crm/opportunities", opp("Mo rong cua s1"), token=S1)["id"]
    o2 = call("POST", "/crm/opportunities", opp("Goi lon cua giam doc", owner=boss), token=BOSS)["id"]
    call("POST", f"/crm/opportunities/{o2}/stage", {"stage": "won", "lost_reason": None}, token=BOSS)
    call("POST", "/crm/activities", {"opportunity_id": o1, "lead_id": None, "partner_id": st["kh"], "kind": "call", "subject": "Goi hoi nhu cau", "due_at": None, "done": True,
                                     "note": None, "user_id": None}, token=S1)
    case = {"code": None, "contact_id": None, "requester_name": None, "requester_phone": None, "requester_email": None, "description": None, "category": None,
            "priority": "normal", "channel": "phone", "owner_id": None, "partner_id": st["kh"]}
    call("POST", "/crm/cases", dict(case, subject="Hoi hoa don"), token=S1)
    call("POST", "/crm/cases", dict(case, subject="Khieu nai giao cham"), token=BOSS)
    ld = call("POST", "/crm/leads", {"code": None, "full_name": "Chi Tu", "title": None, "company_name": "Khach mot", "tax_code": None, "phone": None, "email": None,
                                     "address": None, "source": "Hoi cho", "interest": None, "expected_value": None, "owner_id": None, "note": None}, token=S1)["id"]
    call("POST", f"/crm/leads/{ld}/convert", {"partner_id": st["kh"], "create_contact": True, "create_opportunity": False, "opportunity_name": None,
                                              "expected_value": None}, token=S1)

    # 1. Giám đốc: đủ nguồn, chỉ số khớp màn Phân hạng.
    d = c360(BOSS)
    k = d["kpi"]
    seg = [r for r in call("GET", "/crm/customer-segments", token=BOSS) if r["partner_id"] == st["kh"]][0]
    check(k["revenue_12m"] == 2000000 and k["orders_12m"] == 2 and k["receivable"] == 1700000 and k["segment"] == seg["segment"] == "vip"
          and k["revenue_12m"] == seg["revenue"] and k["receivable"] == seg["receivable"], f"chỉ số khớp phân hạng: {k}")
    check(kinds(d) == {"voucher": 3, "order": 1, "opportunity": 3, "activity": 1, "case": 2, "lead": 1} and d["hidden"] == [], f"dòng thời gian đủ nguồn: {kinds(d)}")
    check(k["open_opps"] == 1 and k["open_cases"] == 2 and k["last_contact"], "cơ hội / phiếu đang mở, chăm sóc gần nhất")
    tl = d["timeline"]
    check([x["at"] for x in tl] == sorted((x["at"] for x in tl), reverse=True), "sắp mới nhất trước")
    hdx = [x for x in tl if x["kind"] == "voucher" and x["ref_type"] == "HD"]
    check(len(hdx) == 2 and hdx[0]["title"].startswith("Hoá đơn bán hàng") and hdx[0]["amount"] == 1100000 and hdx[0]["status"] == "posted", "hoá đơn: tên loại, số tiền, trạng thái")
    check(any(x["title"].startswith("Thắng cơ hội") for x in tl) and any(x["kind"] == "order" and x["title"].startswith("Đơn đặt hàng") and x["amount"] == 660000 for x in tl),
          "thắng cơ hội + đơn đặt hàng")
    check([c["full_name"] for c in d["contacts"]] == ["Chi Tu"], "người liên hệ (từ lead chuyển)")
    d6 = c360(BOSS, 6)
    check(kinds(d6).get("voucher") == 2 and d6["months"] == 6, "6 tháng: bỏ hoá đơn tháng 3")
    c360(BOSS, 0, expect=400)
    c360(BOSS, 61, expect=400)

    # 2. Nhân viên: không có quyền chứng từ / báo cáo; phạm vi CRM.
    d = c360(S1)
    check(sorted(d["hidden"]) == ["reminder", "voucher"] and "voucher" not in kinds(d) and "order" not in kinds(d), "nhân viên: ẩn chứng từ / đơn hàng, báo hidden")
    check(kinds(d) == {"opportunity": 1, "activity": 1, "case": 1, "lead": 1} and d["kpi"]["open_opps"] == 1 and d["kpi"]["open_cases"] == 1,
          f"nhân viên: chỉ cơ hội / phiếu của mình: {kinds(d)}")

    # 3. Khách không thuộc đơn vị.
    other = sql("select min(id) from partners where company_id = 1")
    c360(BOSS, pid=other, expect=404)
    c360(BOSS, pid=999999999, expect=404)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_cases where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; delete from crm_activities where company_id = {cid}; "
                  f"delete from crm_opportunities where company_id = {cid}; delete from crm_leads where company_id = {cid}; delete from crm_contacts where company_id = {cid}; "
                  f"delete from crm_pipelines where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company') or (entity = 'user' and detail like '%t270%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'crm_pipelines', 'crm_stages') "
                  f"or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
