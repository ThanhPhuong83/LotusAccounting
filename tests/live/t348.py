import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (293 — kéo thả trên bảng giờ, ca): ghim công đoạn vào giờ bắt đầu; việc khác dời ra sau khung ghim (không chen giữa); giờ bận → giờ trống kế tiếp;
# ghim chạy liền qua ngày, lịch ngày theo giờ đã xếp; trước công đoạn trước / trễ hạn chỉ báo; sang trung tâm làm thay; lỗi (giờ đã qua, không làm thay, chưa gán ca,
# đang chạy ở trạm); xếp giờ, ca lại / lưu xếp lịch giữ ghim; dời ngày ở bảng lịch bỏ ghim; bỏ ghim; nhật ký. Ngày tính từ ngày mai.
# Chạy: python tests/live/t348.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>|<lệnh A>|<lệnh B>" rồi đợi Enter — ui/erp-358-shot.js). Đơn vị T348.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state348.json")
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
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
ui = len(sys.argv) > 2 and sys.argv[2] == "ui"
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
T = lambda day, hhmm: f"{D(day)}T{hhmm}:00"
NOW = datetime.datetime.now(datetime.timezone.utc)
AT = lambda m: (NOW + datetime.timedelta(minutes=m)).isoformat()
U = lambda: str(uuid.uuid4())

