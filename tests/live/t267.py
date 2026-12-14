# Thử live: CRM — quy trình bán hàng + giai đoạn cấu hình được, lịch sử chuyển giai đoạn (226). Đơn vị thử riêng T267 (xoá khi clean).
# Kiểm: quy trình mặc định tự tạo, quyền cấu hình (sys.admin), thêm / sửa / tắt / xoá giai đoạn (won / lost cố định), quy trình thứ hai, cơ hội theo giai đoạn của
# đúng quy trình, xác suất mặc định theo giai đoạn, lịch sử chuyển giai đoạn (người đổi), cảnh báo đứng yên, thời gian trung bình ở giai đoạn, chuyển lead → giai đoạn
# mở đầu tiên. Chạy: python -I tests/live/t267.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state267.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t267-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


def opp(**kw):
    b = {"code": None, "name": "Co hoi", "partner_id": st["kh"], "contact_name": None, "company_name": None, "phone": None, "email": None, "source": None,
         "stage": "new", "expected_value": 1000000, "probability": None, "expected_close": None, "owner_id": None, "note": None}
    b.update(kw)
    return b


def stage(code, name, prob=20, sort=5, stale=None, active=True, color=None):
    return {"code": code, "name": name, "probability": prob, "sort": sort, "color": color, "stale_days": stale, "is_active": active}


