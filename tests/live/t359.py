import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (303 — lịch ngày, tải năng lực dùng giờ chuẩn bị theo bảng giờ, ca): tổ sơn gom theo nhóm, ma trận trắng → đen 0,5, đen → trắng 1,5;
# lệnh xếp lịch ngày (không dời tay) → bảng giờ, ca tính giờ chuẩn bị → bảng lịch, xem trước / lưu lịch, tải năng lực (cả chi tiết ô), công đoạn của lệnh dùng giờ đó;
# xếp lại vẫn ổn định; tắt gom thì tải tăng lại; sửa công đoạn lệnh đổi nhóm thì bỏ giờ cũ.
# Chạy: python tests/live/t359.py run | clean (run ui: in "UI cid=<cid>|<ngày lịch>|<lệnh ghế trắng>|<lệnh ghế đen>|<lệnh bàn trắng>" rồi đợi Enter — ui/erp-370-shot.js). Đơn vị T359.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state359.json")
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
    cid = call("POST", "/companies", {"code": "T359", "name": "Đơn vị thử lịch ngày theo ma trận chuẩn bị", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    IT = lambda c, n: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    gtr, gde, btr = IT("GTRANG", "Ghế trắng"), IT("GDEN", "Ghế đen"), IT("BTRANG", "Bàn trắng")
    son = call("POST", "/work-centers", {"code": "SON", "name": "Tổ sơn", "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111",
        "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [son], "breaks": [{"start": "12:00", "end": "13:00"}]}]})
    G = lambda code, name: call("POST", "/production-ops/setup/groups", {"code": code, "name": name, "note": None, "is_active": True})["id"]
    trang, den = G("TRANG", "Màu trắng"), G("DEN", "Màu đen")
    OP = lambda grp: {"operations": [{"seq": 10, "name": "Sơn", "work_center_id": son, "setup_hours": 1, "run_hours": 0.02, "crew": 1, "machines": 1, "move_days": 0,
                                     "note": None, "alternatives": [], "setup_group_id": grp}]}
    call("PUT", f"/routings/{gtr}", OP(trang)); call("PUT", f"/routings/{gde}", OP(den)); call("PUT", f"/routings/{btr}", OP(trang))
    R = lambda f, t, h: {"work_center_id": None, "from_group_id": f, "to_group_id": t, "hours": h, "note": None}
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(trang, den, 0.5), R(den, trang, 1.5)]})
    call("PUT", "/production-ops/setup/sequence", {"center_ids": [son]})
    DUE = D(6)

    def MO(it, prio):
        m = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": DUE, "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                               "priority": prio, "lines": [{"item_id": it, "quantity": 50, "note": None}]})["id"]
        g = call("GET", f"/production-orders/{m}")
        return m, g["operations"][0]["id"], g["code"]
    # Mỗi lệnh 1 giờ chuẩn bị (quy trình) + 1 giờ chạy; thứ tự lệnh: ghế trắng, ghế đen, bàn trắng.
    (ma, a, ca), (mb, b, cb), (mc, c, cc) = MO(gtr, 1), MO(gde, 2), MO(btr, 3)
    SL = lambda o: sql(f"select coalesce(string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'MM-DD HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI'), ', ' order by start_at), '') "
                       f"from production_operation_slots where operation_id = {o}")
    DAYS = lambda o: sql(f"select coalesce(sum(hours), 0)::float8 from production_operation_days where operation_id = {o}")

    def schedule():
        pv = call("POST", "/production-ops/schedule/preview", {"early": False})
        call("POST", "/production-ops/schedule/save", {"early": False, "token": pv["token"]})
        return {o["id"]: o for l in pv["lines"] for o in l["operations"]}
    p1 = schedule()
    check([p1[x]["hours"] for x in (a, b, c)] == [2, 2, 2], f"lần xếp đầu: chưa có giờ, ca nên lịch ngày theo quy trình 2 / 2 / 2 giờ ({[p1[x]['hours'] for x in (a, b, c)]})")
    S1 = (SL(a), SL(c), SL(b))
    day = DUE[5:]
    check(S1 == (f"{day} 08:00-10:00", f"{day} 10:00-11:00", f"{day} 11:00-12:00, {day} 13:00-13:30"), f"bảng giờ, ca gom: trắng 8–10, trắng 10–11, đen 11–13:30 ({S1})")

    # ---- Lịch ngày, tải năng lực dùng giờ chuẩn bị của bảng giờ, ca
    bd = call("GET", f"/production-ops/board?from={DUE}&days=1")
    ops = {o["id"]: o for o in bd["operations"]}
    check([float(ops[x]["hours"]) for x in (a, b, c)] == [2, 1.5, 1], f"bảng lịch: giờ còn lại 2 / 1,5 / 1 (chuẩn bị 1 / 0,5 / 0) ({[ops[x]['hours'] for x in (a, b, c)]})")
    check((float(ops[c]["setup_hours"]), float(ops[c]["routing_setup_hours"]), float(ops[b]["setup_hours"])) == (0, 1, 0.5), "bảng lịch trả giờ chuẩn bị theo giờ, ca và của quy trình")
    cell = [x for x in bd["centers"] if x["code"] == "SON"][0]["days"][0]
    check(float(cell["load"]) == 4.5, f"ô tổ sơn ngày {DUE}: đã xếp 4,5 giờ thay vì 6 ({cell['load']})")
    cap = call("GET", f"/production-ops/capacity?from={DUE}&to={DUE}")
    cl = [x for x in cap["centers"] if x["code"] == "SON"][0]
    check(float(cl["load"]) == 4.5, f"tải năng lực tổ sơn 4,5 giờ ({cl['load']})")
    det = {x["operation_id"]: x for x in call("GET", f"/production-ops/capacity/detail?workCenterId={son}&from={DUE}&to={DUE}")}
    check((float(det[c]["remaining_hours"]), float(det[c]["setup_hours"]), float(det[c]["routing_setup_hours"])) == (1, 0, 1), f"chi tiết ô: bàn trắng 1 giờ, chuẩn bị 0 / quy trình 1 ({det[c]})")
    po = call("GET", f"/production-orders/{mc}")["operations"][0]
    check((float(po["remaining_hours"]), float(po["shift_setup_hours"])) == (1, 0), f"công đoạn của lệnh: giờ còn lại 1, chuẩn bị theo giờ, ca 0 ({po['remaining_hours']}, {po['shift_setup_hours']})")

    # ---- Xếp lại lịch ngày: dùng giờ đó, giờ, ca giữ nguyên
    p2 = schedule()
    check([p2[x]["hours"] for x in (a, b, c)] == [2, 1.5, 1], f"xem trước lịch ngày: 2 / 1,5 / 1 giờ ({[p2[x]['hours'] for x in (a, b, c)]})")
    check((DAYS(a), DAYS(b), DAYS(c)) == ("2", "1.5", "1"), f"lịch ngày lưu giờ từng ngày theo đó ({DAYS(a)}, {DAYS(b)}, {DAYS(c)})")
    check((SL(a), SL(c), SL(b)) == S1, f"xếp lại: giờ, ca không đổi ({SL(a)} | {SL(c)} | {SL(b)})")
    call("POST", "/production-ops/schedule/shifts")
    check((SL(a), SL(c), SL(b)) == S1, "xếp giờ, ca lần nữa: vẫn như cũ")
    if ui:
        save(); print(f"UI cid={cid}|{DUE}|{ca}|{cb}|{cc}", flush=True)
        try: input()
        except EOFError: pass
        sys.exit(0)

    # ---- Tắt gom: đen chen giữa, đen → trắng 1,5; tải tăng
    call("PUT", "/production-ops/setup/sequence", {"center_ids": []})
    det = {x["operation_id"]: x for x in call("GET", f"/production-ops/capacity/detail?workCenterId={son}&from={DUE}&to={DUE}")}
    check([float(det[x]["remaining_hours"]) for x in (a, b, c)] == [2, 1.5, 2.5], f"tắt gom: bàn trắng sau đen 2,5 giờ (chuẩn bị 1,5) ({[det[x]['remaining_hours'] for x in (a, b, c)]})")

    # ---- Sửa công đoạn lệnh đổi nhóm: bỏ giờ chuẩn bị cũ, dùng quy trình tới lần xếp sau (xếp lại ngay khi lưu công đoạn thì đã tính lại)
    ops_c = call("GET", f"/production-orders/{mc}")["operations"]
    call("PUT", f"/production-ops/orders/{mc}", {"operations": [{"id": o["id"], "line_id": o["line_id"], "seq": o["seq"], "name": o["name"], "work_center_id": o["work_center_id"],
        "setup_hours": o["setup_hours"], "run_hours": o["run_hours"], "crew": o["crew"], "machines": o["machines"], "move_days": o["move_days"], "note": o["note"], "qc_required": False,
        "qc_plan_id": None, "setup_group_id": den} for o in ops_c]})
    v = sql(f"select coalesce(shift_setup_hours::float8::text, '-') from production_order_operations where id = {c}")
    po = call("GET", f"/production-orders/{mc}")["operations"][0]
    check(v == "-" and float(po["remaining_hours"]) == 2, f"đổi nhóm bàn sang đen: bỏ giờ chuẩn bị theo giờ, ca cũ, dùng quy trình 1 + 1 ({v}, còn {po['remaining_hours']})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "setup_matrix", "setup_groups", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T359'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
