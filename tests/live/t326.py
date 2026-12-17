import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (269 — xếp lịch theo giờ máy còn trống): mức ưu tiên, thứ tự xếp; xem trước / lưu; công đoạn đang làm và đã dời tay giữ nguyên; trung tâm làm thay trên quy trình và trên lệnh;
# bảng lịch, dời công đoạn sang ngày / trung tâm khác; vật tư chưa về; tải năng lực theo giờ đã xếp; không xếp lịch thì như cũ.
# Chạy: python tests/live/t326.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-336-shot.js). Đơn vị T326. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state326.json")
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
    cid = call("POST", "/companies", {"code": "T326", "name": "Đơn vị thử xếp lịch", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho 1", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, **k: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    ta, tb, tc = I("TUA", "Tủ A", "finished"), I("TUB", "Tủ B", "finished"), I("TUC", "Tủ C", "finished")
    thep, son = I("THEP", "Thép tấm", "material"), I("SON", "Sơn", "goods", lead_time_days=5)
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Thép Việt", "tax_code": None, "is_customer": True, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    for it, m in ((ta, thep), (tc, thep), (tb, son)):
        call("PUT", f"/boms/{it}", {"lines": [{"material_id": m, "quantity": 1, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1})
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {thep}, {w}, 16, 16000)")
    WC = lambda c, n, e=200, **k: (call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                                                  "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": [], **k}, expect=e) or {}).get("id")
    cnc, cnc2, sn = WC("CNC", "Máy CNC"), WC("CNC2", "Máy CNC cũ"), WC("SON", "Buồng sơn")
    alt = lambda c, r, **k: {"work_center_id": c, "setup_hours": 0, "run_hours": r, "crew": 1, "machines": 1, **k}
    op = lambda seq, n, c, r, *alts: {"seq": seq, "name": n, "work_center_id": c, "setup_hours": 0, "run_hours": r, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": list(alts)}
    RT = lambda it, ops, e=200: call("PUT", f"/routings/{it}", {"operations": ops}, expect=e)

    # ---- Trung tâm làm thay trên quy trình
    RT(ta, [op(10, "Tiện", cnc, 1, alt(cnc, 1))], 400); RT(ta, [op(10, "Tiện", cnc, 1, alt(cnc2, 1), alt(cnc2, 2))], 400); RT(ta, [op(10, "Tiện", cnc, 1, alt(cnc2, 1, machines=2))], 400); RT(ta, [op(10, "Tiện", cnc, 1, alt(99999999, 1))], 400)
    for it in (ta, tb, tc): RT(it, [op(10, "Tiện", cnc, 1, alt(cnc2, 1.25)), op(20, "Sơn", sn, 0.5)])
    r = call("GET", f"/routings/{ta}"); check([(a["work_center_id"], N(a["run_hours"])) for a in r[0]["alternatives"]] == [(cnc2, 1.25)] and r[1]["alternatives"] == [], "quy trình giữ trung tâm làm thay CNC2 1,25 giờ / cái")
    call("DELETE", f"/work-centers/{cnc2}", expect=409)

    # ---- Lệnh, mức ưu tiên
    def mo(it, q, due, prio=None, e=200, oid=None, desc=None):
        return (call("PUT" if oid else "POST", f"/production-orders/{oid}" if oid else "/production-orders", {"code": None, "order_date": D(0), "due_date": due, "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": desc,
                "lines": [{"id": None, "item_id": it, "quantity": q, "note": None}], **({} if prio is None else {"priority": prio})}, expect=e) or {}).get("id")
    mo(ta, 1, D(5), 5, 400); mo(ta, 1, D(5), 0, 400)
    a, b, c = mo(ta, 16, D(5)), mo(tb, 16, D(4)), mo(tc, 16, D(3), 1)
    code = {x: call("GET", f"/production-orders/{x}")["code"] for x in (a, b, c)}
    check([call("GET", f"/production-orders/{x}")["priority"] for x in (a, b, c)] == [3, 3, 1], "không ghi ưu tiên thì Thường; lệnh C gấp")
    db = lambda: {tuple(map(int, x.split("|")[:2])): x.split("|")[2:] for x in sql(f"select p.order_id, p.seq, p.start_date, p.end_date, p.work_center_id, p.late, p.manual_dates, (select count(*) from production_operation_days d where d.operation_id = p.id) "
              f"from production_order_operations p join production_orders o on o.id = p.order_id where o.company_id = {cid}").splitlines() if x}
    oid = lambda o, s: int(sql(f"select id from production_order_operations where order_id = {o} and seq = {s}"))
    x = db(); check(x[a, 10][:2] == [D(3), D(4)] and x[b, 10][:2] == [D(2), D(3)] and all(v[5] == "0" for v in x.values()), "lập lệnh: lịch như cũ, không xét giờ máy còn trống (hai lệnh chồng ngày)")
    board = lambda **k: call("GET", "/production-ops/board" + ("?" + "&".join(f"{k_}={v}" for k_, v in k.items()) if k else ""))
    cell = lambda g, wc, n: next(z for z in g["centers"] if z["id"] == wc)["days"][n]
    g = board(); check(cell(g, cnc, 2)["over"] and N(cell(g, cnc, 2)["load"]) == 16 and len(g["operations"]) == 6, "bảng lịch: CNC quá tải ngày thứ 2 (16 / 8 giờ)"); call("GET", "/production-ops/board?days=63", expect=400)
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        call("POST", "/orders", {"kind": "PO", "order_no": "DM01", "order_date": D(0), "delivery_date": D(6), "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                 "lines": [{"item_id": thep, "quantity": 40, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})
        save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)

    # ---- Xem trước: C gấp xếp trước, A trễ 1 ngày, gợi ý CNC2
    PV = lambda e=200, **k: call("POST", "/production-ops/schedule/preview", k, expect=e)
    SV = lambda e=200, **k: call("POST", "/production-ops/schedule/save", k, expect=e)
    L = lambda p: {l["order_id"]: l for l in p["lines"]}
    OPS = lambda l: [(o["start_date"][:10], o["end_date"][:10]) for o in l["operations"]]
    p = PV(); l = L(p); before = db()
    check([x["order_id"] for x in p["lines"]] == [c, b, a], "thứ tự: ưu tiên, rồi ngày phải xong")
    check(OPS(l[c]) == [(D(1), D(2)), (D(3), D(3))] and OPS(l[b]) == [(D(0), D(3)), (D(4), D(4))], "C giữ lịch sát hạn; B lấy hai ngày còn trống 0 và 3")
    check(OPS(l[a]) == [(D(4), D(5)), (D(6), D(6))] and l[a]["late_days"] == 1 and l[a]["old_late_days"] == 0 and l[a]["changed"], "A hết chỗ trước hạn: xếp tiến, trễ 1 ngày")
    f = p["offers"]; check(len(f) == 1 and f[0]["work_center_id"] == cnc2 and N(f[0]["alt_hours"]) == 20 and f[0]["alt_late_days"] == 0, "gợi ý chuyển Tiện của A sang CNC2 (20 giờ), không trễ")
    check(p["centers"][0]["code"] == "CNC" and p["centers"][0]["late_orders"] == 1 and p["centers"][0]["full_days"] >= 6, "trung tâm nghẽn đứng đầu: CNC, sáu ngày kín")
    check(before == db(), "xem trước không ghi gì")
    mats = {m["order_id"]: m["items"] for m in p["materials"]}
    check(set(mats) == {a, b} and mats[a][0]["item_code"] == "THEP" and mats[b][0]["item_code"] == "SON" and mats[b][0]["arrive_date"][:10] == D(5) and mats[b][0]["overdue"], "C đủ thép trong kho; A chưa đặt thép; B chưa đặt sơn, đặt hôm nay thì 5 ngày nữa mới về")
    po = call("POST", "/orders", {"kind": "PO", "order_no": "DM01", "order_date": D(0), "delivery_date": D(6), "partner_id": ncc, "description": None, "status": "open", "valid_until": None,
                                  "lines": [{"item_id": thep, "quantity": 40, "unit_price": 5000, "description": None, "discount_rate": None, "vat_rate": 10, "warehouse_id": w}]})["id"]
    m = {m["order_id"]: m["items"] for m in PV()["materials"]}[a][0]; check((m["kind"], m["doc"], m["arrive_date"][:10], N(m["quantity"])) == ("PO", po, D(6), 16), "A bắt đầu ngày 4 mà đơn mua thép ngày 6 mới về")
    e = PV(early=True); l = L(e); check(OPS(l[c])[0] == (D(0), D(1)) and OPS(l[b])[0] == (D(2), D(3)) and OPS(l[a])[0] == (D(4), D(5)), "xếp sớm nhất: làm liền nhau từ hôm nay")
    k = PV(keep=[b]); l = L(k); check(OPS(l[b])[0] == (D(2), D(3)) and all(o["fixed"] for o in l[b]["operations"]) and OPS(l[c])[0] == (D(0), D(1)), "giữ nguyên B: C phải né giờ của B")
    sw = [{"operation_id": oid(a, 10), "work_center_id": cnc2}]; q = PV(switches=sw); l = L(q); check(OPS(l[a])[1] == (D(5), D(5)) and l[a]["operations"][0]["work_center_code"] == "CNC2" and l[a]["operations"][0]["old_center_code"] == "CNC" and q["offers"] == [], "chọn gợi ý: A làm ở CNC2, kịp hạn")
    PV(400, switches=[{"operation_id": oid(a, 10), "work_center_id": sn}]); PV(400, switches=sw + sw); PV(409, switches=[{"operation_id": 999999999, "work_center_id": cnc2}]); PV(400, switches=sw, keep=[a])

    # ---- Thứ tự xếp của đơn vị
    S = lambda e=200, **k: call("PUT", "/production-ops/settings", {"horizon_days": 14, **k}, expect=e)
    check(call("GET", "/production-ops/settings")["schedule_order"] == "priority,due,order", "mặc định ưu tiên, ngày phải xong, ngày lệnh"); S(400, schedule_order="due")
    mo(ta, 16, D(5), 1, oid=a); mo(tc, 16, D(3), 3, oid=c); check([x["order_id"] for x in PV()["lines"]] == [a, c, b], "đổi ưu tiên: A lên đầu, C cần sớm hơn B")
    S(schedule_order="due,priority,order"); check([x["order_id"] for x in PV()["lines"]] == [c, b, a], "xếp theo ngày phải xong trước"); S(); check(call("GET", "/production-ops/settings")["schedule_order"] == "due,priority,order", "không gửi thì giữ thứ tự đang dùng")
    S(schedule_order="priority,due,order"); mo(ta, 16, D(5), 3, oid=a); mo(tc, 16, D(3), 1, oid=c); sw = [{"operation_id": oid(a, 10), "work_center_id": cnc2}]

    # ---- Lưu
    q = PV(switches=sw); SV(409, switches=sw); SV(409, token=q["token"]); SV(409, switches=sw, token="x")
    z = mo(ta, 8, D(30), 1); SV(409, switches=sw, token=q["token"]); call("DELETE", f"/production-orders/{z}")
    q = PV(switches=sw); r = SV(switches=sw, token=q["token"]); check((r["orders"], r["operations"]) == (3, 6), "lưu ba lệnh, sáu công đoạn")
    x = db(); check(x[a, 10][2] == str(cnc2) and x[b, 10][:2] == [D(0), D(3)] and x[b, 10][5] == "2" and all(v[3:5] == ["f", "f"] for v in x.values()), "lịch đã lưu: A ở CNC2, B hai ngày rời nhau, không trễ, không phải dời tay")
    g = board(); check([N(cell(g, cnc, n)["load"]) for n in range(5)] == [8, 8, 8, 8, 0] and not any(d["over"] for cc in g["centers"] for d in cc["days"]), "bảng lịch: CNC kín bốn ngày, không ngày nào quá tải")
    o = next(o for o in g["operations"] if o["id"] == oid(a, 10)); check([(z["work_center_id"], N(z["hours"])) for z in o["alternatives"]] == [(cnc, 16)], "công đoạn đã chuyển: CNC thành trung tâm làm thay để đổi lại")
    cap = call("GET", f"/production-ops/capacity?from={D(0)}&to={D(5)}&bucket=day"); check([N(t["load"]) for t in next(t for t in cap["centers"] if t["code"] == "CNC")["cells"]] == [8, 8, 8, 8, 0, 0], "tải năng lực theo đúng giờ đã xếp")
    check({m["order_id"] for m in call("GET", "/production-ops/board/materials")} == {a, b}, "bảng lịch: hai lệnh thiếu vật tư")
    q2 = PV(); check(not any(t["changed"] for t in q2["lines"]), "xếp lại ngay: không lệnh nào đổi")
    audit = sql(f"select count(*) from audit_log where company_id = {cid} and action = 'schedule'"); check(audit == "3", "ghi nhật ký ba lệnh")

    # ---- Sửa lệnh: chỉ đổi ghi chú / ưu tiên thì giữ lịch, đổi ngày thì lập lại
    line = call("GET", f"/production-orders/{b}")["lines"][0]["id"]
    ed = lambda **k: call("PUT", f"/production-orders/{b}", {"code": code[b], "order_date": D(0), "due_date": D(4), "job_id": None, "warehouse_id": w, "finished_warehouse_id": w, "description": "gấp", "lines": [{"id": line, "item_id": tb, "quantity": 16, "note": None}], **k})
    ed(); check(db()[b, 10][:2] == [D(0), D(3)] and db()[b, 10][5] == "2", "chỉ sửa diễn giải: lịch đã xếp còn nguyên"); ed(due_date=D(8)); check(db()[b, 10][:2] == [D(6), D(7)] and db()[b, 10][5] == "0", "đổi ngày phải xong: lập lại lịch, bỏ giờ đã xếp")
    q = PV(); SV(token=q["token"])

    # ---- Đang làm, dời tay
    MV = lambda o, s, n, e=200, **k: call("PUT", f"/production-ops/{oid(o, s)}/move", {"date": D(n), **k}, expect=e)
    MV(a, 20, -1, 400); r = MV(a, 20, 8); check(r["start_date"][:10] == D(8) and any("phải xong" in t for t in r["notes"]), "dời Sơn của A sang ngày 8: báo quá hạn: " + " ".join(r["notes"]))
    v = db()[a, 20]; check(v[3:] == ["t", "t", "1"] and db()[a, 10][3] == "t", "ghi dời tay, cả chuỗi đánh dấu trễ")
    r = MV(a, 20, 3); check(any("mới xong" in t for t in r["notes"]) and any("quá tải" in t for t in r["notes"]), "dời về ngày 3: báo công đoạn trước chưa xong và buồng sơn quá tải")
    l = L(PV())[a]; check(l["operations"][1]["fixed"] and OPS(l)[1] == (D(3), D(3)) and l["overlap"] is False and OPS(l)[0][1] <= D(3), "xếp lại: công đoạn dời tay đứng yên, công đoạn trước xếp lùi theo nó")
    MV(a, 10, 1, 400, work_center_id=sn); MV(a, 10, 9, work_center_id=cnc); check(db()[a, 10][:3] == [D(9), D(10), str(cnc)], "kéo Tiện của A về CNC ngày 9: 16 giờ, hai ngày"); MV(a, 10, 1, work_center_id=cnc2)
    call("POST", f"/production-ops/{oid(c, 10)}/reports", {"date": D(0), "good": 4, "scrap": 0, "machine_hours": None, "labor_hours": None, "worker": None, "note": None})
    MV(c, 10, 2, 400, work_center_id=cnc2); PV(400, switches=[{"operation_id": oid(c, 10), "work_center_id": cnc2}])
    l = L(PV())[c]; check(l["operations"][0]["running"] and l["operations"][0]["fixed"] and N(l["operations"][0]["hours"]) == 12, "công đoạn đang làm giữ nguyên ngày, còn 12 giờ")
    sql(f"update production_order_operations set start_date = '{D(-3)}', end_date = '{D(-1)}' where id = {oid(c, 10)}; delete from production_operation_days where operation_id = {oid(c, 10)}")
    q = PV(); l = L(q)[c]; check(not l["operations"][0]["fixed"] and l["operations"][0]["start_date"][:10] == D(-3) and l["operations"][0]["end_date"][:10] >= D(1), "đang làm mà quá hạn: phần còn lại xếp lại từ hôm nay, ngày bắt đầu không đổi")
    SV(token=q["token"]); check(db()[c, 10][0] == D(-3), "lưu giữ ngày bắt đầu thật")
    call("POST", f"/production-ops/{oid(c, 10)}/close", {"closed": True}); check(len(L(PV())[c]["operations"]) == 1, "công đoạn đã kết thúc không xếp nữa"); MV(c, 10, 2, 400)
    call("PUT", f"/production-ops/{oid(a, 20)}/dates", {"start_date": D(9), "end_date": D(10)}); check(db()[a, 20][5] == "0", "nhập khoảng ngày bằng tay: rải giờ đều như cũ")
    call("PUT", f"/production-ops/{oid(a, 20)}/dates", {"start_date": None, "end_date": None}); check(db()[a, 20][4] == "f", "trả về lịch tự động")

    # ---- Đơn vị khác
    call("PUT", f"/production-ops/{oid(a, 20)}/move", {"date": D(3)}, expect=404, h={**H, "X-Company-Id": "1"})
    check(not {z["id"] for z in call("GET", "/production-ops/board", h={**H, "X-Company-Id": "1"})["operations"]} & {oid(a, 10), oid(a, 20)}, "đơn vị khác không thấy công đoạn của đơn vị này")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql("".join(f"delete from {t} where company_id = {cid}; " for t in ("production_plans", "mrp_runs", "mrp_forecasts", "vouchers", "production_orders", "orders", "boms", "routing_operations", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T326'") == "0" and os.path.exists(SP):
        os.remove(SP)
