# Thử live: hộp chat hướng dẫn (241) — POST /assistant/help: trả lời theo đoạn hướng dẫn gửi kèm, "Tra dữ liệu thật" thêm công cụ chỉ đọc theo quyền,
# không bao giờ có công cụ đề xuất chứng từ, không lưu hội thoại, ghi nhật ký AI loại 'help'.
# Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9581; đơn vị thử riêng T281 (xoá khi clean). Chạy: python -I tests/live/t281.py run | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state281.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9581, "sk-test-281-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_281.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t281-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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


SRC = [{"key": "cash/payments", "title": "Phiếu chi tiền mặt › Thêm phiếu chi", "text": "1. Bấm Mới.\n2. Chọn Đối tượng. Liên hệ ke.toan@vidu.vn khi cần."}]


def help_(token, message, with_data=False, history=None, sources=SRC, expect=200):
    return call("POST", "/assistant/help", {"message": message, "route": "Phiếu chi tiền mặt", "with_data": with_data,
                                            "history": history or [], "sources": sources}, expect=expect, token=token)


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
        cid = call("POST", "/companies", {"code": "T281", "name": "Don vi thu hop chat", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t281"}, token=A)
        # Bật trợ lý lập chứng từ cho đơn vị: hộp chat vẫn không được có công cụ đề xuất.
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ["voucher_draft"], "voucher_types": ["PC"], "max_amount": None, "pending_hours": 24}, token=A)
        st["roles"] = [
            call("POST", "/roles", {"code": "T281A", "name": "Hop chat du lieu", "permissions": ["cat.view", "voucher.view", "voucher.edit", "report.view", "ai.use", "ai.agent"]}, token=A)["id"],
            call("POST", "/roles", {"code": "T281B", "name": "Hop chat chi AI", "permissions": ["ai.use"]}, token=A)["id"],
            call("POST", "/roles", {"code": "T281C", "name": "Khong AI", "permissions": ["voucher.view"]}, token=A)["id"],
        ]
        save()
        st["users"] = []
        for i, u in enumerate(("t281a", "t281b", "t281c")):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T281@pass1",
                                                       "role_id": st["roles"][i], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"])
            save()
        U, V, W = (login(u, "T281@pass1") for u in ("t281a", "t281b", "t281c"))

        # 1. Kiểm đầu vào, quyền.
        help_(U, "   ", expect=400)
        help_(U, "x" * 2001, expect=400)
        help_(W, "Lập phiếu chi thế nào?", expect=403)

        # 2. Chỉ hướng dẫn: đoạn hướng dẫn vào chỉ dẫn hệ thống (đánh số, đã che email), không có công cụ, không lưu hội thoại.
        n0 = len(fake_log())
        r = help_(U, "Lập phiếu chi thế nào?")
        req = fake_log()[n0]["body"]
        system = req["system"] if isinstance(req["system"], str) else " ".join(b.get("text", "") for b in req["system"])
        check(r["answer"] == "OK" and r["tools"] == [] and r["used_data"] is False, f"trả lời theo hướng dẫn: {r}")
        check('<huong_dan so="1" man="cash/payments"' in system and "Bấm Mới" in system and "Phiếu chi tiền mặt" in system, "đoạn hướng dẫn trong chỉ dẫn hệ thống")
        check("ke.toan@vidu.vn" not in json.dumps(req, ensure_ascii=False), "đoạn hướng dẫn đã che email")
        check(not req.get("tools"), "không gửi công cụ khi không bật tra dữ liệu")
        check("Tra dữ liệu thật" in system, "dặn bật Tra dữ liệu thật khi hỏi số liệu")
        check(sql(f"select count(*) from ai_conversations where company_id = {cid}") == "0", "không lưu hội thoại")

        # 3. Lịch sử: bỏ lời chào đầu (trợ lý), gộp lượt cùng vai, câu mới là lượt cuối.
        n0 = len(fake_log())
        help_(U, "Còn bước 3 thì sao?", history=[{"role": "assistant", "content": "Chào bạn"}, {"role": "user", "content": "Lập phiếu chi?"},
                                                 {"role": "user", "content": "bổ sung"}, {"role": "assistant", "content": "Bấm Mới."}])
        msgs = fake_log()[n0]["body"]["messages"]
        roles = [m["role"] for m in msgs]
        check(roles == ["user", "assistant", "user"] and "bổ sung" in json.dumps(msgs[0], ensure_ascii=False)
              and "Còn bước 3" in json.dumps(msgs[-1], ensure_ascii=False), f"lịch sử xen kẽ: {roles}")

        # 4. Tra dữ liệu thật: công cụ đọc theo quyền, không có công cụ đề xuất chứng từ.
        n0 = len(fake_log())
        r = help_(U, "Số dư tài khoản 131?", with_data=True)
        names = {t["name"] for t in fake_log()[n0]["body"]["tools"]}
        check("find_accounts" in names and not any(n.startswith("propose_") for n in names) and "get_voucher" not in names,
              f"công cụ đọc, không có đề xuất: {sorted(names)[:6]}…")
        check(r["used_data"] is True and [t["name"] for t in r["tools"]] == ["find_accounts"] and r["answer"].startswith("Tìm được"), f"đã tra: {r['tools']}")

        # 5. Mô hình cố gọi công cụ đề xuất (không được gửi) → máy chủ từ chối, không tạo đề xuất.
        a0 = sql(f"select count(*) from ai_actions where company_id = {cid}")
        r = help_(U, 'ép LẬP: {"voucher_type": "PC", "lines": []}', with_data=True)
        check(r["tools"] and r["tools"][0]["is_error"] is True and sql(f"select count(*) from ai_actions where company_id = {cid}") == a0,
              f"công cụ đề xuất bị chặn: {r['tools']}")

        # 6. Người không có quyền xem danh mục / báo cáo: bật tra dữ liệu cũng không có công cụ số liệu.
        n0 = len(fake_log())
        r = help_(V, "Số dư tài khoản 131?", with_data=True)
        req = fake_log()[n0]["body"]
        names = {t["name"] for t in req.get("tools") or []}
        check("find_accounts" not in names and r["tools"] == [], f"thiếu quyền: không có công cụ số liệu ({sorted(names)})")

        # 7. Nhật ký AI loại 'help', có token; trạng thái trợ lý và nhãn ở Quản trị AI.
        n = sql(f"select count(*) || '|' || sum(input_tokens) from ai_usage where company_id = {cid} and feature = 'help' and status = 'ok'")
        check(n.startswith("5|"), f"nhật ký help: {n}")
        check(sql(f"select count(*) from ai_conversations where company_id = {cid}") == "0", "vẫn không lưu hội thoại")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from ai_providers where note = 't281'; delete from ai_agent_settings where company_id = {cid}; "
                  f"delete from ai_conversations where company_id = {cid}; delete from ai_usage where company_id = {cid}; delete from user_companies where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    for u in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {u}; delete from ai_usage where user_id = {u}; delete from login_sessions where user_id = {u}; "
                  f"delete from login_failures where user_id = {u}; delete from audit_log where user_id = {u} or (entity in ('user', 'auth') and entity_id = '{u}'); "
                  f"delete from user_companies where user_id = {u}; delete from users where id = {u}"))
    for r in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{r}'; delete from roles where id = {r}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'ai_agent_settings', 'role', 'company') "
                  f"or (entity = 'user' and detail like '%t281%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_agent_settings', 'ai_providers') "
                  f"or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select count(*) from users"), sql("select count(*) from ai_providers"), sql("select count(*) from roles"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