if step == "run":
    cid = call("POST", "/companies", {"code": "T348", "name": "Đơn vị thử kéo thả giờ, ca", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    WC = lambda c, n: call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                                     "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, cat2, cat3, may = WC("CAT", "Tổ cắt"), WC("CAT2", "Tổ cắt hai"), WC("CAT3", "Tổ cắt ba"), WC("MAY", "Tổ may")
    alt = lambda w: {"work_center_id": w, "setup_hours": 0, "run_hours": 0.03, "crew": 1, "machines": 1}
    call("PUT", f"/routings/{ghe}", {"operations": [
        {"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.03, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": [alt(cat2), alt(cat3)]},
        {"seq": 20, "name": "May", "work_center_id": may, "setup_hours": 0, "run_hours": 0.02, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [cat, cat2, may], "breaks": [{"start": "12:00", "end": "13:00"}]}]})
    MO = lambda: call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                                    "priority": 3, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    a, b = MO(), MO()                                                          # mỗi lệnh: Cắt 3 giờ, May 2 giờ
    ops = {m: [o["id"] for o in call("GET", f"/production-orders/{m}")["operations"]] for m in (a, b)}
    code = {m: call("GET", f"/production-orders/{m}")["code"] for m in (a, b)}
    for m in (a, b):
        for o in ops[m]:
            call("PUT", f"/production-ops/{o}/move", {"date": D(1), "work_center_id": None})
    SL = lambda o: sql(f"select string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'DD HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI'), ', ' order by start_at) "
                       f"from production_operation_slots where operation_id = {o}")
    dd = lambda n: D(n)[8:10]
    check(SL(ops[a][0]) == f"{dd(1)} 08:00-11:00" and SL(ops[b][0]) == f"{dd(1)} 11:00-12:00, {dd(1)} 13:00-15:00", f"tự xếp: Cắt của A 8–11, của B 11–15 ({SL(ops[a][0])} | {SL(ops[b][0])})")

    # ---- Ghim Cắt của B lúc 8:00: A dời ra sau khung ghim
    r = call("PUT", f"/production-ops/{ops[b][0]}/pin", {"start": T(1, "08:00"), "work_center_id": None})
    check(r["start"][11:16] == "08:00" and r["notes"] == [], f"ghim B 8:00: bắt đầu đúng giờ, không lưu ý ({r})")
    check(SL(ops[b][0]) == f"{dd(1)} 08:00-11:00" and SL(ops[a][0]) == f"{dd(1)} 11:00-12:00, {dd(1)} 13:00-15:00", f"A dời ra sau khung ghim ({SL(ops[a][0])})")
    check(sql(f"select manual_dates from production_order_operations where id = {ops[b][0]}") == "t", "công đoạn ghim giữ ngày khi xếp lịch lại (dời tay)")
    # Ghim A lúc 9:00 (máy đang ghim B tới 11:00) → giờ trống kế tiếp
    r = call("PUT", f"/production-ops/{ops[a][0]}/pin", {"start": T(1, "09:00"), "work_center_id": None})
    check(r["start"][11:16] == "11:00" and any("bắt đầu 11:00" in n for n in r["notes"]), f"ghim A 9:00 trùng khung ghim B: bắt đầu 11:00, có lưu ý ({r['notes']})")
    # Ghim A 14:00: chạy liền qua ngày (14–16, 8–9 hôm sau), lịch ngày theo giờ đã xếp, May của A chờ
    r = call("PUT", f"/production-ops/{ops[a][0]}/pin", {"start": T(1, "14:00"), "work_center_id": None})
    check(SL(ops[a][0]) == f"{dd(1)} 14:00-16:00, {dd(2)} 08:00-09:00", f"ghim A 14:00: 14–16 rồi 8–9 ngày sau ({SL(ops[a][0])})")
    days = sql(f"select string_agg(to_char(day, 'DD') || '=' || hours::float, ',' order by day) from production_operation_days where operation_id = {ops[a][0]}")
    check(days == f"{dd(1)}=2,{dd(2)}=1", f"lịch ngày của A theo giờ đã xếp ({days})")
    check(sql(f"select to_char(end_date, 'YYYY-MM-DD') from production_order_operations where id = {ops[a][0]}") == D(2), "ngày kết thúc của A theo giờ đã xếp")
    check(SL(ops[a][1]).startswith(f"{dd(2)} 09:00"), f"May của A chờ Cắt xong (9:00 ngày sau) ({SL(ops[a][1])})")
    # Ghim May của B trước khi Cắt của B xong: chỉ báo
    r = call("PUT", f"/production-ops/{ops[b][1]}/pin", {"start": T(1, "09:00"), "work_center_id": None})
    check(r["start"][11:16] == "09:00" and any("Công đoạn 10 Cắt xếp xong 11:00" in n for n in r["notes"]), f"ghim May của B trước khi Cắt xong: vẫn ghim, có lưu ý ({r['notes']})")
    # Xếp giờ, ca lại: ghim giữ
    call("POST", "/production-ops/schedule/shifts", {})
    check(SL(ops[a][0]) == f"{dd(1)} 14:00-16:00, {dd(2)} 08:00-09:00" and SL(ops[b][1]) == f"{dd(1)} 09:00-11:00", "xếp giờ, ca lại: giữ các ghim")
    bd = call("GET", f"/production-ops/board/shifts?from={D(1)}&days=2")
    pins = {(s["order_code"], s["seq"]): s["pin_at"] for s in bd["slots"]}
    check(pins[(code[a], 10)][11:16] == "14:00" and pins[(code[b], 10)][11:16] == "08:00" and pins[(code[a], 20)] is None, "bảng giờ, ca ghi giờ ghim")

    # ---- Sang trung tâm làm thay
    r = call("PUT", f"/production-ops/{ops[a][0]}/pin", {"start": T(1, "08:00"), "work_center_id": cat2})
    check(sql(f"select w.code from production_order_operations p join work_centers w on w.id = p.work_center_id where p.id = {ops[a][0]}") == "CAT2"
          and SL(ops[a][0]) == f"{dd(1)} 08:00-11:00", f"kéo sang CAT2 (làm thay) 8:00: đổi trung tâm, chạy 8–11 ({SL(ops[a][0])})")
    x = call("PUT", f"/production-ops/{ops[a][0]}/pin", {"start": T(1, "08:00"), "work_center_id": may}, expect=400)
    check("chưa khai làm thay" in x["message"], f"chặn: MAY không làm thay ({x['message']})")
    x = call("PUT", f"/production-ops/{ops[a][0]}/pin", {"start": T(1, "08:00"), "work_center_id": cat3}, expect=400)
    check("chưa gán ca" in x["message"], f"chặn: CAT3 chưa gán ca ({x['message']})")
    x = call("PUT", f"/production-ops/{ops[a][0]}/pin", {"start": T(-1, "08:00"), "work_center_id": None}, expect=400)
    check("giờ đã qua" in x["message"], "chặn: giờ đã qua")
    call("PUT", "/production-ops/99999999/pin", {"start": T(1, "08:00"), "work_center_id": None}, expect=404)

    # ---- Trễ hạn: ghim May của B sau ngày phải xong — chỉ báo, đánh dấu trễ
    r = call("PUT", f"/production-ops/{ops[b][1]}/pin", {"start": T(8, "08:00"), "work_center_id": None})
    check(any("phải xong" in n for n in r["notes"]) and sql(f"select bool_and(late) from production_order_operations where order_id = {b}") == "t", f"ghim sau hạn: lưu ý, lệnh trễ ({r['notes']})")
    r = call("PUT", f"/production-ops/{ops[b][1]}/pin", {"start": T(1, "13:00"), "work_center_id": None})
    check(sql(f"select bool_or(late) from production_order_operations where order_id = {b}") == "f", "ghim lại trong hạn: hết trễ")

    # ---- Lưu xếp lịch theo ngày giữ ghim
    p = call("POST", "/production-ops/schedule/preview", {})
    call("POST", "/production-ops/schedule/save", {"token": p["token"]})
    check(sql(f"select count(*) from production_order_operations where order_id in ({a},{b}) and shift_pin_at is not null") == "3", "lưu xếp lịch: còn 3 ghim")

    # ---- Việc đang chạy ở trạm không kéo được
    call("POST", "/shopfloor/workers", {"code": "NV1", "name": "Công nhân Một", "team": "Tổ cắt", "pin": "1234"})
    tc = {"X-Station-Token": call("POST", "/shopfloor/stations", {"code": "TMAY", "name": "Trạm may", "kind": "station", "work_center_id": may, "asset_id": None})["token"]}
    call("POST", "/station/login", {"code": "NV1", "pin": "1234"}, h=tc)
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": ops[a][1], "at": AT(-5)}, h=tc)
    x = call("PUT", f"/production-ops/{ops[a][1]}/pin", {"start": T(1, "10:00"), "work_center_id": None}, expect=400)
    check("đang chạy ở trạm" in x["message"], "chặn: việc đang chạy ở trạm")
    call("POST", f"/station/runs/{key}/finish", {"client_id": U(), "at": AT(0), "good": 0, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc)

    if ui:
        save(); print(f"UI cid={cid}|{D(1)}|{code[a]}|{code[b]}", flush=True); input(); sys.exit(0)

    # ---- Bỏ ghim, dời ngày bỏ ghim
    call("DELETE", f"/production-ops/{ops[b][0]}/pin")
    check(sql(f"select shift_pin_at is null and manual_dates from production_order_operations where id = {ops[b][0]}") == "t", "bỏ ghim: hết ghim, vẫn giữ ngày đã dời")
    call("DELETE", f"/production-ops/{ops[b][0]}/pin", expect=400)
    call("PUT", f"/production-ops/{ops[b][1]}/move", {"date": D(3), "work_center_id": None})
    check(sql(f"select shift_pin_at is null from production_order_operations where id = {ops[b][1]}") == "t", "dời ngày ở bảng lịch: bỏ ghim")
    check(int(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'op-pin'")) == 8, "nhật ký: ghim, bỏ ghim")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; "
                  f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T348'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
