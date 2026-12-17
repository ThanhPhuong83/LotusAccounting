import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (266 — phụ phẩm, phế liệu thu hồi, vật tư vượt mức bình thường): khai trên định mức, lệnh chụp lại, phiếu nhập thu hồi Nợ 152 / Có 154, bán ngay không qua kho,
# giá thành trừ thu hồi, vật tư vượt mức Nợ 632 / Có 621 do kế toán xác nhận, thẻ giá thành, báo cáo vật tư, huỷ / tính lại, phần đã kết chuyển tháng trước.
# Chạy: python tests/live/t323.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-333-shot.js). Đơn vị T323.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state323.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
N = lambda x: float(x or 0)
if step == "run":
    cid = call("POST", "/companies", {"code": "T323", "name": "Đơn vị thử phế liệu thu hồi", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-09-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Kg": call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000})["id"]
    ghe, thep, inox, vun, mat = I("GHE", "Ghế sắt", "finished", "Cái"), I("THEP", "Thép ống", "material"), I("INOX", "Ống inox", "material"), I("VUN", "Thép vụn", "material"), I("MAT", "Mạt sắt", "material")
    dv = I("DV", "Dịch vụ", "service")
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    ja, jb = (call("POST", "/jobs", {"code": c, "name": n, "is_active": True})["id"] for c, n in (("A", "Đơn A"), ("B", "Đơn B")))
    ln = lambda m, q, subs=(): {"material_id": m, "quantity": q, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": list(subs)}
    by = lambda i, q, p=None: {"item_id": i, "quantity": q, "price": p, "note": None}
    bom = lambda lines, bys=None, e=200, **k: call("PUT", f"/boms/{ghe}", {"lines": lines, "reason": "thử", "base_quantity": 100, "byproducts": bys, **k}, expect=e)

    def tv(t, date, acc, lines, order=None, job=None, expect=200, **k):
        r = call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": ncc if acc == "331" else None, "partner_name": None, "partner_address": None, "contact_person": None,
                                             "description": t + " thử 323", "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
                                             "exchange_rate": 1, "cost_method": "value", "costs": None, "production_order_id": order, **k,
                                             "lines": [{"item_id": i, "warehouse_id": w, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": job,
                                                        "order_line_id": None} for i, q, p in lines]}, expect=expect)
        return r["id"] if expect == 200 else r

    def pk(date, debit, credit, amount, job=None):
        return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None, "description": "thử 323",
                                          "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": "thử", "partner_id": None, "job_id": job}]})["id"]

    bal = lambda acc, to="2026-12-31": N(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%' and posting_date <= '{to}'"))

    # ---- Khai phụ phẩm trên định mức
    L = [ln(thep, 200, [{"material_id": inox, "factor": 1, "priority": 1, "valid_from": None, "valid_to": None, "note": None}])]
    bom(L, [by(ghe, 1)], 400); bom(L, [by(vun, 0)], 400); bom(L, [by(vun, 1), by(vun, 2)], 400); bom(L, [by(dv, 1)], 400); bom(L, [by(vun, 1, -1)], 400)
    bom(L, [by(vun, 10, 300), by(mat, 2)])
    s = call("GET", f"/boms/{ghe}/sets"); check([(x["item_code"], N(x["quantity"]), x["price"] and N(x["price"])) for x in s["byproducts"]] == [("VUN", 10, 300), ("MAT", 2, None)], "định mức 100 ghế: thu 10 kg vụn giá 300, 2 kg mạt chưa ước giá")
    bom([ln(thep, 400, L[0]["substitutes"])], base_quantity=200); s = call("GET", f"/boms/{ghe}/sets"); top = max(s["versions"], key=lambda v: v["version_no"])["id"]
    check([N(x["quantity"]) for x in s["byproducts"] if x["version_id"] == top] == [20, 4], "sửa định mức không gửi phụ phẩm: giữ, quy theo 200 ghế")

    # ---- Tháng 10: lệnh A 100 ghế, lệnh B 100 ghế chưa xong
    tv("NK", "2026-10-01", "331", [(thep, 5000, 1000), (inox, 500, 1500)])
    lsx = lambda q, d, job: call("POST", "/production-orders", {"code": None, "order_date": d, "due_date": None, "job_id": job, "warehouse_id": w, "finished_warehouse_id": w, "description": None, "lines": [{"item_id": ghe, "quantity": q, "note": None}]})["id"]
    a, b = lsx(100, "2026-10-02", ja), lsx(100, "2026-10-02", jb)
    tv("XK", "2026-10-03", "621", [(thep, 240, 0)], a, ja); tv("NK", "2026-10-20", "621", [(thep, 10, 1000)], a, ja); tv("XK", "2026-10-04", "621", [(inox, 20, 0)], a, ja)   # 230 + 20 inox thay = 250
    tv("XK", "2026-10-05", "621", [(thep, 230, 0)], b, jb)
    pk("2026-10-31", "622", "3341", 50000, ja); pk("2026-10-31", "622", "3341", 20000, jb)
    det = lambda o: call("GET", f"/production-orders/{o}")
    call("POST", f"/production-orders/{a}/completions", {"date": "2026-10-25", "lines": [{"line_id": det(a)["lines"][0]["id"], "quantity": 100, "note": None}]})
    bp = {x["item_code"]: x for x in det(a)["byproducts"]}; check((N(bp["VUN"]["planned"]), N(bp["VUN"]["expected"]), N(bp["VUN"]["price"]), N(bp["VUN"]["recovered"])) == (10, 10, 300, 0) and N(bp["MAT"]["planned"]) == 2, "lệnh chụp phụ phẩm dự kiến: 10 kg vụn, 2 kg mạt")

    # ---- Phiếu thu hồi
    tv("XK", "2026-10-25", "621", [(thep, 1, 0)], a, ja, 400, recovery=True); tv("NK", "2026-10-25", "621", [(vun, 1, 300)], a, ja, 400, recovery=True)
    rec = tv("NK", "2026-10-25", "154", [(vun, 12, 300)], a, ja, recovery=True)
    check(call("GET", f"/trade-vouchers/{rec}")["header"]["recovery"] is True, "phiếu giữ dấu thu hồi")
    check(sql(f"select string_agg(account || ':' || debit || ':' || credit, ' ' order by id) from ledger_entries where voucher_id = {rec}") == "152:3600.00:0.00 154:0.00:3600.00", "hạch toán Nợ 152 / Có 154 3.600")
    bp = {x["item_code"]: x for x in det(a)["byproducts"]}; check((N(bp["VUN"]["recovered"]), N(bp["VUN"]["amount"])) == (12, 3600), "lệnh: đã thu 12 kg, 3.600 đ")
    pk("2026-10-26", "1111", "154", 1000, ja)  # bán mạt sắt tại xưởng, không qua kho
    tv("NK", "2026-10-27", "154", [(vun, 1, 300)], recovery=True)  # thu hồi không ghi vụ việc

    # ---- Chưa khai mức vượt: không gợi ý
    info = call("GET", "/costing?year=2026&month=10"); ex = info["excess"]
    check(ex["rate"] is None and all(N(r["suggest_amount"]) == 0 for r in ex["rows"]) and len(ex["rows"]) == 3, "chưa khai mức vượt: có danh sách vật tư đã xuất, không gợi ý")
    check((N(info["recovered"]), N(info["wip_before"])) == (4900, 0), "thu hồi tháng 10: 3.600 + 1.000 + 300; dở dang đầu kỳ 0")
    cs = lambda r: call("PUT", "/system/settings", {"material_excess_rate": r})
    call("PUT", "/system/settings", {"material_excess_rate": 1.234}, expect=400)
    check(N(cs(5)["material_excess_rate"]) == 5 and N(cs(None)["material_excess_rate"]) == 5 and cs(-1)["material_excess_rate"] is None and cs(0)["material_excess_rate"] == 0 and N(cs(5)["material_excess_rate"]) == 5, "mức vượt: để trống là giữ, số âm là bỏ khai, 0 là hợp lệ")
    ex = call("GET", "/costing?year=2026&month=10")["excess"]; R = {(r["order_code"], r["item_code"]): r for r in ex["rows"]}; oa, ob = det(a)["code"], det(b)["code"]
    check((N(R[(oa, "THEP")]["suggest_quantity"]), N(R[(oa, "THEP")]["suggest_amount"])) == (40, 40000), "lệnh A: dùng 230 + 20 inox thay, mức bình thường 200 × 1,05 = 210: vượt 40 kg, 40.000 đ")
    check(N(R[(ob, "THEP")]["suggest_quantity"]) == 20, "lệnh B chưa xong: so định mức cả lệnh 210, vượt 20 kg")
    check((N(R[(oa, "THEP")]["quantity"]), N(R[(oa, "THEP")]["amount"])) == (230, 230000), "số đã xuất trừ nhập lại")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid}"); input("Enter để kết thúc…"); sys.exit(0)

    # ---- Tính giá thành tháng 10 theo vụ việc
    E = lambda amount, reason="Cắt hỏng do máy", o=a, m=thep, j=ja: {"order_id": o, "material_id": m, "account": "621", "job_id": j, "amount": amount, "reason": reason}
    prod = {"item_id": ghe, "warehouse_id": w, "quantity": 100, "coefficient": 1}
    body = lambda exc: {"year": 2026, "month": 10, "mode": "job", "wip_method": "manual", "wip_closing": 0, "products": [], "excess": exc,
                        "pools": [{"job_id": ja, "wip_closing": 0, "products": [prod]}, {"job_id": jb, "wip_closing": 250000, "products": []}]}
    call("POST", "/costing/preview", body([E(30000, "")]), 400); call("POST", "/costing/preview", body([E(230001)]), 400); call("POST", "/costing/preview", body([E(1, j=None)]), 400)
    call("POST", "/costing/preview", body([E(1), E(2)]), 400); call("POST", "/costing/preview", body([E(10.5)]), 400); call("POST", "/costing/preview", {**body([E(1)]), "excess_account": "642"}, 400)
    pv = call("POST", "/costing/preview", body([])); check((N(pv["total"]), N(pv["recovered"]), N(pv["recovered_unassigned"]), N(pv["excess_total"])) == (230000 + 30000 + 50000 - 4600, 4600, 300, 0), "không ghi vượt: giá thành A = 310.000 − thu hồi 4.600; 300 đ không ghi vụ việc chưa trừ")
    r = call("POST", "/costing/run", body([E(30000)])); d = call("GET", "/costing?year=2026&month=10"); det10 = d["run"]["detail"]
    check((N(r["total"]), N(det10["excess_total"]), N(det10["excess"][0]["quantity"])) == (275400, 30000, 30), "kế toán nhập 30.000: giá thành A 275.400")
    xv = r["excess_voucher_id"]; check(sql(f"select string_agg(account || ':' || debit || ':' || credit || ':' || job_id, ' ' order by id) from ledger_entries where voucher_id = {xv}") == f"632:30000.00:0.00:{ja} 621:0.00:30000.00:{ja}", "phiếu kế toán Nợ 632 / Có 621 đúng vụ việc")
    check((bal("621", "2026-10-31"), bal("622", "2026-10-31"), bal("154", "2026-10-31"), bal("155", "2026-10-31")) == (0, 0, 249700, 275400), "621, 622 hết số dư; 154 còn dở dang B 250.000 − 300; 155 = giá thành")
    check(d["run"]["stale"] is False, "tính xong không báo số liệu đã đổi")
    call("DELETE", f"/vouchers/{xv}", expect=400); call("POST", f"/vouchers/{xv}/unpost", {}, expect=400)
    card = call("GET", "/reports/cost-card?year=2026&month=10"); p = next(x for x in card["pools"] if x["job_code"] == "A"); m = p["elements"][0]
    check((N(p["recovered"]), N(p["cost"]), N(p["total"]), N(m["cost"]), N(m["recovered"]), N(m["product_cost"])) == (4600, 280000, 275400, 230000, 4600, 225400), "thẻ giá thành A: NVL 230.000 − thu hồi 4.600 = 225.400")
    h = call("GET", "/reports/cost-history?year=2026")["months"][0]; check((N(h["recovered"]), N(h["excess"]), N(h["total"])) == (4600, 30000, 275400), "lịch sử giá thành có cột thu hồi, vượt mức")
    u = call("GET", "/reports/material-usage?from=2026-10-01&to=2026-10-31"); check([x["item_code"] for x in u["products"]] == ["GHE"], "báo cáo vật tư: thép vụn không phải thành phẩm")

    # ---- Huỷ, tính lại
    call("DELETE", "/costing?year=2026&month=10"); check(sql(f"select count(*) from vouchers where id = {xv}") == "0" and sql(f"select count(*) from costing_excess where company_id = {cid}") == "0" and bal("632") == 0, "huỷ tính giá thành: xoá cả phiếu vượt mức")
    simple = {"year": 2026, "month": 10, "mode": "simple", "wip_method": "material", "wip_quantity": 100, "wip_closing": 0, "products": [prod], "excess": [E(30000)]}
    pv = call("POST", "/costing/preview", simple); wip = N(pv["wip_closing"]); nvl = 230000 + 30000 + 230000 - 30000 - 4900; check((wip, N(pv["total"])) == (round(nvl / 2), nvl + 70000 - round(nvl / 2)), "giản đơn, dở dang theo NVL: tính trên NVL đã trừ vượt mức và mọi khoản thu hồi")
    call("POST", "/costing/run", body([E(30000)]))

    # ---- Tháng 11: lệnh B xong, phần vượt đã vào dở dang tháng 10
    call("POST", f"/production-orders/{b}/completions", {"date": "2026-11-10", "lines": [{"line_id": det(b)["lines"][0]["id"], "quantity": 100, "note": None}]})
    ex = call("GET", "/costing?year=2026&month=11")["excess"]; check(ex["rows"] == [] and [(c["order_code"], N(c["quantity"])) for c in ex["carried"]] == [(ob, 20)], "tháng 11: 20 kg vượt của lệnh B đã kết chuyển tháng 10, chỉ nêu, không gợi ý")
    tv("XK", "2026-11-12", "621", [(thep, 15, 0)], b, jb); ex = call("GET", "/costing?year=2026&month=11")["excess"]
    check((N(ex["rows"][0]["suggest_quantity"]), N(ex["carried"][0]["quantity"])) == (15, 20), "xuất thêm 15 kg: gợi ý 15 kg còn trên 621, nêu 20 kg tháng trước")
    tv("XK", "2026-11-13", "621", [(thep, 5, 0)]); ex = call("GET", "/costing?year=2026&month=11")["excess"]; free = next(x for x in ex["rows"] if x["order_id"] is None)
    check(N(free["suggest_amount"]) == 0 and N(free["amount"]) == 5000, "xuất không theo lệnh: không gợi ý nhưng vẫn chọn ghi được")
    pb = {"year": 2026, "month": 11, "mode": "job", "wip_method": "manual", "wip_closing": 0, "products": [], "excess": [E(15000, "Hỏng khuôn", b, j=jb), E(5000, "Thử máy", None, j=None)], "pools": [{"job_id": jb, "wip_closing": 0, "products": [prod]}]}
    r = call("POST", "/costing/run", pb); check(N(r["total"]) == 250000 and bal("621") == 0 and bal("632") == 50000, "tháng 11: 15.000 theo lệnh + 5.000 ngoài lệnh vào 632, giá thành B 250.000")

    # ---- Giá thành theo đơn hàng
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-10-01", "delivery_date": "2026-12-01", "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                  "lines": [{"item_id": ghe, "quantity": 100, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})["id"]
    sql(f"update orders set job_id = {ja} where id = {so}"); o = call("GET", "/reports/order-costing?asOf=2026-12-31")[0]
    check((N(o["output"]), N(o["incurred"]), N(o["wip"])) == (275400, 275400, 0), "giá thành theo đơn: đã ra 275.400, thu hồi không tính là giá thành đã ra")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "orders", "boms", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T323'") == "0" and os.path.exists(SP):
        os.remove(SP)
