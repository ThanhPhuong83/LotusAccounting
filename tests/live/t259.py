# Thử live: trợ lý AI lập chứng từ nháp (218) — duyệt từng thao tác + quyền ghi theo vai trò. Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9560;
# đơn vị thử riêng T259 (xoá khi clean). Kiểm: mặc định tắt (không có công cụ, mô hình "ép" gọi vẫn bị chặn), cấu hình đơn vị + quyền ai.agent theo vai trò,
# đề xuất chạy thử không để lại chứng từ / số chứng từ, lỗi đề xuất trả mô hình (loại không cho phép, vượt mức, TK sai, thiếu đối tượng, ngân hàng, trước ngày
# bắt đầu), duyệt (chỉ người hỏi, đúng đơn vị, cần voucher.edit; lập NHÁP, không ghi sổ; không duyệt hai lần), từ chối, hết hạn, quản trị hạ mức / tắt sau khi đề xuất,
# giới hạn số đề xuất chờ, nhật ký kiểm toán. Chạy: python -I tests/live/t259.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state259.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9560, "sk-test-259-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_259.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t259-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
    """POST /assistant/chat/stream → (sự kiện done, các sự kiện tool_done)."""
    c = http.client.HTTPConnection("localhost", 5190, timeout=60)
    c.request("POST", "/api/assistant/chat/stream", json.dumps({"conversation_id": conv, "message": msg}).encode(),
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t259-script"})
    r = c.getresponse()
    if not (r.getheader("Content-Type") or "").startswith("text/event-stream"):
        out = r.read().decode("utf-8")
        check(False, f"chat lỗi {r.status}: {out[:200]}")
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
    errs = [d for n, d in evs if n == "error"]
    check(len(done) == 1, f"có câu trả lời: {errs}")
    return done[0], [d for n, d in evs if n == "tool_done"]


def propose(token, v, conv=None):
    return chat("LẬP: " + json.dumps(v, ensure_ascii=False), token, conv)


def actions_n():
    return int(sql(f"select count(*) from ai_actions where company_id = {st['cid']}"))


def agent_put(A, **kw):
    body = {"enabled": True, "actions": ["voucher_draft"], "voucher_types": ["PT", "PC", "BC", "PK"], "max_amount": 50000000, "pending_hours": 24}
    body.update(kw)
    return call("PUT", f"/admin/ai/agent/{st['cid']}", body, token=A)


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
        cid = call("POST", "/companies", {"code": "T259", "name": "Don vi thu tro ly lap chung tu", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        for code, name, c, s in (("KH01", "Khach mot", True, False), ("NCC01", "Nha cung cap mot", False, True)):
            call("POST", "/partners", {"code": code, "name": name, "is_customer": c, "is_supplier": s, "is_employee": False, "is_active": True}, token=A)
        call("POST", "/bank-accounts", {"code": "NH01", "account_no": "0011223344", "bank_name": "Ngan hang thu", "branch": None, "gl_account": "1121",
                                        "currency": "VND", "is_active": True}, token=A)
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t259"}, token=A)
        acc = sql(f"select string_agg(code, ',') from accounts where company_id = {cid} and code in ('6427', '1331', '131', '1111', '1121', '331', '642')").split(",")
        check({"6427", "1331", "131", "1111", "1121", "331"} <= set(acc), f"hệ thống TK của đơn vị có đủ TK thử: {acc}")
        perms = ["voucher.view", "voucher.edit", "report.view", "cat.view", "ai.use"]
        st["roles"] = [call("POST", "/roles", {"code": "T259R", "name": "Thu tro ly 259", "permissions": perms}, token=A)["id"],
                       call("POST", "/roles", {"code": "T259V", "name": "Chi xem 259", "permissions": ["voucher.view", "report.view", "ai.use", "ai.agent"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u, r in (("t259a", 0), ("t259b", 1), ("t259c", 0)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T259@pass1",
                                                       "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"])
            save()
        U = login("t259a", "T259@pass1")
        PC = {"voucher_type": "PC", "date": "2026-12-10", "description": "Chi tien dien thang 11",
              "lines": [{"debit_account": "6427", "amount": 1200000, "description": "Tien dien"}, {"debit_account": "1331", "amount": 120000}]}

        # 1. Mặc định tắt: trạng thái báo không có; mô hình không nhận công cụ; "ép" gọi → máy chủ chặn, không có đề xuất.
        s = call("GET", "/assistant/status", token=U)
        check({k: s["agent"].get(k) for k in ("enabled", "voucher_types", "actions", "schedules", "pending")}
              == {"enabled": False, "voucher_types": [], "actions": [], "schedules": False, "pending": 0}, f"mặc định tắt: {s['agent']}")
        n0 = len(fake_log())
        d, _ = propose(U, PC)
        req = fake_log()[n0]["body"]
        check(d["answer"] == "OK" and "propose_voucher" not in [t["name"] for t in req.get("tools", [])] and "chỉ đọc số liệu" in json.dumps(req["system"], ensure_ascii=False),
              "tắt: không gửi công cụ đề xuất, chỉ dẫn 'chỉ đọc số liệu'")
        d, tr = chat("ép LẬP: " + json.dumps(PC), U)
        check(d["answer"].startswith("Lỗi đề xuất: Không có công cụ đề xuất này") and tr[0]["is_error"] and actions_n() == 0, "ép gọi khi tắt → bị chặn")

        # 2. Quản trị: kiểm nhập, bật cho đơn vị; đơn vị bật nhưng vai trò chưa có ai.agent → vẫn không có công cụ.
        g = call("GET", "/admin/ai/agent", token=A)
        row = next(c for c in g["companies"] if c["id"] == cid)
        check(row["enabled"] is False and row["voucher_types"] == ["PT", "PC", "BC", "BN", "PK"] and [v["code"] for v in g["voucher_types"]] == ["PT", "PC", "BC", "BN", "PK", "HD", "MH", "TL", "TM", "NK", "XK", "SO", "PO", "QT"],
              "quản trị: mặc định tắt, 5 loại chứng từ tiền mặc định, 14 loại có thể chọn")
        for bad, msg in (({"voucher_types": ["CK"]}, "không cho trợ lý lập"), ({"pending_hours": 0}, "1 đến 720"), ({"max_amount": 0}, "số nguyên dương"),
                         ({"actions": ["xoa_so"]}, "không hỗ trợ")):
            body = {"enabled": True, "actions": ["voucher_draft"], "voucher_types": ["PT"], "max_amount": None, "pending_hours": 24}
            body.update(bad)
            e = call("PUT", f"/admin/ai/agent/{cid}", body, token=A, expect=400)
            check(msg in e["message"], f"cấu hình sai bị chặn: {msg}")
        agent_put(A)
        check(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name = 'ai_agent_settings'") == "1", "nhật ký thay đổi ghi cấu hình")
        U = login("t259a", "T259@pass1")
        check(call("GET", "/assistant/status", token=U)["agent"]["enabled"] is False, "vai trò chưa có ai.agent → chưa dùng được")
        roles = call("GET", "/admin/ai/roles", token=A)
        r0 = next(r for r in roles if r["id"] == st["roles"][0])
        check(r0["ai_agent"] is False and r0["voucher_edit"] is True, "danh sách vai trò có cột lập chứng từ")
        call("PUT", f"/admin/ai/roles/{st['roles'][0]}", {"ai_use": True, "ai_insights": False, "ai_admin": False, "ai_agent": True}, token=A)
        call("PUT", f"/admin/ai/roles/{st['roles'][0]}", {"ai_use": True, "ai_insights": False, "ai_admin": False}, token=A)   # không gửi ai_agent → giữ nguyên
        check("ai.agent" in sql(f"select array_to_string(permissions, ',') from roles where id = {st['roles'][0]}"), "cấp ai.agent; gửi thiếu trường giữ nguyên")
        U = login("t259a", "T259@pass1")
        s = call("GET", "/assistant/status", token=U)
        check(s["agent"]["enabled"] and s["agent"]["voucher_types"] == ["PT", "PC", "BC", "PK"] and [a["code"] for a in s["agent"]["actions"]] == ["voucher_draft"],
              f"bật cho người có quyền: {s['agent']}")
        V = login("t259b", "T259@pass1")
        check(call("GET", "/assistant/status", token=V)["agent"]["enabled"] is False, "có ai.agent nhưng không có quyền lập chứng từ → không dùng được")

        # 3. Đề xuất hợp lệ: chạy thử không để lại chứng từ / số; lưu chờ duyệt; thẻ hiện TK tiền tự lấy.
        seq0 = sql(f"select coalesce(sum(last_no), 0) from voucher_sequences where company_id = {cid}")
        n0 = len(fake_log())
        d, tr = propose(U, PC)
        req = fake_log()[n0]["body"]
        check("propose_voucher" in [t["name"] for t in req["tools"]] and "Lập chứng từ nháp" in json.dumps(req["system"], ensure_ascii=False), "gửi công cụ đề xuất + chỉ dẫn")
        check(d["answer"].startswith("Đề xuất #") and tr[0]["action_id"] and tr[0]["summary"].endswith("chờ duyệt"), f"đề xuất được lưu: {d['answer']}")
        a_pc = tr[0]["action_id"]
        conv = d["conversation_id"]
        check(sql(f"select count(*) from vouchers where company_id = {cid}") == "0"
              and sql(f"select coalesce(sum(last_no), 0) from voucher_sequences where company_id = {cid}") == seq0, "chạy thử không để lại chứng từ, không tốn số")
        acts = call("GET", f"/assistant/actions?conversation_id={conv}", token=U)
        a = acts[0]
        check(len(acts) == 1 and a["status"] == "pending" and a["status_label"] == "Chờ duyệt" and a["amount"] == 1320000
              and [(l["debit_account"], l["credit_account"], l["amount"]) for l in a["display"]["lines"]] == [("6427", "1111", 1200000), ("1331", "1111", 120000)],
              "thẻ đề xuất: TK Có 1111 tự lấy, đủ dòng")
        check("Phiếu chi tiền mặt (PC) ngày 10/12/2026" in a["summary"] and "1.320.000 đ" in a["summary"], f"tóm tắt: {a['summary']}")
        hist = call("GET", f"/assistant/conversations/{conv}", token=U)
        check(json.loads(hist[-1]["tools"])[0]["action_id"] == a_pc, "lịch sử hội thoại giữ mã đề xuất")

        # 4. Đề xuất sai → lỗi trả mô hình, không lưu.
        n_before = actions_n()
        cases = [
            (dict(PC, voucher_type="BN", bank_account="NH01"), "không cho trợ lý lập loại chứng từ BN"),
            (dict(PC, lines=[{"debit_account": "6427", "amount": 60000000}]), "vượt mức tối đa"),
            (dict(PC, lines=[{"debit_account": "9999", "amount": 1000}]), "9999"),
            ({"voucher_type": "PT", "description": "Thu no", "lines": [{"credit_account": "131", "amount": 5000000}]}, "đối tượng"),
            ({"voucher_type": "PT", "description": "Thu no", "partner_code": "KH99", "lines": [{"credit_account": "131", "amount": 5000000}]}, "Không có đối tượng mã \"KH99\""),
            ({"voucher_type": "BC", "description": "Thu no", "partner_code": "KH01", "lines": [{"credit_account": "131", "amount": 5000000}]}, "bank_account"),
            ({"voucher_type": "BC", "description": "Thu no", "partner_code": "KH01", "bank_account": "NH99", "lines": [{"credit_account": "131", "amount": 5}]}, "NH99"),
            (dict(PC, date="2025-12-01"), "trước ngày bắt đầu"),
            (dict(PC, voucher_type="HD"), "chỉ nhận"),
            (dict(PC, lines=[{"debit_account": "6427", "amount": 10.5}]), "số lẻ"),
        ]
        for v, msg in cases:
            d, tr = propose(U, v, conv)
            check(d["answer"].startswith("Lỗi đề xuất:") and msg in d["answer"] and tr[0]["is_error"], f"đề xuất sai → {msg}")
        check(actions_n() == n_before, "đề xuất sai không lưu")

        # 5. Đề xuất phiếu thu / báo có của khách.
        d, tr = propose(U, {"voucher_type": "PT", "description": "Thu tien KH01", "partner_code": "KH01", "lines": [{"credit_account": "131", "amount": 5000000}]}, conv)
        a_pt = tr[0]["action_id"]
        d, tr = propose(U, {"voucher_type": "BC", "description": "KH01 chuyen khoan", "partner_code": "KH01", "bank_account": "NH01",
                            "lines": [{"credit_account": "131", "amount": 7000000}]}, conv)
        a_bc = tr[0]["action_id"]
        bc = next(x for x in call("GET", f"/assistant/actions?conversation_id={conv}", token=U) if x["id"] == a_bc)
        check(bc["display"]["bank_code"] == "NH01" and bc["display"]["lines"][0]["debit_account"] == "1121" and bc["display"]["lines"][0]["partner_code"] == "KH01",
              "báo có: theo mã tài khoản ngân hàng, TK Nợ 1121, đối tượng của chứng từ")

        # 6. Duyệt: người khác / đơn vị khác / thiếu quyền lập chứng từ không duyệt được.
        C = login("t259c", "T259@pass1")
        call("POST", f"/assistant/actions/{a_pc}/approve", token=C, expect=404)   # cùng vai trò (đủ quyền) nhưng không phải người hỏi
        call("POST", f"/assistant/actions/{a_pc}/approve", token=V, expect=403)
        call("POST", f"/assistant/actions/{a_pc}/approve", token=U, company=1, expect=404)
        check(sql(f"select status from ai_actions where id = {a_pc}") == "pending", "vẫn chờ duyệt")
        r = call("POST", f"/assistant/actions/{a_pc}/approve", token=U)
        vid = r["voucher_id"]
        check(r["status"] == "done" and r["voucher_no"] and sql(f"select status || ' ' || created_by from vouchers where id = {vid}") == f"draft {st['users'][0]}",
              f"duyệt → lập nháp {r['voucher_no']} bằng tài khoản người duyệt")
        check(sql(f"select count(*) from ledger_entries where voucher_id = {vid}") == "0"
              and sql(f"select string_agg(debit_account || '/' || credit_account || '/' || amount::bigint, ',' order by line_no) from voucher_lines where voucher_id = {vid}")
              == "6427/1111/1200000,1331/1111/120000", "không ghi sổ; dòng đúng như thẻ")
        check(sql(f"select status || ' ' || result_id || ' ' || result_no from ai_actions where id = {a_pc}") == f"done {vid} {r['voucher_no']}", "đề xuất ghi kết quả")
        e = call("POST", f"/assistant/actions/{a_pc}/approve", token=U, expect=409)
        check("Đã lập" in e["message"], "không duyệt hai lần")

        # 7. Từ chối.
        call("POST", f"/assistant/actions/{a_pt}/reject", token=U)
        e = call("POST", f"/assistant/actions/{a_pt}/approve", token=U, expect=409)
        check("Đã từ chối" in e["message"] and sql(f"select count(*) from vouchers where company_id = {cid}") == "1", "từ chối → không lập")
        call("POST", f"/assistant/actions/{a_pt}/reject", token=U, expect=409)

        # 8. Hết hạn.
        sql(f"update ai_actions set expires_at = now() - interval '1 minute' where id = {a_bc}")
        e = call("POST", f"/assistant/actions/{a_bc}/approve", token=U, expect=409)
        check("hết hạn" in e["message"] and sql(f"select status from ai_actions where id = {a_bc}") == "expired", "quá hạn chờ → hết hạn")

        # 9. Quản trị hạ mức / bỏ loại chứng từ sau khi đề xuất → kiểm lại lúc duyệt; tắt → đề xuất đang chờ hết hiệu lực.
        d, tr = propose(U, PC, conv)
        a2 = tr[0]["action_id"]
        agent_put(A, max_amount=1000000)
        e = call("POST", f"/assistant/actions/{a2}/approve", token=U, expect=403)
        check("vượt mức tối đa" in e["message"] and sql(f"select status from ai_actions where id = {a2}") == "pending", "hạ mức → duyệt bị chặn, vẫn chờ")
        agent_put(A, voucher_types=["PT"])
        e = call("POST", f"/assistant/actions/{a2}/approve", token=U, expect=403)
        check("không cho trợ lý lập loại chứng từ PC" in e["message"], "bỏ loại chứng từ → duyệt bị chặn")
        r = call("PUT", f"/admin/ai/agent/{cid}", {"enabled": False, "actions": ["voucher_draft"], "voucher_types": ["PT"], "max_amount": None, "pending_hours": 24}, token=A)
        check(r["expired"] == 1 and sql(f"select status from ai_actions where id = {a2}") == "expired", "tắt → đề xuất đang chờ hết hiệu lực")
        agent_put(A)

        # 10. Giới hạn số đề xuất chờ của một người.
        uid = st["users"][0]
        sql(f"insert into ai_actions(company_id, user_id, kind, payload, summary, expires_at) select {cid}, {uid}, 'voucher_draft', '{{}}', 't259 lap day', now() + interval '1 hour' "
            "from generate_series(1, 20)")
        d, tr = propose(U, PC, conv)
        check("20 đề xuất chờ duyệt" in d["answer"], "quá số đề xuất đang chờ → báo mô hình")
        sql(f"delete from ai_actions where summary = 't259 lap day' and user_id = {uid}")

        # 11. Quản trị xem nhật ký đề xuất; kiểm toán.
        g = call("GET", f"/admin/ai/agent?company_id={cid}", token=A)
        st_set = {x["status"] for x in g["actions"]}
        check({"done", "rejected", "expired"} <= st_set and all(x["company_code"] == "T259" for x in g["actions"]), f"quản trị thấy đề xuất của đơn vị: {st_set}")
        au = sql(f"select string_agg(action, ',' order by id) from audit_log where id > {st['audit_from']} and entity = 'ai_action'")
        check(au == "approve,reject", f"kiểm toán duyệt / từ chối: {au}")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'voucher' and action = 'create' and user_id = {uid}") == "1",
              "chứng từ ghi người lập là người duyệt")
        check(sql(f"select count(*) from ledger_entries where company_id = {cid}") == "0", "không có bút toán ghi sổ nào")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from ai_providers where note = 't259'; delete from ai_agent_settings where company_id = {cid}; "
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
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'ai_agent_settings', 'role', 'company') "
                  f"or (entity = 'user' and detail like '%t259%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_agent_settings', 'ai_providers') "
                  f"or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"), sql("select count(*) from ai_actions"), sql("select count(*) from ai_agent_settings"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
