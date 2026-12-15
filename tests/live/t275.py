# Thử live: trợ lý AI đề xuất thao tác CRM chờ duyệt (234) — propose_crm_activity (việc chăm sóc), propose_crm_case (phiếu yêu cầu) qua chat thật
# (máy chủ AI giả fake_ai.py cổng 9567, lệnh "GỌI <công cụ>: {json}"). Kiểm: công cụ chỉ gửi khi đơn vị bật thao tác + vai trò có ai.agent + crm.edit;
# chạy thử không để lại gì; phạm vi CRM của người hỏi (nhân viên không gắn cơ hội người khác, không giao việc ngoài nhóm); hạn theo giờ VN, mặc định 09:00;
# khách lẻ, SLA theo chính sách, liên kết đơn hàng; tên khách / điện thoại / email đã che không ghi vào phiếu; duyệt tạo đúng bản ghi bằng quyền người duyệt;
# đổi phạm vi sau đề xuất → duyệt bị chặn; tắt thao tác → hết hạn; người khác không duyệt được.
# Đơn vị thử riêng T275 (xoá khi clean). Chạy: python -I tests/live/t275.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
from datetime import date, datetime, timedelta, timezone
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state275.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9567, "sk-test-275-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_275.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t275-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t275-script"})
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
        cid = call("POST", "/companies", {"code": "T275", "name": "Don vi thu de xuat CRM", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t275"}, token=A)
        base = ["crm.view", "crm.edit", "cat.view", "ai.use", "ai.agent"]
        st["roles"] = [call("POST", "/roles", {"code": "T275S", "name": "Nhan vien 275", "permissions": base}, token=A)["id"],
                       call("POST", "/roles", {"code": "T275B", "name": "Giam doc 275", "permissions": base + ["crm.all"]}, token=A)["id"],
                       call("POST", "/roles", {"code": "T275V", "name": "Chi xem CRM 275", "permissions": ["crm.view", "ai.use", "ai.agent"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u, r in (("t275s1", 0), ("t275s2", 0), ("t275boss", 1), ("t275v", 2)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T275@pass1",
                                                       "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        S1, S2, BOSS, V = (login(u, "T275@pass1") for u in ("t275s1", "t275s2", "t275boss", "t275v"))
        u_s1, u_s2 = st["users"][0], st["users"][1]

        def opp(name, tok):
            return call("POST", "/crm/opportunities", {"code": None, "name": name, "partner_id": kh, "contact_name": None, "company_name": None, "phone": None, "email": None,
                                                       "source": None, "stage": "new", "expected_value": 1000000, "probability": 50, "expected_close": None, "owner_id": None,
                                                       "note": None}, token=tok)["id"]
        o1, o2 = opp("Co hoi s1", S1), opp("Co hoi s2", S2)
        c1, c2 = (sql(f"select code from crm_opportunities where id = {x}") for x in (o1, o2))
        dv = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 10, "is_active": True, "cost_method": "average"}, token=A)["id"]
        so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": T.isoformat(), "delivery_date": None, "partner_id": kh, "description": "Don thu",
                                      "status": "draft", "lines": [{"item_id": dv, "description": None, "quantity": 1, "unit_price": 1000000, "discount_rate": None,
                                                                    "discount_amount": None, "vat_rate": 10}]}, token=A)

        # 1. Mặc định tắt: không gửi công cụ CRM đề xuất; mô hình "ép" gọi → máy chủ chặn.
        s = call("GET", "/assistant/status", token=S1)
        check(s["agent"]["enabled"] is False, "đơn vị chưa bật → trợ lý chưa đề xuất được")
        refused(S1, "propose_crm_activity", {"subject": "ép", "partner_code": "KH01"}, "không thực hiện được")
        g = call("GET", "/admin/ai/agent", token=A)
        kinds = {k["code"]: k["perm"] for k in g["kinds"]}
        check(kinds.get("crm_activity_create") == "crm.edit" and kinds.get("crm_case_create") == "crm.edit", f"quản trị thấy 2 thao tác CRM, quyền crm.edit: {kinds}")
        r_s = next(r for r in g["roles"] if r["id"] == st["roles"][0])
        check(r_s["crm_edit"] is True and r_s["voucher_edit"] is False, "danh sách vai trò có cột thao tác CRM")

        # 2. Bật hai thao tác CRM (không cần loại chứng từ).
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["crm_activity_create", "crm_case_create"], "voucher_types": [], "max_amount": None,
                                               "pending_hours": 24, "schedules": False}, token=A)
        s = call("GET", "/assistant/status", token=S1)["agent"]
        check(s["enabled"] and sorted(a["code"] for a in s["actions"]) == ["crm_activity_create", "crm_case_create"], f"nhân viên CRM dùng được: {s}")
        check(call("GET", "/assistant/status", token=V)["agent"]["enabled"] is False, "vai trò chỉ xem CRM (không crm.edit) → không có công cụ đề xuất")
        n0 = len(fake_log())
        base_counts = counts()

        # 3. Việc chăm sóc: hạn ngày + giờ (giờ VN), gắn cơ hội của mình.
        due = (T + timedelta(days=3)).isoformat()
        a1 = propose(S1, "propose_crm_activity", {"activity_type": "meeting", "subject": "Gặp Cong ty Mot chốt báo giá", "due_date": due, "due_time": "14:30",
                                                  "opportunity_code": c1, "note": "Mang mẫu"})
        names = [t["name"] for t in fake_log()[n0]["body"]["tools"]]
        check("propose_crm_activity" in names and "propose_crm_case" in names and "propose_voucher" not in names, f"chỉ gửi công cụ đề xuất được bật: {[n for n in names if n.startswith('propose')]}")
        req = json.dumps(fake_log()[n0]["body"], ensure_ascii=False)
        check(counts() == base_counts, "chạy thử không để lại việc / phiếu")
        x = action(S1, a1)
        f = {i["label"]: i["value"] for i in x["display"]["fields"]}
        check(x["kind"] == "crm_activity_create" and f["Loại việc"] == "Gặp mặt" and f["Hạn"] == f"{(T + timedelta(days=3)):%d/%m/%Y} 14:30"
              and f["Cơ hội"].startswith(c1) and f["Người thực hiện"] == "T275S1" and f["Nội dung"] == "Gặp Cong ty Mot chốt báo giá", f"thẻ việc chăm sóc: {f}")
        r = call("POST", f"/assistant/actions/{a1}/approve", {}, token=S1)
        row = sql(f"select kind || '|' || subject || '|' || to_char(due_at at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI') || '|' || opportunity_id || '|' || user_id "
                  f"|| '|' || coalesce(partner_id::text, '-') || '|' || done || '|' || note from crm_activities where id = {r['result_id']}")
        check(row == f"meeting|Gặp Cong ty Mot chốt báo giá|{due} 14:30|{o1}|{u_s1}|-|false|Mang mẫu", f"duyệt → tạo việc đúng nội dung, hạn 14:30 giờ VN: {row}")
        check(r["result_no"] == f"#{r['result_id']}" and action(S1, a1)["status"] == "done", "đề xuất đã thực hiện")

        # 4. Chỉ có ngày → 09:00; không có người thực hiện → người hỏi; khách theo mã.
        a2 = propose(S1, "propose_crm_activity", {"subject": "Gọi hỏi thăm", "due_date": due, "partner_code": "KH01"})
        r2 = call("POST", f"/assistant/actions/{a2}/approve", {}, token=S1)
        row = sql(f"select kind || '|' || to_char(due_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '|' || partner_id || '|' || user_id from crm_activities where id = {r2['result_id']}")
        check(row == f"call|09:00|{kh}|{u_s1}", f"mặc định gọi điện, 09:00, giao người hỏi: {row}")

        # 5. Phạm vi: nhân viên không gắn cơ hội người khác, không giao việc cho người ngoài nhóm; giám đốc được.
        refused(S1, "propose_crm_activity", {"subject": "x", "opportunity_code": c2}, "Không tìm thấy cơ hội")
        refused(S1, "propose_crm_activity", {"subject": "x", "partner_code": "KH01", "assignee_username": "t275s2"}, "Chỉ giao cho bản thân")
        refused(S1, "propose_crm_activity", {"subject": "x", "assignee_username": "khongco275"}, "Không có người dùng")
        refused(S1, "propose_crm_activity", {"subject": "x", "partner_code": "KHONG"}, "Không có đối tượng")
        refused(S1, "propose_crm_activity", {"subject": "x", "due_time": "10:00"}, "due_date")
        a3 = propose(BOSS, "propose_crm_activity", {"activity_type": "task", "subject": "Gửi hợp đồng", "opportunity_code": c2, "assignee_username": "t275s2"})
        check({i["label"]: i["value"] for i in action(BOSS, a3)["display"]["fields"]}["Người thực hiện"] == "T275S2", "giám đốc giao việc cho nhân viên khác")
        # Người khác không duyệt / không thấy đề xuất của người hỏi.
        call("POST", f"/assistant/actions/{a3}/approve", {}, token=S2, expect=404)
        # Mất crm.all sau khi đề xuất → duyệt kiểm lại phạm vi bằng quyền hiện tại (token mới) → chặn.
        call("PUT", f"/roles/{st['roles'][1]}", {"code": "T275B", "name": "Giam doc 275", "permissions": base}, token=A)
        BOSS2 = login("t275boss", "T275@pass1")
        e = call("POST", f"/assistant/actions/{a3}/approve", {}, token=BOSS2, expect=404)
        check(action(BOSS2, a3)["status"] == "failed", "mất quyền xem mọi dữ liệu CRM → duyệt bị chặn, đề xuất ghi không thực hiện được")
        call("PUT", f"/roles/{st['roles'][1]}", {"code": "T275B", "name": "Giam doc 275", "permissions": base + ["crm.all"]}, token=A)
        BOSS = login("t275boss", "T275@pass1")

        # 6. Phiếu yêu cầu: khách trong danh mục, ưu tiên cao, SLA theo chính sách đơn vị.
        call("PUT", "/crm/cases/sla", [{"priority": "high", "first_response_hours": 2, "resolve_hours": 12}], token=A)
        cnt = counts()
        c_1 = propose(S1, "propose_crm_case", {"subject": "Hàng giao thiếu", "partner_code": "KH01", "priority": "high", "category": "Khiếu nại", "channel": "email",
                                               "description": "Thiếu 2 thùng"})
        check(counts() == cnt, "chạy thử phiếu không để lại gì")
        f = {i["label"]: i["value"] for i in action(S1, c_1)["display"]["fields"]}
        check(f["Mức ưu tiên"] == "Cao" and f["Kênh tiếp nhận"] == "Email" and f["Người xử lý"] == "T275S1" and "2 giờ" in f["Hạn xử lý (SLA)"]
              and "12 giờ" in f["Hạn xử lý (SLA)"] and f["Khách hàng"].startswith("KH01"), f"thẻ phiếu: {f}")
        r = call("POST", f"/assistant/actions/{c_1}/approve", {}, token=S1)
        row = sql(f"select code || '|' || partner_id || '|' || priority || '|' || channel || '|' || category || '|' || owner_id || '|' || created_by || '|' || status || '|' "
                  f"|| round(extract(epoch from first_response_due - received_at) / 3600) || '|' || round(extract(epoch from resolve_due - received_at) / 3600) || '|' || description "
                  f"from crm_cases where id = {r['result_id']}")
        check(row == f"{r['result_no']}|{kh}|high|email|Khiếu nại|{u_s1}|{u_s1}|new|2|12|Thiếu 2 thùng", f"duyệt → phiếu đúng, hạn theo SLA: {row}")
        check(sql(f"select count(*) from crm_case_events where case_id = {r['result_id']} and kind = 'status' and to_value = 'new'") == "1", "phiếu có sự kiện tiếp nhận")

        # 7. Khách lẻ + liên kết đơn hàng; tên khách có trong danh mục (bị che) / điện thoại đã che → từ chối.
        ono = sql(f"select order_no from orders where company_id = {cid} order by id limit 1") if so else ""
        args = {"subject": "Hỏi bảo hành", "requester_name": "Chị Lan", "channel": "zalo"}
        if ono:
            args["order_no"] = ono
        c_2 = propose(S1, "propose_crm_case", args)
        r = call("POST", f"/assistant/actions/{c_2}/approve", {}, token=S1)
        row = sql(f"select coalesce(partner_id::text, '-') || '|' || requester_name || '|' || coalesce(requester_phone, '-') || '|' || channel || '|' || priority || '|' "
                  f"|| coalesce((select order_no from orders o where o.id = c.order_id), '-') from crm_cases c where id = {r['result_id']}")
        check(row == f"-|Chị Lan|-|zalo|normal|{ono or '-'}", f"phiếu khách lẻ: {row}")
        refused(S1, "propose_crm_case", {"subject": "x", "requester_name": "Cong ty Mot"}, "partner_code")   # tên trong danh mục bị che [ĐT:KH01]
        # Điện thoại / email trong câu hỏi bị che trước khi gửi AI (mặc định) → không ghi được qua trợ lý, nhập trên màn hình.
        refused(S1, "propose_crm_case", {"subject": "x", "requester_name": "A", "requester_phone": "0901 234 567"}, "đã bị che")
        refused(S1, "propose_crm_case", {"subject": "x", "requester_name": "A", "requester_email": "lan@vidu.vn"}, "đã bị che")
        refused(S1, "propose_crm_case", {"subject": "x", "partner_code": "KH01", "owner_username": "t275s2"}, "Chỉ giao cho bản thân")
        refused(S1, "propose_crm_case", {"subject": "x", "partner_code": "KH01", "order_no": "SO-KHONG"}, "Không có đơn hàng")
        refused(S1, "propose_crm_case", {"subject": "x", "partner_code": "KH01", "priority": "p1"}, "priority")

        # 8. Từ chối; tắt một thao tác → đề xuất đang chờ của thao tác đó bị chặn khi duyệt; tắt hẳn → hết hạn.
        c_3 = propose(S1, "propose_crm_case", {"subject": "Đề nghị đổi hàng", "partner_code": "KH01"})
        call("POST", f"/assistant/actions/{c_3}/reject", {}, token=S1)
        check(action(S1, c_3)["status"] == "rejected" and counts() == sql(f"select (select count(*) from crm_activities where company_id = {cid}) || '/' || (select count(*) from crm_cases where company_id = {cid})"),
              "từ chối → không tạo gì")
        a4 = propose(S1, "propose_crm_activity", {"subject": "Gửi catalogue", "partner_code": "KH01"})
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["crm_case_create"], "voucher_types": [], "max_amount": None, "pending_hours": 24, "schedules": False}, token=A)
        e = call("POST", f"/assistant/actions/{a4}/approve", {}, token=S1, expect=403)
        refused(S1, "propose_crm_activity", {"subject": "ép", "partner_code": "KH01"}, "không thực hiện được")
        c_4 = propose(S1, "propose_crm_case", {"subject": "Hỏi giá", "partner_code": "KH01"})
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": False, "actions": ["crm_case_create"], "voucher_types": [], "max_amount": None, "pending_hours": 24, "schedules": False}, token=A)
        check(action(S1, c_4)["status"] == "expired", "tắt trợ lý cho đơn vị → đề xuất đang chờ hết hiệu lực")

        # 9. Nhật ký.
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ai_action' and action = 'approve' and company_id = {cid}") == "4",
              "nhật ký: 4 lần duyệt thành công")
        check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'crm_cases' and company_id = {cid}") != "0", "nhật ký thay đổi ghi phiếu yêu cầu")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from ai_agent_settings where company_id = {cid}; "
                  f"delete from crm_cases where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; "
                  f"delete from crm_activities where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; "
                  f"delete from orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from ai_providers where note = 't275'; delete from ai_conversations where company_id = {cid}; "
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
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'role', 'company', 'ai_agent_settings') or (entity = 'user' and detail like '%t275%'))"))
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
