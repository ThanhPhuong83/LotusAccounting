# Thử live: trợ lý AI lập chứng từ — hàng bán trả lại / trả hàng mua theo hoá đơn gốc, sửa hoá đơn nháp, đơn hàng / báo giá nháp (221).
# Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9563; đơn vị thử riêng T262 (xoá khi clean). Chạy: python -I tests/live/t262.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state262.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9563, "sk-test-262-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_262.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}
ALL = ["voucher_draft", "voucher_update", "trade_draft", "trade_update", "order_draft", "partner_create", "item_create"]


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t262-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t262-script"})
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
        cid = call("POST", "/companies", {"code": "T262", "name": "Don vi thu tra lai hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        for code, name, c, s in (("KH01", "Khach mot", True, False), ("KH02", "Khach hai", True, False), ("NCC01", "Nha cung cap mot", False, True)):
            call("POST", "/partners", {"code": code, "name": name, "is_customer": c, "is_supplier": s, "is_employee": False, "is_active": True}, token=A)
        call("POST", "/warehouses", {"code": "K1", "name": "Kho mot", "address": None, "keeper": None, "inventory_account": None, "partner_id": None, "is_active": True}, token=A)
        base = {"item_type": "goods", "is_active": True, "cost_method": "average", "unit": "Cai", "vat_rate": 10}
        call("POST", "/items", dict(base, code="H1", name="Hang mot", sale_price=200000, purchase_price=150000), token=A)
        call("POST", "/items", dict(base, code="H2", name="Hang hai", sale_price=50000, purchase_price=30000), token=A)
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t262"}, token=A)
        full = ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "cat.edit", "report.view", "ai.use", "ai.agent"]
        st["roles"] = [call("POST", "/roles", {"code": "T262R", "name": "Day du 262", "permissions": full}, token=A)["id"]]; save()
        st["users"] = [call("POST", "/users", {"must_change_password": False, "username": "t262a", "full_name": "T262A", "email": None, "password": "T262@pass1",
                                               "role_id": st["roles"][0], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"]]
        save()
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ALL, "voucher_types": ["PT", "PC", "HD", "MH", "TL", "TM", "SO", "PO", "QT"],
                                               "max_amount": None, "pending_hours": 24}, token=A)
        U = login("t262a", "T262@pass1")

        # 1. Công cụ.
        s = call("GET", "/assistant/status", token=U)
        check([a["code"] for a in s["agent"]["actions"]] == ALL, "đủ 7 thao tác")
        n0 = len(fake_log())
        chat("chào", U)
        names = {t["name"] for t in fake_log()[n0]["body"]["tools"]}
        check({"propose_trade_update", "propose_order", "get_voucher", "propose_trade_invoice"} <= names, "gửi công cụ sửa hoá đơn, đơn hàng")

        # 2. Hoá đơn mua + bán (ghi sổ) làm hoá đơn gốc.
        def approve(aid):
            return call("POST", f"/assistant/actions/{aid}/approve", token=U)
        r = approve(proposed(U, "propose_trade_invoice", {"voucher_type": "MH", "partner_code": "NCC01", "lines": [{"item_code": "H1", "quantity": 10}, {"item_code": "H2", "quantity": 5}]}))
        mh_id, mh_no = r["result_id"], r["result_no"]
        call("POST", f"/trade-vouchers/{mh_id}/post", token=U)
        r = approve(proposed(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH01", "lines": [{"item_code": "H1", "quantity": 4, "unit_price": 210000}]}))
        hd_id, hd_no = r["result_id"], r["result_no"]
        r = approve(proposed(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH02", "lines": [{"item_code": "H2", "quantity": 1}]}))
        hd2_no = r["result_no"]
        refused(U, "propose_trade_invoice", {"voucher_type": "TL", "partner_code": "KH01", "source_voucher_no": hd_no, "lines": [{"item_code": "H1", "quantity": 1}]},
                "chưa ghi sổ")
        call("POST", f"/trade-vouchers/{hd_id}/post", token=U)

        # 3. Hàng bán bị trả lại theo hoá đơn gốc: giá / thuế / kho theo gốc, dòng gắn dòng gốc.
        refused(U, "propose_trade_invoice", {"voucher_type": "TL", "partner_code": "KH01", "source_voucher_no": hd_no, "lines": [{"item_code": "H2", "quantity": 1}]},
                "không có trên hoá đơn gốc")
        refused(U, "propose_trade_invoice", {"voucher_type": "TL", "partner_code": "KH02", "source_voucher_no": hd_no, "lines": [{"item_code": "H1", "quantity": 1}]},
                "không phải của KH02")
        refused(U, "propose_trade_invoice", {"voucher_type": "TL", "partner_code": "KH01", "source_voucher_no": mh_no, "lines": [{"item_code": "H1", "quantity": 1}]},
                "Không có hoá đơn bán")
        a_tl = proposed(U, "propose_trade_invoice", {"voucher_type": "TL", "partner_code": "KH01", "source_voucher_no": hd_no, "description": "Khach tra 1 cai",
                                                     "lines": [{"item_code": "H1", "quantity": 1}]})
        x = action(U, a_tl)
        it = x["display"]["items"][0]
        check(x["display"]["title"] == "Đề xuất lập hàng bán bị trả lại nháp" and it["unit_price"] == 210000 and it["vat_rate"] == 10 and it["warehouse"] == "K1"
              and {"label": "Hoá đơn bán gốc", "value": hd_no} in x["display"]["fields"] and x["display"]["total"] == 231000, f"thẻ TL: giá / thuế / kho theo gốc {it}")
        r = approve(a_tl)
        check(sql(f"select v.voucher_type || '|' || v.status || '|' || (t.source_line_id = (select id from trade_lines where voucher_id = {hd_id} limit 1)) "
                  f"from vouchers v join trade_lines t on t.voucher_id = v.id where v.id = {r['result_id']}") == "TL|draft|true", "duyệt → TL nháp, dòng gắn dòng hoá đơn gốc")

        # 4. Trả lại hàng mua theo hoá đơn mua gốc.
        a_tm = proposed(U, "propose_trade_invoice", {"voucher_type": "TM", "partner_code": "NCC01", "source_voucher_no": mh_no, "lines": [{"item_code": "H2", "quantity": 2}]})
        d = action(U, a_tm)["display"]
        check(d["items"][0]["unit_price"] == 30000 and d["total"] == 66000, "thẻ TM: giá mua gốc")
        r = approve(a_tm)
        check(sql(f"select voucher_type || '|' || status from vouchers where id = {r['result_id']}") == "TM|draft", "duyệt → TM nháp")

        # 5. Sửa hoá đơn nháp.
        ans, _ = tool(U, "get_voucher", {"voucher_no": hd2_no})
        check(ans.startswith("Đọc: ") and '"item_code":"H2"' in ans and "draft (sửa được)" in ans, "đọc hoá đơn nháp (dòng hàng)")
        upd = {"voucher_no": hd2_no, "voucher_type": "HD", "partner_code": "KH02", "description": "Sua so luong",
               "lines": [{"item_code": "H2", "quantity": 3}, {"item_code": "H1", "quantity": 1}]}
        refused(U, "propose_trade_update", dict(upd, voucher_no=hd_no), "đã ghi sổ")
        refused(U, "propose_trade_update", dict(upd, voucher_type="MH", partner_code="NCC01"), "không đổi được loại")
        a_u = proposed(U, "propose_trade_update", upd)
        x = action(U, a_u)
        check(x["kind"] == "trade_update" and x["display"]["target_no"] == hd2_no and [i["quantity"] for i in x["display"]["old_items"]] == [1]
              and [i["quantity"] for i in x["display"]["items"]] == [3, 1], "thẻ sửa hoá đơn: dòng cũ / mới")
        check(sql(f"select count(*) from trade_lines t join vouchers v on v.id = t.voucher_id where v.company_id = {cid} and v.voucher_no = '{hd2_no}'") == "1",
              "chạy thử không sửa thật")
        approve(a_u)
        check(sql(f"select string_agg(i.code || ':' || t.quantity::int, ',' order by t.line_no) from trade_lines t join items i on i.id = t.item_id "
                  f"join vouchers v on v.id = t.voucher_id where v.company_id = {cid} and v.voucher_no = '{hd2_no}'") == "H2:3,H1:1", "duyệt → sửa hoá đơn nháp")
        a_u2 = proposed(U, "propose_trade_update", dict(upd, description="Lan 2"))
        sql(f"update vouchers set updated_at = now() where company_id = {cid} and voucher_no = '{hd2_no}'")
        e = call("POST", f"/assistant/actions/{a_u2}/approve", token=U, expect=409)
        check("đã được sửa sau khi trợ lý đề xuất" in e["message"], "hoá đơn bị sửa sau khi đề xuất → 409")

        # 6. Đơn hàng / báo giá.
        refused(U, "propose_order", {"order_type": "PO", "partner_code": "KH01", "lines": [{"item_code": "H1", "quantity": 1}]}, "nhà cung cấp")
        a_so = proposed(U, "propose_order", {"order_type": "SO", "partner_code": "KH01", "delivery_date": "2026-12-30", "lines": [{"item_code": "H1", "quantity": 3}]})
        d = action(U, a_so)["display"]
        check(d["type_name"] == "Đơn đặt hàng" and d["items"][0]["unit_price"] == 200000 and d["total"] == 660000
              and {"label": "Ngày giao", "value": "30/12/2026"} in d["fields"], "thẻ đơn đặt hàng")
        check(sql(f"select count(*) from orders where company_id = {cid}") == "0", "chạy thử không lập đơn")
        r = approve(a_so)
        check(sql(f"select kind || '|' || status || '|' || total_amount::bigint || '|' || order_no from orders where id = {r['result_id']}") == f"SO|draft|660000|{r['result_no']}",
              "duyệt → đơn đặt hàng nháp")
        a_qt = proposed(U, "propose_order", {"order_type": "QT", "partner_code": "KH02", "valid_until": "2026-12-31", "lines": [{"item_code": "H2", "quantity": 10, "discount_rate": 10}]})
        r = approve(a_qt)
        check(sql(f"select kind || '|' || valid_until from orders where id = {r['result_id']}") == "QT|2026-12-31", "duyệt → báo giá nháp, hiệu lực")
        a_po = proposed(U, "propose_order", {"order_type": "PO", "partner_code": "NCC01", "lines": [{"item_code": "H1", "quantity": 20}]})
        r = approve(a_po)
        check(sql(f"select kind || '|' || status from orders where id = {r['result_id']}") == "PO|draft", "duyệt → đơn mua hàng nháp")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from orders where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from ai_providers where note = 't262'; delete from ai_agent_settings where company_id = {cid}; delete from ai_conversations where company_id = {cid}; "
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
                  f"or (entity = 'user' and detail like '%t262%'))"))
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
