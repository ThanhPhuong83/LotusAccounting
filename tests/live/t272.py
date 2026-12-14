# Thử live: CRM — chỉ tiêu và dự báo doanh số (231). Đơn vị thử riêng T272 (xoá khi clean). Kiểm: kiểm nhập (thước đo × đối tượng, trùng, nhân viên bán hàng
# phải là đối tượng nhân viên), quyền giao (crm.edit + crm.all), thực hiện: doanh thu thuần (HD theo ngày ghi sổ, theo nhân viên bán hàng) / cơ hội thắng
# (người phụ trách, nhóm = trưởng nhóm + thành viên, đơn vị), tiến độ thời gian, dự báo theo tốc độ, pipeline có trọng số; phạm vi xem; dự báo theo tháng.
# Chạy: python -I tests/live/t272.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
from datetime import date, timedelta
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state272.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t272-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
Y, M = T.year, T.month
QTR = (M - 1) // 3 + 1


def D(n):
    return (T + timedelta(days=n)).isoformat()


def month_start(y, m):
    return date(y, m, 1)


def hd(partner, d, price, sp, token):
    return call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "salesperson_id": sp,
        "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Ban {d}", "header_account": None, "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 1, "unit_price": price}]}, token=token)["id"]


def opp(name, value, prob, close, token, owner=None):
    return call("POST", "/crm/opportunities", {"code": None, "name": name, "partner_id": st["kh"], "contact_name": None, "company_name": None, "phone": None, "email": None,
                                               "source": None, "stage": "new", "expected_value": value, "probability": prob, "expected_close": close, "owner_id": owner,
                                               "note": None}, token=token)["id"]


def tg(kind, no, scope, subject, metric, amount, **kw):
    b = {"year": Y, "period_kind": kind, "period_no": no, "scope": scope, "subject_id": subject, "metric": metric, "amount": amount, "note": None}
    b.update(kw)
    return b


def elapsed(start, end):
    if T < start: return 0
    if T >= end: return 1
    return round(((T - start).days + 1) / ((end - start).days + 1), 4)


