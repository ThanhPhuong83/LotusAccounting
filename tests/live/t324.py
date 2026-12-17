import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (267 — kế hoạch sản xuất tổng thể): số đề xuất theo tuần, sửa số, tải trung tâm, chốt / duyệt / bản mới / ngừng dùng, hoạch định vật tư lấy đúng số chốt,
# ra lệnh từ ô kế hoạch và từ màn hoạch định (không ra trùng), theo dõi đã ra lệnh / đã hoàn thành, huỷ / kết thúc lệnh trả lại phần chưa làm, kế hoạch riêng kho.
# Chạy: python tests/live/t324.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-334-shot.js). Đơn vị T324. Ngày tính theo hôm nay: kế hoạch bắt đầu thứ Hai tuần sau.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state324.json")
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
D = lambda n: (MON + datetime.timedelta(days=n)).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T324", "name": "Đơn vị thử kế hoạch sản xuất", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w, w2 = (call("POST", "/warehouses", {"code": c, "name": n, "address": None, "is_active": True})["id"] for c, n in (("K1", "Kho 1"), ("K2", "Kho 2")))
    I = lambda c, n, t, u="Cái", **k: call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    ban, ghe = I("BAN", "Bàn gỗ", "finished", min_stock=20), I("GHE", "Ghế gỗ", "finished")
    mat, go, dv = I("MATBAN", "Mặt bàn (bán thành phẩm)", "finished"), I("GO", "Gỗ tấm", "material", "Tấm", lead_time_days=3), I("DV", "Dịch vụ", "service")
    ncc = call("POST", "/partners", {"code": "KH", "name": "Khách hàng", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    ln = lambda m, q: {"material_id": m, "quantity": q, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}
    for p, ls in ((ban, [ln(mat, 1)]), (mat, [ln(go, 2)]), (ghe, [ln(go, 1)])): call("PUT", f"/boms/{p}", {"lines": ls, "reason": "thử", "base_quantity": 1})
    wc = call("POST", "/work-centers", {"code": "LR", "name": "Tổ lắp ráp", "units": 1, "hours_per_shift": 10, "shifts": 1, "efficiency": 100, "work_days": "1111100", "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0,
                                        "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    for p in (ban, ghe): call("PUT", f"/routings/{p}", {"operations": [{"seq": 10, "name": "Lắp ráp", "work_center_id": wc, "setup_hours": 0, "run_hours": 1, "crew": 1, "machines": 1, "move_days": 0, "note": None}]})
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {ban}, {w}, 50, 50000)")
    so = lambda item, date, q, wh=None: call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": TODAY.isoformat(), "delivery_date": date, "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                                                 "lines": [{"item_id": item, "quantity": q, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": wh}]})["id"]
    for i, q in enumerate((50, 70, 50)): so(ban, D(7 * i + 3), q)
    so(ban, D(24), 30)
    G = lambda pid, v=None: call("GET", f"/production-plans/{pid}" + (f"?version={v}" if v else ""))
    row = lambda grid, code: next(r for r in grid["items"] if r["item_code"] == code)
    col = lambda grid, code, k: [N(c[k]) if c[k] is not None else None for c in row(grid, code)["cells"]]
    load = lambda grid: [(N(c["load"]), N(c["capacity"]), c["over"]) for c in grid["centers"][0]["cells"]]

    # ---- Chọn mặt hàng, lập kế hoạch
    cand = {c["code"]: c for c in call("GET", f"/production-plans/candidates?to={D(27)}")}
    check(set(cand) == {"BAN", "GHE", "MATBAN"} and N(cand["BAN"]["demand"]) == 200 and N(cand["MATBAN"]["demand"]) == 170, "gợi ý chỉ mặt hàng tự sản xuất; bàn cần 200, mặt bàn cần 170 cho bàn")
    new = lambda e=200, **k: call("POST", "/production-plans", {"name": "Tháng tới", "from": D(0), "to": D(27), "bucket": "week", "warehouse_id": None, "item_ids": [ban], **k}, expect=e)
    new(400, item_ids=[]); new(400, item_ids=[go]); new(400, item_ids=[dv]); new(400, name=" "); new(400, bucket="day"); new(400, to=D(-1)); new(400, **{"from": "2026-01-01", "to": "2026-01-31"})
    pid = new()["id"]; p = G(pid); g = p["grid"]
    check(col(g, "BAN", "quantity") == [20, 70, 50, 30], "số đề xuất 20 / 70 / 50 / 30 như ví dụ trong đề xuất")
    check((col(g, "BAN", "opening")[0], col(g, "BAN", "ending")) == (50, [20, 20, 20, 20]), "tồn đầu 50, tồn cuối mỗi tuần giữ 20")
    check(load(g) == [(20, 50, False), (70, 50, True), (50, 50, False), (30, 50, False)], "giờ lắp ráp 20 / 70 / 50 / 30 trên 50: tuần 2 quá tải")
    check([(x["kind"], x["item_code"], N(x["hours"])) for x in g["centers"][0]["cells"][1]["parts"]] == [("plan", "BAN", 70)], "ô quá tải nêu mặt hàng gây ra")
    check(p["status"] == "draft" and any(f["kind"] == "SO" and "Đơn bán" in f["source"] for f in row(g, "BAN")["flows"]), "xem được đơn bán tạo ra nhu cầu")

    # ---- Sửa số, xem trước, lưu
    C = lambda item, qs: [{"item_id": item, "period": D(7 * i), "quantity": q} for i, q in enumerate(qs)]
    v = call("POST", f"/production-plans/{pid}/preview", {"item_ids": [ban], "cells": C(ban, (40, 50, 50, 30)), "suggest": []})
    check(col(v, "BAN", "ending") == [40, 20, 20, 20] and not any(x[2] for x in load(v)), "kéo 20 cái lên tuần 1: đủ hàng, không quá tải")
    v = call("POST", f"/production-plans/{pid}/preview", {"item_ids": [ban], "cells": C(ban, (0, 50, 50, 30)), "suggest": []}); check(col(v, "BAN", "ending")[:2] == [0, -20], "số thấp: tồn cuối âm, phần mềm không tự thêm")
    call("POST", f"/production-plans/{pid}/preview", {"item_ids": [ban], "cells": [{"item_id": ban, "period": D(1), "quantity": 1}]}, 400); call("POST", f"/production-plans/{pid}/preview", {"item_ids": [ban], "cells": C(ban, (-1,))}, 400)
    v = call("POST", f"/production-plans/{pid}/preview", {"item_ids": [ban, mat], "cells": C(ban, (40, 50, 50, 30)), "suggest": [mat]})
    check(col(v, "MATBAN", "demand") == [40, 50, 50, 30] and col(v, "MATBAN", "quantity") == [40, 50, 50, 30], "bán thành phẩm: nhu cầu và số đề xuất đi theo số bàn đã sửa")
    call("PUT", f"/production-plans/{pid}", {"name": "Tháng tới", "item_ids": [ban], "cells": C(ban, (40, 50, 50, 30))})
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        print(f"UI cid={cid} plan={pid}"); input("Enter để kết thúc…"); sys.exit(0)

    # ---- Chưa chốt thì hoạch định như cũ; chốt rồi lấy đúng số
    run = lambda **k: call("POST", "/mrp/runs", {"date": TODAY.isoformat(), "to": D(60), "bucket": "day", **k})
    of = lambda r, code: [(N(o["quantity"]), o["need_date"][:10], o["plan_name"]) for o in sorted((o for o in r["orders"] if o["item_code"] == code), key=lambda o: o["need_date"])]
    r = run(); check(all(x[2] is None for x in of(r, "BAN")) and sum(x[0] for x in of(r, "BAN")) == 170, "kế hoạch chưa chốt: hoạch định tự tính như cũ")
    call("POST", f"/production-plans/{pid}/finalize", {}); check(G(pid)["status"] == "active", "chốt xong dùng ngay (không bật duyệt)")
    r = run(); check(of(r, "BAN") == [(40, D(6), "Tháng tới"), (50, D(13), "Tháng tới"), (50, D(20), "Tháng tới"), (30, D(27), "Tháng tới")], "hoạch định lấy đúng số đã chốt, ngày cần là cuối tuần")
    check(of(r, "MATBAN")[0][:2] == (40, D(0)) and sum(N(o["quantity"]) for o in r["orders"] if o["item_code"] == "GO") == 340, "bán thành phẩm cần từ đầu tuần; gỗ 2 tấm một bàn = 340")
    so(ban, D(10), 35); r = run(); check(any("Nhu cầu vượt kế hoạch" in x and "BAN thiếu 15" in x for x in r["warnings"]), "thêm đơn 35: cảnh báo vượt kế hoạch, thiếu 15")
    extra = [x for x in of(r, "BAN") if x[2] is None]; check(extra == [(35, D(28), None)], "phần thiếu đặt ngay sau kế hoạch, không chen vào kế hoạch")
    o1 = next(o for o in r["orders"] if o["item_code"] == "BAN" and o["plan_name"] and o["need_date"][:10] == D(6))

    # ---- Ra lệnh: từ màn kế hoạch và màn hoạch định, không trùng
    od = lambda cells, e=200, **k: call("POST", f"/production-plans/{pid}/orders", {"cells": cells, "warehouse_id": w, "finished_warehouse_id": w, **k}, expect=e)
    od([], 400); od([{"item_id": ban, "period": D(0), "quantity": 41}], 409); od([{"item_id": ban, "period": D(0), "quantity": 0}], 400); od([{"item_id": ghe, "period": D(0), "quantity": 1}], 409)
    a = od([{"item_id": ban, "period": D(0), "quantity": 25}])[0]["id"]; po = lambda i: call("GET", f"/production-orders/{i}")
    d = po(a); check((d["order_date"][:10], d["due_date"][:10]) == (D(0), D(6)), "lệnh lập từ ô: ngày lệnh đầu tuần, phải xong cuối tuần")
    g = G(pid)["grid"]; check((col(g, "BAN", "ordered")[0], col(g, "BAN", "to_order")[0], col(g, "BAN", "supply")[0], col(g, "BAN", "ending")[0]) == (25, 15, 25, 40), "đã ra 25, còn 15; tồn cuối không tính trùng")
    check(load(g)[0][0] == 40, "tải tuần 1: lệnh 25 giờ + còn lại 15 giờ = 40")
    call("POST", f"/mrp/runs/{r['id']}/convert", {"kind": "MO", "order_date": TODAY.isoformat(), "warehouse_id": w, "finished_warehouse_id": w, "lines": [{"id": o1["id"], "quantity": 40}]}, 409)
    b = call("POST", f"/mrp/runs/{r['id']}/convert", {"kind": "MO", "order_date": TODAY.isoformat(), "warehouse_id": w, "finished_warehouse_id": w, "lines": [{"id": o1["id"], "quantity": 15}]})[0]["id"]
    check(col(G(pid)["grid"], "BAN", "to_order")[0] == 0, "lập từ màn hoạch định cũng trừ vào ô kế hoạch"); od([{"item_id": ban, "period": D(0), "quantity": 1}], 409)
    r = run(); check(of(r, "BAN")[0][:2] == (50, D(13)), "tuần 1 đã ra đủ: hoạch định không đề xuất lại")
    call("POST", f"/production-orders/{b}/status", {"status": "cancelled"}); check(col(G(pid)["grid"], "BAN", "to_order")[0] == 15, "huỷ lệnh: 15 cái được ra lệnh lại")
    ln0 = d["lines"][0]; body = {"code": d["code"], "order_date": d["order_date"], "due_date": d["due_date"], "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": None}
    call("PUT", f"/production-orders/{a}", {**body, "lines": [{"item_id": ban, "quantity": 30, "note": None}, {"item_id": ghe, "quantity": 5, "note": None}]}); g = G(pid)["grid"]
    check((col(g, "BAN", "ordered")[0], len([o for o in g["orders"] if o["id"] == a])) == (30, 1), "sửa lệnh 30 cái, thêm dòng ghế: vẫn gắn ô kế hoạch, ghế không gắn")
    call("PUT", f"/production-orders/{a}", {**body, "lines": [{"item_id": ban, "quantity": 30, "note": None}]})

    # ---- Hoàn thành một phần rồi kết thúc lệnh
    sql(f"update production_orders set order_date = '{TODAY}' where id = {a}"); op = po(a)["operations"][0]["id"]
    call("POST", f"/production-ops/{op}/reports", {"date": TODAY.isoformat(), "good": 18, "scrap": 0}); g = G(pid)["grid"]
    check((col(g, "BAN", "completed")[0], col(g, "BAN", "ending")[0]) == (18, 40), "hoàn thành 18, tồn cuối tuần 1 không đổi (40)")
    call("POST", f"/production-orders/{a}/status", {"status": "done"}); check((col(G(pid)["grid"], "BAN", "ordered")[0], col(G(pid)["grid"], "BAN", "to_order")[0]) == (18, 22), "kết thúc lệnh làm được 18: 22 cái còn thiếu được ra lệnh lại")

    # ---- Bản mới, giữ bản cũ
    call("PUT", f"/production-plans/{pid}", {"name": "x", "item_ids": [ban], "cells": []}, 400); call("DELETE", f"/production-plans/{pid}", expect=400)
    call("POST", f"/production-plans/{pid}/revise", {"note": ""}, 400); call("POST", f"/production-plans/{pid}/revise", {"note": "Thêm đơn 35 cái"}); call("POST", f"/production-plans/{pid}/revise", {"note": "x"}, 400)
    call("PUT", f"/production-plans/{pid}", {"name": "Tháng tới", "item_ids": [ban, ghe], "cells": C(ban, (40, 70, 50, 30)) + C(ghe, (0, 0, 0, 10))}); p = G(pid)
    check((p["version_no"], p["status"], col(p["grid"], "BAN", "before")) == (2, "draft", [40, 50, 50, 30]) and row(p["grid"], "GHE")["cells"][0]["before"] is None, "bản 2 đang soạn, có số bản trước để so")
    r = run(); check((50, D(13), "Tháng tới") in of(r, "BAN"), "bản 2 chưa chốt: hoạch định vẫn dùng bản 1")
    call("POST", f"/production-plans/{pid}/finalize", {}); r = run(); check((70, D(13), "Tháng tới") in of(r, "BAN") and not any("vượt kế hoạch" in x for x in r["warnings"]), "chốt bản 2: hoạch định lấy 70, hết cảnh báo")
    check([(v["version_no"], v["status"], v["reason"]) for v in G(pid)["versions"]] == [(2, "active", "Thêm đơn 35 cái"), (1, "replaced", None)] and col(G(pid, 1)["grid"], "BAN", "quantity") == [40, 50, 50, 30], "giữ bản 1, xem lại được")

    # ---- Trùng kế hoạch, kho riêng
    p2 = new(name="Trùng", item_ids=[ban, ghe], **{"from": D(21), "to": D(41)})["id"]; call("POST", f"/production-plans/{p2}/finalize", {}, 409); call("DELETE", f"/production-plans/{p2}")
    sql(f"update orders set status = 'cancelled' where company_id = {cid} and kind = 'SO'")
    p3 = new(name="Kho 1", item_ids=[mat], warehouse_id=w)["id"]; call("PUT", f"/production-plans/{p3}", {"name": "Kho 1", "item_ids": [mat], "cells": C(mat, (0, 5))}); call("POST", f"/production-plans/{p3}/finalize", {})
    r = run(warehouse_ids=[w]); check(of(r, "MATBAN")[0] == (5, D(13), "Kho 1") and any("lập cho mọi kho" in x for x in r["warnings"]), "hoạch định riêng kho 1: dùng kế hoạch của kho 1, nêu kế hoạch mọi kho không dùng")
    r = run(warehouse_ids=[w2]); check(all(x[2] is None for x in of(r, "MATBAN")), "kho 2 không dính kế hoạch kho 1")

    # ---- Duyệt
    call("PUT", "/production-plans/settings", {"approval": True})
    call("POST", f"/production-plans/{p3}/revise", {"note": "Tăng"}); call("PUT", f"/production-plans/{p3}", {"name": "Kho 1", "item_ids": [mat], "cells": C(mat, (0, 8))}); call("POST", f"/production-plans/{p3}/finalize", {})
    check(G(p3)["status"] == "pending", "bật duyệt: chốt là gửi duyệt"); call("PUT", f"/production-plans/{p3}", {"name": "Kho 1", "item_ids": [mat], "cells": []}, 400); call("POST", f"/production-plans/{p3}/approve", {}, 403)
    todo = call("GET", "/todo"); check("plan-approve" in json.dumps(todo), "Việc cần làm nêu kế hoạch chờ duyệt")
    call("POST", f"/production-plans/{p3}/reject", {"note": ""}, 400); call("POST", f"/production-plans/{p3}/reject", {"note": "Xem lại"}); check((G(p3)["status"], G(p3)["versions"][0]["reject_note"]) == ("draft", "Xem lại"), "trả lại kèm lý do")
    call("POST", f"/production-plans/{p3}/finalize", {}); call("POST", f"/production-plans/{p3}/recall", {}); call("POST", f"/production-plans/{p3}/finalize", {})
    sql(f"update production_plan_versions set created_by = null where plan_id = {p3} and status = 'pending'"); call("POST", f"/production-plans/{p3}/approve", {}); check((G(p3)["status"], col(G(p3)["grid"], "MATBAN", "quantity")[1]) == ("active", 8), "người khác duyệt: bản 2 được dùng")

    # ---- Ngừng dùng
    call("POST", f"/production-plans/{p3}/stop", {"note": ""}, 400); call("POST", f"/production-plans/{p3}/stop", {"note": "Hết mùa"}); r = run(warehouse_ids=[w]); check(all(x[2] is None for x in of(r, "MATBAN")), "ngừng dùng: hoạch định bỏ qua")
    lst = {x["name"]: x["status"] for x in call("GET", "/production-plans")["plans"]}; check(lst == {"Tháng tới": "active", "Kho 1": "stopped"}, "danh sách kế hoạch đúng trạng thái")
    check(sql(f"select count(*) from ledger_entries where company_id = {cid}") == "0", "kế hoạch không tạo bút toán")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("production_plans", "mrp_runs", "mrp_forecasts", "vouchers", "production_orders", "orders", "boms", "routing_operations", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T324'") == "0" and os.path.exists(SP):
        os.remove(SP)
