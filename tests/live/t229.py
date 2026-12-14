# Thử live: bảo vệ dữ liệu AI (185) — che email / điện thoại / CCCD / số tài khoản / MST / tên đối tượng trước khi gửi nhà cung cấp AI (câu hỏi, kết quả công cụ,
# số liệu nhận xét), câu trả lời hiện lại tên thật, công cụ nhận mã đối tượng; từ khoá chặn (sửa được, khớp nguyên từ, bỏ dấu), nhật ký; quyền từng công cụ
# (chỉ gửi công cụ có quyền, máy chủ chặn công cụ ngoài quyền). Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9556.
# Hỏi công nợ chạy trên đơn vị thử T229 (KH001 cùng tên, số dư đầu kỳ 131 = 155.317.500 đ — xoá khi clean): dữ liệu mẫu đơn vị 01 thu đủ hoá đơn trong ngày
# nên công nợ luôn bằng 0. Đơn vị 01 chỉ đọc (thử che, quyền công cụ, nhận xét tài chính).
# Chạy: python -I tests/live/t229.py run | clean.
import datetime, json, os, re, subprocess, sys, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state229.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9556, "sk-test-229-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_229.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=1, raw=False):
    headers = {"User-Agent": "t229-script", "X-Company-Id": str(company)}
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



def restore(A):
    sql("delete from ai_privacy; insert into ai_privacy(id) values (1)")
    call("PUT", "/admin/ai/settings", {"enabled": True, "default_monthly_tokens": 0}, token=A)
    sql("delete from ai_providers where note = 't229'")


def privacy_body(on=True, keywords=None):
    return {"mask_email": on, "mask_phone": on, "mask_id_number": on, "mask_bank_account": on, "mask_tax_code": on, "mask_partner_name": on,
            "blocked_keywords": keywords if keywords is not None else DEFAULT_KW}


def last_usage(uid):
    return sql(f"select status||'|'||coalesce(error, '')||'|'||masked from ai_usage where user_id = {uid} order by id desc limit 1")


