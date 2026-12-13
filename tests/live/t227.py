# Thử live: quản trị AI (183) — nhà cung cấp mặc định hệ thống / riêng đơn vị (Claude qua địa chỉ giả, chuẩn OpenAI), khoá mã hoá + che, kiểm tra kết nối,
# hỏi đáp có gọi công cụ qua cả hai chuẩn (đổi nhà cung cấp giữa hội thoại), nhận xét tài chính, hạn mức tháng (mặc định / riêng / chặn), tắt AI,
# quyền AI theo vai trò, thống kê, nhật ký. Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9555.
# Chạy: python -I tests/live/t227.py run | clean.  (đổi cài đặt AI chung — run tự trả về cuối kịch bản, clean cũng trả)
import datetime, json, os, subprocess, sys, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state227.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9555, "sk-test-227-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_227.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1, raw=False):
    headers = {"User-Agent": "t227-script", "X-Company-Id": str(company)}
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
    if raw:
        return txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    return call("POST", "/auth/login", {"username": u, "password": p})["token"]


def fake_log():
    if not os.path.exists(LOG):
        return []
    return [json.loads(l) for l in open(LOG, encoding="utf-8") if l.strip()]


def prov(kind, model, endpoint, key=None, effort=None, max_out=16000, active=True, clear=False):
    return {"kind": kind, "model": model, "endpoint": endpoint, "api_key": key, "clear_key": clear, "effort": effort, "max_output_tokens": max_out,
            "is_active": active, "note": "t227"}


def restore(A):
    call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 0}, token=A)
    sql("delete from ai_providers where note = 't227' or note is null and model in ('claude-opus-5-5', 'local-model')")


