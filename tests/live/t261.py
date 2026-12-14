# Thử live: lịch hỏi trợ lý AI (220). Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9562; đơn vị thử riêng T261 (xoá khi clean).
# Kiểm: quản trị chưa bật → không đặt lịch; kiểm nhập; tối đa 10 lịch / người; chạy thử (hội thoại mới "[Lịch] …", lời dặn không hỏi lại, đề xuất chỉ chờ duyệt —
# không lập chứng từ); chỉ người lập chạy thử / sửa câu hỏi (quản trị chỉ tạm dừng / xoá); tác vụ nền "ai-schedules" nhận lịch đến hạn và dời lần sau;
# người lập mất quyền / quản trị tắt → lịch tự tạm dừng; người dùng đang hỏi trợ lý → "đang bận", chạy lại sau; nhật ký kiểm toán.
# Chạy: python -I tests/live/t261.py run | clean.
import http.client, json, os, subprocess, sys, threading, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state261.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9562, "sk-test-261-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_261.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}
PERMS = ["voucher.view", "voucher.edit", "cat.view", "report.view", "ai.use", "ai.agent"]


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t261-script", "X-Company-Id": str(company or st.get("cid") or 1)}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req, timeout=90) as r:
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


def sched(name="Cong no sang", prompt="Tóm tắt công nợ phải thu", freq="daily", hour=8, active=True, weekday=None, month_day=None):
    return {"name": name, "prompt": prompt, "frequency": freq, "weekday": weekday, "month_day": month_day, "hour": hour, "active": active}


def row(sid):
    r = sql(f"select active || '|' || coalesce(last_status, '') || '|' || coalesce(last_error, '') || '|' || coalesce(last_actions::text, '') "
            f"|| '|' || coalesce(last_conversation_id::text, '') || '|' || (next_run_at > now()) from ai_schedules where id = {sid}")
    return r.split("|")


def wait_job(sid, since, sec=150):
    """Chờ tác vụ nền nhận lịch đến hạn (chạy mỗi phút)."""
    for _ in range(sec):
        if sql(f"select coalesce(last_run_at > '{since}'::timestamptz, false) from ai_schedules where id = {sid}") == "t" or \
                sql(f"select (last_run_at > '{since}'::timestamptz)::text from ai_schedules where id = {sid}") == "true":
            return True
        time.sleep(1)
    return False


def due(sid):
    now = sql("select now()::text")
    sql(f"update ai_schedules set next_run_at = now() - interval '1 second' where id = {sid}")
    return now


