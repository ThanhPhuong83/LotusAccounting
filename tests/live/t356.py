import datetime, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (300 — đo tại trạm theo số sản phẩm, sau thay dao): quy trình đặt đo mỗi N sản phẩm (theo số máy đếm trong lượt) và đo sau thay dao;
# trạm biết số đếm đến hạn, phiếu đo ghi số đếm; thay dao trong lượt thì phải đo đạt sau lần thay mới kết thúc; văn phòng xem số đếm, các lần thay dao, phiếu đo kiểm lần thay.
# Chạy: python tests/live/t356.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-366-shot.js). Đơn vị T356.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state356.json")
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
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {urllib.parse.unquote(path)[:120]} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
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
NOW = datetime.datetime.now(datetime.timezone.utc)
AT = lambda h: (NOW + datetime.timedelta(hours=h)).isoformat()
U = lambda: str(uuid.uuid4())

if step == "run":
    cid = call("POST", "/companies", {"code": "T356", "name": "Đơn vị thử đo theo số đếm, thay dao", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    truc = call("POST", "/items", {"code": "TRUC", "name": "Trục thép", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    tien = call("POST", "/work-centers", {"code": "TIEN", "name": "Tổ tiện", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                          "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", "/shopfloor/settings", {"enabled": True})
    w1 = call("POST", "/shopfloor/workers", {"code": "NV1", "name": "Thợ tiện Một", "team": "Tổ tiện", "pin": "1234"})["id"]
    s1 = call("POST", "/shopfloor/stations", {"code": "TTIEN", "name": "Máy tiện 1", "kind": "station", "work_center_id": tien, "asset_id": None})
    tc = {"X-Station-Token": s1["token"]}
    kcd = call("POST", "/qc/plans", {"code": "KCD", "name": "Đo đường kính trục", "item_id": None, "group_id": None, "sampling": None, "note": None, "is_active": True, "usage": "operation", "aql": None,
                                    "inspection_level": None, "switching": True,
                                    "criteria": [{"name": "Đường kính", "kind": "measure", "unit": "mm", "min_value": 19.98, "max_value": 20.02, "method": "Panme", "subgroup_size": 1},
                                                 {"name": "Bavia", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": None, "subgroup_size": None}]})["id"]

    # ---- Quy trình: đo mỗi N sản phẩm, đo sau thay dao
    OPS = lambda **k: {"operations": [{"seq": 10, "name": "Tiện", "work_center_id": tien, "setup_hours": 0, "run_hours": 0.01, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": [], **k}]}
    call("PUT", f"/routings/{truc}", OPS(sample_every_qty=50), expect=400)
    call("PUT", f"/routings/{truc}", OPS(sample_tool_change=True), expect=400)
    call("PUT", f"/routings/{truc}", OPS(sample_plan_id=kcd, sample_every_qty=0), expect=400)
    call("PUT", f"/routings/{truc}", OPS(sample_plan_id=kcd, sample_every_qty=50, sample_tool_change=True))
    r0 = call("GET", f"/routings/{truc}")[0]
    check((r0["sample_plan_id"], N(r0["sample_every_qty"]), r0["sample_tool_change"], r0["sample_first"]) == (kcd, 50, True, False), "quy trình: đo mỗi 50 sản phẩm, đo sau thay dao")
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-1), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": truc, "quantity": 500, "note": None}]})["id"]
    op10 = call("GET", f"/production-orders/{mo}")["operations"][0]["id"]

    # ---- Gắn máy cho trạm (bộ đếm), số đếm ghi thẳng vào CSDL như bộ thu gửi lên
    g = call("POST", "/shopfloor/machines/gateways", {"code": "GW1", "name": "Bộ thu tổ tiện"})
    call("PUT", "/shopfloor/machines/links", {"station_id": s1["id"], "gateway_id": g["id"], "protocol": "modbus", "units_per_count": 1, "auto_downtime": False, "min_stop_seconds": 180,
                                               "config": {"host": "127.0.0.1", "port": 15020, "unit_id": 1, "poll_ms": 1000, "counter": {"area": "holding", "address": 0, "words": 2}}})
    CNT = lambda h, odo: sql(f"insert into machine_counter_samples(station_id, at, odometer) values ({s1['id']}, '{AT(h)}', {odo})")
    CNT(-2.2, 1000)

    # ---- Trạm: lượt làm, đo theo số đếm
    call("POST", "/station/login", {"code": "NV1", "pin": "1234"}, h=tc)
    sql(f"update shopfloor_logins set login_at = now() - interval '3 hours' where worker_id = {w1}")
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op10, "at": AT(-2)}, h=tc)
    CNT(-1.5, 1030); CNT(-1.1, 1062)
    sm = call("GET", "/station/me", h=tc)["sampling"]
    check(N(sm["every_qty"]) == 50 and N(sm["run_count"]) == 62 and N(sm["next_qty"]) == 50 and sm["tool_change"] and sm["tool_ok"] and sm["finish_block"] is None,
          f"trạm: máy đếm 62 trong lượt, đến hạn đo ở 50 (chưa thay dao nên kết thúc được)")
    SMP = lambda kind, dia, bavia=True, at=None, e=200, cid_=None: call("POST", f"/station/runs/{key}/samples", {"client_id": cid_ or U(), "at": at, "kind": kind, "worker_id": None,
        "results": [{"seq": 1, "measured": dia, "passed": None, "note": None, "values": None}, {"seq": 2, "measured": None, "passed": bavia, "note": None, "values": None}], "note": None}, h=tc, expect=e)
    FIN = lambda e=200: call("POST", f"/station/runs/{key}/finish", {"client_id": U(), "at": AT(0), "good": 120, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc, expect=e)
    SMP("first", 20.0, e=400)
    SMP("tool", 20.0, e=400)
    check(sql(f"select count(*) from qc_station_samples where company_id = {cid}") == "0", "không đặt đo sản phẩm đầu; chưa thay dao thì không đo Sau thay dao")
    r = SMP("count", 20.01, at=AT(-1.0))
    check(r["passed"] and N(sql(f"select counter_qty from qc_station_samples where id = {r['id']}")) == 62, f"đo theo số sản phẩm {r['sample_no']}: ghi số đếm 62")
    CNT(-0.6, 1100)
    sm = call("GET", "/station/me", h=tc)["sampling"]
    check(N(sm["run_count"]) == 100 and N(sm["next_qty"]) == 112, "đến hạn tiếp = 62 + 50 = 112, máy mới đếm 100: chưa đến hạn")

    # ---- Thay dao
    TCH = lambda tool, reason, at, e=200, cid_=None, worker=None: call("POST", "/station/tools/change", {"client_id": cid_ or U(), "at": at, "tool": tool, "reason": reason, "worker_id": worker, "note": "Mòn lưỡi"}, h=tc, expect=e)
    TCH("", "wear", AT(-0.5), 400); TCH("Dao tiện T1", "xx", AT(-0.5), 400); TCH("Dao tiện T1", "wear", AT(-0.5), 400, worker=999999)
    c1 = U(); t1 = TCH("Dao tiện T1", "wear", AT(-0.5), cid_=c1); t1b = TCH("Dao tiện T1", "wear", AT(-0.5), cid_=c1)
    check(t1["measure"] is True and t1b.get("duplicate") and sql(f"select count(*) from shopfloor_tool_changes where company_id = {cid}") == "1", "ghi thay dao: trạm được nhắc đo; gửi lại cùng mã không ghi hai lần")
    sm = call("GET", "/station/me", h=tc)["sampling"]
    check(not sm["tool_ok"] and "thay dao" in sm["finish_block"] and sm["last_tool_change"]["tool"] == "Dao tiện T1" and sm["last_tool_change"]["reason"] == "Mòn", "đã thay dao: chưa đo thì chưa kết thúc được")
    FIN(409)
    SMP("tool", 20.0, at=AT(-0.55), e=400)
    r = SMP("tool", 20.05, at=AT(-0.45))
    check(r["passed"] is False, f"đo sau thay dao {r['sample_no']}: 20,05 ngoài yêu cầu → không đạt")
    check("chưa đạt" in call("GET", "/station/me", h=tc)["sampling"]["finish_block"], "đo sau thay dao chưa đạt: chưa kết thúc được")
    FIN(409)
    rt = SMP("tool", 20.0, at=AT(-0.4))
    check(rt["passed"] and call("GET", "/station/me", h=tc)["sampling"]["tool_ok"], f"đo lại đạt {rt['sample_no']}")
    FIN()
    check(sql(f"select count(*) from production_operation_reports where order_id = {mo}") == "1", "đo sau thay dao đạt: kết thúc lượt, lập báo cáo")
    t2 = TCH("Mũi khoan 6", "planned", AT(0))
    check(t2["measure"] is False and sql(f"select run_id is null from shopfloor_tool_changes where company_id = {cid} and tool like 'M_i khoan 6'") == "t", "thay dao khi không có lượt: ghi lại, không gắn lượt, không phải đo")

    # ---- Văn phòng
    ls = call("GET", "/qc/station-samples")
    byno = {x["sample_no"]: x for x in ls}
    check(len(ls) == 3 and [x["kind_name"] for x in ls][::-1] == ["Theo số sản phẩm", "Sau thay dao", "Sau thay dao"], "danh sách phiếu đo: 1 theo số sản phẩm, 2 sau thay dao")
    check(N(ls[-1]["counter_qty"]) == 62 and N(byno[rt["sample_no"]]["counter_qty"]) == 100 and (byno[rt["sample_no"]]["tool"] or "").startswith("Dao tiện T1 (Mòn,"),
          f"cột Số đếm 62 / 100, cột Sau thay dao: {byno[rt['sample_no']]['tool']}")
    check(N(call("GET", f"/qc/station-samples/{rt['id']}")["sample"]["counter_qty"]) == 100, "chi tiết phiếu đo có số đếm")
    tl = call("GET", f"/qc/station-tool-changes?from={D(-1)}&to={D(0)}")
    tm = {x["tool"]: x for x in tl}
    check(len(tl) == 2 and tm["Dao tiện T1"]["checked_by"] == rt["sample_no"] and tm["Dao tiện T1"]["reason_name"] == "Mòn" and tm["Dao tiện T1"]["order_code"] and tm["Dao tiện T1"]["worker_code"] == "NV1"
          and tm["Mũi khoan 6"]["checked_by"] is None and tm["Mũi khoan 6"]["reason_name"] == "Định kỳ", "các lần thay dao: phiếu đo đạt kiểm lần thay; lần thay ngoài lượt chưa có phiếu")
    check(len(call("GET", f"/qc/station-tool-changes?from={D(1)}&to={D(1)}")) == 0, "lọc theo ngày")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op10, "at": AT(-0.02)}, h=tc)
        CNT(0, 1160)                                                                            # lượt mới: máy đếm 60, đến hạn đo ở 50
        save(); print(f"UI cid={cid}|{tc['X-Station-Token']}|{rt['sample_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from qc_station_samples where company_id = {cid}; delete from shopfloor_tool_changes where company_id = {cid}; "
                  f"delete from machine_links where company_id = {cid}; delete from machine_gateways where company_id = {cid}; "
                  f"delete from shopfloor_downtimes where company_id = {cid}; "
                  f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; delete from qc_checks where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "qc_plans", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T356'") == "0" and os.path.exists(SP):
        os.remove(SP)