step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        st["usage_from"] = int(sql("select coalesce(max(id), 0) from ai_usage"))
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log")); save()
        check(sql("select count(*) from ai_providers") == "0", "chưa có cấu hình nhà cung cấp")
        restore(A)
        r = call("POST", "/roles", {"code": "T227AI", "name": "Thu AI 227", "permissions": ["voucher.view", "cat.view", "report.view", "ai.use", "ai.insights"]}, token=A)
        st["role"] = r["id"]; save()
        r = call("POST", "/roles", {"code": "T227NO", "name": "Khong AI 227", "permissions": ["voucher.view"]}, token=A)
        st["role2"] = r["id"]; save()
        uid = call("POST", "/users", {"must_change_password": False, "username": "t227u", "full_name": "Nguoi dung AI 227", "email": None, "password": "T227@pass1", "role_id": st["role"],
                                      "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"] = [uid]; save()
        uid2 = call("POST", "/users", {"must_change_password": False, "username": "t227n", "full_name": "Khong AI 227", "email": None, "password": "T227@pass1", "role_id": st["role2"],
                                       "is_admin": False, "is_active": True, "company_ids": [1]}, token=A)["id"]
        st["users"].append(uid2); save()
        U = login("t227u", "T227@pass1")
        N = login("t227n", "T227@pass1")

        # 1. Quyền: người không có quyền AI không vào được trợ lý / quản trị AI.
        call("GET", "/assistant/status", token=N, expect=403)
        call("GET", "/admin/ai/settings", token=U, expect=403)
        roles = call("GET", "/admin/ai/roles", token=A)
        adm = next(r for r in roles if r["code"] == "ADMIN")
        check(adm["ai_admin"] and not adm["ai_use"], "migration: vai trò có sys.admin được thêm ai.admin")
        mine = next(r for r in roles if r["id"] == st["role"])
        check(mine["ai_use"] and mine["ai_insights"] and not mine["ai_admin"] and mine["users"] == 1, "ma trận quyền AI theo vai trò")

        # 2. Kiểm cấu hình.
        call("PUT", "/admin/ai/providers/0", prov("openai", "gpt-x", "https://api.example.com/v1/chat/completions"), token=A, expect=400)   # thiếu khoá
        call("PUT", "/admin/ai/providers/0", prov("openai", "m", "http://10.1.2.3/v1/chat/completions", key=KEY), token=A, expect=400)       # http ngoài máy chủ
        call("PUT", "/admin/ai/providers/0", prov("openai", "m", "http://localhost:9555/v1/chat/completions", effort="high"), token=A, expect=400)
        call("PUT", "/admin/ai/providers/999999", prov("anthropic", "claude-opus-5-5", None), token=A, expect=404)

        # 3. Mặc định hệ thống: Claude qua địa chỉ giả, khoá mã hoá, giao diện chỉ thấy 4 ký tự cuối.
        call("PUT", "/admin/ai/providers/0", prov("anthropic", "claude-opus-5-5", f"http://localhost:{PORT}", key=KEY, effort="medium"), token=A)
        txt = call("GET", "/admin/ai/providers", token=A, raw=True)
        check(KEY not in txt and KEY[:12] not in txt, "không trả khoá về giao diện")
        p = json.loads(txt)
        row = next(r for r in p["rows"] if r["company_id"] is None)
        check(row["has_key"] and row["key_masked"] == "••••WXYZ" and row["local"], f"khoá che {row['key_masked']}")
        check(all(c["source"] == "system" for c in p["companies"]), "các đơn vị dùng mặc định hệ thống")
        check(sql("select api_key_enc like 'CfDJ8%' and position('sk-test' in api_key_enc) = 0 from ai_providers where company_id is null") == "t", "khoá lưu mã hoá")
        check(sql("select count(*) from audit_log where entity = 'ai_provider' and detail like '%sk-test%'") == "0", "nhật ký không ghi khoá")
        r = call("POST", "/admin/ai/providers/0/test", token=A)
        check(r["ok"] and "OK" in r["message"], f"kiểm tra kết nối: {r['message']}")
        # Lưu lại không nhập khoá → giữ khoá cũ.
        call("PUT", "/admin/ai/providers/0", prov("anthropic", "claude-opus-5-5", f"http://localhost:{PORT}", effort="medium"), token=A)
        check(call("POST", "/admin/ai/providers/0/test", token=A)["ok"], "lưu không nhập khoá: giữ khoá cũ")
        call("PUT", "/admin/ai/providers/0", prov("anthropic", "claude-opus-5-5", f"http://localhost:{PORT}", key="sai-khoa-123456", effort="medium"), token=A)
        r = call("POST", "/admin/ai/providers/0/test", token=A)
        check(not r["ok"] and "không hợp lệ" in r["message"], f"khoá sai: {r['message']}")
        call("PUT", "/admin/ai/providers/0", prov("anthropic", "claude-opus-5-5", f"http://localhost:{PORT}", key=KEY, effort="medium"), token=A)

        # 4. Hỏi đáp (Claude): vòng gọi công cụ, nhật ký token.
        s = call("GET", "/assistant/status", token=U)
        check(s["configured"] and s["enabled"] and s["provider"] == "anthropic" and s["quota"]["limit"] == 0, "trạng thái: Claude, không giới hạn")
        n0 = len(fake_log())
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "Tìm tài khoản phải thu khách hàng"}, token=U)
        conv = r["conversation_id"]
        check(r["answer"].startswith("Tìm được ") and not r["answer"].startswith("Tìm được -1") and r["tools"][0]["name"] == "find_accounts",
              f"Claude gọi công cụ rồi trả lời: {r['answer']}")
        check(r["usage"] == {"input_tokens": 200, "output_tokens": 40}, "cộng token 2 lượt gọi")
        reqs = fake_log()[n0:]
        check(len(reqs) == 2 and all(q["path"] == "/v1/messages" and q["body"]["model"] == "claude-opus-5-5" for q in reqs), "2 lượt gọi /v1/messages")
        check(reqs[0]["body"]["tools"] and reqs[0]["body"].get("output_config", {}).get("effort") == "medium" and reqs[0]["body"]["max_tokens"] == 16000,
              "gửi công cụ, mức suy nghĩ, số token tối đa")
        u = sql(f"select feature||'|'||status||'|'||provider_kind||'|'||provider_source||'|'||(input_tokens + output_tokens)||'|'||conversation_id from ai_usage where user_id = {uid} order by id desc limit 1")
        check(u == f"chat|ok|anthropic|system|240|{conv}", f"nhật ký: {u}")

        # 5. Riêng đơn vị 1: chuẩn OpenAI — tiếp hội thoại cũ (lịch sử dạng Claude được quy đổi).
        call("PUT", "/admin/ai/providers/1", prov("openai", "local-model", f"http://127.0.0.1:{PORT}/v1/chat/completions", key=KEY, max_out=2048), token=A)
        p = call("GET", "/admin/ai/providers", token=A)
        check(next(c for c in p["companies"] if c["id"] == 1)["source"] == "company", "đơn vị 1 dùng cấu hình riêng")
        n0 = len(fake_log())
        r = call("POST", "/assistant/chat", {"conversation_id": conv, "message": "Tìm tài khoản lần nữa"}, token=U)
        check(r["answer"].startswith("Tìm được ") and r["usage"] == {"input_tokens": 160, "output_tokens": 30}, f"chuẩn OpenAI gọi công cụ: {r['answer']}")
        reqs = fake_log()[n0:]
        b0, b1 = reqs[0]["body"], reqs[1]["body"]
        check(reqs[0]["auth"] == "Bearer " + KEY and b0["max_completion_tokens"] == 2048 and b0["tools"][0]["type"] == "function", "Bearer, số token, công cụ dạng function")
        roles_seq = [m["role"] for m in b0["messages"]]
        check(roles_seq[0] == "system" and "tool" in roles_seq and roles_seq.count("assistant") >= 2, f"lịch sử Claude quy đổi: {roles_seq}")
        check(b1["messages"][-1]["role"] == "tool" and b1["messages"][-1]["tool_call_id"] == "call_fake1", "kết quả công cụ gửi lại role tool")
        msgs = call("GET", f"/assistant/conversations/{conv}", token=U)
        check(len(msgs) == 4, "hội thoại 4 tin hiển thị")

        # 6. Nhận xét tài chính.
        r = call("POST", "/assistant/insights", {"from": "2026-01-01", "to": "2026-12-31"}, token=U)
        check(r["text"] == "OK" and r["model"] == "local-model", "nhận xét tài chính qua nhà cung cấp của đơn vị")
        call("GET", "/assistant/insights/data?from=2026-01-01&to=2026-01-31", token=U)

        # 7. Hạn mức: mặc định 500 token / tháng → người dùng đã dùng 240 + 190 + 95 = 525 → bị chặn; riêng 0 = không giới hạn; tạm ngừng.
        used = int(sql(f"select sum(input_tokens + output_tokens) from ai_usage where user_id = {uid}"))
        check(used == 525, f"đã dùng {used} token")
        call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 500}, token=A)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U, expect=429)
        check("hết hạn mức" in r["message"] and "525" in r["message"], "hết hạn mức tháng")
        check(sql(f"select status from ai_usage where user_id = {uid} order by id desc limit 1") == "quota", "nhật ký: bị chặn do hạn mức")
        call("POST", "/assistant/insights", {"from": "2026-01-01", "to": "2026-01-31"}, token=U, expect=429)
        q = next(x for x in call("GET", "/admin/ai/quotas", token=A) if x["id"] == uid)
        check(q["limit"] == 500 and q["used"] == 525 and q["percent"] == 105.0 and q["has_ai"] and q["monthly_tokens"] is None, "bảng hạn mức: vượt 105%")
        call("PUT", f"/admin/ai/quotas/{uid}", {"monthly_tokens": 0, "enabled": True}, token=A)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U)
        check(r["answer"] == "OK", "hạn mức riêng 0 = không giới hạn")
        call("PUT", f"/admin/ai/quotas/{uid}", {"monthly_tokens": None, "enabled": False}, token=A)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U, expect=403)
        check("tạm ngừng" in r["message"], "tạm ngừng dùng AI")
        check(not call("GET", "/assistant/status", token=U)["enabled"], "trạng thái: không dùng được")
        call("PUT", f"/admin/ai/quotas/{uid}", {"monthly_tokens": -5, "enabled": True}, token=A, expect=400)
        call("PUT", f"/admin/ai/quotas/{uid}", {"monthly_tokens": None, "enabled": True}, token=A)
        call("PUT", "/admin/ai/settings", {"enabled": False, "default_monthly_tokens": 0}, token=A)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U, expect=403)
        check("tắt" in r["message"], "quản trị tắt AI")
        call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 0}, token=A)

        # 8. Lỗi nhà cung cấp: khoá sai ở chuẩn OpenAI → báo lỗi, ghi nhật ký lỗi.
        call("PUT", "/admin/ai/providers/1", prov("openai", "local-model", f"http://127.0.0.1:{PORT}/v1/chat/completions", key="khoa-sai-0000", max_out=2048), token=A)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U, expect=503)
        check("không hợp lệ" in r["message"], "khoá sai: báo không hợp lệ")
        check(sql(f"select status from ai_usage where user_id = {uid} order by id desc limit 1") == "error", "nhật ký: lỗi")
        r = call("POST", "/admin/ai/providers/1/test", token=A)
        check(not r["ok"], "kiểm tra kết nối đơn vị 1: lỗi")
        # Đơn vị tắt cấu hình riêng → về mặc định hệ thống.
        call("PUT", "/admin/ai/providers/1", prov("openai", "local-model", f"http://127.0.0.1:{PORT}/v1/chat/completions", max_out=2048, active=False), token=A)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=U)
        check(r["answer"] == "OK" and sql(f"select provider_source from ai_usage where user_id = {uid} order by id desc limit 1") == "system", "cấu hình riêng tắt: dùng mặc định")

        # 9. Quyền theo vai trò: bỏ ai.insights khỏi vai trò → (đăng nhập lại) không gọi được nhận xét.
        call("PUT", f"/admin/ai/roles/{st['role']}", {"ai_use": True, "ai_insights": False, "ai_admin": False}, token=A)
        check(sql(f"select 'ai.insights' = any(permissions) from roles where id = {st['role']}") == "f", "bỏ quyền nhận xét")
        U = login("t227u", "T227@pass1")
        call("POST", "/assistant/insights", {"from": "2026-01-01", "to": "2026-01-31"}, token=U, expect=403)
        call("GET", "/assistant/status", token=U)
        call("PUT", f"/admin/ai/roles/{st['role2']}", {"ai_use": False, "ai_insights": False, "ai_admin": True}, token=A)
        N = login("t227n", "T227@pass1")
        call("GET", "/admin/ai/settings", token=N)
        call("POST", "/assistant/chat", {"conversation_id": None, "message": "chào"}, token=N, expect=403)

        # 10. Thống kê + nhật ký.
        today = datetime.date.today().isoformat()
        s = call("GET", f"/admin/ai/summary?from={today}&to={today}", token=A)
        k = s["kpi"]
        check(k["requests"] >= 9 and k["errors"] >= 2 and k["blocked"] >= 4 and k["users"] >= 1, f"KPI: {k}")
        feats = {f["feature"] for f in s["by_feature"]}
        check({"chat", "insights", "test"} <= feats, f"theo chức năng: {sorted(feats)}")
        check(any(x["username"] == "t227u" for x in s["by_user"]) and any(m["model"] == "local-model" for m in s["by_model"]), "theo người dùng / mô hình")
        lg = call("GET", f"/admin/ai/usage?from={today}&to={today}&userId={uid}", token=A)
        check({x["status_label"] for x in lg} >= {"Thành công", "Lỗi", "Hết hạn mức", "Bị chặn"}, "nhật ký: các trạng thái")
        check(len(call("GET", f"/admin/ai/usage?from={today}&to={today}&status=quota", token=A)) >= 2, "lọc theo trạng thái")

        # 11. Xoá cấu hình → về cấu hình máy chủ.
        call("DELETE", "/admin/ai/providers/1", token=A)
        call("DELETE", "/admin/ai/providers/1", token=A, expect=404)
        call("DELETE", "/admin/ai/providers/0", token=A)
        p = call("GET", "/admin/ai/providers", token=A)
        check(not p["rows"] and all(c["source"] == "config" for c in p["companies"]), "không còn cấu hình: theo cấu hình máy chủ")
        restore(A)
        print("TẤT CẢ OK")
    finally:
        srv.terminate()
elif step == "clean":
    A = login("admin", "Admin@123")
    restore(A)
    for uid in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth', 'ai_quota') and entity_id = '{uid}'); delete from users where id = {uid}"))
    for k in ("role", "role2"):
        if st.get(k):
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st[k]}'; delete from roles where id = {st[k]}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ai_provider', 'ai_settings', 'ai_quota', 'role')"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select enabled||'/'||default_monthly_tokens from ai_settings"), sql("select count(*) from roles"))
    if os.path.exists(SP):
        os.remove(SP)
