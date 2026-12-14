# Thử live: CRM — quyền xem theo người phụ trách / nhóm (227). Đơn vị thử riêng T268 (xoá khi clean). Kiểm: vai trò cũ có crm.view được thêm crm.all,
# nhân viên chỉ thấy / thao tác cơ hội, khách tiềm năng, hoạt động của mình (404 với của người khác), không giao cho người ngoài nhóm, trưởng nhóm thấy của thành viên,
# crm.all thấy hết, tổng quan / hiệu quả theo phạm vi, bản ghi chưa giao → người tạo, nhóm bán hàng và chuyển giao (crm.all).
# Chạy: python -I tests/live/t268.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state268.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t268-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
         "stage": "new", "expected_value": 1000000, "probability": None, "expected_close": None, "owner_id": owner, "note": None}
    b.update(kw)
    return b


def lead(name, owner=None):
    return {"code": None, "full_name": None, "title": None, "company_name": name, "tax_code": None, "phone": None, "email": None, "address": None,
            "source": None, "interest": None, "expected_value": None, "owner_id": owner, "note": None}


def act(subject, opp_id=None, lead_id=None, user=None):
    return {"opportunity_id": opp_id, "lead_id": lead_id, "partner_id": None, "kind": "call", "subject": subject, "due_at": None, "done": False, "note": None, "user_id": user}


