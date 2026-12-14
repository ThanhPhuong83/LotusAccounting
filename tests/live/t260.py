# Thử live: trợ lý AI lập chứng từ — thao tác mở rộng (219). Tự chạy máy chủ AI giả (tests/live/fake_ai.py) cổng 9561; đơn vị thử riêng T260 (xoá khi clean).
# Kiểm: công cụ theo loại thao tác + quyền nghiệp vụ (cat.edit / voucher.edit), thêm đối tượng (không nhận thông tin đã che, mã trùng), thêm mặt hàng,
# hoá đơn bán HD (giá / thuế suất / kho mặc định theo danh mục), hoá đơn mua MH, chứng từ ngoại tệ (TK ngân hàng cùng loại tiền, mức tối đa theo VND),
# sửa chứng từ nháp (đọc chứng từ, giữ dòng cũ trên thẻ, chặn khi chứng từ bị sửa / ghi sổ sau khi đề xuất), mất quyền sau khi đề xuất.
# Chạy: python -I tests/live/t260.py run | clean.
import http.client, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state260.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
PORT, KEY = 9561, "sk-test-260-abcdWXYZ"
LOG = os.path.join(HERE, "fake_ai_260.jsonl")
st = json.load(open(SP)) if os.path.exists(SP) else {}
ALL = ["voucher_draft", "voucher_update", "trade_draft", "partner_create", "item_create"]


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, company=None):
    headers = {"User-Agent": "t260-script", "X-Company-Id": str(company or st.get("cid") or 1)}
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
              {"Authorization": "Bearer " + token, "X-Company-Id": str(st["cid"]), "Content-Type": "application/json", "User-Agent": "t260-script"})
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
        cid = call("POST", "/companies", {"code": "T260", "name": "Don vi thu tro ly mo rong", "tax_code": None, "address": None, "phone": None, "email": None,
                                          "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, token=A, company=1)["id"]
        st["cid"] = cid; save()
        for code, name, c, s in (("KH01", "Khach mot", True, False), ("NCC01", "Nha cung cap mot", False, True)):
            call("POST", "/partners", {"code": code, "name": name, "is_customer": c, "is_supplier": s, "is_employee": False, "is_active": True}, token=A)
        for code, acc, cur in (("NH01", "1121", "VND"), ("NH02", "1122", "USD")):
            call("POST", "/bank-accounts", {"code": code, "account_no": "88" + code, "bank_name": "Ngan hang thu", "branch": None, "gl_account": acc,
                                            "currency": cur, "is_active": True}, token=A)
        call("POST", "/warehouses", {"code": "K1", "name": "Kho mot", "address": None, "keeper": None, "inventory_account": None, "partner_id": None, "is_active": True}, token=A)
        base = {"item_type": "goods", "is_active": True, "cost_method": "average"}
        call("POST", "/items", dict(base, code="H1", name="Hang mot", unit="Cai", vat_rate=10, sale_price=200000, purchase_price=150000), token=A)
        call("PUT", f"/admin/ai/providers/{cid}", {"kind": "anthropic", "model": "claude-opus-5-5", "endpoint": f"http://localhost:{PORT}", "api_key": KEY,
                                                    "clear_key": False, "effort": None, "max_output_tokens": 4000, "is_active": True, "note": "t260"}, token=A)
        full = ["voucher.view", "voucher.edit", "voucher.post", "cat.view", "cat.edit", "report.view", "ai.use", "ai.agent"]
        st["roles"] = [call("POST", "/roles", {"code": "T260R", "name": "Day du 260", "permissions": full}, token=A)["id"],
                       call("POST", "/roles", {"code": "T260N", "name": "Khong danh muc 260", "permissions": [p for p in full if p != "cat.edit"]}, token=A)["id"]]
        save()
        st["users"] = []
        for u, r in (("t260a", 0), ("t260n", 1)):
            st["users"].append(call("POST", "/users", {"must_change_password": False, "username": u, "full_name": u.upper(), "email": None, "password": "T260@pass1",
                                                       "role_id": st["roles"][r], "is_admin": False, "is_active": True, "company_ids": [1, cid]}, token=A)["id"])
            save()
        call("PUT", f"/admin/ai/agent/{cid}", {"enabled": True, "actions": ALL, "voucher_types": ["PT", "PC", "BC", "BN", "PK", "HD", "MH"],
                                               "max_amount": 500000000, "pending_hours": 24}, token=A)
        U = login("t260a", "T260@pass1")
        N = login("t260n", "T260@pass1")

        # 1. Công cụ theo thao tác + quyền nghiệp vụ.
        s = call("GET", "/assistant/status", token=U)
        check([a["code"] for a in s["agent"]["actions"]] == ALL, f"đủ quyền: 5 thao tác {s['agent']['actions']}")
        n0 = len(fake_log())
        chat("chào", U)
        names = [t["name"] for t in fake_log()[n0]["body"]["tools"]]
        check({"propose_voucher", "propose_voucher_update", "get_voucher", "propose_trade_invoice", "propose_partner", "propose_item"} <= set(names), "gửi đủ 6 công cụ")
        s = call("GET", "/assistant/status", token=N)
        check([a["code"] for a in s["agent"]["actions"]] == ["voucher_draft", "voucher_update", "trade_draft"], "không có cat.edit → không thêm danh mục")
        n0 = len(fake_log())
        ans, _ = tool(N, "propose_partner", {"code": "KH08", "name": "X", "is_customer": True})
        check("propose_partner" not in [t["name"] for t in fake_log()[n0]["body"]["tools"]] and ans == "OK", "không gửi propose_partner")
        ans, _ = tool(N, "propose_partner", {"code": "KH08", "name": "X", "is_customer": True, "ép": 1})
        check(ans.startswith("Lỗi đề xuất: Không có công cụ đề xuất này"), "ép gọi → bị chặn")

        # 2. Thêm đối tượng.
        refused(U, "propose_partner", {"code": "KH09", "name": "Cong ty Chin", "is_customer": True, "tax_code": "0312345678"}, "đã bị che")
        refused(U, "propose_partner", {"code": "kh01", "name": "Trung ma", "is_customer": True}, "Đã có đối tượng mã")
        refused(U, "propose_partner", {"code": "KH09", "name": "Khong vai tro"}, "vai trò")
        a_p = proposed(U, "propose_partner", {"code": "KH09", "name": "Cong ty Chin", "is_customer": True, "address": "1 Le Loi", "payment_terms_days": 30})
        x = action(U, a_p)
        check(x["kind"] == "partner_create" and {"label": "Hạn thanh toán (ngày)", "value": "30"} in x["display"]["fields"]
              and sql(f"select count(*) from partners where company_id = {cid} and code = 'KH09'") == "0", "thẻ đối tượng, chạy thử không thêm")
        r = call("POST", f"/assistant/actions/{a_p}/approve", token=U)
        check(r["result_no"] == "KH09" and sql(f"select name || '|' || is_customer || '|' || payment_terms_days from partners where company_id = {cid} and code = 'KH09'")
              == "Cong ty Chin|true|30", "duyệt → thêm đối tượng KH09")

        # 3. Thêm mặt hàng; mất cat.edit sau khi đề xuất → không duyệt được.
        a_i = proposed(U, "propose_item", {"code": "DV1", "name": "Phi van chuyen", "unit": "Lan", "item_type": "service", "vat_rate": 8, "sale_price": 250000})
        call("PUT", f"/roles/{st['roles'][0]}", {"code": "T260R", "name": "Day du 260", "permissions": [p for p in full if p != "cat.edit"]}, token=A)
        U2 = login("t260a", "T260@pass1")
        e = call("POST", f"/assistant/actions/{a_i}/approve", token=U2, expect=403)
        check("quyền thêm / sửa danh mục" in e["message"] and sql(f"select status from ai_actions where id = {a_i}") == "pending", "mất cat.edit → không duyệt, vẫn chờ")
        call("PUT", f"/roles/{st['roles'][0]}", {"code": "T260R", "name": "Day du 260", "permissions": full}, token=A)
        U = login("t260a", "T260@pass1")
        call("POST", f"/assistant/actions/{a_i}/approve", token=U)
        check(sql(f"select item_type || '|' || vat_rate::int || '|' || sale_price::int from items where company_id = {cid} and code = 'DV1'") == "service|8|250000",
              "duyệt → thêm mặt hàng DV1")

        # 4. Hoá đơn bán: giá, thuế suất, kho mặc định theo danh mục; chạy thử không để lại chứng từ.
        refused(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH01", "lines": [{"item_code": "H9", "quantity": 1}]}, "Không có mặt hàng mã \"H9\"")
        refused(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH01", "lines": [{"item_code": "H1", "quantity": 5000}]}, "vượt mức tối đa")
        refused(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH01", "lines": [{"item_code": "H1", "quantity": 1, "warehouse_code": "K9"}]}, "kho mã \"K9\"")
        a_hd = proposed(U, "propose_trade_invoice", {"voucher_type": "HD", "partner_code": "KH01", "description": "Ban hang KH01",
                                                     "lines": [{"item_code": "H1", "quantity": 3}, {"item_code": "DV1", "quantity": 1}]})
        x = action(U, a_hd)
        d = x["display"]
        check(d["type"] == "HD" and [(i["item_code"], i["warehouse"], i["unit_price"], i["vat_rate"], i["amount"]) for i in d["items"]]
              == [("H1", "K1", 200000, 10, 600000), ("DV1", None, 250000, 8, 250000)] and d["vat"] == 80000 and d["total"] == 930000 and x["amount"] == 930000,
              f"thẻ hoá đơn: giá / thuế suất theo mặt hàng, kho K1 tự lấy, dịch vụ không kho: {d['items']}")
        check(sql(f"select count(*) from vouchers where company_id = {cid}") == "0", "chạy thử không để lại hoá đơn")
        r = call("POST", f"/assistant/actions/{a_hd}/approve", token=U)
        check(sql(f"select voucher_type || '|' || status || '|' || total_amount::bigint || '|' || (select count(*) from trade_lines where voucher_id = {r['result_id']}) "
                  f"from vouchers where id = {r['result_id']}") == "HD|draft|930000|2", f"duyệt → hoá đơn bán nháp {r['result_no']}")

        # 5. Hoá đơn mua có số hoá đơn người bán.
        a_mh = proposed(U, "propose_trade_invoice", {"voucher_type": "MH", "partner_code": "NCC01", "warehouse_code": "K1", "invoice_series": "1C26TAA",
                                                     "invoice_no": "456", "invoice_date": "2026-12-12", "lines": [{"item_code": "H1", "quantity": 10}]})
        d = action(U, a_mh)["display"]
        check(d["items"][0]["unit_price"] == 150000 and d["total"] == 1650000 and d["fields"][0]["value"] == "1C26TAA 456 ngày 12/12/2026", "hoá đơn mua: giá mua, số hoá đơn")
        r = call("POST", f"/assistant/actions/{a_mh}/approve", token=U)
        check(sql(f"select invoice_no || '|' || status from vouchers where id = {r['result_id']}") == "456|draft", "duyệt → hoá đơn mua nháp")

        # 6. Ngoại tệ.
        refused(U, "propose_voucher", {"voucher_type": "BN", "description": "Tra NCC USD", "currency": "USD", "exchange_rate": 25000, "bank_account": "NH01",
                                       "partner_code": "NCC01", "lines": [{"debit_account": "331", "amount": 100.5}]}, "tài khoản ngân hàng USD")
        refused(U, "propose_voucher", {"voucher_type": "BN", "description": "Tra NCC USD", "currency": "USD", "bank_account": "NH02",
                                       "lines": [{"debit_account": "331", "amount": 100.5}]}, "exchange_rate")
        a_fx = proposed(U, "propose_voucher", {"voucher_type": "BN", "description": "Tra NCC USD", "currency": "USD", "exchange_rate": 25000, "bank_account": "NH02",
                                               "partner_code": "NCC01", "lines": [{"debit_account": "331", "amount": 100.5}]})
        x = action(U, a_fx)
        check(x["display"]["currency"] == "USD" and x["display"]["total"] == 100.5 and x["display"]["total_vnd"] == 2512500 and x["amount"] == 2512500
              and x["display"]["lines"][0]["credit_account"] == "1122" and "100,50 USD" in x["summary"], f"thẻ ngoại tệ: {x['summary']}")
        r = call("POST", f"/assistant/actions/{a_fx}/approve", token=U)
        check(sql(f"select trim(currency) || '|' || exchange_rate::int || '|' || total_amount_vnd::bigint from vouchers where id = {r['result_id']}") == "USD|25000|2512500",
              "duyệt → báo nợ USD nháp")

        # 7. Sửa chứng từ nháp.
        a_pc = proposed(U, "propose_voucher", {"voucher_type": "PC", "description": "Chi tien dien", "lines": [{"debit_account": "6427", "amount": 1000000}]})
        r = call("POST", f"/assistant/actions/{a_pc}/approve", token=U)
        vid, vno = r["result_id"], r["result_no"]
        ans, _ = tool(U, "get_voucher", {"voucher_no": vno})
        check(ans.startswith("Đọc: ") and '"status":"draft (sửa được)"' in ans and '"debit_account":"6427"' in ans, "đọc chứng từ nháp")
        upd = {"voucher_no": vno, "voucher_type": "PC", "description": "Chi tien dien thang 11 (sua)",
               "lines": [{"debit_account": "6427", "amount": 1500000}, {"debit_account": "1331", "amount": 150000}]}
        refused(U, "propose_voucher_update", dict(upd, voucher_type="PT", lines=[{"credit_account": "711", "amount": 1}]), "không đổi được loại")
        refused(U, "propose_voucher_update", dict(upd, voucher_no="PC00000000"), "Không có chứng từ")
        a_u = proposed(U, "propose_voucher_update", upd)
        x = action(U, a_u)
        check(x["kind"] == "voucher_update" and x["display"]["target_no"] == vno and [l["amount"] for l in x["display"]["old_lines"]] == [1000000]
              and [l["amount"] for l in x["display"]["lines"]] == [1500000, 150000], "thẻ sửa: dòng cũ / dòng mới")
        check(sql(f"select total_amount::bigint from vouchers where id = {vid}") == "1000000", "chạy thử không sửa thật")
        r = call("POST", f"/assistant/actions/{a_u}/approve", token=U)
        check(sql(f"select status || '|' || total_amount::bigint || '|' || description from vouchers where id = {vid}") == "draft|1650000|Chi tien dien thang 11 (sua)",
              "duyệt → sửa nháp")
        # Chứng từ bị sửa sau khi đề xuất → không duyệt.
        a_u2 = proposed(U, "propose_voucher_update", dict(upd, description="Lan sua 2"))
        sql(f"update vouchers set updated_at = now() where id = {vid}")   # giả lập người khác vừa sửa trên màn chứng từ
        e = call("POST", f"/assistant/actions/{a_u2}/approve", token=U, expect=409)
        check("đã được sửa sau khi trợ lý đề xuất" in e["message"] and sql(f"select status from ai_actions where id = {a_u2}") == "pending", "chứng từ bị sửa → 409")
        call("POST", f"/assistant/actions/{a_u2}/reject", token=U)
        # Ghi sổ sau khi đề xuất → không duyệt; đề xuất sửa chứng từ đã ghi sổ → bị từ chối.
        a_u3 = proposed(U, "propose_voucher_update", dict(upd, description="Lan sua 3"))
        call("POST", f"/vouchers/{vid}/post", token=U)
        e = call("POST", f"/assistant/actions/{a_u3}/approve", token=U, expect=409)
        check("đã được ghi sổ" in e["message"], "ghi sổ sau khi đề xuất → 409")
        refused(U, "propose_voucher_update", dict(upd, description="Lan sua 4"), "đã ghi sổ")
        ans, _ = tool(U, "get_voucher", {"voucher_no": vno})
        check("posted (đã ghi sổ" in ans, "đọc: báo đã ghi sổ")
        call("POST", f"/vouchers/{vid}/unpost", token=U)

        # 8. Kiểm toán.
        au = sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'ai_action' and action = 'approve'")
        check(au == "7", f"kiểm toán: 7 lần duyệt ({au})")
        check(sql(f"select count(*) from audit_log where id > {st['audit_from']} and entity = 'partners' and action = 'create' and user_id = {st['users'][0]}") == "1",
              "đối tượng ghi người thêm là người duyệt")
        print("TẤT CẢ OK")
    finally:
        srv.kill()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ai_actions where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from ai_providers where note = 't260'; delete from ai_agent_settings where company_id = {cid}; "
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
                  f"or (entity = 'user' and detail like '%t260%'))"))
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