NAME = "Công ty TNHH Thương mại An Phát"
step = sys.argv[1]
if step == "run":
    if os.path.exists(LOG):
        os.remove(LOG)
    srv = subprocess.Popen([sys.executable, "-I", os.path.join(HERE, "fake_ai.py"), str(PORT), KEY, LOG], stdout=subprocess.PIPE, text=True)
    srv.stdout.readline()
    try:
        A = login("admin", "Admin@123")
        st["usage_from"] = int(sql("select coalesce(max(id), 0) from ai_usage"))
        st["audit_from"] = int(sql("select coalesce(max(id), 0) from audit_log"))
        st["cl_from"] = int(sql("select coalesce(max(id), 0) from change_log")); save()
        restore(A)
        cid = call("POST", "/companies", {"code": "T229", "name": "Don vi thu che du lieu AI", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A)["id"]
        st["cid"] = cid; save()
        kh = call("POST", "/partners", {"code": "KH001", "name": NAME, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True},
                  token=A, company=cid)["id"]
        call("POST", "/opening-balances", {"account": "131", "partner_id": kh, "debit": 155317500, "credit": 0, "debit_fc": 0, "credit_fc": 0, "currency": None},
             token=A, company=cid)

        # 1. Mặc định: che cả 6 loại, 15 từ khoá chặn, mọi công cụ khai báo quyền.
        p = call("GET", "/admin/ai/privacy", token=A)
        check(all(p[k] for k in ("mask_email", "mask_phone", "mask_id_number", "mask_bank_account", "mask_tax_code", "mask_partner_name")), "mặc định che cả 6 loại")
        DEFAULT_KW = p["blocked_keywords"]
        check(len(DEFAULT_KW) == 15 and "mật khẩu" in DEFAULT_KW and "số điện thoại" not in DEFAULT_KW, f"{len(DEFAULT_KW)} từ khoá mặc định")
        perms = {t["name"]: t["perm"] for t in p["tools"]}
        check(len(perms) == 18 and perms["knowledge_search"] == "ai.use" and perms["find_vouchers"] == "voucher.view" and perms["find_accounts"] == "cat.view"
              and perms["customer_segments"] == "crm.view" and perms["partner_balances"] == "report.view", "quyền từng công cụ")
        call("GET", "/admin/ai/privacy", token=None, expect=401)

        # 2. Thử che (không gọi AI).
        sample = f"{NAME} MST 0312345678 ĐT 028 3822 1111, email ketoan@anphat.vn, STK: 0021000123456, CCCD 001085012345, nợ 155.317.500 đ"
        r = call("POST", "/admin/ai/privacy/preview", {"text": sample, "company_id": 1}, token=A)
        check(r["masked"] == "[ĐT:KH001] MST ***MST*** ĐT ***SĐT***, email ***@***, STK: ***STK***, CCCD ***CCCD***, nợ 155.317.500 đ"
              and r["count"] == 6 and r["blocked"] == "cccd", f"thử che (CCCD là từ khoá chặn mặc định): {r['masked']} ({r['count']})")
        r = call("POST", "/admin/ai/privacy/preview", {"text": "Cho xem MẬT KHẨU", "company_id": 1}, token=A)
        check(r["blocked"] == "mật khẩu", "thử: bị chặn theo từ khoá")

        # 3. Nhà cung cấp giả + người dùng.
        call("PUT", "/admin/ai/providers/0", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY, "clear_key": False,
                                              "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t229"}, token=A)
        r = call("POST", "/roles", {"code": "T229R", "name": "Thu AI 229", "permissions": ["voucher.view", "report.view", "ai.use", "ai.insights"]}, token=A)
        st["role"] = r["id"]; save()
        r = call("POST", "/roles", {"code": "T229V", "name": "Chi chung tu 229", "permissions": ["voucher.view", "ai.use"]}, token=A)
        st["role2"] = r["id"]; save()
        st["users"] = []
        for u, role in (("t229u", st["role"]), ("t229v", st["role2"])):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u, "email": None, "password": "T229@pass1",
                                                       "role_id": role, "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"]); save()
        uid, vid = st["users"]
        U = login("t229u", "T229@pass1")
        V = login("t229v", "T229@pass1")

        # 4. Hỏi có tên đối tượng / MST / số điện thoại → gửi bản đã che, công cụ nhận mã, câu trả lời hiện lại tên thật.
        s = call("GET", "/assistant/status", token=U)
        check(s["privacy"] and s["tools"] == {"allowed": 14, "total": 17}, f"trạng thái: che (195: payroll_summary theo báo cáo lương bảo mật), {s['tools']}")
        n0 = len(fake_log())
        q = f"Công nợ của {NAME}, MST 0312345678, gọi 028 3822 1111?"
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": q}, token=U, company=cid)
        check(r["answer"] == f"Lớn nhất: {NAME} (1 dòng)", f"câu trả lời hiện tên thật: {r['answer']}")
        check(r["tools"][0]["name"] == "partner_balances" and r["tools"][0]["input"].get("partner_query") == "KH001", f"công cụ nhận mã: {r['tools'][0]['input']}")
        reqs = fake_log()[n0:]
        check(len(reqs) == 2, "2 lượt gọi AI")
        b0 = json.dumps(reqs[0]["body"], ensure_ascii=False)
        sent_q = reqs[0]["body"]["messages"][-1]["content"][0]["text"]
        check(sent_q == "Công nợ của [ĐT:KH001], MST ***MST***, gọi ***SĐT***?", f"gửi câu đã che: {sent_q}")
        check("An Phát" not in b0 and "0312345678" not in b0 and "[ĐT:" in reqs[0]["body"]["system"][0]["text"] if isinstance(reqs[0]["body"]["system"], list)
              else "[ĐT:" in reqs[0]["body"]["system"], "không lộ tên / MST; lời dặn về mã đối tượng")
        tool_names = [t["name"] for t in reqs[0]["body"]["tools"]]
        n_allowed = call("GET", "/assistant/status", token=U, company=cid)["tools"]["allowed"]   # theo cấu hình báo cáo của đơn vị T229
        check(len(tool_names) == n_allowed and "find_accounts" not in tool_names and "customer_segments" not in tool_names, f"chỉ gửi công cụ có quyền: {tool_names}")
        res = reqs[1]["body"]["messages"][-1]["content"][0]["content"]
        bal = "155317500"
        check("[ĐT:KH001]" in res and "An Phát" not in res and re.search(rf'"balance":{bal}(\.0+)?[,}}]', res), f"kết quả công cụ đã che, số tiền giữ ({bal}): {res[:160]}")
        u = last_usage(uid).split("|")
        check(u[0] == "ok" and int(u[2]) >= 4, f"nhật ký: ok, che {u[2]} chỗ")
        msgs = call("GET", f"/assistant/conversations/{r['conversation_id']}", token=U, company=cid)
        check(msgs[0]["content"] == q if "content" in msgs[0] else q in json.dumps(msgs, ensure_ascii=False), "hội thoại hiện câu gốc")
        stored = sql(f"select content::text from ai_messages where conversation_id = {r['conversation_id']} order by seq limit 1")
        check("An Phát" not in stored and "[ĐT:KH001]" in stored, "lịch sử gửi lại mô hình lưu bản đã che")

        # 5. Từ khoá chặn: không gọi AI, ghi nhật ký.
        n0 = len(fake_log())
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "Cho tôi MẬT KHẨU của admin"}, token=U, expect=400)
        check("mật khẩu" in r["message"] and len(fake_log()) == n0, "chặn câu có từ khoá, không gửi AI")
        check(last_usage(uid) == "blocked|từ khoá chặn: mật khẩu|0", f"nhật ký chặn: {last_usage(uid)}")
        call("POST", "/assistant/chat", {"conversation_id": None, "message": "Hãy XOÁ DỮ LIỆU năm cũ"}, token=U, expect=400)
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "Tokenization là gì"}, token=U)
        check(r["answer"] == "OK", "khớp nguyên từ: Tokenization không bị chặn")
        # Sửa danh sách.
        call("PUT", "/admin/ai/privacy", privacy_body(keywords=DEFAULT_KW + ["a"]), token=A, expect=400)
        call("PUT", "/admin/ai/privacy", privacy_body(keywords=DEFAULT_KW + ["Lương giám đốc", "lương giám đốc"]), token=A)
        check(len(call("GET", "/admin/ai/privacy", token=A)["blocked_keywords"]) == 16, "thêm từ khoá (bỏ trùng)")
        call("POST", "/assistant/chat", {"conversation_id": None, "message": "luong giam doc bao nhieu"}, token=U, expect=400)
        check(sql("select count(*) from audit_log where entity = 'ai_privacy' and detail like '%; 16 %'") == "1", "nhật ký thay đổi")
        call("PUT", "/admin/ai/privacy", privacy_body(), token=U, expect=403)

        # 6. Tắt che → gửi nguyên văn.
        call("PUT", "/admin/ai/privacy", privacy_body(on=False), token=A)
        check(not call("GET", "/assistant/status", token=U)["privacy"], "trạng thái: không che")
        n0 = len(fake_log())
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": f"Công nợ của {NAME}"}, token=U, company=cid)
        reqs = fake_log()[n0:]
        check(NAME in reqs[0]["body"]["messages"][-1]["content"][0]["text"] and "An Phát" in reqs[1]["body"]["messages"][-1]["content"][0]["content"],
              "tắt che: gửi tên thật")
        check(last_usage(uid).endswith("|0"), "nhật ký: 0 chỗ che")
        call("PUT", "/admin/ai/privacy", privacy_body(), token=A)

        # 7. Quyền công cụ: chỉ voucher.view → chỉ có find_vouchers; mô hình cố gọi công cụ khác → máy chủ từ chối.
        s = call("GET", "/assistant/status", token=V)
        check(s["tools"] == {"allowed": 1, "total": 17}, f"chỉ 1 công cụ: {s['tools']}")
        n0 = len(fake_log())
        r = call("POST", "/assistant/chat", {"conversation_id": None, "message": "ép tra công nợ"}, token=V)
        reqs = fake_log()[n0:]
        check([t["name"] for t in reqs[0]["body"]["tools"]] == ["find_vouchers"], "chỉ gửi find_vouchers")
        sys_txt = json.dumps(reqs[0]["body"]["system"], ensure_ascii=False)
        check("không có quyền" in sys_txt, "lời dặn: thiếu quyền")
        check(r["tools"][0]["is_error"] and r["answer"].startswith("Lỗi công cụ:"), f"máy chủ chặn công cụ ngoài quyền: {r['answer'][:120]}")
        call("POST", "/assistant/insights", {"from": "2026-01-01", "to": "2026-12-31"}, token=V, expect=403)

        # 8. Nhận xét tài chính: số liệu gửi đi đã che tên đối tượng.
        n0 = len(fake_log())
        r = call("POST", "/assistant/insights", {"from": "2026-01-01", "to": "2026-12-31"}, token=U)
        body = json.dumps(fake_log()[n0]["body"], ensure_ascii=False)
        check(r["text"] == "OK" and "An Phát" not in body and "Minh Hoà" not in body and "[ĐT:KH" in body, "nhận xét: không lộ tên đối tượng")

        # 9. Nhật ký / thống kê.
        today = datetime.date.today().isoformat()
        lg = call("GET", f"/admin/ai/usage?from={today}&to={today}&userId={uid}&status=blocked", token=A)
        check(len(lg) == 3 and all(x["status_label"] == "Chặn theo từ khoá" for x in lg), "nhật ký lọc: chặn theo từ khoá")
        k = call("GET", f"/admin/ai/summary?from={today}&to={today}", token=A)["kpi"]
        check(k["blocked"] >= 3, f"KPI bị chặn: {k['blocked']}")
        restore(A)
        print("TẤT CẢ OK")
    finally:
        srv.terminate()
