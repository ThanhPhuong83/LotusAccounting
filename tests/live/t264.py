# Thử live: trợ lý AI — phiếu nhập / xuất kho nháp (TK đối ứng, không bắt buộc đối tượng), sửa đơn hàng / báo giá nháp, đếm đề xuất chờ duyệt (223).
# Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9565; đơn vị thử riêng T264 (xoá khi clean). Chạy: python -I tests/live/t264.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state264.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9565, "sk-test-264-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_264.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}
ALL = ["voucher_draft", "voucher_update", "trade_draft", "trade_update", "order_draft", "order_update", "partner_create", "item_create"]


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t264-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t264-script"})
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


def proposed(token, name, args, msg=""):
    ans, aid = tool(token, name, args)
    check(aid is not None and ans.startswith("Đề xuất #"), f"đề xuất {name} {msg}: {ans[:160]}")
    return aid


def refused(token, name, args, msg):
    n0 = int(sql(f"select count(*) from ai_actions where company_id = {st['cid']}"))
    ans, aid = tool(token, name, args)
    check(aid is None and ans.startswith("Lỗi đề xuất:") and msg in ans
          and int(sql(f"select count(*) from ai_actions where company_id = {st['cid']}")) == n0, f"{name} bị từ chối: {msg} ({ans[:150]})")


