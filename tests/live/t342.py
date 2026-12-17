import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (289 — xếp giờ, ca): lịch ngày (269) chia vào ca của trung tâm (giờ nghỉ cụ thể), lệnh gấp lấy máy trước, trung tâm hai máy chạy song song, công đoạn sau chờ
# công đoạn trước, không vừa ca thì dồn sang ngày sau; tự xếp lại khi lưu lịch / dời công đoạn; trạm xếp việc theo giờ dự kiến; trung tâm chưa gán ca không có giờ.
# Lệnh lấy ngày lệnh là ngày mai để kết quả không phụ thuộc giờ chạy thử.
# Chạy: python tests/live/t342.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-352-shot.js). Đơn vị T342.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state342.json")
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
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
T = lambda day, hhmm: f"{D(day)}T{hhmm}"

if step == "run":
    cid = call("POST", "/companies", {"code": "T342", "name": "Đơn vị thử xếp giờ, ca", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    IT = lambda c: call("POST", "/items", {"code": c, "name": "SP " + c, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    ghe, ban = IT("GHE"), IT("BAN")
    WC = lambda c, units: call("POST", "/work-centers", {"code": c, "name": "Tổ " + c, "units": units, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                                        "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, may, dg = WC("CAT", 1), WC("MAY", 2), WC("DG", 1)
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.05, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []},
                                                    {"seq": 20, "name": "May", "work_center_id": may, "setup_hours": 0, "run_hours": 0.04, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", f"/routings/{ban}", {"operations": [{"seq": 10, "name": "Đóng gói", "work_center_id": dg, "setup_hours": 0, "run_hours": 0.05, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca 1", "start": "06:00", "end": "14:00", "break_minutes": 0, "work_center_ids": [cat, may], "breaks": [{"start": "10:00", "end": "10:30"}]}]})
    MO = lambda item, q, prio: call("POST", "/production-orders", {"code": None, "order_date": D(1), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                                                   "priority": prio, "lines": [{"item_id": item, "quantity": q, "note": None}]})["id"]
    m2, m1, m3 = MO(ghe, 40, 3), MO(ghe, 60, 1), MO(ban, 20, 3)          # lệnh thường lập trước, lệnh gấp lập sau
    ops = {}
    for m in (m1, m2, m3):
        d = call("GET", f"/production-orders/{m}")
        for o in d["operations"]: ops[(d["code"], o["seq"])] = o["id"]
    code = {m: call("GET", f"/production-orders/{m}")["code"] for m in (m1, m2, m3)}
    SAVE = lambda: call("POST", "/production-ops/schedule/save", {"early": True, "token": call("POST", "/production-ops/schedule/preview", {"early": True})["token"]})
    SAVE()
    slots = lambda c, s: sql(f"select string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD\"T\"HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '/' || shift_code, ' ' order by start_at) "
                             f"from production_operation_slots where operation_id = {ops[(code[c], s)]}")
    # Ngày mai: CAT (1 máy) lệnh gấp 60 × 0,05 = 3 giờ trước: 06:00–09:00; lệnh thường 2 giờ: 09:00–10:00, nghỉ 10:00–10:30, 10:30–11:30.
    check(slots(m1, 10) == f"{D(1)}T06:00-09:00/C1", f"lệnh gấp cắt 06:00–09:00 ({slots(m1, 10)})")
    check(slots(m2, 10) == f"{D(1)}T09:00-10:00/C1 {D(1)}T10:30-11:30/C1", f"lệnh thường cắt sau lệnh gấp, tránh giờ nghỉ ({slots(m2, 10)})")
    # MAY (2 máy): may của lệnh gấp chờ cắt xong 09:00, 2,4 giờ: 09:00–10:00, 10:30–11:54; may lệnh thường chờ cắt xong 11:30, máy thứ hai rảnh: 11:30–13:06.
    check(slots(m1, 20) == f"{D(1)}T09:00-10:00/C1 {D(1)}T10:30-11:54/C1", f"may lệnh gấp chờ cắt xong ({slots(m1, 20)})")
    check(slots(m2, 20) == f"{D(1)}T11:30-13:06/C1", f"may lệnh thường chạy song song trên máy thứ hai ({slots(m2, 20)})")
    pl = sql(f"select to_char(planned_start_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '-' || to_char(planned_end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || ':' || shift_spill from production_order_operations where id = {ops[(code[m2], 10)]}")
    check(pl == "09:00-11:30:false", "giờ bắt đầu / xong dự kiến của công đoạn")
    check(sql(f"select count(*) from production_operation_slots where operation_id = {ops[(code[m3], 10)]}") == "0"
          and sql(f"select planned_start_at is null from production_order_operations where id = {ops[(code[m3], 10)]}") == "t", "trung tâm DG chưa gán ca: chỉ có lịch ngày")
    b = call("GET", f"/production-ops/board/shifts?from={D(1)}&days=1")
    check([c["code"] for c in b["centers"]] == ["CAT", "MAY"] and b["no_shift_centers"] == 1 and len(b["slots"]) == 6 and b["centers"][0]["windows"][0]["breaks"][0]["start"][11:16] == "10:00",
          "bảng giờ, ca: 2 trung tâm có ca, khung ca có giờ nghỉ, 6 đoạn; 1 trung tâm có lịch chưa gán ca")

    # ---- Không vừa ca: lệnh 220 ghế, cắt 11 giờ; lịch ngày xếp 3 giờ ngày +1 (còn trống) và 8 giờ ngày +2 theo năng lực, ca chỉ làm được 7,5 giờ → ngày +2 thiếu, dồn sang ngày +3
    m4 = MO(ghe, 220, 4)
    code[m4] = call("GET", f"/production-orders/{m4}")["code"]
    for o in call("GET", f"/production-orders/{m4}")["operations"]: ops[(code[m4], o["seq"])] = o["id"]
    SAVE()
    sp = sql(f"select shift_spill from production_order_operations where id = {ops[(code[m4], 10)]}")
    days4 = sql(f"select count(distinct (start_at at time zone 'Asia/Ho_Chi_Minh')::date) from production_operation_slots where operation_id = {ops[(code[m4], 10)]}")
    check(sp == "t" and int(days4) >= 2, f"lệnh 220 ghế: không vừa ca của các ngày lịch ngày đã định, dồn sang ngày sau ({days4} ngày)")
    check(slots(m1, 10) == f"{D(1)}T06:00-09:00/C1", "lưu lịch lại: lệnh gấp vẫn cắt đầu ca")
    b = call("GET", f"/production-ops/board/shifts?from={D(1)}&days=3")
    check(any(s["spill"] for s in b["slots"]), "bảng giờ, ca đánh dấu đoạn không vừa ca")

    # ---- Dời công đoạn: tự xếp lại giờ
    call("PUT", f"/production-ops/{ops[(code[m2], 10)]}/move", {"date": D(3), "work_center_id": None})
    check(slots(m2, 10).startswith(f"{D(3)}T"), f"dời cắt lệnh thường sang ngày +3: giờ, ca theo ngày mới ({slots(m2, 10)})")
    pe = lambda c, q: sql(f"select to_char(planned_start_at at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI') || '|' || to_char(planned_end_at at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI') || '|' || shift_spill from production_order_operations where id = {ops[(code[c], q)]}").split("|")
    c10, m20 = pe(m2, 10), pe(m2, 20)
    check(m20[0] >= c10[1] and m20[2] == "true", f"may của lệnh thường chờ cắt xong ({c10[1]}) mới bắt đầu ({m20[0]}), đánh dấu không vừa ngày đã định")
    r = call("POST", "/production-ops/schedule/shifts", {})
    check(r["placed"] >= 5, f"bấm Xếp giờ, ca: {r['placed']} công đoạn có giờ")

    # ---- Trạm: việc xếp theo giờ dự kiến
    tok = {"X-Station-Token": call("POST", "/shopfloor/stations", {"code": "TCAT", "name": "Trạm cắt", "kind": "station", "work_center_id": cat, "asset_id": None})["token"]}
    jobs = call("GET", "/station/jobs", h=tok)
    check(jobs[0]["order_code"] == code[m1] and jobs[0]["planned_start"][11:16] == "06:00" and jobs[0]["planned_start"][:10] == D(1), f"trạm cắt: việc đầu tiên là lệnh gấp, dự kiến {D(1)} 06:00")
    check([j["planned_start"] is not None for j in jobs] == [True] * len(jobs) and jobs == sorted(jobs, key=lambda j: j["planned_start"]), "danh sách việc xếp theo giờ dự kiến")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}|{D(1)}|{tok['X-Station-Token']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_shifts where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T342'") == "0" and os.path.exists(SP):
        os.remove(SP)
