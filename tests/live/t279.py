# Thử live: trợ lý AI CRM (238) — gắn người liên hệ theo tên (propose_crm_activity / propose_crm_case: contact_name) và đề xuất chuyển khách tiềm năng
# thành khách hàng / cơ hội (propose_crm_lead_convert) qua chat thật (fake_ai.py cổng 9569, "GỌI <công cụ>: {json}").
# Kiểm: tên trùng nhiều người → hỏi lại (liệt kê người khớp), không thấy → không lộ danh sách tên, người liên hệ ngừng dùng không chọn; người liên hệ theo khách
# của cơ hội; chuyển lead: chạy thử không để lại gì, báo khách có thể trùng, MST đã có ở khách khác → phải dùng khách đó, lead bị sửa sau đề xuất → 409,
# phạm vi CRM, duyệt → khách / người liên hệ / cơ hội + lịch sử chăm sóc đi theo; nhật ký. Đơn vị thử riêng T279. Chạy: python -I tests/live/t279.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
from datetime import date, datetime, timedelta, timezone
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state279.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9569, "sk-test-279-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_279.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t279-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


def fake_log():
    if not os.path.exists(LOG):
        return []
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()]


def chat(msg, token, conv=None):
    c = http.client.HTTPConnection("localhost", 5190, timeout=60)
    c.request("POST", "/api/assistant/chat/stream", json.dumps({"conversation_id": conv, "message": msg}).encode(),
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t279-script"})
    r = c.getresponse()
    if not (r.getheader("Content-Type") or "").startswith("text/event-stream"):
        check(False, f"chat lỗi {r.status}: {r.read().decode('utf-8')[:200]}")
    evs, name = [], None
    while True:
        line = r.readline()
        if not line:
            break
        line = line.decode("utf-8").rstrip("\r\n")
        if line.startswith("event: "):
            name = line[7:]
        elif line.startswith("data: "):
            evs.append((name, json.loads(line[6:])))
    c.close()
    done = [d for n, d in evs if n == "done"]
    check(len(done) == 1, f"có câu trả lời: {[d for n, d in evs if n == 'error']}")
    return done[0], [d for n, d in evs if n == "tool_done"]


def tool(token, name, args):
    """Mô hình giả gọi công cụ name với args → (câu trả lời, id đề xuất hoặc None)."""
    d, tr = chat(f"GỌI {name}: " + json.dumps(args, ensure_ascii=False), token)
    aid = next((t.get("action_id") for t in tr if t.get("action_id")), None)
    return d["answer"], aid


def propose(token, name, args):
    ans, aid = tool(token, name, args)
    check(aid is not None and "chờ duyệt" in ans, f"{name} → đề xuất chờ duyệt: {ans[:200]}")
    return aid


def refused(token, name, args, text):
    ans, aid = tool(token, name, args)
    check(aid is None and text in ans, f"{name} bị từ chối ({text}): {ans[:220]}")


def action(token, aid):
    return next(a for a in call("GET", "/assistant/actions", token=token) if a["id"] == aid)


def counts():
    cid = st["cid"]
    return sql(f"select (select count(*) from crm_activities where company_id = {cid}) || '/' || (select count(*) from crm_cases where company_id = {cid})")


T = date.today()
step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"), ("usage_from", "ai_usage"))})
        save()
        cid = call("POST", "/companies", {"code": "T279", "name": "Don vi thu de xuat CRM 3", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mot", "tax_code": "0101234567", "phone": "0901 234 567", "is_customer": True,
                                        "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t279"}, token=A)
        base = ["crm.view", "crm.edit", "cat.view", "ai.use", "ai.agent"]
        st["roles"] = [call("POST", "/roles", {"code": "T279S", "name": "Nhan vien 279", "permissions": base}, token=A)["id"]]
        save()
        st["users"] = []
        for u in ("t279s1", "t279s2"):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T279@pass1",
                                                       "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        S1, S2 = (login(u, "T279@pass1") for u in ("t279s1", "t279s2"))
        u_s1 = st["users"][0]

        def contact(name, active=True):
            return call("POST", "/crm/contacts", {"partner_id": kh, "full_name": name, "title": None, "department": None, "phone": None, "mobile": None, "email": None,
                                                  "birthday": None, "decision_role": None, "is_primary": False, "is_active": active, "note": None}, token=A)["id"]
        lan1, lan2, minh = contact("Nguyễn Thị Lan"), contact("Lê Thị Lan"), contact("Trần Văn Minh")
        contact("Phạm Văn Hùng", active=False)
        o1 = call("POST", "/crm/opportunities", {"code": None, "name": "Co hoi 279", "partner_id": kh, "contact_name": None, "company_name": None, "phone": None, "email": None,
                                                 "source": None, "stage": "new", "expected_value": 1000000, "probability": 10, "expected_close": None, "owner_id": None,
                                                 "note": None}, token=S1)["id"]
        c1 = sql(f"select code from crm_opportunities where id = {o1}")

        def lead(tok, **kw):
            b = {"code": None, "full_name": None, "title": None, "company_name": None, "tax_code": None, "phone": None, "email": None, "address": None, "source": None,
                 "interest": None, "expected_value": None, "owner_id": None, "note": None}
            b.update(kw)
            r = call("POST", "/crm/leads", b, token=tok)
            return r["id"], sql(f"select code from crm_leads where id = {r['id']}")

        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["crm_activity_create", "crm_case_create", "crm_lead_convert"], "voucher_types": [],
                                               "max_amount": None, "pending_hours": 24, "schedules": False}, token=A)
        s = call("GET", "/assistant/status", token=S1)["agent"]
        check(sorted(a["code"] for a in s["actions"]) == ["crm_activity_create", "crm_case_create", "crm_lead_convert"], f"3 thao tác được bật: {s['actions']}")

        # 1. Người liên hệ theo tên trên việc chăm sóc.
        n0 = len(fake_log())
        ans, _ = tool(S1, "propose_crm_activity", {"subject": "Gọi xác nhận đơn", "partner_code": "KH01", "contact_name": "chị Lan"})
        check("2 người liên hệ khớp" in ans and "Nguyễn Thị Lan" in ans and "Lê Thị Lan" in ans and "Trần Văn Minh" not in ans, f"trùng tên → hỏi lại: {ans[:200]}")
        names = [t["name"] for t in fake_log()[n0]["body"]["tools"]]
        check("propose_crm_lead_convert" in names and "propose_crm_lead" not in names, "gửi công cụ chuyển khách tiềm năng khi được bật")
        ans, _ = tool(S1, "propose_crm_activity", {"subject": "Gọi", "partner_code": "KH01", "contact_name": "anh Hùng"})
        check("không có người liên hệ đang dùng nào tên" in ans and "có 3 người liên hệ" in ans and "Lan" not in ans, f"không thấy (người ngừng dùng) → không lộ tên: {ans[:200]}")
        refused(S1, "propose_crm_activity", {"subject": "Gọi", "contact_name": "Lan"}, "partner_code")
        a1 = propose(S1, "propose_crm_activity", {"subject": "Gọi xác nhận đơn", "partner_code": "KH01", "contact_name": "chị Nguyễn Thị Lan", "due_date": str(T + timedelta(days=2))})
        f = {i["label"]: i["value"] for i in action(S1, a1)["display"]["fields"]}
        check(f.get("Người liên hệ") == "Nguyễn Thị Lan", f"thẻ việc có người liên hệ: {f}")
        r = call("POST", f"/assistant/actions/{a1}/approve", {}, token=S1)
        check(sql(f"select contact_id || '|' || partner_id from crm_activities where id = {r['result_id']}") == f"{lan1}|{kh}", "việc gắn đúng người liên hệ")
        a2 = propose(S1, "propose_crm_activity", {"subject": "Gặp chốt giá", "opportunity_code": c1, "contact_name": "nguyen thi lan", "activity_type": "meeting"})
        r = call("POST", f"/assistant/actions/{a2}/approve", {}, token=S1)
        check(sql(f"select contact_id || '|' || opportunity_id from crm_activities where id = {r['result_id']}") == f"{lan1}|{o1}", "người liên hệ theo khách của cơ hội (không dấu)")

        # 2. Người liên hệ trên phiếu yêu cầu.
        k1 = propose(S1, "propose_crm_case", {"subject": "Hàng giao thiếu", "partner_code": "KH01", "contact_name": "anh Minh", "priority": "high"})
        r = call("POST", f"/assistant/actions/{k1}/approve", {}, token=S1)
        check(sql(f"select contact_id from crm_cases where id = {r['result_id']}") == str(minh), "phiếu gắn người liên hệ Trần Văn Minh")
        refused(S1, "propose_crm_case", {"subject": "x", "requester_name": "Khach le", "contact_name": "Minh"}, "requester_name")

        # 3. Chuyển khách tiềm năng thành khách mới + cơ hội.
        l1, lc1 = lead(S1, company_name="Cty Moi 279", full_name="Chị Thu", phone="0901234567", expected_value=30000000, source="Website")
        call("POST", "/crm/activities", {"opportunity_id": None, "partner_id": None, "kind": "call", "subject": "Gọi lần đầu", "due_at": None, "done": True, "note": None,
                                        "user_id": None, "contact_id": None, "lead_id": l1}, token=S1)
        npart = sql(f"select count(*) from partners where company_id = {cid}")
        refused(S1, "propose_crm_lead_convert", {"lead_code": lc1, "expected_value": 5}, "create_opportunity")
        v1 = propose(S1, "propose_crm_lead_convert", {"lead_code": lc1, "create_opportunity": True, "opportunity_name": "Quà Tết 2027", "expected_value": 50000000,
                                                       "expected_close": "2027-01-20"})
        check(sql(f"select count(*) from partners where company_id = {cid}") == npart and sql(f"select status from crm_leads where id = {l1}") == "new",
              "chạy thử không tạo khách, lead vẫn mới")
        f = {i["label"]: i["value"] for i in action(S1, v1)["display"]["fields"]}
        check(f.get("Tạo khách hàng mới") == "Cty Moi 279 (mã khách cấp khi duyệt)" and f.get("Người liên hệ") == "tạo Chị Thu"
              and f.get("Cơ hội") == "Quà Tết 2027 (mã cấp khi duyệt)" and f.get("Giá trị dự kiến") == "50.000.000 đ" and f.get("Dự kiến chốt") == "20/01/2027"
              and "KH01" in f.get("Khách có thể trùng", "") and "điện thoại" in f["Khách có thể trùng"], f"thẻ chuyển lead + báo trùng điện thoại: {f}")
        # Lead bị sửa trên màn hình sau khi đề xuất → duyệt chặn.
        call("PUT", f"/crm/leads/{l1}", {"code": lc1, "full_name": "Chị Thu", "title": "Kế toán", "company_name": "Cty Moi 279", "tax_code": None, "phone": "0901234567",
                                         "email": None, "address": None, "source": "Website", "interest": None, "expected_value": 30000000, "owner_id": u_s1, "note": None}, token=S1)
        call("POST", f"/assistant/actions/{v1}/approve", {}, token=S1, expect=409)
        check(sql(f"select status from crm_leads where id = {l1}") == "new", "lead sửa sau đề xuất → 409, chưa chuyển")
        call("POST", f"/assistant/actions/{v1}/reject", {}, token=S1)
        v2 = propose(S1, "propose_crm_lead_convert", {"lead_code": lc1, "create_opportunity": True, "opportunity_name": "Quà Tết 2027", "expected_value": 50000000,
                                                       "expected_close": "2027-01-20"})
        r = call("POST", f"/assistant/actions/{v2}/approve", {}, token=S1)
        row = sql(f"select l.status || '|' || p.code || '|' || p.name || '|' || p.is_customer || '|' || c.full_name || '|' || c.title || '|' || o.name || '|' || o.expected_value::bigint "
                  f"|| '|' || o.expected_close || '|' || o.owner_id || '|' || o.lead_id from crm_leads l join partners p on p.id = l.converted_partner_id "
                  f"join crm_contacts c on c.id = l.converted_contact_id join crm_opportunities o on o.id = l.converted_opportunity_id where l.id = {l1}")
        pc = sql(f"select p.code from crm_leads l join partners p on p.id = l.converted_partner_id where l.id = {l1}")
        oc = sql(f"select o.code from crm_leads l join crm_opportunities o on o.id = l.converted_opportunity_id where l.id = {l1}")
        check(row == f"converted|{pc}|Cty Moi 279|true|Chị Thu|Kế toán|Quà Tết 2027|50000000|2027-01-20|{u_s1}|{l1}" and r["result_no"] == f"{pc} / {oc}",
              f"duyệt → khách mới + người liên hệ + cơ hội: {row} / {r['result_no']}")
        check(sql(f"select partner_id || '|' || opportunity_id from crm_activities where lead_id = {l1}") == sql(f"select converted_partner_id || '|' || converted_opportunity_id from crm_leads where id = {l1}"),
              "lịch sử chăm sóc của lead đi theo khách / cơ hội")
        refused(S1, "propose_crm_lead_convert", {"lead_code": lc1}, "đã chuyển thành khách hàng")

        # 4. MST đã có ở khách khác → phải gắn vào khách đó; gắn khách có sẵn, không tạo người liên hệ.
        l2, lc2 = lead(S1, company_name="Cong ty Mot chi nhanh", full_name="Anh Bao", tax_code="0101234567")
        refused(S1, "propose_crm_lead_convert", {"lead_code": lc2}, "đã có ở khách KH01")
        v3 = propose(S1, "propose_crm_lead_convert", {"lead_code": lc2, "partner_code": "KH01", "create_contact": False})
        f = {i["label"]: i["value"] for i in action(S1, v3)["display"]["fields"]}
        check(f.get("Gắn vào khách hàng") == "KH01 — Cong ty Mot" and f.get("Người liên hệ") == "không tạo" and "Cơ hội" not in f, f"thẻ gắn khách có sẵn: {f}")
        nc = sql(f"select count(*) from crm_contacts where partner_id = {kh}")
        r = call("POST", f"/assistant/actions/{v3}/approve", {}, token=S1)
        check(r["result_id"] == kh and r["result_no"] == "KH01" and sql(f"select status || '|' || converted_partner_id from crm_leads where id = {l2}") == f"converted|{kh}"
              and sql(f"select count(*) from crm_contacts where partner_id = {kh}") == nc, "lead gắn vào KH01, không thêm người liên hệ")

        # 5. Phạm vi: lead của người khác.
        l3, lc3 = lead(S2, full_name="Chi Hong")
        refused(S1, "propose_crm_lead_convert", {"lead_code": lc3}, "Không tìm thấy")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ai_action' and action = 'approve' and company_id = {cid}") == "5",
              "nhật ký: 5 lần duyệt thành công")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'crm_leads' and action = 'convert' and company_id = {cid}") == "2",
              "nhật ký chuyển lead ghi 2 lần (chạy thử không ghi)")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from ai_agent_settings where company_id = {cid}; "
                  f"delete from crm_cases where company_id = {cid}; delete from crm_contacts where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; "
                  f"delete from crm_activities where company_id = {cid}; delete from crm_leads where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; "
                  f"delete from orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from ai_providers where note = 't279'; delete from ai_conversations where company_id = {cid}; "
                  f"delete from ai_usage where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {u}; delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; "
                  f"delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); delete from user_companies where user_id = {u}; "
                  f"delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'role', 'company', 'ai_agent_settings') or (entity = 'user' and detail like '%t279%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_providers', 'crm_pipelines', 'crm_stages', "
                  f"'ai_agent_settings') or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