def action(token, aid):
    return next(a for a in call("GET", "/assistant/actions", token=token) if a["id"] == aid)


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
        cid = call("POST", "/companies", {"code": "T264", "name": "Don vi thu phieu kho", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        for code, name, c, s in (("KH01", "Khach mot", True, False), ("NCC01", "Nha cung cap mot", False, True)):
            call("POST", "/partners", {"code": code, "name": name, "is_customer": c, "is_supplier": s, "is_employee": False, "is_active": True}, token=A)
        call("POST", "/warehouses", {"code": "K1", "name": "Kho mot", "address": None, "keeper": None, "inventory_account": None, "partner_id": None, "is_active": True}, token=A)
        call("POST", "/items", {"item_type": "goods", "is_active": True, "cost_method": "average", "unit": "Cai", "vat_rate": 10, "code": "H1", "name": "Hang mot",
                                "sale_price": 200000, "purchase_price": 150000}, token=A)
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t264"}, token=A)
        full = ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "cat.edit", "report.view", "ai.use", "ai.agent"]
        st["roles"] = [call("POST", "/roles", {"code": "T264R", "name": "Day du 264", "permissions": full}, token=A)["id"]]; save()
        st["users"] = [call("POST", "/users", {"must_change_password": False, "username": "t264a", "full_name": "T264A", "email": None, "password": "T264@pass1",
                                               "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"]]
        save()
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ALL, "voucher_types": ["PC", "NK", "XK", "HD", "SO", "QT"], "max_amount": None, "pending_hours": 24},
             token=A)
        U = login("t264a", "T264@pass1")

        def approve(aid):
            return call("POST", f"/assistant/actions/{aid}/approve", token=U)

        def pending():
            return call("GET", "/assistant/actions/pending-count", token=U)["count"]

        # 1. Phiếu nhập kho: không cần đối tượng, TK đối ứng mặc định 154; giá theo giá mua.
        check(pending() == 0, "chưa có đề xuất chờ")
        refused(U, "propose_trade_invoice", {"voucher_type": "NK", "currency": "USD", "exchange_rate": 25000, "lines": [{"item_code": "H1", "quantity": 1}]}, "lập bằng VND")
        refused(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH01", "contra_account": "632", "lines": [{"item_code": "H1", "quantity": 1}]}, "chỉ dùng cho NK / XK")
        refused(U, "propose_trade_invoice", {"voucher_type": "NK", "contra_account": "642", "lines": [{"item_code": "H1", "quantity": 1}]}, "642")
        a_nk = proposed(U, "propose_trade_invoice", {"voucher_type": "NK", "description": "Nhap thanh pham", "lines": [{"item_code": "H1", "quantity": 10}]})
        check(pending() == 1, "đếm đề xuất chờ: 1")
        d = action(U, a_nk)["display"]
        check(d["type"] == "NK" and d["partner_code"] is None and {"label": "TK đối ứng", "value": "154"} in d["fields"] and d["items"][0]["unit_price"] == 150000
              and d["items"][0]["warehouse"] == "K1", f"thẻ NK: {d['fields']}")
        r = approve(a_nk)
        check(pending() == 0 and sql(f"select voucher_type || '|' || status || '|' || header_account from vouchers where id = {r['result_id']}") == "NK|draft|154",
              "duyệt → NK nháp, TK đối ứng 154")
        call("POST", f"/trade-vouchers/{r['result_id']}/post", token=U)

        # 2. Phiếu xuất kho: TK đối ứng 6422, giá xuất phần mềm tính.
        a_xk = proposed(U, "propose_trade_invoice", {"voucher_type": "XK", "contra_account": "6422", "description": "Xuat dung van phong",
                                                     "lines": [{"item_code": "H1", "quantity": 2, "unit_price": 999}]})
        d = action(U, a_xk)["display"]
        check({"label": "TK đối ứng", "value": "6422"} in d["fields"], "thẻ XK: TK đối ứng 6422")
        r = approve(a_xk)
        check(sql(f"select voucher_type || '|' || header_account || '|' || status from vouchers where id = {r['result_id']}") == "XK|6422|draft", "duyệt → XK nháp")

        # 3. Sửa đơn hàng nháp.
        r = approve(proposed(U, "propose_order", {"order_type": "SO", "partner_code": "KH01", "lines": [{"item_code": "H1", "quantity": 3}]}))
        oid, ono = r["result_id"], r["result_no"]
        ans, _ = tool(U, "get_voucher", {"voucher_no": ono})
        check(ans.startswith("Đọc: ") and '"order_type":"SO"' in ans and "draft (sửa được)" in ans, "đọc đơn hàng")
        upd = {"order_no": ono, "order_type": "SO", "partner_code": "KH01", "delivery_date": "2026-12-31", "lines": [{"item_code": "H1", "quantity": 5}]}
        refused(U, "propose_order_update", dict(upd, order_type="QT"), "không đổi được loại đơn")
        refused(U, "propose_order_update", dict(upd, order_no="SO-KHONG-CO"), "Không có đơn hàng")
        a_ou = proposed(U, "propose_order_update", upd)
        x = action(U, a_ou)
        check(x["kind"] == "order_update" and x["display"]["target_no"] == ono and [i["quantity"] for i in x["display"]["old_items"]] == [3]
              and [i["quantity"] for i in x["display"]["items"]] == [5], "thẻ sửa đơn: dòng cũ / mới")
        check(sql(f"select sum(quantity)::int from order_lines where order_id = {oid}") == "3", "chạy thử không sửa thật")
        approve(a_ou)
        check(sql(f"select sum(l.quantity)::int || '|' || o.delivery_date || '|' || o.status from order_lines l join orders o on o.id = l.order_id where o.id = {oid} "
                  f"group by o.delivery_date, o.status") == "5|2026-12-31|draft", "duyệt → sửa đơn nháp")
        check(sql(f"select order_no from orders where id = {oid}") == ono, "sửa đơn giữ nguyên số đơn")
        a_ou2 = proposed(U, "propose_order_update", dict(upd, description="Lan 2"))
        sql(f"update orders set updated_at = now() where id = {oid}")
        e = call("POST", f"/assistant/actions/{a_ou2}/approve", token=U, expect=409)
        check("đã được sửa sau khi trợ lý đề xuất" in e["message"], "đơn bị sửa sau khi đề xuất → 409")
        call("POST", f"/assistant/actions/{a_ou2}/reject", token=U)
        call("PUT", f"/orders/{oid}/status", {"status": "open"}, token=U)
        refused(U, "propose_order_update", dict(upd, description="Lan 3"), "không còn nháp")
        check(pending() == 0, "không còn đề xuất chờ")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from orders where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from ai_providers where note = 't264'; delete from ai_agent_settings where company_id = {cid}; delete from ai_conversations where company_id = {cid}; "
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
        print(sql(f"delete from audit_log where id > {st['audit_from']} and (entity in ('ai_provider', 'ai_agent_settings', 'role', 'company') "
                  f"or (entity = 'user' and detail like '%t264%'))"))
    if "cl_from" in st:
        print(sql(f"delete from change_log where id > {st['cl_from']} and (table_name in ('roles', 'users', 'user_companies', 'companies', 'ai_agent_settings', 'ai_providers') "
                  f"or company_id = {cid or 0})"))
    if os.path.exists(LOG):
        os.remove(LOG)
    print(sql("select count(*) from companies"), sql("select sum(debit)::numeric(18,2) || '/' || count(*) from ledger_entries"), sql("select count(*) from users"),
          sql("select count(*) from ai_providers"), sql("select count(*) from roles"), sql("select count(*) from ai_actions"), sql("select count(*) from orders where company_id <> 1"))
    if cid is None or sql(f"select count(*) from companies where id = {cid}") == "0":
        if os.path.exists(SP):
            os.remove(SP)