def names(rows, key="name"):
    return sorted(r[key] for r in rows)


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    check(sql("select count(*) from roles where 'crm.view' = any(permissions) and not ('crm.all' = any(permissions))") == "0", "migration: vai trò có crm.view được thêm crm.all")
    cid = call("POST", "/companies", {"code": "T268", "name": "Don vi thu phan quyen CRM", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    st["kh"] = call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    base = ["crm.view", "crm.edit", "cat.view"]
    st["roles"] = [call("POST", "/roles", {"code": "T268S", "name": "Nhan vien 268", "permissions": base}, token=A)["id"],
                   call("POST", "/roles", {"code": "T268A", "name": "Giam doc 268", "permissions": base + ["crm.all"]}, token=A)["id"]]
    save()
    st["users"] = []
    for u, r in (("t268s1", 0), ("t268s2", 0), ("t268m", 0), ("t268boss", 1)):
        st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T268@pass1",
                                                   "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
        save()
    s1, s2, m, boss = st["users"]
    S1, S2, M, BOSS = (login(u, "T268@pass1") for u in ("t268s1", "t268s2", "t268m", "t268boss"))

    # 1. Dữ liệu của từng người.
    o1 = call("POST", "/crm/opportunities", opp("O1 cua s1"), token=S1)["id"]
    o2 = call("POST", "/crm/opportunities", opp("O2 cua s2"), token=S2)["id"]
    l1 = call("POST", "/crm/leads", lead("L1 cua s1"), token=S1)["id"]
    l2 = call("POST", "/crm/leads", lead("L2 cua s2"), token=S2)["id"]
    a1 = call("POST", "/crm/activities", act("Viec O1", opp_id=o1), token=S1)["id"]
    a2 = call("POST", "/crm/activities", act("Viec O2", opp_id=o2), token=S2)["id"]
    a3 = call("POST", "/crm/activities", act("Viec rieng s2", user=s2), token=BOSS)["id"]

    # 2. Nhân viên chỉ thấy của mình.
    check(names(call("GET", "/crm/opportunities", token=S1)) == ["O1 cua s1"], "s1: chỉ cơ hội của mình")
    call("GET", f"/crm/opportunities/{o2}", token=S1, expect=404)
    call("POST", f"/crm/opportunities/{o2}/stage", {"stage": "qualified", "lost_reason": None}, token=S1, expect=404)
    call("PUT", f"/crm/opportunities/{o2}", opp("Sua trom"), token=S1, expect=404)
    call("DELETE", f"/crm/opportunities/{o2}", token=S1, expect=404)
    check(names(call("GET", "/crm/leads", token=S1)["rows"], "company_name") == ["L1 cua s1"], "s1: chỉ khách tiềm năng của mình")
    call("GET", f"/crm/leads/{l2}", token=S1, expect=404)
    call("POST", f"/crm/leads/{l2}/convert", {"partner_id": st["kh"]}, token=S1, expect=404)
    check(names(call("GET", "/crm/activities?done=false", token=S1), "subject") == ["Viec O1"], "s1: chỉ việc của mình")
    call("POST", f"/crm/activities/{a2}/done", token=S1, expect=404)
    call("POST", "/crm/activities", act("Gan vao O2", opp_id=o2), token=S1, expect=404)
    check([u["id"] for u in call("GET", "/crm/owners", token=S1)] == [s1], "s1: chọn người phụ trách chỉ có mình")
    e = call("POST", "/crm/opportunities", opp("Giao cho s2", owner=s2), token=S1, expect=403)
    check("thành viên nhóm" in e["message"], "s1 không giao cơ hội cho s2")
    check(call("GET", "/crm/summary", token=S1)["stages"][0]["count"] == 1, "tổng quan theo phạm vi")
    check([o["owner_id"] for o in call("GET", "/crm/performance?from=2026-01-01&to=2026-12-31", token=S1)["owners"]] == [s1], "hiệu quả bán hàng theo phạm vi")

    # 3. crm.all thấy hết.
    check(names(call("GET", "/crm/opportunities", token=BOSS)) == ["O1 cua s1", "O2 cua s2"], "crm.all: thấy mọi cơ hội")
    check(len(call("GET", "/crm/owners", token=BOSS)) >= 4, "crm.all: giao cho mọi người")

    # 4. Nhóm: trưởng nhóm thấy của thành viên.
    call("POST", "/crm/teams", {"name": "Nhom A", "manager_id": m, "member_ids": [s1], "is_active": True}, token=S1, expect=403)
    tid = call("POST", "/crm/teams", {"name": "Nhom A", "manager_id": m, "member_ids": [s1, m], "is_active": True}, token=BOSS)["id"]
    t = call("GET", "/crm/teams", token=M)[0]
    check(t["manager_name"] == "T268M" and [x["name"] for x in t["members"]] == ["T268S1"], "nhóm: trưởng nhóm + thành viên (bỏ trưởng nhóm khỏi thành viên)")
    M = login("t268m", "T268@pass1")
    check(names(call("GET", "/crm/opportunities", token=M)) == ["O1 cua s1"], "trưởng nhóm thấy cơ hội của thành viên")
    check(sorted(u["id"] for u in call("GET", "/crm/owners", token=M)) == sorted([s1, m]), "trưởng nhóm giao được cho thành viên")
    r = call("POST", "/crm/leads/assign", {"ids": [l1, l2], "owner_id": m}, token=M)
    check(r["assigned"] == 1 and sql(f"select owner_id from crm_leads where id = {l2}") == str(s2), "phân bổ: chỉ lead trong phạm vi (L2 của s2 giữ nguyên)")
    call("POST", "/crm/leads/assign", {"ids": [l1], "owner_id": s2}, token=M, expect=403)
    call("PUT", f"/crm/teams/{tid}", {"name": "Nhom A", "manager_id": m, "member_ids": [], "is_active": False}, token=BOSS)
    check(names(call("GET", "/crm/opportunities", token=M)) == [], "nhóm tắt → trưởng nhóm không thấy nữa")

    # 5. Chưa giao → người tạo.
    o4 = call("POST", "/crm/opportunities", opp("O4 chua giao"), token=S1)["id"]
    sql(f"update crm_opportunities set owner_id = null where id = {o4}")
    check("O4 chua giao" in names(call("GET", "/crm/opportunities", token=S1)) and "O4 chua giao" not in names(call("GET", "/crm/opportunities", token=S2)),
          "cơ hội chưa giao: người tạo thấy")
    check("Viec rieng s2" in names(call("GET", "/crm/activities?done=false", token=S2), "subject"), "việc giao cho s2 (không gắn cơ hội) s2 thấy")

    # 6. Chuyển giao (crm.all).
    call("POST", "/crm/transfer", {"from_user_id": s1, "to_user_id": s2}, token=S1, expect=403)
    call("POST", "/crm/transfer", {"from_user_id": s1, "to_user_id": s1}, token=BOSS, expect=400)
    call("POST", f"/crm/opportunities/{o1}/stage", {"stage": "qualified", "lost_reason": None}, token=S1)
    r = call("POST", "/crm/transfer", {"from_user_id": s1, "to_user_id": s2}, token=BOSS)
    check(r == {"opportunities": 1, "leads": 0, "activities": 1}, f"chuyển giao s1 → s2: {r}")
    check(names(call("GET", "/crm/opportunities", token=S1)) == ["O4 chua giao"] and "O1 cua s1" in names(call("GET", "/crm/opportunities", token=S2)),
          "sau chuyển giao: s2 thấy O1, s1 chỉ còn cơ hội chưa giao do mình tạo")
    check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and action = 'transfer' and entity = 'crm'") == "1", "kiểm toán chuyển giao")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_activities where company_id = {cid}; delete from crm_leads where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; "
                  f"delete from crm_teams where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company') or (entity = 'user' and detail like '%t268%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'crm_teams', 'crm_team_members', "
                  f"'crm_pipelines', 'crm_stages') or company_id = {cid or 0})"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_teams"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