step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        st.update({k: int(sql(f"select coalesce(max(id), 0) from {t}")) for k, t in (("audit_from", "audit_log"), ("cl_from", "change_log"), ("usage_from", "ai_usage"),
                                                                                    ("runs_from", "job_runs"))})
        save()
        cid = call("POST", "/companies", {"code": "T261", "name": "Don vi thu lich tro ly", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t261"}, token=A)
        st["roles"] = [call("POST", "/roles", {"code": "T261R", "name": "Lich tro ly 261", "permissions": PERMS}, token=A)["id"]]; save()
        st["users"] = []
        for u in ("t261a", "t261b"):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T261@pass1",
                                                       "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"])
            save()
        uid = st["users"][0]
        U = login("t261a", "T261@pass1")
        Vb = login("t261b", "T261@pass1")
        agent = {"enabled": True, "actions": ["voucher_draft"], "voucher_types": ["PT", "PC"], "max_amount": None, "pending_hours": 24}

        # 1. Quản trị chưa bật lịch.
        r = call("GET", "/assistant/schedules", token=U)
        check(r["allowed"] is False and r["rows"] == [] and call("GET", "/assistant/status", token=U)["agent"]["schedules"] is False, "mặc định: chưa bật lịch")
        e = call("POST", "/assistant/schedules", sched(), token=U, expect=403)
        check("chưa bật lịch" in e["message"], "chưa bật → không đặt lịch")
        call("PUT", f"/admin/ai/agent/{cid}", dict(agent, schedules=True), token=A)
        check(call("GET", "/assistant/status", token=U)["agent"]["schedules"] is True, "quản trị bật lịch")

        # 2. Kiểm nhập; tối đa 10 lịch.
        for bad, msg in ((sched(name=""), "tên lịch"), (sched(prompt=""), "câu hỏi"), (sched(freq="weekly"), "ngày trong tuần"),
                         (sched(freq="monthly", month_day=30), "1 đến 28"), (sched(hour=25), "0 đến 23")):
            e = call("POST", "/assistant/schedules", bad, token=U, expect=400)
            check(msg in e["message"], f"lịch sai bị chặn: {msg}")
        prompt = "LẬP: " + json.dumps({"voucher_type": "PC", "description": "Chi tien dien dinh ky", "lines": [{"debit_account": "6427", "amount": 500000}]})
        s1 = call("POST", "/assistant/schedules", sched(name="Phieu chi dien", prompt=prompt, freq="weekly", weekday=1, hour=7), token=U)["id"]
        st["s1"] = s1; save()
        lst = call("GET", "/assistant/schedules", token=U)["rows"]
        check(lst[0]["schedule"] == "Hằng tuần thứ Hai lúc 7:00" and lst[0]["mine"] and lst[0]["next_run_at"]
              and sql(f"select to_char(next_run_at at time zone 'Asia/Ho_Chi_Minh', 'ID HH24:MI') from ai_schedules where id = {s1}") == "1 07:00",
              "lịch tuần: lần chạy kế tiếp thứ Hai 7:00 giờ Việt Nam")
        extra = [call("POST", "/assistant/schedules", sched(name=f"Lich {i}"), token=U)["id"] for i in range(9)]
        e = call("POST", "/assistant/schedules", sched(name="Lich 11"), token=U, expect=400)
        check("tối đa 10 lịch" in e["message"], "tối đa 10 lịch / người")
        for x in extra:
            call("DELETE", f"/assistant/schedules/{x}", token=U)

        # 3. Chạy thử: hội thoại mới, lời dặn, đề xuất chờ duyệt (không lập chứng từ).
        n0 = len(fake_log())
        r = call("POST", f"/assistant/schedules/{s1}/run", token=U)
        check(r["status"] == "ok" and r["actions"] == 1 and r["conversation_id"], f"chạy thử: {r}")
        sysmsg = json.dumps(fake_log()[n0]["body"]["system"], ensure_ascii=False)
        check("lượt chạy THEO LỊCH" in sysmsg and "propose_voucher" in [t["name"] for t in fake_log()[n0]["body"]["tools"]], "lời dặn chạy theo lịch + công cụ đề xuất")
        check(sql(f"select title from ai_conversations where id = {r['conversation_id']}") == "[Lịch] Phieu chi dien", "hội thoại '[Lịch] tên lịch'")
        check(sql(f"select status from ai_actions where conversation_id = {r['conversation_id']}") == "pending"
              and sql(f"select count(*) from vouchers where company_id = {cid}") == "0", "đề xuất chỉ chờ duyệt, chưa lập chứng từ")
        check(row(s1)[1] == "ok" and row(s1)[3] == "1", "lịch ghi kết quả lần chạy")
        call("POST", f"/assistant/schedules/{s1}/run", token=Vb, expect=404 if False else 403)
        call("POST", f"/assistant/schedules/{s1}/run", token=A, expect=403)

        # 4. Quản trị: xem mọi lịch, chỉ tạm dừng / xoá lịch người khác.
        al = call("GET", "/assistant/schedules?all=true", token=A)["rows"]
        check(len(al) == 1 and al[0]["owner"] == "T261A" and not al[0]["mine"], "quản trị xem lịch của đơn vị")
        e = call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi dien", prompt="Lam viec khac", freq="weekly", weekday=1, hour=7), token=A, expect=403)
        check("chỉ tạm dừng" in e["message"], "quản trị không đổi câu hỏi của người khác")
        call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi dien", prompt=prompt, freq="weekly", weekday=1, hour=7, active=False), token=A)
        check(row(s1)[0] == "false", "quản trị tạm dừng lịch")
        call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi dien", prompt=prompt, freq="weekly", weekday=1, hour=7), token=Vb, expect=403)
        call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi dien", prompt=prompt, freq="weekly", weekday=1, hour=7), token=U)

        # 5. Tác vụ nền nhận lịch đến hạn, dời lần sau.
        s2 = call("POST", "/assistant/schedules", sched(name="Hoi hang ngay", prompt="Có những tài khoản nào?"), token=U)["id"]
        since = due(s2)
        check(wait_job(s2, since), "tác vụ nền 'ai-schedules' chạy lịch đến hạn")
        r2 = row(s2)
        check(r2[1] == "ok" and r2[5] == "true" and sql(f"select count(*) from ai_messages where conversation_id = {r2[4]}") != "0", f"chạy xong, dời lần sau: {r2}")
        check(sql(f"select count(*) from job_runs where id > {st['runs_from']} and job = 'ai-schedules'") != "0", "ghi lịch sử tác vụ nền")

        # 6. Người lập mất quyền → lịch tự tạm dừng; có lại quyền, bật lại.
        call("PUT", f"/roles/{st['roles'][0]}", {"code": "T261R", "name": "Lich tro ly 261", "permissions": [p for p in PERMS if p != "ai.use"]}, token=A)
        since = due(s2)
        check(wait_job(s2, since), "tác vụ nền chạy lại")
        r2 = row(s2)
        check(r2[0] == "false" and r2[1] == "paused" and "không còn quyền dùng trợ lý" in r2[2], f"mất ai.use → tạm dừng: {r2}")
        call("PUT", f"/roles/{st['roles'][0]}", {"code": "T261R", "name": "Lich tro ly 261", "permissions": PERMS}, token=A)
        U = login("t261a", "T261@pass1")
        call("PUT", f"/assistant/schedules/{s2}", sched(name="Hoi hang ngay", prompt="Có những tài khoản nào?"), token=U)
        check(row(s2)[0] == "true" and row(s2)[1] == "", "bật lại lịch → bỏ trạng thái tạm dừng")
        # Khoá tài khoản → tạm dừng.
        sql(f"update users set is_active = false where id = {uid}")
        r = None
        since = due(s2)
        check(wait_job(s2, since), "tác vụ nền chạy lại (tài khoản khoá)")
        check(row(s2)[1] == "paused" and "bị khoá" in row(s2)[2], "tài khoản bị khoá → tạm dừng")
        sql(f"update users set is_active = true where id = {uid}")
        U = login("t261a", "T261@pass1")
        call("PUT", f"/assistant/schedules/{s2}", sched(name="Hoi hang ngay", prompt="Có những tài khoản nào?"), token=U)

        # 7. Quản trị tắt lịch cho đơn vị → không bật lại được, lịch đến hạn tạm dừng.
        call("PUT", f"/admin/ai/agent/{cid}", dict(agent, schedules=False), token=A)
        e = call("PUT", f"/assistant/schedules/{s1}", sched(name="Phieu chi dien", prompt=prompt, freq="weekly", weekday=1, hour=7), token=U, expect=403)
        check("chưa bật lịch" in e["message"], "tắt → không bật / sửa lịch đang chạy được")
        since = due(s2)
        check(wait_job(s2, since), "tác vụ nền chạy lại (đơn vị tắt)")
        check(row(s2)[1] == "paused" and "Quản trị đã tắt" in row(s2)[2], "đơn vị tắt → tạm dừng")
        call("PUT", f"/admin/ai/agent/{cid}", dict(agent, schedules=True), token=A)
        call("PUT", f"/assistant/schedules/{s2}", sched(name="Hoi hang ngay", prompt="Có những tài khoản nào?"), token=U)

        # 8. Đang hỏi trợ lý → "đang bận", chạy lại sau.
        def slow():
            c = http.client.HTTPConnection("localhost", 5190, timeout=60)
            c.request("POST", "/api/assistant/chat/stream", json.dumps({"conversation_id": None, "message": "Trả lời chậm giúp tôi"}).encode(),
                      {"Authorization": "Bearer " + U, "X-Company-Id": str(cid), "Content-Type": "application/json"})
            c.getresponse().read()
        th = threading.Thread(target=slow)
        th.start()
        time.sleep(1.5)
        r = call("POST", f"/assistant/schedules/{s2}/run", token=U)
        check(r["status"] == "busy" and row(s2)[1] == "busy"
              and sql(f"select next_run_at <= now() + interval '2 minutes 5 seconds' from ai_schedules where id = {s2}") in ("t", "true"), "đang hỏi → đang bận, chạy lại sau 2 phút")
        th.join()

        # 9. Xoá; kiểm toán.
        call("DELETE", f"/assistant/schedules/{s2}", token=Vb, expect=403)
        call("DELETE", f"/assistant/schedules/{s2}", token=U)
        au = sql(f"select action || ':' || count(*) from audit_log where id > {st['audit_from']} and entity = 'ai_schedule' group by action order by action")
        check(au.replace("\n", ",") == "create:11,delete:10,update:5", f"kiểm toán lịch: {au}")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_schedules where company_id = {cid}; delete from ai_actions where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from ai_providers where note = 't261'; delete from ai_agent_settings where company_id = {cid}; delete from ai_conversations where company_id = {cid}; "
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
    if "runs_from" in st:
        print(sql(f"delete from job_runs where id > {st['runs_from']} and job = 'ai-schedules'"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'ai_agent_settings', 'role', 'company') "
                  f"or (entity = 'user' and detail like '%t261%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_agent_settings', 'ai_providers') "
                  f"or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"), sql("select count(*) from ai_actions"), sql("select count(*) from ai_schedules"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
