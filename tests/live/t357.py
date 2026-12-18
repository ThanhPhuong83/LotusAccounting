import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (301 — thời gian chuẩn bị phụ thuộc thứ tự): nhóm chuẩn bị (màu) gắn vào công đoạn quy trình, lệnh chụp theo; bảng giờ, ca thay giờ chuẩn bị của quy trình
# bằng giờ của ma trận theo việc chạy liền trước trên máy (cùng màu 0 giờ, trắng → đen 0,5 giờ, bất kỳ → trắng 1,5 giờ ở tổ sơn); ghim chạy trước đổi thứ tự thì đổi giờ chuẩn bị;
# đổi nhóm ở công đoạn lệnh; xoá / ngừng dùng nhóm; nhật ký.
# Chạy: python tests/live/t357.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>|<lệnh ghế trắng>|<lệnh bàn>|<lệnh ghế đen>" rồi đợi Enter — ui/erp-368-shot.js). Đơn vị T357.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state357.json")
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
    cid = call("POST", "/companies", {"code": "T357", "name": "Đơn vị thử chuẩn bị theo thứ tự", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    IT = lambda c, n: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    gtr, gde, gtr2 = IT("GTRANG", "Ghế trắng"), IT("GDEN", "Ghế đen"), IT("BTRANG", "Bàn trắng")
    son = call("POST", "/work-centers", {"code": "SON", "name": "Tổ sơn", "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                         "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [son], "breaks": [{"start": "12:00", "end": "13:00"}]}]})

    # ---- Nhóm chuẩn bị
    G = lambda code, name, e=200, active=True: call("POST", "/production-ops/setup/groups", {"code": code, "name": name, "note": None, "is_active": active}, expect=e)
    G("", "x", 400); G("X" * 31, "x", 400)
    trang, den = G("TRANG", "Màu trắng")["id"], G("DEN", "Màu đen")["id"]
    G("trang", "Trùng", 409)
    OP = lambda grp, setup=1: {"operations": [{"seq": 10, "name": "Sơn", "work_center_id": son, "setup_hours": setup, "run_hours": 0.02, "crew": 1, "machines": 1, "move_days": 0, "note": None,
                                               "alternatives": [], "setup_group_id": grp}]}
    call("PUT", f"/routings/{gtr}", OP(999999), expect=400)
    call("PUT", f"/routings/{gtr}", OP(trang)); call("PUT", f"/routings/{gtr2}", OP(trang)); call("PUT", f"/routings/{gde}", OP(den))
    check(call("GET", f"/routings/{gtr}")[0]["setup_group_id"] == trang, "quy trình: công đoạn Sơn nhóm TRANG")

    def MO(it, qty, prio):
        m = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                               "priority": prio, "lines": [{"item_id": it, "quantity": qty, "note": None}]})["id"]
        g = call("GET", f"/production-orders/{m}")
        for o in g["operations"]:
            call("PUT", f"/production-ops/{o['id']}/move", {"date": D(1), "work_center_id": None})
        return m, g["operations"][0]["id"], g["code"]
    ma, a, ca = MO(gtr, 100, 1)                                               # Ghế trắng: 1 + 2 giờ
    mb, b, cb = MO(gtr2, 100, 2)                                              # Bàn trắng: 1 + 2 giờ
    mc, c, cc = MO(gde, 50, 3)                                                # Ghế đen: 1 + 1 giờ
    check(sql(f"select string_agg(coalesce(setup_group_id::text, '-'), ',' order by id) from production_order_operations where id in ({a}, {b}, {c})") == f"{trang},{trang},{den}",
          "lệnh chụp nhóm chuẩn bị từ quy trình")
    SL = lambda o: sql(f"select coalesce(string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI'), ', ' order by start_at), '') "
                       f"from production_operation_slots where operation_id = {o}")
    SU = lambda o: sql(f"select coalesce(shift_setup_hours::float8::text, '-') || '|' || coalesce((select code from setup_groups where id = shift_setup_from), '-') from production_order_operations where id = {o}")
    call("POST", "/production-ops/schedule/shifts")
    check((SL(a), SL(b), SL(c)) == ("08:00-11:00", "11:00-12:00, 13:00-14:00", "14:00-16:00"), f"chưa có ma trận: trắng 8–11, trắng tiếp 11–14 (cùng màu 0 giờ chuẩn bị), đen 14–16 ({SL(a)} | {SL(b)} | {SL(c)})")
    check((SU(a), SU(b), SU(c)) == ("1|-", "0|TRANG", "1|TRANG"), f"giờ chuẩn bị đã dùng: 1 (chưa biết máy) / 0 (cùng trắng) / 1 (trắng → đen, chưa có dòng: quy trình) ({SU(a)}, {SU(b)}, {SU(c)})")

    # ---- Ma trận
    R = lambda wc, f, t, h, note=None: {"work_center_id": wc, "from_group_id": f, "to_group_id": t, "hours": h, "note": note}
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(None, trang, den, 0.5), R(None, trang, den, 1)]}, expect=400)
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(None, trang, den, -1)]}, expect=400)
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(None, trang, 999999, 1)]}, expect=400)
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(999999, trang, den, 1)]}, expect=400)
    r = call("PUT", "/production-ops/setup/matrix", {"rules": [R(None, trang, den, 0.5, "Trắng sang đen: rửa nhanh"), R(son, None, trang, 1.5, "Sang trắng: rửa kỹ")]})
    check(r["rules"] == 2 and r["placed"] == 3, f"lưu ma trận 2 dòng, xếp lại 3 công đoạn ({r})")
    check((SL(a), SL(b), SL(c)) == ("08:00-11:30", "11:30-12:00, 13:00-14:30", "14:30-16:00"),
          f"theo ma trận: trắng 8–11:30 (bất kỳ → trắng 1,5), trắng tiếp 11:30–14:30 (0), đen 14:30–16 (trắng → đen 0,5) ({SL(a)} | {SL(b)} | {SL(c)})")
    check((SU(a), SU(b), SU(c)) == ("1.5|-", "0|TRANG", "0.5|TRANG"), f"giờ chuẩn bị: 1,5 / 0 / 0,5 ({SU(a)}, {SU(b)}, {SU(c)})")
    bd = call("GET", f"/production-ops/board/shifts?from={D(1)}&days=1")
    sc = [s for s in bd["slots"] if s["operation_id"] == c][0]
    check((sc["setup_group"], sc["setup_from"], float(sc["setup_hours"]), float(sc["routing_setup_hours"])) == ("DEN", "TRANG", 0.5, 1.0), f"bảng giờ, ca: đen, đổi từ trắng, 0,5 giờ / quy trình 1 ({sc['setup_group']}, {sc['setup_from']})")
    sg = call("GET", "/production-ops/setup")
    gm = {x["code"]: x for x in sg["groups"]}
    check(gm["TRANG"]["routing_ops"] == 2 and gm["TRANG"]["open_ops"] == 2 and gm["DEN"]["open_ops"] == 1 and len(sg["rules"]) == 2 and sg["rules"][0]["work_center_code"] is None,
          "danh sách nhóm: số công đoạn quy trình, lệnh mở; 2 dòng ma trận")

    # ---- Ghim đen chạy trước lúc 8:00: thứ tự đổi → giờ chuẩn bị đổi
    call("PUT", f"/production-ops/{c}/pin", {"start": T(1, "08:00"), "work_center_id": None, "chain": False})
    check((SL(c), SU(c)) == ("08:00-10:00", "1|-"), f"đen ghim 8:00: máy chưa biết nhóm, không có dòng sang đen: giờ quy trình 1 ({SL(c)}, {SU(c)})")
    check((SL(a), SU(a)) == ("10:00-12:00, 13:00-14:30", "1.5|DEN"), f"trắng sau đen: bất kỳ → trắng 1,5 (tổ sơn) ({SL(a)}, {SU(a)})")
    check(SU(b) == "0|TRANG", f"trắng tiếp: 0 ({SU(b)})")

    # ---- Đổi nhóm ở công đoạn lệnh
    def EDIT(m, grp, e=200):
        ops = call("GET", f"/production-orders/{m}")["operations"]
        return call("PUT", f"/production-ops/orders/{m}", {"operations": [{"id": o["id"], "line_id": o["line_id"], "seq": o["seq"], "name": o["name"], "work_center_id": o["work_center_id"],
            "setup_hours": o["setup_hours"], "run_hours": o["run_hours"], "crew": o["crew"], "machines": o["machines"], "move_days": o["move_days"], "note": o["note"], "qc_required": False,
            "qc_plan_id": None, "setup_group_id": grp} for o in ops]}, expect=e)
    check(call("GET", f"/production-orders/{mb}")["operations"][0]["setup_group_id"] == trang, "công đoạn lệnh trả nhóm chuẩn bị")
    EDIT(mb, 999999, 400)
    EDIT(mb, den)
    call("POST", "/production-ops/schedule/shifts")
    check(SU(b) == "0.5|TRANG", f"bàn đổi sang đen ở lệnh: trắng → đen 0,5 ({SU(b)})")

    # ---- Nhóm: xoá / ngừng dùng
    call("DELETE", f"/production-ops/setup/groups/{trang}", expect=409)
    xanh = G("XANH", "Màu xanh")["id"]
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(None, trang, den, 0.5), R(son, None, trang, 1.5), R(None, xanh, trang, 2)]})
    call("DELETE", f"/production-ops/setup/groups/{xanh}")
    check(sql(f"select count(*) from setup_matrix where company_id = {cid}") == "2", "xoá nhóm chưa dùng: dòng ma trận của nhóm xoá theo")
    call("PUT", f"/production-ops/setup/groups/{den}", {"code": "DEN", "name": "Màu đen", "note": "Ngừng", "is_active": False})
    call("PUT", f"/routings/{gde}", OP(den), expect=400)
    call("PUT", f"/production-ops/setup/groups/{den}", {"code": "DEN", "name": "Màu đen", "note": None, "is_active": True})
    au = sql(f"select string_agg(entity, ',' order by id) from audit_log where company_id = {cid} and entity in ('setup_groups', 'setup_matrix')")
    check(au.count("setup_matrix") == 2 and au.count("setup_groups") >= 6, f"nhật ký nhóm, ma trận ({au})")
    if ui:
        save(); print(f"UI cid={cid}|{D(1)}|{ca}|{cb}|{cc}", flush=True)
        try: input()
        except EOFError: pass
        sys.exit(0)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "setup_matrix", "setup_groups", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T357'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
