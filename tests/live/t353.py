import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (298 — số máy làm thêm giờ, nhắc vượt giới hạn): làm thêm chỉ một số máy của trung tâm; năng lực ngày cộng giờ máy theo số máy làm thêm; bảng giờ, ca chỉ xếp
# việc của Máy 1…N vào khung làm thêm; kiểm số máy; sửa số máy; nhật ký; Việc cần làm nhắc lần làm thêm vượt giới hạn trong 31 ngày tới.
# Chạy: python tests/live/t353.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>" rồi đợi Enter — ui/erp-363-shot.js). Đơn vị T353.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state353.json")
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

NOW = datetime.datetime.now(datetime.timezone.utc)
AT = lambda m: (NOW + datetime.timedelta(minutes=m)).isoformat()
U = lambda: str(uuid.uuid4())
VN = lambda col, t, i: sql(f"select to_char({col} at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI') from {t} where id = {i}")
MIN = lambda a, b: (datetime.datetime.fromisoformat(b) - datetime.datetime.fromisoformat(a)).total_seconds() / 60

if step == "run":
    cid = call("POST", "/companies", {"code": "T353", "name": "Đơn vị thử số máy làm thêm", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    IT = lambda c, n: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    ao, quan = IT("AO", "Áo"), IT("QUAN", "Quần")
    may = call("POST", "/work-centers", {"code": "MAY", "name": "Tổ may 2 máy", "units": 2, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                         "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    for it in (ao, quan):
        call("PUT", f"/routings/{it}", {"operations": [{"seq": 10, "name": "May", "work_center_id": may, "setup_hours": 0, "run_hours": 0.1, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [may], "breaks": [{"start": "12:00", "end": "13:00"}]}]})

    # ---- Kiểm số máy
    OT = lambda **k: {"work_center_ids": [may], "from": D(1), "to": None, "start": "16:00", "end": "19:00", "break_minutes": 0, "note": None, **k}
    for u, why in ((3, "từ 1 đến 2"), (0, "từ 1 đến 2")):
        x = call("POST", "/production-ops/overtime", OT(units=u), expect=400)
        check(why in x["message"], f"chặn số máy {u} ({x['message']})")
    r = call("POST", "/production-ops/overtime", OT(units=1, note="Một máy"))
    check(r["created"] == 1 and r["warnings"] == [], "thêm làm thêm 16–19 ngày +1 chỉ 1 máy")
    lst = call("GET", f"/production-ops/overtime?from={D(1)}&to={D(1)}")["rows"]
    check([(x["units"], x["center_units"], N(x["hours"]), N(x["machine_hours"])) for x in lst] == [(1, 2, 3, 3)], f"danh sách: 1 / 2 máy, 3 giờ, 3 giờ máy ({lst})")
    otid = lst[0]["id"]
    cap = lambda: N({d["day"][:10]: d for d in call("GET", f"/work-centers/{may}/calendar?from={D(1)}&to={D(1)}")["days"]}[D(1)]["capacity"])
    check(cap() == 17, f"năng lực ngày +1 = 2 máy × 7 + 1 máy × 3 = 17 giờ ({cap()})")
    bd = [x for x in call("GET", f"/production-ops/board?from={D(1)}&days=1")["centers"] if x["code"] == "MAY"][0]["days"][0]
    check((N(bd["capacity"]), N(bd["overtime"])) == (17, 3), "bảng lịch: năng lực 17, làm thêm 3 giờ (giờ đồng hồ)")

    # ---- Hai lệnh: áo 10 giờ máy, quần 7 giờ máy, cùng ngày +1
    def mo(it, qty, prio):
        o = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(9), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                               "priority": prio, "lines": [{"item_id": it, "quantity": qty, "note": None}]})["id"]
        op = call("GET", f"/production-orders/{o}")["operations"][0]["id"]
        call("PUT", f"/production-ops/{op}/move", {"date": D(1), "work_center_id": None})
        return op
    op1, op2 = mo(ao, 100, 1), mo(quan, 70, 2)
    days = lambda op: {r.split("|")[0]: float(r.split("|")[1]) for r in sql(f"select day, hours from production_operation_days where operation_id = {op} order by day").splitlines() if r}
    check(days(op1) == {D(1): 10.0} and days(op2) == {D(1): 7.0}, f"lịch ngày: áo 10, quần 7 giờ ngày +1 (vừa năng lực 17) ({days(op1)}, {days(op2)})")
    SL = lambda op: sql(f"select string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'DD HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || ' ' || shift_code, ', ' order by start_at) from production_operation_slots where operation_id = {op}")
    d1 = D(1)[8:10]
    check(SL(op1) == f"{d1} 08:00-12:00 C1, {d1} 13:00-16:00 C1, {d1} 16:00-19:00 Làm thêm", f"áo (Máy 1): ca C1 rồi khung làm thêm ({SL(op1)})")
    check(SL(op2) == f"{d1} 08:00-12:00 C1, {d1} 13:00-16:00 C1", f"quần (Máy 2): chỉ ca C1 ({SL(op2)})")
    b = [x for x in call("GET", f"/production-ops/board/shifts?from={D(1)}&days=1")["centers"] if x["code"] == "MAY"][0]
    check([(w["code"], w["lanes"]) for w in b["windows"]] == [("C1", None), ("Làm thêm", 1)], f"bảng giờ, ca: khung làm thêm ghi 1 máy ({b['windows']})")

    # ---- Sửa: mọi máy → năng lực 20, cả hai lệnh vào được khung làm thêm
    call("PUT", f"/production-ops/overtime/{otid}", {"day": D(1), "start": "16:00", "end": "19:00", "break_minutes": 0, "note": None, "units": None})
    check(cap() == 20, f"bỏ giới hạn số máy: năng lực 2 × 7 + 2 × 3 = 20 ({cap()})")
    x = call("PUT", f"/production-ops/overtime/{otid}", {"day": D(1), "start": "16:00", "end": "19:00", "break_minutes": 0, "note": None, "units": 5}, expect=400)
    check("từ 1 đến 2" in x["message"], "sửa: chặn số máy 5")
    call("PUT", f"/production-ops/overtime/{otid}", {"day": D(1), "start": "16:00", "end": "19:00", "break_minutes": 0, "note": None, "units": 1})
    check(cap() == 17, "sửa lại 1 máy: năng lực 17")
    check(int(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'work_center_overtime' and detail like '%, 1 m_y%'")) >= 2, "nhật ký ghi số máy")

    # ---- Nhắc vượt giới hạn ở Việc cần làm
    todo = lambda: [t for t in call("GET", "/todo")["items"] if t["key"] == "overtime-limit"]
    check(todo() == [], "chưa vượt giới hạn: không nhắc")
    r = call("POST", "/production-ops/overtime", OT(**{"from": D(3)}, start="16:00", end="21:00"))
    check(len(r["warnings"]) == 1, "ngày +3 làm thêm 5 giờ > 50% của 7 giờ: cảnh báo khi lưu")
    t = todo()
    check(len(t) == 1 and t[0]["count"] == 1 and t[0]["route"] == "costing/operations" and "quá 50%" in t[0]["detail"], f"Việc cần làm: nhắc làm thêm vượt giới hạn ({t})")
    sql(f"update work_center_overtime set day = '{D(40)}' where company_id = {cid} and day = '{D(3)}'")
    check(todo() == [], "lần vượt giới hạn ở ngoài 31 ngày tới: không nhắc")

    ui = len(sys.argv) > 2 and sys.argv[2] == "ui"
    if ui:
        sql(f"update work_center_overtime set day = '{D(3)}' where company_id = {cid} and day = '{D(40)}'")
        save(); print(f"UI cid={cid}|{D(1)}", flush=True)
        try: input()
        except EOFError: pass
        sys.exit(0)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("work_center_overtime", "period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T353'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