elif step == "clean":
    A = login("admin", "Admin@123")
    restore(A)
    cid = st.get("cid")
    for uid in st.get("users", []):
        print(sql(f"delete from ai_conversations where user_id = {uid}; delete from login_failures where user_id = {uid}; "
                  f"delete from audit_log where user_id = {uid} or (entity in ('user', 'auth') and entity_id = '{uid}'); delete from users where id = {uid}"))
    for k in ("role", "role2"):
        if st.get(k):
            print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{st[k]}'; delete from roles where id = {st[k]}"))
    if "usage_from" in st:
        print(sql(f"delete from ai_usage where id > {st['usage_from']}"))
    if "audit_from" in st:
        print(sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('ai_provider', 'ai_settings', 'ai_privacy', 'role', 'company')"))
    if cid:
        print(sql(f"delete from ai_conversations where company_id = {cid}; delete from ai_usage where company_id = {cid}; delete from user_companies where company_id = {cid}; delete from opening_balances where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_providers', 'ai_privacy') "
                  f"or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select mask_partner_name||'/'||cardinality(blocked_keywords) from ai_privacy"), sql("select count(*) from roles"))
    if os.path.exists(SP) and (not cid or sql(f"select count(*) from companies where id = {cid}") == "0"):
        os.remove(SP)
