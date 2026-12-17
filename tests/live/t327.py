import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (hoạch định theo lịch công đoạn, tính phụ phẩm thu hồi): phụ phẩm của lệnh đang làm và lệnh dự kiến là nguồn, trừ phần đã thu, tắt được; lệnh đã xếp lịch lấy ngày xong,
# ngày cần vật tư theo lịch; lịch trễ thì cảnh báo, không đề xuất làm thêm; lệnh chưa xếp lịch như cũ; khả năng đáp ứng, truy nhu cầu theo cùng số.
# Chạy: python tests/live/t327.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-337-shot.js). Đơn vị T327. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state327.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, h=None):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    print(f"{'OK ' if code == expect else 'BAD'} {method} {path} -> {code} {txt[:300] if code != expect or code >= 400 else ''}")
    if code != expect:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T327", "name": "Đơn vị thử hoạch định theo lịch", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Kg", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    ghe, ban, thep, vun = I("GHE", "Ghế", "finished"), I("BAN", "Bàn", "finished"), I("THEP", "Thép", "material"), I("VUN", "Thép vụn", "material")
    nhua, mat = I("KHAY", "Khay đúc từ vụn", "finished"), I("MAT", "Mạt sắt", "material")
    kh = call("POST", "/partners", {"code": "AN", "name": "Công ty An", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    bom = lambda it, m, q, by=None: call("PUT", f"/boms/{it}", {"lines": [{"material_id": m, "quantity": q, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1, "byproducts": by or []})
    by = lambda i, q: {"item_id": i, "quantity": q, "price": 300, "note": None}
    bom(ghe, thep, 2, [by(vun, 0.5), by(mat, 0.1)]); bom(ban, thep, 1); bom(nhua, vun, 1)
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {thep}, {w}, 1000, 1000000)")
    def so(it, q, n, no):
        return call("POST", "/orders", {"kind": "SO", "order_no": no, "order_date": D(0), "delivery_date": D(n), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
                                        "lines": [{"item_id": it, "quantity": q, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})["id"]
    mo = lambda it, q, due: call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": due, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None,
                                                                "lines": [{"id": None, "item_id": it, "quantity": q, "note": None}]})["id"]
    RUN = lambda **k: call("POST", "/mrp/runs", {"date": D(0), "to": D(60), "bucket": "day", **k})
    of = lambda r, c: [(N(o["quantity"]), o["need_date"][:10]) for o in r["orders"] if o["item_code"] == c]
    items = lambda r: {i["item_code"] for i in r["items"]}

    # ---- Phụ phẩm
    so(nhua, 60, 30, "DB01")                                       # cần 60 kg vụn ngày 30
    r = RUN(); check(of(r, "VUN") == [(60, D(30))], "chưa có lệnh ghế: mua đủ 60 vụn")
    m = mo(ghe, 40, D(10)); r = RUN(); check(of(r, "VUN") == [(40, D(30))], "lệnh 40 ghế ngày 10 thu 20 vụn: chỉ mua 40")
    check("MAT" not in items(r), "mạt sắt không ai cần: không hiện trong bảng")
    check(of(RUN(include_byproducts=False), "VUN") == [(60, D(30))], "bỏ chọn tính phụ phẩm: mua đủ 60 như trước")
    so(ghe, 100, 20, "DB02"); r = RUN(); check(of(r, "GHE") == [(60, D(20))] and of(r, "VUN") == [(10, D(30))], "lệnh ghế dự kiến 60 cái thu thêm 30 vụn: chỉ mua 10")
    line = [l for i in r["items"] if i["item_code"] == "VUN" for l in i["lines"]]
    sup = [l for l in line if l["kind"] in ("BY", "BYP")]; check([(l["kind"], N(l["supply"])) for l in sup] == [("BY", 20), ("BYP", 30)], "diễn biến tồn ghi rõ phụ phẩm của lệnh nào")
    # Đã thu hồi một phần
    tv = call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None,
              "description": "Thu hồi", "header_account": "154", "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "production_order_id": m,
              "recovery": True, "lines": [{"item_id": vun, "warehouse_id": w, "to_warehouse_id": None, "description": None, "vat_rate": None, "discount_rate": None, "discount_amount": None, "account": None, "job_id": None,
                                           "quantity": 8, "unit_price": 300, "order_line_id": None}]})
    r = RUN(); check(of(r, "VUN") == [(10, D(30))], "đã nhập kho 8 vụn: còn phải thu 12, tổng không đổi, không tính hai lần")
    v = call("GET", f"/mrp/pegging?kind=MO&doc={m}"); check({x["order_no"] for x in v["sales"]} >= {"DB01", "DB02"}, "lệnh ghế phục vụ cả đơn ghế và đơn khay (qua vụn)")

    # ---- Lịch công đoạn
    wc = call("POST", "/work-centers", {"code": "HAN", "name": "Hàn", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                        "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", f"/routings/{ban}", {"operations": [{"seq": 10, "name": "Hàn", "work_center_id": wc, "setup_hours": 0, "run_hours": 1, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    so(ban, 32, 6, "DB03"); b = mo(ban, 32, D(6)); op = int(sql(f"select id from production_order_operations where order_id = {b}"))
    th = lambda r: [l for i in r["items"] if i["item_code"] == "THEP" for l in i["lines"] if l["kind"] == "MO" and N(l["demand"]) == 32]
    r = RUN(); check(of(r, "BAN") == [] and not any("lịch công đoạn" in x for x in r["warnings"]), "chưa xếp lịch: lấy ngày ghi trên lệnh"); check(th(r)[0]["date"][:10] == D(0), "thép của lệnh bàn cần từ ngày lệnh")
    call("PUT", f"/production-ops/{op}/move", {"date": D(5)})        # 32 giờ: ngày 5 đến ngày 8
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)
    r = RUN(); check(of(r, "BAN") == [], "lịch xong ngày 8, đơn cần ngày 6: không đề xuất làm thêm lệnh bàn")
    t = [x for x in r["warnings"] if "lịch công đoạn" in x]; check(len(t) == 1 and "BAN cần ngày" in t[0], "cảnh báo: " + (t[0] if t else ""))
    check(th(r)[0]["date"][:10] == D(5), "thép của lệnh bàn cần từ ngày 5 theo lịch")
    v = call("GET", f"/mrp/pegging?kind=MO&doc={b}"); check([(x["order_no"], x["late_days"]) for x in v["sales"]] == [("DB03", 2)], "Phục vụ ai: đơn DB03 muộn 2 ngày")
    call("PUT", "/mrp/settings", {"fence_days": None, "advice": True, "tolerance": 0, "horizon": None}); r = RUN(); check(not [x for x in r["advices"] if x["item_code"] == "BAN"], "bật nhắc điều chỉnh: ngày trên lệnh đã đúng nên không nhắc dời, chỉ cảnh báo lịch")
    call("PUT", "/mrp/settings", {"fence_days": None, "advice": False, "tolerance": 0, "horizon": None})
    call("PUT", f"/production-ops/{op}/move", {"date": D(0)}); r = RUN(); check(not any("lịch công đoạn" in x for x in r["warnings"]) and of(r, "BAN") == [], "dời về hôm nay: xong ngày 3, hết cảnh báo")
    sql(f"update production_order_operations set start_date = '{D(-5)}', end_date = '{D(-2)}' where id = {op}; update production_operation_days set day = day - 5 where operation_id = {op}")
    r = RUN(); check(th(r)[0]["date"][:10] == D(0) and not any("lịch công đoạn" in x for x in r["warnings"]), "lịch đã quá hạn mà chưa xong: bỏ lịch, lấy ngày ghi trên lệnh")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("production_plans", "mrp_runs", "mrp_forecasts", "vouchers", "production_orders", "orders", "boms", "routing_operations", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T327'") == "0" and os.path.exists(SP):
        os.remove(SP)
