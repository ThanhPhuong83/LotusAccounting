import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (302 — tự gom việc cùng nhóm chuẩn bị): tổ sơn bật gom, trong ngày chạy liền các lệnh cùng màu (trắng, trắng, rồi đen) thay vì theo thứ tự xếp lệnh (trắng, đen, trắng);
# lệnh của ngày sau không kéo lên; trung tâm không bật vẫn theo thứ tự lệnh; tắt gom thì về như cũ; kiểm đầu vào; bảng giờ, ca ghi trung tâm gom; nhật ký.
# Chạy: python tests/live/t358.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>|<lệnh ghế trắng>|<lệnh ghế đen>|<lệnh bàn trắng>" rồi đợi Enter — ui/erp-369-shot.js). Đơn vị T358.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state358.json")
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
    cid = call("POST", "/companies", {"code": "T358", "name": "Đơn vị thử gom theo nhóm chuẩn bị", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    IT = lambda c, n: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    gtr, gde, btr, ltr, lde = IT("GTRANG", "Ghế trắng"), IT("GDEN", "Ghế đen"), IT("BTRANG", "Bàn trắng"), IT("LTRANG", "Lọ trắng"), IT("LDEN", "Lọ đen")
    WC = lambda code, name, active=True: call("POST", "/work-centers", {"code": code, "name": name, "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111",
        "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": active, "asset_ids": [], "exceptions": []})["id"]
    son, in_, cu = WC("SON", "Tổ sơn"), WC("IN", "Máy in"), WC("CU", "Máy cũ", False)
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [son, in_], "breaks": [{"start": "12:00", "end": "13:00"}]}]})
    G = lambda code, name: call("POST", "/production-ops/setup/groups", {"code": code, "name": name, "note": None, "is_active": True})["id"]
    trang, den = G("TRANG", "Màu trắng"), G("DEN", "Màu đen")
    OP = lambda wc, grp: {"operations": [{"seq": 10, "name": "Sơn" if wc == son else "In", "work_center_id": wc, "setup_hours": 1, "run_hours": 0.02, "crew": 1, "machines": 1, "move_days": 0,
                                         "note": None, "alternatives": [], "setup_group_id": grp}]}
    call("PUT", f"/routings/{gtr}", OP(son, trang)); call("PUT", f"/routings/{gde}", OP(son, den)); call("PUT", f"/routings/{btr}", OP(son, trang))
    call("PUT", f"/routings/{ltr}", OP(in_, trang)); call("PUT", f"/routings/{lde}", OP(in_, den))
    R = lambda f, t, h: {"work_center_id": None, "from_group_id": f, "to_group_id": t, "hours": h, "note": None}
    call("PUT", "/production-ops/setup/matrix", {"rules": [R(trang, den, 0.5), R(den, trang, 1.5)]})

    def MO(it, prio, day=1):
        m = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                               "priority": prio, "lines": [{"item_id": it, "quantity": 50, "note": None}]})["id"]
        g = call("GET", f"/production-orders/{m}")
        for o in g["operations"]:
            call("PUT", f"/production-ops/{o['id']}/move", {"date": D(day), "work_center_id": None})
        return g["operations"][0]["id"], g["code"]
    # Mỗi lệnh 1 giờ chuẩn bị (quy trình) + 1 giờ chạy. Thứ tự xếp lệnh: ghế trắng, ghế đen, bàn trắng; bàn trắng ngày kia; máy in: lọ trắng, lọ đen, lọ trắng.
    a, ca = MO(gtr, 1); b, cb = MO(gde, 2); c, cc = MO(btr, 3); d, _ = MO(btr, 4, day=2)
    e, _ = MO(ltr, 1); f, _ = MO(lde, 2); g2, _ = MO(ltr, 3)
    SL = lambda o: sql(f"select coalesce(string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI'), ', ' order by start_at), '') "
                       f"from production_operation_slots where operation_id = {o}")
    SU = lambda o: sql(f"select coalesce(shift_setup_hours::float8::text, '-') || '|' || coalesce((select code from setup_groups where id = shift_setup_from), '-') from production_order_operations where id = {o}")
    DAY = lambda o: sql(f"select to_char(min(start_at at time zone 'Asia/Ho_Chi_Minh'), 'YYYY-MM-DD') from production_operation_slots where operation_id = {o}")
    call("POST", "/production-ops/schedule/shifts")
    before = (SL(a), SL(b), SL(c))
    check(before == ("08:00-10:00", "10:00-11:30", "11:30-12:00, 13:00-15:00"), f"chưa gom: theo thứ tự lệnh, trắng → đen 0,5, đen → trắng 1,5 ({before})")

    # ---- Kiểm đầu vào
    call("PUT", "/production-ops/setup/sequence", {"center_ids": [999999]}, expect=400)
    call("PUT", "/production-ops/setup/sequence", {"center_ids": [cu]}, expect=400)
    r = call("PUT", "/production-ops/setup/sequence", {"center_ids": [son, son]})
    check(r["changed"] == 1 and r["placed"] == 7, f"bật gom tổ sơn: đổi 1 trung tâm, xếp lại 7 công đoạn ({r})")
    check((SL(a), SL(c), SL(b)) == ("08:00-10:00", "10:00-11:00", "11:00-12:00, 13:00-13:30"),
          f"gom: ghế trắng 8–10, bàn trắng liền 10–11 (0 giờ chuẩn bị), ghế đen 11–13:30 (trắng → đen 0,5) ({SL(a)} | {SL(c)} | {SL(b)})")
    check((SU(c), SU(b)) == ("0|TRANG", "0.5|TRANG"), f"giờ chuẩn bị: bàn trắng 0 từ TRANG, ghế đen 0,5 từ TRANG ({SU(c)}, {SU(b)})")
    check(DAY(d) == D(2) and SU(d) == "1.5|DEN", f"bàn trắng ngày kia không kéo lên, đổi đen → trắng 1,5 ({DAY(d)}, {SU(d)})")
    check((SL(e), SL(f), SL(g2)) == ("08:00-10:00", "10:00-11:30", "11:30-12:00, 13:00-15:00"), f"máy in không bật gom: theo thứ tự lệnh ({SL(e)} | {SL(f)} | {SL(g2)})")
    r = call("PUT", "/production-ops/setup/sequence", {"center_ids": [son]})
    check(r["changed"] == 0, "lưu lại như cũ: không đổi gì")
    sg = call("GET", "/production-ops/setup")
    cm = {x["code"]: x for x in sg["centers"]}
    check(cm["SON"]["setup_sequence"] and not cm["IN"]["setup_sequence"] and cm["SON"]["has_shifts"] and "CU" not in cm, "danh sách trung tâm: tổ sơn gom, máy in không, máy cũ ngừng dùng không hiện")
    bd = call("GET", f"/production-ops/board/shifts?from={D(1)}&days=1")
    bm = {x["code"]: x for x in bd["centers"]}
    check(bm["SON"]["setup_sequence"] and not bm["IN"]["setup_sequence"], "bảng giờ, ca: trung tâm ghi gom theo nhóm")
    if ui:
        save(); print(f"UI cid={cid}|{D(1)}|{ca}|{cb}|{cc}", flush=True)
        try: input()
        except EOFError: pass
        sys.exit(0)
    # ---- Tắt gom: về như cũ
    call("PUT", "/production-ops/setup/sequence", {"center_ids": []})
    check((SL(a), SL(b), SL(c)) == before, f"tắt gom: về thứ tự lệnh ({SL(a)} | {SL(b)} | {SL(c)})")
    au = sql(f"select string_agg(detail, ' / ' order by id) from audit_log where company_id = {cid} and entity = 'work_centers' and action = 'update'")
    check("SON bật" in au and "SON tắt" in au, f"nhật ký bật / tắt gom ({au})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "setup_matrix", "setup_groups", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T358'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
