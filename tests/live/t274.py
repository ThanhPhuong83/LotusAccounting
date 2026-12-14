# Thử live: trợ lý AI — công cụ CRM (233): crm_pipeline, crm_forecast, crm_targets, crm_customer_overview, crm_service_queue qua chat thật (máy chủ AI giả fake_ai.py
# cổng 9566, lệnh "GỌI <công cụ>: {json}"). Kiểm: chỉ gửi công cụ CRM cho người có crm.view, máy chủ chặn khi mô hình cố gọi; phạm vi xem CRM của người hỏi
# (nhân viên chỉ thấy cơ hội / phiếu / việc của mình, giám đốc thấy hết); hồ sơ 360° ẩn chứng từ khi không có quyền; tên khách gửi AI đã che.
# Đơn vị thử riêng T274 (xoá khi clean). Chạy: python -I tests/live/t274.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
from datetime import date, timedelta
sys.stdout.reconfigure(encoding="utf-8")
B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state274.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9566, "sk-test-274-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_274.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t274-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t274-script"})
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


def tool(token, name, args, conv=None):
    """Mô hình giả gọi công cụ name với args → (câu trả lời, id đề xuất hoặc None)."""
    d, tr = chat(f"GỌI {name}: " + json.dumps(args, ensure_ascii=False), token, conv)
    return d["answer"], (tr[0].get("action_id") if tr else None)


def read(token, name, args):
    ans, _ = tool(token, name, args)
    check(ans.startswith("Đọc: "), f"{name} trả kết quả: {ans[:200]}")
    return json.loads(ans[5:])


