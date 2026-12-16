import datetime, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (263 — quản lý định mức): nhiều bộ cho một sản phẩm, bản theo ngày, lý do đổi, định mức cho nhiều sản phẩm, bộ mặc định theo ngày, lệnh chọn bộ,
# đưa bản mới vào lệnh đang mở, duyệt / trả lại, lặp vòng, cây cấu trúc, nơi dùng, gia công ngoài, lắp ráp, hoạch định, tệp đính kèm.
# Chạy: python tests/live/t320.py run | clean (run ui: đợi Enter — ui/erp-330-shot.js). Đơn vị T320.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state320.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, files=None):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode() + content + f"\r\n--{boundary}--\r\n".encode())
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


def day(n):
    return (datetime.date.today() + datetime.timedelta(days=n)).isoformat()


def ln(m, q, loss=0, note=None):
    return {"material_id": m, "quantity": q, "loss_rate": loss, "note": note}


def mats(order):
    return {m["item_code"]: float(m["norm_planned"]) for m in call("GET", f"/production-orders/{order}")["materials"]}


def lsx(item, qty, date=0, bom=None, expect=200):
    r = call("POST", "/production-orders", {"code": None, "order_date": day(date), "due_date": None, "job_id": None, "warehouse_id": st["w"], "finished_warehouse_id": st["w"], "description": None,
                                            "lines": [{"item_id": item, "quantity": qty, "note": None, "bom_id": bom}]}, expect=expect)
    return r["id"] if expect == 200 else r


