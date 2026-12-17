import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (268 — giữ kế hoạch ổn định, nhắc điều chỉnh, truy nhu cầu): tắt thì hoạch định như cũ; nhắc kéo sớm / dời muộn / giảm / không cần / quá hạn; áp dụng cho lệnh sản xuất
# (dời ngày, giảm số, huỷ), chặn đơn mua, chặn lệnh đã đổi; số ngày giữ nguyên của đơn vị và của mặt hàng, trong bảng kế hoạch; đơn mua / lệnh phục vụ đơn bán nào và ngược lại.
# Chạy: python tests/live/t325.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-335-shot.js). Đơn vị T325. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state325.json")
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
MON = TODAY + datetime.timedelta(days=7 - TODAY.weekday())
M = lambda n: (MON + datetime.timedelta(days=n)).isoformat()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T325", "name": "Đơn vị thử nhắc điều chỉnh", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    ITEM = lambda c, n, t, **k: {"code": c, "name": n, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k}
    I = lambda c, n, t, e=200, **k: (call("POST", "/items", ITEM(c, n, t, **k), expect=e) or {}).get("id")
    tu, ghe, ban = I("TU", "Tủ sắt", "finished"), I("GHE", "Ghế sắt", "finished", supply_type="make"), I("BAN", "Bàn sắt", "finished", supply_type="make")
    thep, son, oc, keo = I("THEP", "Thép tấm", "material"), I("SON", "Sơn", "goods"), I("OC", "Ốc vít", "goods"), I("KEO", "Keo", "goods")
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True, **k})["id"]
    k1, k2, ncc = P("AN", "Công ty An"), P("BINH", "Công ty Bình"), P("THEPVIET", "Thép Việt")
    call("PUT", f"/boms/{tu}", {"lines": [{"material_id": thep, "quantity": 3, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1})
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {thep}, {w}, 10, 10000)")
    def order(kind, partner, item, q, date, no=None):
        return call("POST", "/orders", {"kind": kind, "order_no": no, "order_date": min(date, TODAY.isoformat()), "delivery_date": date, "partner_id": partner, "description": None, "status": "open", "valid_until": None,
                                        "lines": [{"item_id": item, "quantity": q, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})["id"]
    mo = lambda lines, od, due: call("POST", "/production-orders", {"code": None, "order_date": od, "due_date": due, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None,
                                                                    "lines": [{"item_id": i, "quantity": q, "note": None} for i, q in lines]})["id"]
    s1, s2 = order("SO", k1, tu, 6, D(12), "DB01"), order("SO", k2, tu, 4, D(20), "DB02")
    m1 = mo([(tu, 10)], D(3), D(16))                                        # cần ngày 12, đang ghi 16
    p1 = order("PO", ncc, thep, 20, D(8), "DM01")                          # lệnh cần thép ngày 3, đơn mua về ngày 8
    order("SO", k1, son, 50, D(30), "DB03"); p2 = order("PO", ncc, son, 50, D(10), "DM02")     # về sớm 20 ngày
    order("SO", k1, oc, 60, D(10), "DB04"); p3 = order("PO", ncc, oc, 100, D(10), "DM03")      # dư 40
    p4 = order("PO", ncc, keo, 40, D(9), "DM04")                                             # không ai cần
    order("SO", k2, ban, 12, D(25), "DB05"); m2 = mo([(ban, 20)], D(1), D(5))                  # dời muộn và dư 8
    m3 = mo([(ghe, 5)], D(0), D(10))                                                        # không ai cần
    RUN = lambda **k: call("POST", "/mrp/runs", {"date": TODAY.isoformat(), "to": D(60), "bucket": "day", **k})
    SET = lambda e=200, **k: call("PUT", "/mrp/settings", {"fence_days": None, "advice": False, "tolerance": 0, "horizon": None, **k}, expect=e)
    adv = lambda r: {(a["action"], a["item_code"]): a for a in r["advices"]}
    of = lambda r, code: [(N(o["quantity"]), o["need_date"][:10], o["late"]) for o in sorted((o for o in r["orders"] if o["item_code"] == code), key=lambda o: o["need_date"])]

    # ---- Chưa bật: như cũ
    r0 = RUN(); check(r0["advices"] == [] and of(r0, "TU") == [(6, D(12), False)] and of(r0, "THEP")[0][:2] == (20, D(3)), "chưa bật: đề xuất thêm 6 tủ, 20 thép như trước, không có dòng nhắc")
    s = call("GET", "/mrp/settings"); check(s["fence_days"] is None and s["advice"] is False, "mặc định không giữ ngày, không nhắc")
    for bad in ({"fence_days": 0}, {"fence_days": 366}, {"tolerance": -1}, {"horizon": 0}): SET(400, **bad)
    SET(advice=True)
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid}"); input("Enter để kết thúc…"); sys.exit(0)

    # ---- Các loại nhắc
    r = RUN(); a = adv(r)
    check(of(r, "TU") == [] and of(r, "THEP") == [], "bật: dùng lệnh và đơn mua đang có, không đề xuất thêm")
    check(set(a) == {("in", "TU"), ("in", "THEP"), ("out", "SON"), ("reduce", "OC"), ("cancel", "KEO"), ("out", "BAN"), ("reduce", "BAN"), ("cancel", "GHE")}, "đủ tám dòng nhắc: " + str(sorted(a)))
    check((a["in", "TU"]["old_date"][:10], a["in", "TU"]["new_date"][:10]) == (D(16), D(12)) and "DB01" in a["in", "TU"]["reason"], "lệnh tủ: từ ngày 16 kéo về ngày 12 vì đơn bán DB01")
    check((a["in", "THEP"]["new_date"][:10], a["in", "THEP"]["doc_no"], a["in", "THEP"]["partner_name"]) == (D(3), "DM01", "Thép Việt") and "Lệnh" in a["in", "THEP"]["reason"] or "lệnh" in a["in", "THEP"]["reason"], "thép: kéo về ngày 3 cho lệnh sản xuất")
    check(a["out", "SON"]["new_date"][:10] == D(30) and N(a["reduce", "OC"]["new_quantity"]) == 60 and N(a["cancel", "KEO"]["new_quantity"]) == 0, "sơn dời đến ngày 30; ốc còn 60; keo không cần")
    check(a["out", "BAN"]["new_date"][:10] == D(25) and N(a["reduce", "BAN"]["new_quantity"]) == 12, "bàn: dời đến ngày 25, giảm còn 12")
    SET(advice=True, tolerance=5); check(("in", "TU") not in adv(RUN()) and ("out", "SON") in adv(RUN()), "bỏ qua lệch dưới 5 ngày: tủ lệch 4 không nhắc")
    SET(advice=True, horizon=3); x = RUN(); check(of(x, "TU") == [(6, D(12), False)], "kéo sớm tối đa 3 ngày: lệnh muộn 4 ngày thì đề xuất làm thêm")
    SET(advice=True)
    sql(f"update orders set delivery_date = '{D(-3)}', order_date = '{D(-9)}' where id = {p1}"); x = adv(RUN(date=D(3))); check(("overdue", "THEP") in x or ("out", "THEP") in x, "đơn mua quá ngày chưa nhận được nhắc"); sql(f"update orders set delivery_date = '{D(8)}', order_date = '{TODAY}' where id = {p1}")

    # ---- Truy nhu cầu
    PEG = lambda k, d, e=200: call("GET", f"/mrp/pegging?kind={k}&doc={d}", expect=e)
    v = PEG("PO", p1); check([(x["order_no"], x["partner_code"], x["late_days"]) for x in v["sales"]] == [("DB01", "AN", 9), ("DB02", "BINH", 1)], "đơn mua thép muộn 5 ngày: lệnh xong muộn theo, DB01 muộn 9 ngày, DB02 muộn 1 ngày")
    check([(x["level"], x["kind"]) for x in v["serves"]] == [(0, "MO"), (1, "SO"), (1, "SO")] and v["sources"] == [], "đơn mua → lệnh sản xuất → hai đơn bán")
    v = PEG("SO", s2); check([(x["level"], x["kind"], N(x["quantity"])) for x in v["sources"]] == [(0, "MO", 4), (1, "OH", 10), (1, "PO", 20)], "đơn bán DB02 lấy từ lệnh, lệnh lấy thép ở tồn kho và đơn mua")
    v = PEG("MO", m1); check(len(v["sales"]) == 2 and len(v["sources"]) == 2, "từ lệnh xem được cả hai phía")
    check(PEG("PO", p4)["serves"][0]["kind"] == "FREE" and PEG("PO", p4)["sales"] == [], "đơn mua keo chưa gắn nhu cầu nào"); PEG("PO", s1, 404); PEG("XX", 1, 400)
    seq = r0["orders"][0]["seq"]; v = call("GET", f"/mrp/runs/{r0['id']}/pegging?kind=PLAN&doc={seq}"); check(len(v["serves"]) > 0, "lệnh dự kiến của lần chạy cũ cũng truy được")
    other = call("GET", f"/mrp/pegging?kind=PO&doc={p1}", expect=404, h={**H, "X-Company-Id": "1"})

    # ---- Áp dụng
    AP = lambda ids, e=200, rid=None, **k: call("POST", f"/mrp/runs/{rid or r['id']}/advices/apply", {"ids": ids, **k}, expect=e)
    r = RUN(); a = adv(r); po = lambda i: call("GET", f"/production-orders/{i}")
    AP([], 400); AP([a["out", "SON"]["id"]], 400); AP([999999999], 404)
    t = AP([a["in", "TU"]["id"]]); d = po(m1); check((d["order_date"][:10], d["due_date"][:10]) == (D(0), D(12)), "kéo sớm 4 ngày: xong ngày 12, ngày lệnh lùi theo nhưng không trước hôm nay: " + t[0]["text"])
    AP([a["in", "TU"]["id"]], 409)
    AP([a["out", "BAN"]["id"], a["reduce", "BAN"]["id"]]); d = po(m2); check((d["order_date"][:10], d["due_date"][:10], N(d["lines"][0]["quantity"])) == (D(21), D(25), 12), "lệnh bàn: ngày xong 25, ngày lệnh 21, còn 12")
    AP([a["cancel", "GHE"]["id"]]); check(po(m3)["status"] == "cancelled", "lệnh ghế không còn cần: đã huỷ")
    x = call("GET", f"/mrp/runs/{r['id']}"); check(sum(1 for z in x["advices"] if z["applied_at"]) == 4, "lần chạy ghi lại bốn dòng đã áp dụng")
    r = RUN(); a = adv(r); check(not [k for k in a if k[1] in ("TU", "BAN", "GHE")], "chạy lại: không còn nhắc ba lệnh đã sửa")
    # Lệnh đã đổi sau khi chạy; lệnh nhiều mặt hàng; lệnh đã làm dở
    m4 = mo([(ghe, 5)], D(0), D(10)); r = RUN(); a = adv(r); sql(f"update production_orders set due_date = '{D(11)}' where id = {m4}"); AP([a["cancel", "GHE"]["id"]], 409, r["id"])
    call("POST", f"/production-orders/{m4}/completions", {"date": TODAY.isoformat(), "lines": [{"line_id": po(m4)["lines"][0]["id"], "quantity": 1, "note": None}]})
    r = RUN(); AP([adv(r)["cancel", "GHE"]["id"]], 400, r["id"]); call("POST", f"/production-orders/{m4}/status", {"status": "done"})
    order("SO", k1, ghe, 10, D(15), "DB06"); order("SO", k1, ban, 5, D(40), "DB07"); m5 = mo([(ghe, 10), (ban, 5)], D(2), D(15)); r = RUN(); a = adv(r)
    check(("out", "BAN") in a and ("in", "GHE") not in a, "lệnh hai mặt hàng: ghế cần đúng ngày, bàn cần muộn hơn"); AP([a["out", "BAN"]["id"]], 400, r["id"])

    # ---- Số ngày giữ nguyên
    que = I("QUE", "Que hàn", "goods"); I("X1", "x", "goods", 400, fence_days=-1); I("X1", "x", "goods", 400, fence_days=366)
    order("SO", k1, que, 30, D(2), "DB08"); check(of(RUN(), "QUE") == [(30, D(2), False)], "không giữ: đề xuất đúng ngày 2")
    SET(advice=True, fence_days=7); r = RUN(); check(of(r, "QUE") == [(30, D(7), True)] and any("khoảng giữ nguyên" in x and "QUE thiếu 30" in x for x in r["warnings"]), "giữ 7 ngày: đề xuất dời ra ngày thứ 7, đánh dấu trễ, có cảnh báo")
    call("PUT", f"/items/{que}", ITEM("QUE", "Que hàn", "goods", fence_days=0)); check(of(RUN(), "QUE") == [(30, D(2), False)], "mặt hàng khai 0: không giữ dù đơn vị giữ 7 ngày")
    call("PUT", f"/items/{que}", ITEM("QUE", "Que hàn", "goods", fence_days=4)); check(of(RUN(), "QUE")[0][1] == D(4), "mặt hàng khai 4 ngày: theo số riêng"); check(call("GET", "/mrp/settings")["own_fence"] == 1, "đếm mặt hàng khai riêng")
    # Bảng kế hoạch: kỳ nằm trọn trong khoảng giữ nguyên thì đề xuất không đổi số đang có
    kho = I("KHUNG", "Khung", "finished", supply_type="make"); order("SO", k1, kho, 100, M(2), "DB09"); SET(advice=True, fence_days=14)
    pid = call("POST", "/production-plans", {"name": "KH", "from": M(0), "to": M(27), "bucket": "week", "warehouse_id": None, "item_ids": [kho]})["id"]
    q = lambda g: [N(c["quantity"]) for c in g["items"][0]["cells"]]
    check(q(call("GET", f"/production-plans/{pid}")["grid"]) == [0, 100, 0, 0], "lập kế hoạch: tuần trong khoảng giữ để trống, đề xuất dồn sang tuần sau")
    g = call("POST", f"/production-plans/{pid}/preview", {"item_ids": [kho], "cells": [{"item_id": kho, "period": M(0), "quantity": 30}], "suggest": [kho]}); check(q(g) == [30, 70, 0, 0], "đã nhập 30 ở tuần đang giữ: bấm Đề xuất không đổi số 30")
    SET(); r = RUN(); check(r["advices"] == [] and of(r, "QUE")[0][1] == D(4), "tắt hết: chỉ còn số riêng của mặt hàng")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("production_plans", "mrp_runs", "mrp_forecasts", "vouchers", "production_orders", "orders", "boms", "routing_operations", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T325'") == "0" and os.path.exists(SP):
        os.remove(SP)