T = date.today()
END = ((T.replace(day=1) + timedelta(days=32)).replace(day=1) - timedelta(days=1)).isoformat()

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
        cid = call("POST", "/companies", {"code": "T274", "name": "Don vi thu tro ly CRM", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        kh = call("POST", "/partners", {"code": "KH01", "name": "Cong ty Mot", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)["id"]
        call("POST", "/partners", {"code": "KH02", "name": "Cong ty Hai", "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True}, token=A)
        dv = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lần", "item_type": "service", "vat_rate": 10, "is_active": True, "cost_method": "average"}, token=A)["id"]
        call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": T.isoformat(), "posting_date": T.isoformat(), "partner_id": kh,
            "partner_name": None, "partner_address": None, "contact_person": None, "description": "Ban", "header_account": None, "invoice_series": None, "invoice_no": None,
            "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
            "lines": [{"item_id": dv, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None, "discount_amount": None,
                       "account": None, "job_id": None, "quantity": 1, "unit_price": 3000000}]}, token=A)
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t274"}, token=A)
        base = ["crm.view", "crm.edit", "cat.view", "ai.use"]
        st["roles"] = [call("POST", "/roles", {"code": "T274S", "name": "Nhan vien 274", "permissions": base}, token=A)["id"],
                       call("POST", "/roles", {"code": "T274B", "name": "Giam doc 274", "permissions": base + ["crm.all", "voucher.view", "report.view"]}, token=A)["id"],
                       call("POST", "/roles", {"code": "T274K", "name": "Ke toan 274", "permissions": ["report.view", "ai.use"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u, r in (("t274s1", 0), ("t274s2", 0), ("t274boss", 1), ("t274kt", 2)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T274@pass1",
                                                       "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [cid]}, token=A)["id"])
            save()
        S1, S2, BOSS, KT = (login(u, "T274@pass1") for u in ("t274s1", "t274s2", "t274boss", "t274kt"))

        def opp(name, value, prob, tok):
            return call("POST", "/crm/opportunities", {"code": None, "name": name, "partner_id": kh, "contact_name": None, "company_name": None, "phone": None, "email": None,
                                                       "source": None, "stage": "new", "expected_value": value, "probability": prob, "expected_close": END, "owner_id": None,
                                                       "note": None}, token=tok)["id"]
        o1 = opp("Co hoi s1", 10000000, 50, S1)
        opp("Co hoi s2", 4000000, 25, S2)
        w = opp("Thang s1", 2000000, 50, S1)
        call("POST", f"/crm/opportunities/{w}/stage", {"stage": "won", "lost_reason": None}, token=S1)
        case = {"code": None, "partner_id": kh, "contact_id": None, "requester_name": None, "requester_phone": None, "requester_email": None, "description": None,
                "category": None, "channel": "phone", "owner_id": None}
        call("POST", "/crm/cases", dict(case, subject="Khan s1", priority="urgent"), token=S1)
        call("POST", "/crm/cases", dict(case, subject="Thuong s2", priority="normal"), token=S2)
        def act(subject, due, tok):
            call("POST", "/crm/activities", {"opportunity_id": None, "lead_id": None, "partner_id": kh, "kind": "call", "subject": subject, "due_at": due, "done": False,
                                             "note": None, "user_id": None}, token=tok)
        act("Goi lai s1", (T - timedelta(days=1)).isoformat() + "T09:00:00", S1)
        act("Hen s2", (T + timedelta(days=2)).isoformat() + "T09:00:00", S2)
        call("POST", "/crm/targets", {"year": T.year, "period_kind": "month", "period_no": T.month, "scope": "company", "subject_id": None, "metric": "revenue",
                                      "amount": 6000000, "note": None}, token=BOSS)

        # 1. Công cụ gửi theo quyền.
        st1 = call("GET", "/assistant/status", token=S1)["tools"]
        stk = call("GET", "/assistant/status", token=KT)["tools"]
        check(st1["total"] == 22 and st1["allowed"] == 7 and stk["allowed"] == 13, f"số công cụ: nhân viên CRM {st1}, kế toán {stk}")
        n0 = len(fake_log())
        p = read(S1, "crm_pipeline", {})
        names = [t["name"] for t in fake_log()[n0]["body"]["tools"]]
        check(all(n in names for n in ("crm_pipeline", "crm_forecast", "crm_targets", "crm_customer_overview", "crm_service_queue")) and "partner_balances" not in names,
              "gửi công cụ CRM, không gửi công cụ báo cáo cho nhân viên CRM")
        k, _ = tool(KT, "crm_pipeline", {"ép": 1})   # câu có chữ "ép" → mô hình giả gọi dù công cụ không được gửi
        check("không có quyền" in k, f"kế toán (không crm.view) cố gọi → máy chủ chặn: {k[:120]}")

        # 2. Phễu theo phạm vi.
        check(sum(s["count"] for s in p["by_stage"]) == 1 and [b["name"] for b in p["biggest_open"]] == ["Co hoi s1"] and p["last_90_days"]["won"] == 1
              and p["scope"] != "toàn đơn vị", f"nhân viên s1: chỉ cơ hội của mình: {p}")
        pb = read(BOSS, "crm_pipeline", {"top": 5})
        check(sum(s["count"] for s in pb["by_stage"]) == 2 and pb["scope"] == "toàn đơn vị" and pb["biggest_open"][0]["owner"] == "T274S1", "giám đốc: toàn đơn vị")
        req = json.dumps(fake_log()[-1]["body"], ensure_ascii=False)
        check("Cong ty Mot" not in req, "tên khách trong kết quả công cụ đã che trước khi gửi AI")

        # 3. Dự báo, chỉ tiêu.
        cur = f"{T.year}-{T.month:02d}"
        f1 = {m["month"]: m for m in read(S1, "crm_forecast", {"months": 3})["months"]}
        fb = {m["month"]: m for m in read(BOSS, "crm_forecast", {"months": 3})["months"]}
        check(f1[cur]["weighted"] == 5000000 and fb[cur]["weighted"] == 6000000 and fb[cur]["won_value"] == 2000000, f"dự báo: s1 {f1[cur]}, giám đốc {fb[cur]}")
        tg = read(BOSS, "crm_targets", {})
        check(len(tg["targets"]) == 1 and tg["targets"][0]["actual"] == 3000000 and tg["targets"][0]["percent"] == 50, f"chỉ tiêu: {tg['targets']}")
        check(read(BOSS, "crm_targets", {"year": T.year - 1})["note"], "năm chưa giao chỉ tiêu → ghi chú")

        # 4. Hồ sơ 360°.
        c1 = read(S1, "crm_customer_overview", {"customer": "kh01"})
        check(c1["customer"]["code"] == "KH01" and sorted(c1["not_shown"]) == ["reminder", "voucher"] and c1["kpi"]["open_opps"] == 1
              and all(e["kind"] != "voucher" for e in c1["recent_events"]), f"360 nhân viên: ẩn chứng từ, cơ hội của mình: {c1['kpi']}")
        cb = read(BOSS, "crm_customer_overview", {"customer": "KH01", "events": 50})
        check(cb["not_shown"] == [] and cb["kpi"]["open_opps"] == 2 and cb["kpi"]["revenue_12m"] == 3000000 and any(e["kind"] == "voucher" for e in cb["recent_events"]),
              "360 giám đốc: đủ nguồn")
        amb = read(BOSS, "crm_customer_overview", {"customer": "Cong ty"})
        check(amb["ambiguous"] and len(amb["candidates"]) == 2, "nhiều khách khớp → hỏi lại")
        nf, _ = tool(BOSS, "crm_customer_overview", {"customer": "KHONGCO"})
        check("Không tìm thấy khách hàng" in nf, "không có khách → báo lại cho mô hình")

        # 5. Hàng đợi chăm sóc.
        q1 = read(S1, "crm_service_queue", {"days": 7})
        qb = read(BOSS, "crm_service_queue", {"days": 7})
        check(sum(x["open"] for x in q1["cases_by_priority"]) == 1 and q1["activities"]["overdue"] == 1 and q1["activities"]["upcoming"] == 0
              and [c["subject"] for c in q1["most_urgent_cases"]] == ["Khan s1"], f"hàng đợi s1: {q1['activities']}")
        check(sum(x["open"] for x in qb["cases_by_priority"]) == 2 and qb["activities"]["overdue"] == 1 and qb["activities"]["upcoming"] == 1
              and qb["cases_by_priority"][0]["priority"] == "urgent", f"hàng đợi giám đốc: {qb['activities']}")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_targets where company_id = {cid}; delete from crm_cases where company_id = {cid}; delete from crm_sla_policies where company_id = {cid}; "
                  f"delete from crm_activities where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from crm_pipelines where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from ai_providers where note = 't274'; delete from ai_conversations where company_id = {cid}; "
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
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'role', 'company') or (entity = 'user' and detail like '%t274%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_providers', 'crm_pipelines', 'crm_stages') "
                  f"or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
