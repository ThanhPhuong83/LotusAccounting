import datetime, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (262 — phân hệ sử dụng): tạo đơn vị theo gói, bật / tắt từng phân hệ, phụ thuộc, không tắt khi đã có số liệu, chặn ghi + báo cáo + HRM, việc cần làm, việc khoá sổ gợi ý, tắt AI dừng agent.
# Chạy: python tests/live/t319.py run | clean (run ui: đợi Enter — ui/erp-329-shot.js). Đơn vị T319, T319B.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state319.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None, "cid2": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def company(code, **k):
    return call("POST", "/companies", {"code": code, "name": "Đơn vị " + code, "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                       "start_date": datetime.date.today().replace(month=1, day=1).isoformat(), "is_active": True, **k}, expect=k.pop("expect", 200))


def put(codes, expect=200):
    return call("PUT", "/system/modules", {"modules": codes}, expect=expect)


def mods():
    return call("GET", "/system/modules")


def hrm(key):
    req = urllib.request.Request(B + "/integrations/payroll", method="POST", headers={"Content-Type": "application/json", "X-Api-Key": key}, data=json.dumps({"year": 2026, "month": 13, "lines": []}).encode())
    try:
        with urllib.request.urlopen(req) as r: return r.status, ""
    except urllib.error.HTTPError as e: return e.code, e.read().decode("utf-8")


if step == "run":
    today = datetime.date.today().isoformat()
    # ---- Tạo đơn vị theo gói
    call("POST", "/companies", {"code": "T319X", "name": "x", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": today, "is_active": True, "package": "sai"}, expect=400)
    check(sql("select count(*) from companies where code = 'T319X'") == "0", "gói sai thì không tạo đơn vị")
    cid2 = company("T319B")["id"]; st["cid2"] = cid2; save()
    check(sql(f"select modules is null from companies where id = {cid2}") == "t", "không chọn gói: dùng tất cả")
    cid = company("T319", package="basic")["id"]; st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    m = mods(); on = [x["code"] for x in m["modules"] if x["enabled"]]
    check(on == ["assets"] and not m["all"] and len(m["modules"]) == 18 and not any(x["has_data"] for x in m["modules"]), f"gói Kế toán + Kho: {on}")
    sc = call("GET", "/data-scope/me")
    check("sales/orders" in sc["hidden_screens"] and "costing/" in sc["hidden_screens"] and "orders" in sc["modules_off"] and "assets" not in sc["modules_off"], "web nhận danh sách màn ẩn")
    H["X-Company-Id"] = str(cid2); sc = call("GET", "/data-scope/me"); check(sorted(sc["hidden_screens"]) == ["costing/oee", "costing/plants", "costing/shopfloor", "costing/toll-orders", "costing/worker-output", "inventory/plant-transfers"] and sorted(sc["modules_off"]) == ["multi-plant", "shopfloor", "toll"], "đơn vị dùng tất cả: chỉ ẩn màn của tính năng mặc định tắt (270, 271, 274)"); H["X-Company-Id"] = str(cid)

    # ---- Chặn ghi; phần lõi vẫn dùng
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    it = call("POST", "/items", {"code": "A", "name": "Hàng A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "min_stock": 5})["id"]
    od = {"kind": "SO", "order_no": None, "order_date": today, "delivery_date": None, "partner_id": kh, "description": None, "status": "open", "valid_until": None,
          "lines": [{"item_id": it, "quantity": 1, "unit_price": 1000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]}
    r = call("POST", "/orders", od, expect=403); check(r["code"] == "module_off" and "Đơn hàng, báo giá" in r["message"], r["message"])
    for p in ("/contracts", "/crm/leads", "/production-orders", "/payroll/mappings", "/warehouse-bins", "/budgets", "/qc/plans", "/assistant/chat/stream", "/agents/mailboxes", "/maintenance/plans"):
        check(call("POST", p, {}, expect=403)["code"] == "module_off", "chặn ghi " + p)
    check(call("POST", "/import/warehouse-bins", files=("a.xlsx", b"x", "application/octet-stream"), expect=403)["code"] == "module_off", "chặn nhập vị trí kho từ Excel")
    tv = lambda t, **k: {"voucher_type": t, "voucher_no": None, "voucher_date": today, "posting_date": today, "partner_id": kh, "person_name": None, "description": "Thử 319", "currency": "VND", "exchange_rate": 1,
                         "lines": [{"item_id": it, "warehouse_id": w, "quantity": 1, "unit_price": 1000, "vat_rate": 10}], **k}
    hd = call("POST", "/trade-vouchers", tv("HD", header_account="131")); check(bool(hd), "hoá đơn bán (phần lõi) vẫn lập được")
    r = call("POST", "/trade-vouchers", tv("XK", header_account="157", delivery=True), expect=403); check("Đơn hàng, báo giá" in r["message"], "phiếu giao hàng bị chặn ở lớp nghiệp vụ")
    call("GET", "/orders?kind=SO"); call("GET", "/contracts/options?kind=sale")

    # ---- Báo cáo: chặn cả quản trị, Trung tâm báo cáo không liệt kê
    q = f"from={today}&to={today}"
    r = call("GET", f"/reports/voucher-anomalies?{q}", expect=403); check(r["code"] == "module_off", "báo cáo của phân hệ tắt bị chặn")
    call("GET", f"/inventory/stock-summary?{q}")
    my = {x["code"]: x for x in call("GET", "/report-center/my")["reports"]}
    check(not my["costing/cost-card"]["can_view"] and not my["sales/order-progress"]["can_view"] and my["inventory/stock-summary"]["can_view"] and my["assets/register"]["can_view"], "Trung tâm báo cáo theo phân hệ")

    # ---- Việc cần làm, việc khoá sổ gợi ý
    todo = lambda: {x["key"] for x in call("GET", "/todo")["items"]}
    check("reorder" not in todo(), "việc cần làm không nhắc gợi ý đặt hàng")
    call("POST", "/close/templates/suggested")
    rt = sql(f"select string_agg(distinct route, ',') from close_task_templates where company_id = {cid}")
    check("costing/" not in rt and "payroll/" not in rt and "gl/" in rt, "việc khoá sổ gợi ý: " + rt)

    # ---- HRM đẩy lương
    key = call("POST", "/system/api-keys", {"name": "HRM 319"})["key"]; c, t = hrm(key); check(c == 403 and "Tiền lương" in t, "HRM đẩy bảng lương vào phân hệ tắt: 403")

    # ---- Phụ thuộc, mã sai
    check("Sản xuất" in put(["planning"], 400)["message"], "Hoạch định cần Sản xuất"); put(["abc"], 400)
    put(["assets", "orders", "production", "planning", "payroll"])
    c, t = hrm(key); check(c == 400, f"bật Tiền lương: nhận yêu cầu (dữ liệu sai thì 400) — {t[:80]}")
    check("reorder" in todo(), "bật Đơn hàng: nhắc gợi ý đặt hàng")
    oid = call("POST", "/orders", od)["id"]

    # ---- Có số liệu thì không tắt; xoá đi thì tắt được
    r = put(["assets", "production", "planning", "payroll"], 409); check("Đơn hàng, báo giá" in r["message"] and "đơn hàng" in r["message"], r["message"])
    check(sql(f"select 'orders' = any(modules) from companies where id = {cid}") == "t", "không lưu nửa chừng")
    check(next(x for x in mods()["modules"] if x["code"] == "orders")["has_data"], "màn báo đã có số liệu")
    call("PUT", f"/companies/{cid}", {"code": "T319", "name": "Đơn vị T319 đổi tên", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": datetime.date.today().replace(month=1, day=1).isoformat(), "is_active": True, "package": "factory"})
    check("orders" in sql(f"select modules from companies where id = {cid}") and "crm" not in sql(f"select modules from companies where id = {cid}") and "quality" not in sql(f"select modules from companies where id = {cid}"), "sửa đơn vị không đổi phân hệ")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        sql(f"update companies set modules = '{{orders,assets}}' where id = {cid}")
        print(f"UI cid={cid}"); input("Enter để tiếp tục…")
        H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
    call("DELETE", f"/orders/{oid}"); put(["assets"])
    call("POST", "/items", {"code": "L", "name": "Hàng lô", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average", "track_lot": True}); put(["assets", "stock-plus"])
    check("lô" in put(["assets"], 409)["message"], "mặt hàng theo dõi lô giữ Kho nâng cao")

    # ---- Tắt AI: agent, lịch hỏi dừng; bật lại không tự bật
    put(None); check(mods()["all"], "chọn tất cả = null")
    uid = sql("select id from users where username = 'admin'")
    sql(f"insert into agent_settings(company_id, agent, enabled) values ({cid}, 'invoice-post', true); insert into ai_schedules(company_id, user_id, name, prompt, frequency, hour) values ({cid}, {uid}, 'x', 'x', 'daily', 23)")
    allc = [x["code"] for x in mods()["modules"]]
    put([c for c in allc if c != "ai"])
    check(sql(f"select bool_or(enabled) from agent_settings where company_id = {cid}") == "f" and sql(f"select bool_or(active) from ai_schedules where company_id = {cid}") == "f", "tắt AI: agent và lịch hỏi tắt theo")
    put(allc); check(mods()["all"] and sql(f"select bool_or(enabled) from agent_settings where company_id = {cid}") == "f", "chọn đủ 18 = tất cả; agent không tự bật lại")
    check(int(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'company_modules'")) >= 5, "nhật ký ghi mỗi lần đổi")

    # ---- Người thường không đổi được
    role = call("POST", "/roles", {"code": "T319R", "name": "Vai tro T319", "permissions": ["voucher.view", "voucher.edit"]})["id"]; st["role"] = role; save()
    st["uid"] = call("POST", "/users", {"must_change_password": False, "username": "t319u", "full_name": "T319", "email": None, "password": "Thu@123456", "role_id": role, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]; save()
    put(["orders", "stock-plus"]); adm = H["Authorization"]
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "t319u", "password": "Thu@123456"})["token"]
    call("GET", "/system/modules", expect=403); put(None, 403); check("crm/" in call("GET", "/data-scope/me")["hidden_screens"], "người thường cũng nhận danh sách màn ẩn")
    H["Authorization"] = adm
    print("XONG")

elif step == "clean":
    if st.get("uid"): print(sql(f"delete from users where id = {st['uid']}"))
    if st.get("role"): print(sql(f"delete from roles where id = {st['role']}"))
    for cid in (st.get("cid"), st.get("cid2")):
        if cid:
            print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("ai_schedules", "agent_settings", "api_keys", "orders", "vouchers", "close_task_templates", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code like 'T319%'") == "0" and os.path.exists(SP):
        os.remove(SP)
