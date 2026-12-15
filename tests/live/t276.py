# Thử live: trợ lý AI đề xuất thêm thao tác CRM chờ duyệt (235) — propose_crm_opportunity_stage (chuyển giai đoạn cơ hội), propose_crm_case_update
# (trao đổi / ghi chú / trạng thái phiếu yêu cầu), propose_crm_lead (khách tiềm năng) qua chat thật (fake_ai.py cổng 9568, "GỌI <công cụ>: {json}").
# Kiểm: chỉ gửi công cụ được bật; chạy thử không để lại gì; mã giai đoạn sai → danh sách mã hợp lệ; thua cần lý do; phạm vi CRM; đối tượng bị đổi sau đề xuất
# → duyệt bị chặn (409); trao đổi đầu = phản hồi SLA; bảng chuyển trạng thái; lead báo trùng, tên khách / SĐT đã che bị từ chối; nhật ký.
# Đơn vị thử riêng T276 (xoá khi clean). Chạy: python -I tests/live/t276.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
from datetime import date, datetime, timedelta, timezone
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state276.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9568, "sk-test-276-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_276.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t276-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t276-script"})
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
        cid = call("POST", "/companies", {"code": "T276", "name": "Don vi thu de xuat CRM 2", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t276"}, token=A)
        base = ["crm.view", "crm.edit", "cat.view", "ai.use", "ai.agent"]
        st["roles"] = [call("POST", "/roles", {"code": "T276S", "name": "Nhan vien 276", "permissions": base}, token=A)["id"],
                       call("POST", "/roles", {"code": "T276B", "name": "Giam doc 276", "permissions": base + ["crm.all"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u, r in (("t276s1", 0), ("t276s2", 0), ("t276boss", 1)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T276@pass1",
                                                       "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        S1, S2, BOSS = (login(u, "T276@pass1") for u in ("t276s1", "t276s2", "t276boss"))
        u_s1 = st["users"][0]

        def opp(name, tok):
            return call("POST", "/crm/opportunities", {"code": None, "name": name, "partner_id": kh, "contact_name": None, "company_name": None, "phone": None, "email": None,
                                                       "source": None, "stage": "new", "expected_value": 1000000, "probability": 10, "expected_close": None, "owner_id": None,
                                                       "note": None}, token=tok)["id"]
        o1, o2 = opp("Co hoi s1", S1), opp("Co hoi s2", S2)
        c1, c2 = (sql(f"select code from crm_opportunities where id = {x}") for x in (o1, o2))
        case = {"code": None, "partner_id": kh, "contact_id": None, "requester_name": None, "requester_phone": None, "requester_email": None, "description": None,
                "category": None, "channel": "phone", "owner_id": None, "priority": "normal"}
        k1 = call("POST", "/crm/cases", dict(case, subject="Phieu s1"), token=S1)["id"]
        k2 = call("POST", "/crm/cases", dict(case, subject="Phieu s2"), token=S2)["id"]
        y1, y2 = (sql(f"select code from crm_cases where id = {x}") for x in (k1, k2))
        call("POST", "/crm/leads", {"code": None, "full_name": "Chi Hoa", "title": None, "company_name": "Cty Hoa Sen", "tax_code": "0109998887", "phone": None, "email": None,
                                    "address": None, "source": None, "interest": None, "expected_value": None, "owner_id": None, "note": None}, token=S1)

        # 1. Bật ba thao tác mới; chỉ gửi công cụ được bật.
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["crm_opp_stage", "crm_case_update", "crm_lead_create"], "voucher_types": [],
                                               "max_amount": None, "pending_hours": 24, "schedules": False}, token=A)
        s = call("GET", "/assistant/status", token=S1)["agent"]
        check(sorted(a["code"] for a in s["actions"]) == ["crm_case_update", "crm_lead_create", "crm_opp_stage"], f"nhân viên dùng được 3 thao tác: {s['actions']}")
        n0 = len(fake_log())

        # 2. Giai đoạn cơ hội.
        e, _ = tool(S1, "propose_crm_opportunity_stage", {"opportunity_code": c1, "stage": "ky_hop_dong"})
        check("Mã hợp lệ" in e and "proposal (Đã báo giá)" in e and "won (Thành công)" in e, f"mã sai → danh sách mã hợp lệ: {e[:200]}")
        refused(S1, "propose_crm_opportunity_stage", {"opportunity_code": c1, "stage": "new"}, "đang ở giai đoạn này")
        refused(S1, "propose_crm_opportunity_stage", {"opportunity_code": c1, "stage": "lost"}, "lost_reason")
        refused(S1, "propose_crm_opportunity_stage", {"opportunity_code": c2, "stage": "won"}, "Không tìm thấy cơ hội")
        g1 = propose(S1, "propose_crm_opportunity_stage", {"opportunity_code": c1, "stage": "proposal"})
        names = [t["name"] for t in fake_log()[n0]["body"]["tools"]]
        check({"propose_crm_opportunity_stage", "propose_crm_case_update", "propose_crm_lead"} <= set(names) and "propose_crm_activity" not in names,
              "chỉ gửi công cụ của thao tác được bật")
        f = {i["label"]: i["value"] for i in action(S1, g1)["display"]["fields"]}
        check(f["Giai đoạn hiện tại"] == "Mới" and f["Chuyển sang"] == "Đã báo giá (xác suất 50%)" and f["Khách"] == "Cong ty Mot", f"thẻ chuyển giai đoạn: {f}")
        # Cơ hội bị chuyển trên màn hình trong lúc chờ → duyệt chặn.
        call("POST", f"/crm/opportunities/{o1}/stage", {"stage": "qualified", "lost_reason": None}, token=S1)
        call("POST", f"/assistant/actions/{g1}/approve", {}, token=S1, expect=409)
        check(action(S1, g1)["status"] == "pending" and sql(f"select stage from crm_opportunities where id = {o1}") == "qualified", "đổi sau đề xuất → 409, không ghi đè")
        call("POST", f"/assistant/actions/{g1}/reject", {}, token=S1)
        g2 = propose(S1, "propose_crm_opportunity_stage", {"opportunity_code": c1, "stage": "WON"})
        r = call("POST", f"/assistant/actions/{g2}/approve", {}, token=S1)
        row = sql(f"select stage || '|' || probability || '|' || (closed_at is not null) from crm_opportunities where id = {o1}")
        check(r["result_no"] == c1 and row == "won|100|true", f"duyệt → thắng, xác suất 100, ngày đóng: {row}")
        check(sql(f"select to_stage || '|' || user_id from crm_stage_history where opportunity_id = {o1} order by id desc limit 1") == f"won|{u_s1}",
              "lịch sử giai đoạn ghi người duyệt")
        g3 = propose(BOSS, "propose_crm_opportunity_stage", {"opportunity_code": c2, "stage": "lost", "lost_reason": "Khách chọn bên khác giá thấp hơn"})
        call("POST", f"/assistant/actions/{g3}/approve", {}, token=BOSS)
        check(sql(f"select stage || '|' || lost_reason from crm_opportunities where id = {o2}") == "lost|Khách chọn bên khác giá thấp hơn", "giám đốc chuyển cơ hội người khác sang thua + lý do")

        # 3. Phiếu yêu cầu.
        cnt = sql(f"select count(*) from crm_case_events where case_id = {k1}")
        refused(S1, "propose_crm_case_update", {"case_code": y2, "message": "x"}, "Không tìm thấy phiếu")
        refused(S1, "propose_crm_case_update", {"case_code": y1, "status": "resolved"}, "cách giải quyết")
        refused(S1, "propose_crm_case_update", {"case_code": y1, "status": "closed"}, "Không chuyển được")
        p1 = propose(S1, "propose_crm_case_update", {"case_code": y1, "message": "Chào anh, bên em đã nhận yêu cầu và sẽ kiểm tra trong hôm nay."})
        check(sql(f"select count(*) from crm_case_events where case_id = {k1}") == cnt, "chạy thử không ghi trao đổi")
        f = {i["label"]: i["value"] for i in action(S1, p1)["display"]["fields"]}
        check(f["Trạng thái hiện tại"] == "Mới" and f["Trạng thái sau khi duyệt"] == "Đang xử lý" and "Trao đổi với khách (chỉ ghi vào phiếu)" in f, f"thẻ trao đổi: {f}")
        call("POST", f"/assistant/actions/{p1}/approve", {}, token=S1)
        row = sql(f"select status || '|' || (first_responded_at is not null) || '|' || (select count(*) from crm_case_events where case_id = {k1} and kind = 'reply' and user_id = {u_s1}) "
                  f"from crm_cases where id = {k1}")
        check(row == "in_progress|true|1", f"trao đổi đầu = phản hồi SLA, đang xử lý: {row}")
        p2 = propose(S1, "propose_crm_case_update", {"case_code": y1, "message": "Đã kiểm kho, gửi bù", "internal": True, "status": "resolved",
                                                     "status_note": "Gửi bù 2 thùng ngày mai"})
        # Có trao đổi mới trên màn hình → duyệt chặn.
        call("POST", f"/crm/cases/{k1}/comment", {"body": "Khách gọi lại hỏi", "internal": True}, token=S1)
        call("POST", f"/assistant/actions/{p2}/approve", {}, token=S1, expect=409)
        call("POST", f"/assistant/actions/{p2}/reject", {}, token=S1)
        p3 = propose(S1, "propose_crm_case_update", {"case_code": y1, "message": "Đã kiểm kho, gửi bù", "internal": True, "status": "resolved",
                                                     "status_note": "Gửi bù 2 thùng ngày mai"})
        r = call("POST", f"/assistant/actions/{p3}/approve", {}, token=S1)
        row = sql(f"select status || '|' || resolution || '|' || (resolved_at is not null) || '|' || "
                  f"(select string_agg(kind, ',' order by id) from (select * from crm_case_events where case_id = {k1} order by id desc limit 2) x) from crm_cases where id = {k1}")
        check(r["result_no"] == y1 and row == "resolved|Gửi bù 2 thùng ngày mai|true|note,status", f"ghi chú nội bộ + giải quyết: {row}")

        # 4. Khách tiềm năng.
        refused(S1, "propose_crm_lead", {"company_name": "Cong ty Mot"}, "partner_code")
        refused(S1, "propose_crm_lead", {"full_name": "Anh Nam", "phone": "0912 345 678"}, "đã bị che")
        refused(S1, "propose_crm_lead", {"full_name": "Anh Nam", "owner_username": "t276s2"}, "Chỉ giao cho bản thân")
        refused(S1, "propose_crm_lead", {"full_name": "Anh Nam", "tax_code": "123"}, "Mã số thuế")
        refused(S1, "propose_crm_lead", {"full_name": "Anh Nam", "tax_code": "0109998887"}, "đã bị che")  # MST bị che mặc định
        sql("update ai_privacy set mask_tax_code = false")  # quản trị tắt che MST → AI nhận được MST để báo trùng
        cntl = sql(f"select count(*) from crm_leads where company_id = {cid}")
        l1 = propose(S1, "propose_crm_lead", {"company_name": "Cty Hoa Sen Moi", "full_name": "Anh Nam", "tax_code": "0109998887", "source": "Hội chợ",
                                              "interest": "Đặt 500 giỏ quà Tết", "expected_value": 75000000})
        check(sql(f"select count(*) from crm_leads where company_id = {cid}") == cntl, "chạy thử không tạo lead")
        f = {i["label"]: i["value"] for i in action(S1, l1)["display"]["fields"]}
        check(f["Giá trị dự kiến"] == "75.000.000 đ" and f["Người phụ trách"] == "T276S1" and "trùng MST" in f.get("Có thể trùng", ""), f"thẻ lead, báo trùng MST: {f}")
        r = call("POST", f"/assistant/actions/{l1}/approve", {}, token=S1)
        row = sql(f"select code || '|' || company_name || '|' || full_name || '|' || tax_code || '|' || source || '|' || interest || '|' || expected_value::bigint || '|' "
                  f"|| owner_id || '|' || created_by || '|' || status from crm_leads where id = {r['result_id']}")
        check(row == f"{r['result_no']}|Cty Hoa Sen Moi|Anh Nam|0109998887|Hội chợ|Đặt 500 giỏ quà Tết|75000000|{u_s1}|{u_s1}|new", f"duyệt → lead: {row}")

        # 5. Tắt thao tác → chặn duyệt; nhật ký.
        l2 = propose(S1, "propose_crm_lead", {"full_name": "Chi Mai"})
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["crm_case_update"], "voucher_types": [], "max_amount": None, "pending_hours": 24,
                                               "schedules": False}, token=A)
        call("POST", f"/assistant/actions/{l2}/approve", {}, token=S1, expect=403)
        refused(S1, "propose_crm_opportunity_stage", {"opportunity_code": c1, "stage": "ép"}, "không thực hiện được")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ai_action' and action = 'approve' and company_id = {cid}") == "5",
              "nhật ký: 5 lần duyệt thành công")
        print("TẤT CẢ OK")
    finally:
        sql("update ai_privacy set mask_tax_code = true")
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from ai_agent_settings where company_id = {cid}; "
                  f"delete from crm_cases where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; "
                  f"delete from crm_activities where company_id = {cid}; delete from crm_leads where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; "
                  f"delete from orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from ai_providers where note = 't276'; delete from ai_conversations where company_id = {cid}; "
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
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'role', 'company', 'ai_agent_settings') or (entity = 'user' and detail like '%t276%'))"))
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