step = sys.argv[1]
if step == "run":
    A = login("admin", "Admin@123")
    st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"))})
    save()
    check(sql("select count(*) from crm_pipelines where company_id = 1 and is_default") == "1"
          and sql("select count(*) from crm_stages s join crm_pipelines p on p.id = s.pipeline_id where p.company_id = 1") == "6"
          and sql("select count(*) from crm_opportunities where pipeline_id is null") == "0", "migration: đơn vị cũ có quy trình mặc định 6 giai đoạn")
    cid = call("POST", "/companies", {"code": "T267", "name": "Don vi thu quy trinh ban hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
    st["cid"] = cid; save()
    st["kh"] = call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
    st["roles"] = [call("POST", "/roles", {"code": "T267R", "name": "Ban hang 267", "permissions": ["crm.view", "crm.edit", "cat.view"]}, token=A)["id"]]; save()
    st["users"] = [call("POST", "/users", {"must_change_password": False, "username": "t267a", "full_name": "T267A", "email": None, "password": "T267@pass1",
                                           "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"]]
    save()
    ua = st["users"][0]
    U = login("t267a", "T267@pass1")

    # 1. Quy trình mặc định tự tạo cho đơn vị mới.
    ps = call("GET", "/crm/pipelines", token=U)
    md = ps[0]
    check(len(ps) == 1 and md["is_default"] and [s["code"] for s in md["stages"]] == ["new", "qualified", "proposal", "negotiation", "won", "lost"],
          "đơn vị mới: quy trình mặc định 6 giai đoạn")
    sid = {s["code"]: s["id"] for s in md["stages"]}

    # 2. Cấu hình (chỉ quản trị).
    call("POST", f"/crm/pipelines/{md['id']}/stages", stage("khao_sat", "Khao sat"), token=U, expect=403)
    for bad, msg in ((stage("won", "X"), "won / lost"), (stage("Khảo sát", "X"), "chữ thường không dấu"), (stage("ks", "X", color="red"), "#RRGGBB"),
                     (stage("ks", "X", stale=0), "1 đến 3650"), (stage("new", "Trung"), "đã có")):
        e = call("POST", f"/crm/pipelines/{md['id']}/stages", bad, token=A, expect=(400, 409))
        check(msg in e["message"], f"giai đoạn sai: {msg}")
    ks = call("POST", f"/crm/pipelines/{md['id']}/stages", stage("khao_sat", "Khao sat", prob=20, sort=2, stale=5, color="#123456"), token=A)["id"]
    call("PUT", f"/crm/stages/{sid['won']}", stage("won", "Chot don", prob=40, sort=90, stale=3, active=False), token=A)
    check(sql(f"select name || '|' || probability || '|' || is_active || '|' || coalesce(stale_days::text, '-') from crm_stages where id = {sid['won']}") == "Chot don|100|true|-",
          "đổi tên giai đoạn thắng — xác suất / luôn dùng cố định")
    e = call("DELETE", f"/crm/stages/{sid['lost']}", token=A, expect=409)
    check("giai đoạn kết thúc" in e["message"], "không xoá giai đoạn kết thúc")
    e = call("POST", "/crm/pipelines", {"code": "du an", "name": "Du an", "is_default": False, "is_active": True}, token=A, expect=400)
    da = call("POST", "/crm/pipelines", {"code": "du_an", "name": "Du an", "is_default": False, "is_active": True}, token=A)["id"]
    st["da"] = da; save()
    td = call("POST", f"/crm/pipelines/{da}/stages", stage("thiet_ke", "Thiet ke", prob=40, sort=2), token=A)["id"]
    ps = call("GET", "/crm/pipelines", token=U)
    check([p["code"] for p in ps] == ["MD", "DU_AN"] and [s["code"] for s in ps[1]["stages"]] == ["new", "thiet_ke", "won", "lost"], "quy trình thứ hai: mới + thiết kế + 2 kết thúc")

    # 3. Cơ hội theo giai đoạn của đúng quy trình; xác suất mặc định; lịch sử.
    o1 = call("POST", "/crm/opportunities", opp(name="CH khao sat", stage="khao_sat"), token=U)["id"]
    check(sql(f"select pipeline_id || '|' || probability from crm_opportunities where id = {o1}") == f"{md['id']}|20", "quy trình mặc định, xác suất theo giai đoạn")
    e = call("POST", "/crm/opportunities", opp(stage="thiet_ke"), token=U, expect=400)
    check("không có trong quy trình" in e["message"], "giai đoạn của quy trình khác → chặn")
    o2 = call("POST", "/crm/opportunities", opp(name="CH du an", stage="thiet_ke", pipeline_id=da), token=U)["id"]
    e = call("PUT", f"/crm/opportunities/{o2}", opp(name="CH du an", stage="thiet_ke", pipeline_id=md["id"]), token=U, expect=400)
    check("không có trong quy trình" in e["message"], "đổi quy trình mà giữ giai đoạn cũ → chặn")
    call("POST", f"/crm/opportunities/{o1}/stage", {"stage": "proposal", "lost_reason": None}, token=U)
    call("POST", f"/crm/opportunities/{o1}/stage", {"stage": "thiet_ke", "lost_reason": None}, token=U, expect=400)
    h = call("GET", f"/crm/opportunities/{o1}", token=U)["history"]
    check([(x["from_stage"], x["to_stage"], x["user_name"]) for x in h] == [(None, "khao_sat", "T267A"), ("khao_sat", "proposal", "T267A")]
          and h[0]["to_name"] == "Khao sat", f"lịch sử chuyển giai đoạn có người đổi: {h}")
    call("POST", f"/crm/opportunities/{o1}/stage", {"stage": "won", "lost_reason": None}, token=U)
    check(sql(f"select probability || '|' || (closed_at is not null) from crm_opportunities where id = {o1}") == "100|true", "thắng: xác suất 100, đóng")

    # 4. Đứng yên, thời gian trung bình.
    o3 = call("POST", "/crm/opportunities", opp(name="CH dung yen", stage="khao_sat"), token=U)["id"]
    sql(f"update crm_opportunities set stage_changed_at = now() - interval '10 days' where id = {o3}")
    r = next(x for x in call("GET", "/crm/opportunities", token=U) if x["id"] == o3)
    check(r["stale_days"] == 10 and r["stage_name"] == "Khao sat" and r["stage_color"] == "#123456", f"đứng yên quá 5 ngày → 10 ngày: {r['stale_days']}")
    sql(f"update crm_stage_history set changed_at = now() - interval '10 days' where opportunity_id = {o1} and to_stage = 'khao_sat'")
    sql(f"update crm_stage_history set changed_at = now() - interval '4 days' where opportunity_id = {o1} and to_stage = 'proposal'")
    sql(f"update crm_stage_history set changed_at = now() - interval '1 days' where opportunity_id = {o1} and to_stage = 'won'")
    d = {x["stage"]: x for x in call("GET", f"/crm/stage-durations?pipeline_id={md['id']}", token=U)}
    check(d["khao_sat"]["avg_days"] == 6.0 and d["proposal"]["avg_days"] == 3.0 and "won" not in d, f"thời gian trung bình ở giai đoạn: {d}")
    s = call("GET", f"/crm/summary?pipelineId={da}", token=U)
    check([x["stage"] for x in s["stages"]] == ["thiet_ke"], "tổng quan theo quy trình")

    # 5. Tắt / xoá giai đoạn, xoá quy trình.
    call("PUT", f"/crm/stages/{ks}", stage("khao_sat", "Khao sat", prob=20, sort=2, stale=5, active=False, color="#123456"), token=A)
    e = call("POST", "/crm/opportunities", opp(stage="khao_sat"), token=U, expect=400)
    check("đang tắt" in e["message"], "giai đoạn tắt → không chọn cho cơ hội mới")
    call("PUT", f"/crm/opportunities/{o3}", opp(name="CH dung yen 2", stage="khao_sat"), token=U)
    e = call("DELETE", f"/crm/stages/{ks}", token=A, expect=409)
    check("Đang có 1 cơ hội" in e["message"], "giai đoạn có cơ hội → không xoá")
    e = call("DELETE", f"/crm/pipelines/{md['id']}", token=A, expect=409)
    e = call("DELETE", f"/crm/pipelines/{da}", token=A, expect=409)
    check("tắt quy trình thay vì xoá" in e["message"], "quy trình có cơ hội → không xoá")
    e = call("PUT", f"/crm/pipelines/{md['id']}", {"code": "MD", "name": "Mac dinh", "is_default": False, "is_active": True}, token=A, expect=400)
    call("PUT", f"/crm/pipelines/{da}", {"code": "DU_AN", "name": "Du an", "is_default": True, "is_active": True}, token=A)
    check(sql(f"select string_agg(code, ',') from crm_pipelines where company_id = {cid} and is_default") == "DU_AN", "đổi quy trình mặc định")

    # 6. Lead → cơ hội ở giai đoạn mở đầu tiên của quy trình mặc định.
    lid = call("POST", "/crm/leads", {"code": None, "full_name": None, "title": None, "company_name": "Cong ty Lead", "tax_code": None, "phone": None, "email": None,
                                      "address": None, "source": None, "interest": None, "expected_value": None, "owner_id": None, "note": None}, token=U)["id"]
    r = call("POST", f"/crm/leads/{lid}/convert", {"partner_id": st["kh"], "create_contact": False, "create_opportunity": True}, token=U)
    check(sql(f"select pipeline_id || '|' || stage || '|' || probability from crm_opportunities where id = {r['opportunity_id']}") == f"{da}|new|10",
          "lead → cơ hội ở giai đoạn đầu của quy trình mặc định")
    check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name in ('crm_stages', 'crm_pipelines')") != "0", "nhật ký thay đổi cấu hình")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_activities where company_id = {cid}; delete from crm_leads where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; "
                  f"delete from crm_pipelines where company_id = {cid}; delete from crm_contacts where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from user_companies where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('role', 'company') or (entity = 'user' and detail like '%t267%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies') or company_id = {cid or 0} "
                  f"or table_name in ('crm_pipelines', 'crm_stages'))"))
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from roles"), sql("select count(*) from crm_pipelines"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
