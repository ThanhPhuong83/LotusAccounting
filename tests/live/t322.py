import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (265 — vật tư thay thế, hao cố định mỗi lệnh): khai trên định mức, lệnh chụp lại, gợi ý xuất khi thiếu tồn, quy đổi khi so định mức, thời gian cho phép,
# hoạch định ghi chú vật tư thay, tính vật tư cần xuất, báo cáo vật tư so định mức, vật tư dùng ở đâu.
# Chạy: python tests/live/t322.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-332-shot.js). Đơn vị T322.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state322.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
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


def day(n):
    return (datetime.date.today() + datetime.timedelta(days=n)).isoformat()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
if step == "run":
    cid = call("POST", "/companies", {"code": "T322", "name": "Đơn vị thử vật tư thay", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": day(-60), "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w, w2 = (call("POST", "/warehouses", {"code": c, "name": c, "address": None, "is_active": True})["id"] for c in ("K1", "K2"))
    I = lambda c, n, t, u="Mét": call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000})["id"]
    ban, va, vb, vc, vit = I("BAN", "Bàn bọc vải", "finished", "Cái"), I("VA", "Vải A", "material"), I("VB", "Vải B", "material"), I("VC", "Vải C", "material"), I("VIT", "Vít", "material", "Cái")
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    sub = lambda m, f=1, p=1, **k: {"material_id": m, "factor": f, "priority": p, "valid_from": None, "valid_to": None, "note": None, **k}
    ln = lambda m, q, fixed=0, subs=(), loss=0: {"material_id": m, "quantity": q, "loss_rate": loss, "note": None, "fixed_loss": fixed, "substitutes": list(subs)}
    bom = lambda lines, e=200, **k: call("PUT", f"/boms/{ban}", {"lines": lines, "reason": "thử", **k}, expect=e)

    def tv(t, date, acc, lines, order=None, expect=200):
        r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": kh if acc == "331" else None, "partner_name": None, "partner_address": None, "contact_person": None,
                                             "description": t + " thử 322", "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
                                             "exchange_rate": 1, "cost_method": "value", "costs": None, "production_order_id": order,
                                             "lines": [{"item_id": i, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None,
                                                        "order_line_id": None} for i, q, p, wh in lines]}, expect=expect)
        return r["id"] if expect == 200 else r

    # ---- Kiểm nhập
    bom([ln(va, 2.5, subs=[sub(va)])], 400); bom([ln(va, 2.5, subs=[sub(ban)])], 400); bom([ln(va, 2.5, subs=[sub(vb), sub(vb)])], 400); bom([ln(va, 2.5, subs=[sub(vb, 0)])], 400)
    bom([ln(va, 2.5, -1)], 400); bom([ln(va, 2.5, subs=[sub(vb, valid_from=day(5), valid_to=day(1))])], 400)
    # 1 bàn: 2,5 m vải A (thay bằng B × 1,1; C × 1, ưu tiên sau, chỉ tới hôm qua), hao cố định 8 m mỗi lệnh; 4 vít.
    bom([ln(va, 250, 8, [sub(vb, 1.1), sub(vc, 1, 2, valid_to=day(-1))]), ln(vit, 400)], base_quantity=100)
    s = call("GET", f"/boms/{ban}/sets"); check(float(next(l for l in s["lines"] if l["material_code"] == "VA")["fixed_loss"]) == 8 and [(x["material_code"], float(x["factor"])) for x in s["substitutes"]] == [("VB", 1.1), ("VC", 1)], "định mức giữ hao cố định, vật tư thay")
    u = call("GET", f"/boms/where-used/{vb}"); check(len(u) == 1 and "thay cho VA" in u[0]["bom"] and float(u[0]["per_unit"]) == 2.75, "vật tư dùng ở đâu: có cả vai trò thay thế")

    tv("NK", day(-30), "331", [(va, 208, 1000, w), (va, 900, 1000, w2), (vb, 500, 1200, w), (vc, 500, 900, w), (vit, 5000, 10, w)])
    ex = {x["item_code"]: float(x["quantity"]) for x in call("POST", "/boms/explode", {"warehouse_id": w, "date": day(0), "products": [{"item_id": ban, "quantity": 100}]})}; check(ex == {"VA": 258, "VIT": 400}, "tính vật tư cần xuất: 250 + 8 hao cố định")

    # ---- Lệnh chụp lại, gợi ý khi thiếu
    lsx = lambda q, d=0: call("POST", "/production-orders", {"code": None, "order_date": day(d), "due_date": None, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None, "lines": [{"item_id": ban, "quantity": q, "note": None}]})["id"]
    o1 = lsx(100, -10); mat = lambda o: {m["item_code"]: m for m in call("GET", f"/production-orders/{o}")["materials"]}
    m = mat(o1); check((float(m["VA"]["norm_planned"]), float(m["VA"]["to_issue"]), m["VA"]["has_substitute"]) == (258, 258, True), "lệnh: định mức gồm 8 m hao cố định")
    plan = lambda o, d=0: {x["item_code"]: x for x in call("GET", f"/production-orders/{o}/issue-plan?date={day(d)}")}
    p = plan(o1); a = p["VA"]; check((float(a["on_hand"]), float(a["suggest"])) == (208, 208) and [(x["item_code"], float(x["suggest"])) for x in a["substitutes"]] == [("VB", 55)], "gợi ý: 208 m A + 55 m B (thiếu 50 × 1,1); C hết thời gian cho phép")
    check([x["item_code"] for x in plan(o1, -2)["VA"]["substitutes"]] == ["VB", "VC"] and float(p["VIT"]["suggest"]) == 400 and p["VIT"]["substitutes"] == [], "ngày trong thời gian cho phép: có cả C; vít đủ tồn")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": day(0), "delivery_date": day(5), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
                                 "lines": [{"item_id": ban, "quantity": 1000, "unit_price": 1000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})
        print(f"UI cid={cid}"); input("Enter để kết thúc…"); sys.exit(0)
    bom([ln(va, 250), ln(vit, 400)], base_quantity=100); check(float(mat(o1)["VA"]["norm_planned"]) == 258 and len(plan(o1)["VA"]["substitutes"]) == 1, "đổi định mức sau: lệnh giữ hao cố định, vật tư thay lúc lập")

    # ---- Xuất thay, so định mức
    x1 = tv("XK", day(-5), "621", [(va, 208, 0, w), (vb, 55, 0, w), (vit, 400, 0, w)], o1)
    m = mat(o1); check((float(m["VA"]["covered"]), float(m["VA"]["to_issue"])) == (50, 0) and (float(m["VB"]["replacing"]), m["VB"]["replaces"], m["VB"]["in_norm"], float(m["VB"]["over_norm"])) == (55, ["VA"], False, 0), "55 m B quy ra 50 m A: lệnh đã xuất đủ")
    check(call("GET", f"/production-orders/{o1}/issue-plan") == [], "không còn gì phải xuất")
    call("POST", f"/production-orders/{o1}/completions", {"date": day(-4), "lines": [{"line_id": call("GET", f"/production-orders/{o1}")["lines"][0]["id"], "quantity": 40, "note": None}]})
    m = mat(o1); check((float(m["VA"]["norm_completed"]), float(m["VA"]["over_norm"])) == (108, 150), "hoàn thành 40: định mức 100 + 8 hao cố định; chênh lệch tính trên A đã gồm phần thay")
    # Xuất C sau thời gian cho phép: không quy đổi, hiện ngoài định mức.
    o2 = lsx(10); check(len(plan(o2)["VA"]["substitutes"]) == 0, "định mức mới không khai vật tư thay: lệnh mới không gợi ý")
    tv("XK", day(0), "621", [(vc, 5, 0, w)], o1); m = mat(o1); check((float(m["VC"]["replacing"]), float(m["VC"]["over_norm"])) == (0, 5), "xuất C sau thời gian cho phép: vẫn là ngoài định mức")

    # ---- Báo cáo vật tư so định mức
    tv("NK", day(-3), "154", [(ban, 40, 5000, w)])
    r = {x["item_code"]: x for x in call("GET", f"/reports/material-usage?from={day(-20)}&to={day(-1)}")["materials"]}
    check("VB" not in r and (float(r["VA"]["actual_qty"]), float(r["VA"]["substituted_qty"]), float(r["VA"]["standard_qty"])) == (258, 50, 108), f"báo cáo: B gộp vào A (208 + 50), định mức 40 × 2,5 + 8")
    check(abs(float(r["VA"]["actual_value"]) - (208 * 1000 + 55 * 1200)) < 1, "giá trị thực tế giữ nguyên tiền đã xuất của B")

    # ---- Hoạch định: hao cố định theo lệnh dự kiến, ghi chú vật tư thay
    bom([ln(va, 250, 8, [sub(vb, 1.1)]), ln(vit, 400)], base_quantity=100); sql(f"update production_orders set status = 'done' where company_id = {cid}")
    call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": day(0), "delivery_date": day(5), "partner_id": kh, "description": None, "status": "open", "valid_until": None,
                             "lines": [{"item_id": ban, "quantity": 1080, "unit_price": 1000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})
    rid = call("POST", "/mrp/runs", {"date": day(0), "to": day(30), "bucket": "day"})["id"]; it = {x["item_code"]: x for x in call("GET", f"/mrp/runs/{rid}")["items"]}
    check(float(it["VA"]["demand"]) == 2508 and "VB còn 445 Mét (1 = 1,1)" in it["VA"]["substitutes"] and float(it["VA"]["planned"]) == 2508 - 900, f"hoạch định: cần làm 1.000 (bán 1.080, tồn 40, đã hoàn thành chưa nhập 40) × 2,5 + 8; ghi chú vật tư thay, không trừ vào số cần mua ({it['VA']['substitutes']})")
    check(it["VIT"]["substitutes"] is None, "vít không có vật tư thay")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "vouchers", "production_orders", "orders", "boms", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T322'") == "0" and os.path.exists(SP):
        os.remove(SP)