step = sys.argv[1]
if step == "run":
    if T.day > 25 or T.day < 3:
        print("Chạy trong khoảng ngày 3–25 của tháng (kịch bản đặt ngày trong tháng hiện tại)."); sys.exit(1)
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    cid = call("POST", "/companies", {"code": "T272", "name": "Don vi thu chi tieu", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": f"{Y - 1}-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    P = {}
    for code, emp in (("KH01", False), ("NV01", True), ("NV02", True)):
        P[code] = call("POST", "/partners", {"code": code, "name": f"Doi tuong {code}", "is_customer": not emp, "is_supplier": False, "is_employee": emp, "is_active": True}, token=A)["id"]
    st["kh"] = P["KH01"]
    st["dv"] = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 10, "is_active": True, "cost_method": "average"}, token=A)["id"]
    save()
    base = ["crm.view", "crm.edit", "cat.view"]
    st["roles"] = [call("POST", "/roles", {"code": "T272S", "name": "Nhan vien 272", "permissions": base}, token=A)["id"],
                   call("POST", "/roles", {"code": "T272B", "name": "Giam doc 272", "permissions": base + ["crm.all"]}, token=A)["id"]]
    save()
    st["users"] = []
    for u, r in (("t272s1", 0), ("t272s2", 0), ("t272m", 0), ("t272boss", 1)):
        st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T272@pass1",
                                                   "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
        save()
    s1, s2, m, boss = st["users"]
    S1, S2, MM, BOSS = (login(u, "T272@pass1") for u in ("t272s1", "t272s2", "t272m", "t272boss"))
    team = call("POST", "/crm/teams", {"name": "Nhom A", "manager_id": m, "member_ids": [s1], "is_active": True}, token=BOSS)["id"]

    # Doanh thu: tháng này NV01 1.000.000, NV02 500.000; tháng trước NV01 3.000.000.
    hd(P["KH01"], D(-2), 1000000, P["NV01"], A)
    hd(P["KH01"], D(-1), 500000, P["NV02"], A)
    prev = month_start(Y, M) - timedelta(days=5)
    hd(P["KH01"], prev.isoformat(), 3000000, P["NV01"], A)
    # Cơ hội.
    w1 = opp("Thang s1", 2000000, 50, D(0), S1)
    w2 = opp("Thang s2", 1000000, 50, D(0), S2)
    for o, tok in ((w1, S1), (w2, S2)):
        call("POST", f"/crm/opportunities/{o}/stage", {"stage": "won", "lost_reason": None}, token=tok)
    end_month = (month_start(Y, M) + timedelta(days=32)).replace(day=1) - timedelta(days=1)
    opp("Mo s1 trong thang", 10000000, 50, end_month.isoformat(), S1)              # trọng số 5.000.000
    opp("Mo s1 qua han", 4000000, 25, (month_start(Y, M) - timedelta(days=1)).isoformat(), S1)   # tháng trước, quá hạn, trọng số 1.000.000
    nxt = end_month + timedelta(days=15)
    opp("Mo s2 thang sau", 3000000, 40, nxt.isoformat(), S2)                       # trọng số 1.200.000
    opp("Mo s2 chua co ngay", 1000000, 10, None, S2)

    # 1. Kiểm nhập, quyền.
    call("POST", "/crm/targets", tg("month", M, "company", None, "revenue", 2000000), token=S1, expect=403)
    for bad, msg in ((tg("month", M, "owner", s1, "revenue", 1), "Doanh thu thuần chỉ giao"), (tg("month", M, "salesperson", P["NV01"], "won_value", 1), "Giá trị cơ hội thắng giao"),
                     (tg("month", 13, "company", None, "revenue", 1), "Số kỳ"), (tg("year", 2, "company", None, "revenue", 1), "Kỳ năm"),
                     (tg("month", M, "company", s1, "revenue", 1), "không chọn đối tượng"), (tg("month", M, "salesperson", P["KH01"], "revenue", 1), "Nhân viên bán hàng không có"),
                     (tg("month", M, "company", None, "revenue", 0), "lớn hơn 0")):
        e = call("POST", "/crm/targets", bad, token=BOSS, expect=400)
        check(msg in e["message"], f"kiểm nhập: {msg}")

    t1 = call("POST", "/crm/targets", tg("month", M, "company", None, "revenue", 2000000), token=BOSS)["id"]
    e = call("POST", "/crm/targets", tg("month", M, "company", None, "revenue", 9), token=BOSS, expect=400)
    check("Đã có chỉ tiêu" in e["message"], "chặn trùng chỉ tiêu")
    t2 = call("POST", "/crm/targets", tg("month", M, "salesperson", P["NV01"], "revenue", 800000), token=BOSS)["id"]
    t3 = call("POST", "/crm/targets", tg("quarter", QTR, "owner", s1, "won_value", 5000000), token=BOSS)["id"]
    t4 = call("POST", "/crm/targets", tg("month", M, "team", team, "won_value", 4000000), token=BOSS)["id"]
    t5 = call("POST", "/crm/targets", tg("year", 1, "company", None, "won_value", 10000000, note="Ca nam"), token=BOSS)["id"]

    # 2. Thực hiện / dự báo (giám đốc).
    r = {x["id"]: x for x in call("GET", f"/crm/targets?year={Y}", token=BOSS)}
    el = elapsed(month_start(Y, M), end_month)
    x = r[t1]
    check(x["actual"] == 1500000 and x["percent"] == 75 and abs(x["elapsed"] - round(el * 100, 1)) < 0.01 and x["run_rate"] == round(1500000 / el)
          and x["pipeline_weighted"] == 5000000 and x["with_pipeline"] == 6500000 and x["gap"] == 500000 and x["expected_to_date"] == round(2000000 * el),
          f"đơn vị / doanh thu tháng: {x}")
    x = r[t2]
    check(x["actual"] == 1000000 and x["percent"] == 125 and x["pipeline_weighted"] is None and x["with_pipeline"] is None and x["gap"] == 0, f"nhân viên bán hàng NV01: {x}")
    x = r[t3]
    in_q = (month_start(Y, M) - timedelta(days=1)) >= month_start(Y, (QTR - 1) * 3 + 1)
    check(x["actual"] == 2000000 and x["pipeline_weighted"] == 5000000 + (1000000 if in_q else 0) and x["subject_name"] == "T272S1", f"người phụ trách s1 / quý: {x}")
    check(r[t4]["actual"] == 2000000 and r[t4]["subject_name"] == "Nhom A", "nhóm = trưởng nhóm + thành viên (s1), không gồm s2")
    check(r[t5]["actual"] == 3000000 and r[t5]["note"] == "Ca nam", "đơn vị / cả năm cơ hội thắng")
    check(len(call("GET", f"/crm/targets?year={Y}&kind=month&no={M}", token=BOSS)) == 3, "lọc kỳ tháng")

    # 3. Phạm vi xem.
    ids = lambda tok: sorted(x["id"] for x in call("GET", f"/crm/targets?year={Y}", token=tok))
    check(ids(S1) == sorted([t1, t3, t4, t5]), "s1: đơn vị + của mình + nhóm mình thuộc (không thấy nhân viên bán hàng)")
    check(ids(S2) == sorted([t1, t5]), "s2: chỉ chỉ tiêu đơn vị")
    check(ids(MM) == sorted([t1, t3, t4, t5]), "trưởng nhóm: thấy chỉ tiêu thành viên")
    call("GET", "/crm/targets/subjects", token=S1, expect=403)

    # 4. Dự báo.
    f = call("GET", "/crm/forecast?months=3", token=BOSS)
    cur = f"{Y}-{M:02d}"
    nx = f"{nxt.year}-{nxt.month:02d}"
    mm = {x["month"]: x for x in f["months"]}
    check(len(f["months"]) == 3 and mm[cur]["weighted"] == 5000000 and mm[cur]["won_value"] == 3000000 and mm[nx]["weighted"] == 1200000
          and f["overdue"]["count"] == 1 and f["overdue"]["value"] == 4000000 and f["undated"]["count"] == 1, f"dự báo đơn vị: {f['months']} {f['overdue']}")
    f = call("GET", "/crm/forecast?months=3", token=S1)
    mm = {x["month"]: x for x in f["months"]}
    check(mm[cur]["won_value"] == 2000000 and mm[nx]["weighted"] == 0 and f["undated"]["count"] == 0 and [o["owner_name"] for o in f["by_owner"]] == ["T272S1"],
          "dự báo của s1 theo phạm vi")
    call("GET", "/crm/forecast?months=25", token=BOSS, expect=400)

    # 5. Sửa / xoá, nhật ký.
    call("PUT", f"/crm/targets/{t1}", tg("month", M, "company", None, "revenue", 3000000), token=BOSS)
    check(sql(f"select amount::bigint from crm_targets where id = {t1}") == "3000000", "sửa chỉ tiêu")
    call("DELETE", f"/crm/targets/{t5}", token=BOSS)
    call("DELETE", f"/crm/targets/{t5}", token=BOSS, expect=404)
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'crm_targets'") != "0", "nhật ký thay đổi")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_targets where company_id = {cid}; delete from crm_activities where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; "
                  f"delete from crm_teams where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company') or (entity = 'user' and detail like '%t272%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'crm_pipelines', 'crm_stages', "
                  f"'crm_teams', 'crm_team_members') or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_targets"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