login("admin", "Admin@123")
step = sys.argv[1]
if step == "run":
    cid = call("POST", "/companies", {"code": "T320", "name": "Đơn vị thử định mức", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": day(-90), "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    st["w"] = w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, p, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": p, **k})["id"]
    ban, mat, go, keo, vit, son = I("BAN", "Bàn tròn", "finished", 0), I("MAT", "Mặt bàn", "finished", 0), I("GO", "Gỗ", "material", 100000), I("KEO", "Keo", "material", 20000), I("VIT", "Vít", "material", 500), I("SON", "Sơn", "material", 80000)

    # ---- Lưu lần đầu, định mức cho nhiều sản phẩm
    r = call("PUT", f"/boms/{mat}", {"lines": [ln(go, 0.5), ln(keo, 0.1, 5)]}); check(r["version_no"] == 1 and not r["draft"], "lần đầu: tạo bộ 01, dùng ngay, không cần lý do")
    call("PUT", f"/boms/{ban}", {"base_quantity": 100, "lines": [ln(mat, 100), ln(vit, 800, 2), ln(son, 1.25)]})
    b = {x["material_code"]: x for x in call("GET", f"/boms?productId={ban}")}
    check(float(b["SON"]["quantity"]) == 0.0125 and float(b["VIT"]["gross_quantity"]) == 8.16, "khai cho 100 cái: quy về 1 cái 0,0125 sơn, 8,16 vít gồm hao hụt")
    call("PUT", f"/boms/{ban}", {"base_quantity": 0, "reason": "x", "lines": [ln(mat, 1)]}, expect=400); call("PUT", f"/boms/{ban}", {"reason": "x", "lines": []}, expect=400)
    o1 = lsx(ban, 30); check(mats(o1) == {"MAT": 30, "VIT": 244.8, "SON": 0.375}, "lệnh 30 bàn lấy đúng định mức")

    # ---- Lý do, ngày áp dụng tương lai, giữ bản cũ
    check("lý do" in call("PUT", f"/boms/{ban}", {"lines": [ln(mat, 1)]}, expect=400)["message"], "đổi định mức phải có lý do")
    r = call("PUT", f"/boms/{ban}", {"base_quantity": 100, "valid_from": day(10), "reason": "Đổi vít ngắn, bớt sơn", "lines": [ln(mat, 100), ln(vit, 600), ln(son, 1)]}); v2 = r["version_id"]
    o2 = lsx(ban, 10); o3 = lsx(ban, 10, 10)
    check(mats(o2)["VIT"] == 81.6 and mats(o3)["VIT"] == 60, "bản áp dụng sau 10 ngày: lệnh hôm nay dùng bản cũ, lệnh ngày đó dùng bản mới")
    check(float({x["material_code"]: x for x in call("GET", f"/boms?productId={ban}")}["VIT"]["quantity"]) == 8 and float({x["material_code"]: x for x in call("GET", f"/boms?productId={ban}&date={day(10)}")}["VIT"]["quantity"]) == 6, "xem định mức theo ngày")
    ex = {x["item_code"]: float(x["quantity"]) for x in call("POST", "/boms/explode", {"warehouse_id": w, "date": day(10), "products": [{"item_id": ban, "quantity": 10}]})}
    check(ex["VIT"] == 60, "tính vật tư cần xuất theo ngày")
    s = call("GET", f"/boms/{ban}/sets"); vs = [v for v in s["versions"] if v["status"] == "active"]
    check(len(vs) == 2 and vs[1]["valid_to"][:10] == day(9) and vs[0]["reason"] == "Đổi vít ngắn, bớt sơn" and vs[0]["created_by_name"], "các bản: hiệu lực, lý do, người lập")

    # ---- Hoạch định theo ngày bắt đầu sản xuất
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    sql(f"delete from production_orders where id in ({o2}, {o3})"); sql(f"update production_orders set status = 'cancelled' where id = {o1}")
    for dd in (5, 20):
        call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": day(0), "delivery_date": day(dd), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
                                 "lines": [{"item_id": ban, "quantity": 10, "unit_price": 1000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})
    m = call("POST", "/mrp/runs", {"date": day(0), "to": day(30), "bucket": "day"}); m = call("GET", f"/mrp/runs/{m['id']}")["orders"]
    check(sorted(float(x["quantity"]) for x in m if x["item_code"] == "VIT") == [60, 81.6], "hoạch định: lệnh trước ngày đổi dùng bản cũ, sau ngày đổi dùng bản mới")
    sql(f"update production_orders set status = 'open' where id = {o1}")

    # ---- Bộ thứ hai, chọn trên lệnh, đổi mặc định theo ngày
    r = call("POST", f"/boms/{ban}/sets", {"code": "TIET-KIEM", "name": "Sơn mỏng", "note": None, "kind": "production", "lines": [ln(mat, 1), ln(vit, 8)]}); b2 = r["bom_id"]
    call("POST", f"/boms/{ban}/sets", {"code": "tiet-kiem", "name": "x", "note": None, "lines": [ln(mat, 1)]}, expect=409)
    thu = call("POST", f"/boms/{ban}/sets", {"code": None, "name": None, "note": None, "kind": "trial", "lines": [ln(mat, 1), ln(son, 0.5)]})["bom_id"]
    opt = {x["code"]: x["is_default"] for x in call("GET", "/boms/options") if x["product_id"] == ban}; check(opt == {"01": True, "02": False, "TIET-KIEM": False}, f"bộ chọn được trên lệnh: {opt}")
    o4 = lsx(ban, 10, bom=b2); o5 = lsx(ban, 10, bom=thu); check(mats(o4) == {"MAT": 10, "VIT": 80} and mats(o5) == {"MAT": 10, "SON": 5}, "lệnh theo bộ được chọn, kể cả làm thử")
    d4 = call("GET", f"/production-orders/{o4}")["lines"][0]; check(d4["bom_id"] == b2 and "Sơn mỏng, bản 1" in d4["bom"], "lệnh ghi bộ, bản đã dùng: " + d4["bom"])
    check("không thuộc" in lsx(mat, 1, bom=b2, expect=400)["message"], "bộ của sản phẩm khác: chặn"); call("PUT", f"/boms/{ban}/default", {"kind": "production", "bom_id": thu}, expect=400)
    edit = lambda oid, bom, q=10, expect=200: call("PUT", f"/production-orders/{oid}", {"code": None, "order_date": day(0), "due_date": None, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None,
                                                                                          "lines": [{"item_id": ban, "quantity": q, "note": None, "bom_id": bom}]}, expect=expect)
    edit(o4, None, 20); check(mats(o4) == {"MAT": 20, "VIT": 160}, "sửa số lượng: giữ bộ đã chọn"); edit(o4, thu); check(mats(o4) == {"MAT": 10, "SON": 5}, "đổi bộ trên lệnh"); edit(o4, b2)
    call("PUT", f"/boms/{ban}/default", {"kind": "production", "bom_id": b2, "valid_from": day(3)})
    o6, o7 = lsx(ban, 10), lsx(ban, 10, 3); check("SON" in mats(o6) and "SON" not in mats(o7), "bộ mặc định đổi từ ngày: lệnh trước ngày giữ bộ cũ")
    call("PUT", f"/boms/{ban}/default", {"kind": "production", "bom_id": b2, "valid_from": day(0)}); call("PUT", f"/boms/{ban}/default", {"kind": "production", "bom_id": b2, "valid_from": day(-5)}, expect=400)
    check(float({x["material_code"]: x for x in call("GET", f"/boms?productId={ban}&date={day(-1)}")}["SON"]["quantity"]) == 0.0125, "hôm qua vẫn theo bộ cũ")
    call("PUT", f"/boms/{ban}/default", {"kind": "production", "bom_id": next(x["id"] for x in s["sets"] if x["code"] == "01"), "valid_from": day(0)})

    # ---- Đưa bản mới vào lệnh đang mở
    v3 = call("PUT", f"/boms/{ban}", {"base_quantity": 100, "reason": "Sửa số vít", "lines": [ln(mat, 100), ln(vit, 400), ln(son, 1.25)]})["version_id"]
    op = {x["order_id"]: x for x in call("GET", f"/boms/versions/{v3}/orders")}; check(op[o1]["blocked"] is None and mats(o1)["VIT"] == 244.8, "lệnh đang mở giữ định mức cũ cho tới khi chọn")
    sql(f"insert into production_completions(order_id, line_id, completion_date, quantity) select order_id, id, current_date, 1 from production_order_lines where order_id = {o6}")
    op = {x["order_id"]: x for x in call("GET", f"/boms/versions/{v3}/orders")}; check(op[o6]["blocked"] == "đã báo hoàn thành", "lệnh đã báo hoàn thành: không chọn được")
    call("POST", f"/boms/versions/{v3}/apply", {"line_ids": [op[o1]["line_id"], op[o6]["line_id"]]}, expect=409); check(mats(o1)["VIT"] == 244.8, "lỗi một lệnh thì không lệnh nào đổi")
    call("POST", f"/boms/versions/{v3}/apply", {"line_ids": [op[o1]["line_id"]]}); check(mats(o1)["VIT"] == 120, "lệnh lấy định mức mới: 4 vít × 30")
    edit(o6, b2, expect=400)

    # ---- Lặp vòng, cây, nơi dùng
    m1 = call("PUT", f"/boms/{mat}", {"reason": "x", "lines": [ln(ban, 1)]}, expect=400)["message"]; check("MAT → BAN → MAT" in m1, m1)
    t = call("GET", f"/boms/{ban}/tree"); rows = [(x["level"], x["item_code"], float(x["per_root"])) for x in t["rows"]]
    check(rows == [(1, "MAT", 1), (2, "GO", 0.5), (2, "KEO", 0.105), (1, "VIT", 4), (1, "SON", 0.0125)], f"cây cấu trúc {rows}")
    check(float(t["amount"]) == 50000 + 2100 + 2000 + 1000, f"tiền vật tư một bàn {t['amount']}")
    u = [(x["level"], x["product_code"], x["via"], float(x["per_unit"])) for x in call("GET", f"/boms/where-used/{go}")]; check(u == [(1, "MAT", None, 0.5), (2, "BAN", "MAT", 0.5)], f"gỗ dùng ở {u}")
    pr = {x["item_id"]: float(x["price"]) for x in call("GET", f"/boms/prices?ids={mat},{vit}")}; check(pr == {mat: 52100, vit: 500}, "giá ước tính: bán thành phẩm cộng từ vật tư của nó")
    check(len([x for x in call("GET", f"/boms/where-used/{mat}") if x["level"] == 1]) == 3, "mặt bàn: ba bộ của bàn, mỗi bộ một dòng")

    # ---- Gia công ngoài: bộ riêng, chưa khai thì theo bộ sản xuất; lắp ráp
    g = lambda: {x["item_code"]: float(x["per_unit"]) for x in call("GET", f"/subcontract/bom/{mat}")}
    check(g() == {"GO": 0.5, "KEO": 0.105}, "gia công chưa có bộ riêng: theo định mức sản xuất")
    call("POST", f"/boms/{mat}/sets", {"code": None, "name": None, "note": None, "kind": "subcontract", "lines": [ln(go, 0.6)]}); check(g() == {"GO": 0.6}, "gia công theo bộ riêng")
    check([float(x["quantity"]) for x in call("GET", f"/assembly-orders/bom/{mat}?quantity=10") if x["item_code"] == "GO"] == [5], "lắp ráp theo bộ sản xuất")

    # ---- Ngừng dùng, xoá, tệp
    call("DELETE", f"/boms/sets/{b2}", expect=409); call("DELETE", f"/boms/versions/{v3}", expect=400); call("DELETE", f"/boms/versions/{v2}")
    tmp = call("POST", f"/boms/{ban}/sets", {"code": "BO", "name": "x", "note": None, "lines": [ln(mat, 1)]})["bom_id"]; call("DELETE", f"/boms/sets/{tmp}")
    pdf = b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"; call("POST", f"/boms/sets/{b2}/attachments", files=("banve.pdf", pdf, "application/pdf")); call("GET", "/attachments/usage", expect=(200, 404))
    check(next(x for x in call("GET", f"/boms/{ban}/sets")["sets"] if x["id"] == b2)["files"] == 1, "đính kèm bản vẽ vào bộ")
    call("PUT", f"/boms/sets/{b2}", {"code": None, "name": None, "note": "hết dùng", "is_active": False}); check("ngừng dùng" in lsx(ban, 1, bom=b2, expect=400)["message"], "bộ ngừng dùng: lệnh không chọn được")
    mb = next(x["id"] for x in call("GET", f"/boms/{mat}/sets")["sets"] if x["code"] == "01"); call("PUT", f"/boms/sets/{mb}", {"code": None, "name": None, "note": None, "is_active": False})
    check(call("GET", f"/boms?productId={mat}") == [] and len(call("GET", f"/boms?productId={mat}&date={day(-1)}")) == 2, "ngừng bộ mặc định: từ hôm nay hết định mức, kỳ trước giữ nguyên")
    check("ngừng dùng" in call("PUT", f"/boms/{mat}", {"reason": "x", "lines": [ln(go, 1)]}, expect=400)["message"], "sửa khi đã ngừng: yêu cầu chọn bộ")
    call("PUT", f"/boms/sets/{mb}", {"code": None, "name": None, "note": None, "is_active": True}); call("PUT", f"/boms/{mat}/default", {"kind": "production", "bom_id": mb}); check(len(call("GET", f"/boms?productId={mat}")) == 2, "dùng lại bộ và đặt mặc định")

    # ---- Duyệt
    role = call("POST", "/roles", {"code": "T320R", "name": "Ky thuat T320", "permissions": ["cat.view", "cat.edit", "voucher.view"]})["id"]; st["role"] = role; save()
    st["uid"] = call("POST", "/users", {"must_change_password": False, "username": "t320u", "full_name": "Kỹ thuật Năm", "email": None, "password": "Thu@123456", "role_id": role, "is_admin": False, "is_active": True, "company_ids": [cid]})["id"]; save()
    call("PUT", "/boms/settings", {"approval": True}); adm = H["Authorization"]
    call("PUT", f"/boms/{ban}", {"reason": "Quản trị tự lập", "lines": [ln(mat, 1), ln(vit, 5)]}); dr = lambda: next((v for v in call("GET", f"/boms/{ban}/sets")["versions"] if v["status"] == "draft"), None)
    check("không tự duyệt" in call("POST", f"/boms/versions/{dr()['id']}/approve", expect=403)["message"], "người lập không tự duyệt, kể cả quản trị")
    login("t320u", "Thu@123456"); call("PUT", "/boms/settings", {"approval": False}, expect=403)
    r = call("PUT", f"/boms/{ban}", {"reason": "Thêm vít", "lines": [ln(mat, 1), ln(vit, 9)]}); check(r["draft"] and float({x["material_code"]: x for x in call("GET", f"/boms?productId={ban}")}["VIT"]["quantity"]) == 4, "lưu chờ duyệt: định mức đang dùng chưa đổi")
    call("POST", f"/boms/versions/{r['version_id']}/approve", expect=403); call("PUT", f"/boms/{ban}/default", {"kind": "production", "bom_id": None}, expect=403)
    H["Authorization"] = adm
    todo = lambda: {x["key"] for x in call("GET", "/todo")["items"]}; check("bom-approve" in todo(), "việc cần làm: định mức chờ duyệt")
    call("POST", f"/boms/versions/{r['version_id']}/reject", {"note": ""}, expect=400); call("POST", f"/boms/versions/{r['version_id']}/reject", {"note": "9 vít quá nhiều"}); check("bom-rejected" in todo() and dr()["reject_note"] == "9 vít quá nhiều", "trả lại có lý do")
    login("t320u", "Thu@123456"); r = call("PUT", f"/boms/{ban}", {"reason": "Thêm vít", "lines": [ln(mat, 1), ln(vit, 6)]}); H["Authorization"] = adm
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid}"); input("Enter để kết thúc…"); sys.exit(0)
    call("POST", f"/boms/versions/{r['version_id']}/approve")
    v = next(v for v in call("GET", f"/boms/{ban}/sets")["versions"] if v["id"] == r["version_id"])
    check(v["status"] == "active" and v["approved_by_name"] and float({x["material_code"]: x for x in call("GET", f"/boms?productId={ban}")}["VIT"]["quantity"]) == 6, "duyệt xong dùng ngay")
    call("POST", f"/boms/versions/{r['version_id']}/approve", expect=400)
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'bom' and action in ('approve', 'reject')") == "2", "nhật ký duyệt, trả lại")
    print("XONG")

elif step == "clean":
    if st.get("uid"): print(sql(f"delete from users where id = {st['uid']}"))
    if st.get("role"): print(sql(f"delete from roles where id = {st['role']}"))
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "production_orders", "orders", "boms", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T320'") == "0" and os.path.exists(SP):
        os.remove(SP)
