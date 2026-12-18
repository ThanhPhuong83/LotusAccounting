import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (292 — làm thêm giờ ngoài ca): thêm làm thêm theo khoảng ngày / thứ / nhiều trung tâm; cộng vào năng lực ngày (cả ngày nghỉ), dời công đoạn dùng được,
# bảng giờ, ca có khung làm thêm và đặt việc vào đó; không trùng ca / lần làm thêm khác / ca đêm hôm trước; cảnh báo giới hạn ngày, ngày nghỉ, tháng; tuỳ chọn 200 / 300 giờ năm;
# sửa, bỏ; mã ca "Làm thêm" bị chặn; OEE, tình hình xưởng chạy được. Ngày tính từ ngày mai để không phụ thuộc giờ chạy thử.
# Chạy: python tests/live/t347.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>" rồi đợi Enter — ui/erp-357-shot.js). Đơn vị T347.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state347.json")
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
    cid = call("POST", "/companies", {"code": "T347", "name": "Đơn vị thử làm thêm giờ", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    REST = (TODAY + datetime.timedelta(days=2)).weekday()                       # ngày +2 là ngày nghỉ của trung tâm
    wd = "".join("0" if k == REST else "1" for k in range(7))
    WC = lambda c, n: call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": wd, "queue_days": 0,
                                                     "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, may = WC("CAT", "Tổ cắt"), WC("MAY", "Tổ may")
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.1, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    x = call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "Làm thêm", "name": "x", "start": "08:00", "end": "16:00", "break_minutes": 60, "work_center_ids": [cat], "breaks": []}]}, expect=400)
    check("dành cho làm thêm" in x["message"], "mã ca \"Làm thêm\" bị chặn")
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [cat, may], "breaks": [{"start": "12:00", "end": "13:00"}]}]})
    s = call("GET", "/production-ops/settings")
    check(s["overtime_year_limit"] == 200, "mặc định giới hạn làm thêm 200 giờ / năm")
    call("PUT", "/production-ops/settings", {"horizon_days": 14, "overtime_year_limit": 250}, expect=400)
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(9), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                            "priority": 3, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    op = call("GET", f"/production-orders/{mo}")["operations"][0]["id"]
    days = lambda: {r.split("|")[0]: float(r.split("|")[1]) for r in sql(f"select day, hours from production_operation_days where operation_id = {op} order by day").splitlines() if r}
    call("PUT", f"/production-ops/{op}/move", {"date": D(1), "work_center_id": None})
    check(days() == {D(1): 7.0, D(3): 3.0}, f"chưa làm thêm: 10 giờ = ngày +1 7 giờ, ngày +2 nghỉ, ngày +3 3 giờ ({days()})")

    # ---- Kiểm lỗi
    OT = lambda **k: {"work_center_ids": [cat], "from": D(1), "to": None, "start": "16:00", "end": "19:00", "break_minutes": 0, "note": None, **k}
    for body, why in ((OT(start="15:00", end="17:00"), "trùng ca C1"), (OT(start="25:00"), "dạng 17:00"), (OT(end="16:00"), "khác nhau"), (OT(break_minutes=180), "nghỉ"),
                      (OT(work_center_ids=[]), "Chọn trung tâm"), (OT(work_center_ids=[999999]), "không hợp lệ"), (OT(to=D(70)), "tối đa 62"), (OT(weekdays="0000000"), "Không có ngày"),
                      (OT(to=D(0)), "Đến ngày")):
        x = call("POST", "/production-ops/overtime", body, expect=400)
        check(why in x["message"], f"chặn: {why} ({x['message']})")

    # ---- Thêm làm thêm 16–19 ngày +1, ngày nghỉ +2 07–12 cho cả hai trung tâm
    r = call("POST", "/production-ops/overtime", OT(note="Đơn gấp"))
    check(r["created"] == 1 and r["warnings"] == [], "thêm 16:00–19:00 ngày +1 (3 giờ ≤ 50% của 7 giờ): không cảnh báo")
    x = call("POST", "/production-ops/overtime", OT(start="18:00", end="20:00"), expect=400)
    check("lần làm thêm khác" in x["message"], "chặn: trùng lần làm thêm khác")
    r = call("POST", "/production-ops/overtime", OT(work_center_ids=[cat, may], **{"from": D(2)}, start="07:00", end="12:00"))
    check(r["created"] == 2, "thêm ngày nghỉ +2 07:00–12:00 cho CAT và MAY: 2 dòng")
    cal = {d["day"][:10]: d for d in call("GET", f"/work-centers/{cat}/calendar?from={D(1)}&to={D(3)}")["days"]}
    check((N(cal[D(1)]["capacity"]), N(cal[D(1)]["overtime"]), N(cal[D(2)]["capacity"]), cal[D(2)]["work_day"]) == (10, 3, 5, False),
          "lịch năng lực: ngày +1 7 + 3 làm thêm = 10 giờ; ngày nghỉ +2 có 5 giờ làm thêm")
    bd = call("GET", f"/production-ops/board?from={D(1)}&days=3")
    c = [x for x in bd["centers"] if x["code"] == "CAT"][0]["days"]
    check([(N(d["capacity"]), N(d["overtime"])) for d in c] == [(10, 3), (5, 5), (7, 0)], "bảng lịch: năng lực ngày gồm làm thêm, ghi riêng giờ làm thêm")

    # ---- Dời công đoạn dùng giờ làm thêm; giờ, ca đặt việc vào khung làm thêm
    call("PUT", f"/production-ops/{op}/move", {"date": D(1), "work_center_id": None})
    check(days() == {D(1): 10.0}, f"dời lại ngày +1: 10 giờ vừa một ngày nhờ 3 giờ làm thêm ({days()})")
    sl = sql(f"select string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || ' ' || shift_code, ', ' order by start_at) from production_operation_slots where operation_id = {op}")
    check(sl == "08:00-12:00 C1, 13:00-16:00 C1, 16:00-19:00 Làm thêm", f"giờ, ca: ca C1 (nghỉ trưa) rồi khung làm thêm 16–19 ({sl})")
    b = call("GET", f"/production-ops/board/shifts?from={D(1)}&days=2")
    cw = [x for x in b["centers"] if x["code"] == "CAT"][0]["windows"]
    check([(w["code"], w["start"][11:16], w["end"][11:16], w["overtime"]) for w in cw] == [("C1", "08:00", "16:00", False), ("Làm thêm", "16:00", "19:00", True), ("Làm thêm", "07:00", "12:00", True)],
          "bảng giờ, ca: ca C1, khung làm thêm ngày +1 và ngày nghỉ +2 (không có ca C1 ngày nghỉ)")

    # ---- Qua nửa đêm, ca đêm hôm trước
    r = call("POST", "/production-ops/overtime", OT(**{"from": D(3)}, start="22:00", end="02:00", break_minutes=30))
    x = call("POST", "/production-ops/overtime", OT(**{"from": D(4)}, start="01:00", end="03:00"), expect=400)
    check("lần làm thêm khác" in x["message"], "chặn: 01:00–03:00 ngày +4 trùng khung 22:00–02:00 của ngày +3")

    # ---- Danh sách, cảnh báo, sửa
    lst = call("GET", f"/production-ops/overtime?from={D(1)}&to={D(4)}")
    rows = {(x["work_center_code"], x["day"][:10]): x for x in lst["rows"]}
    check(len(lst["rows"]) == 4 and N(rows[("CAT", D(3))]["hours"]) == 3.5 and rows[("CAT", D(3))]["overnight"] and rows[("CAT", D(1))]["note"] == "Đơn gấp" and rows[("CAT", D(1))]["created_by"],
          "danh sách: 4 dòng, 22:00–02:00 nghỉ 30 phút = 3,5 giờ (qua đêm), ghi chú, người lập")
    check({t["code"]: N(t["hours"]) for t in lst["totals"]} == {"CAT": 11.5, "MAY": 5}, "tổng theo trung tâm: CAT 3 + 5 + 3,5 = 11,5; MAY 5")
    w = call("PUT", f"/production-ops/overtime/{rows[('CAT', D(1))]['id']}", {"day": D(1), "start": "16:00", "end": "20:00", "break_minutes": 0, "note": "Đơn gấp"})["warnings"]
    check(len(w) == 1 and "quá 50%" in w[0] and "(3,5 giờ)" in w[0].replace(".", ","), f"sửa thành 4 giờ: cảnh báo quá 50% giờ làm việc bình thường 7 giờ ({w})")
    w = call("PUT", f"/production-ops/overtime/{rows[('CAT', D(2))]['id']}", {"day": D(2), "start": "06:00", "end": "20:00", "break_minutes": 60, "note": None})["warnings"]
    check(any("ngày nghỉ" in x and "13 giờ" in x for x in w), f"ngày nghỉ 06:00–20:00 nghỉ 60 phút = 13 giờ > 12: cảnh báo ({w})")
    call("PUT", f"/production-ops/overtime/{rows[('CAT', D(1))]['id']}", {"day": D(1), "start": "15:00", "end": "17:00", "break_minutes": 0, "note": None}, expect=400)

    # ---- Tháng > 40 giờ (một tháng cố định trong năm sau)
    r = call("POST", "/production-ops/overtime", {"work_center_ids": [may], "from": "2027-03-01", "to": "2027-03-12", "start": "17:00", "end": "21:00", "break_minutes": 0, "note": None, "weekdays": "1111111"})
    check(r["created"] == 12 and any("tháng 03/2027" in x and "48 giờ" in x for x in r["warnings"]), "MAY 12 ngày × 4 giờ = 48 giờ: cảnh báo quá 40 giờ một tháng")
    r = call("POST", "/production-ops/overtime", {"work_center_ids": [may], "from": "2027-03-15", "to": "2027-03-28", "start": "17:00", "end": "19:00", "break_minutes": 0, "note": None, "weekdays": "0000010"})
    check(r["created"] == 2, "chỉ thứ bảy trong khoảng: 2 dòng (20/3, 27/3)")
    call("PUT", "/production-ops/settings", {"horizon_days": 14, "overtime_year_limit": 300})
    check(call("GET", "/production-ops/overtime?from=2027-03-01&to=2027-03-31")["year_limit"] == 300, "tuỳ chọn 300 giờ / năm")

    # ---- OEE, tình hình xưởng vẫn chạy
    call("GET", f"/shopfloor/oee?from={D(0)}&to={D(3)}&by=shift")
    call("GET", "/shopfloor/floor")

    # ---- Bỏ
    ui = len(sys.argv) > 2 and sys.argv[2] == "ui"
    if ui:
        save(); print(f"UI cid={cid}|{D(1)}", flush=True); input(); sys.exit(0)
    call("DELETE", f"/production-ops/overtime/{rows[('CAT', D(1))]['id']}")
    check(N({d["day"][:10]: d for d in call("GET", f"/work-centers/{cat}/calendar?from={D(1)}&to={D(1)}")["days"]}[D(1)]["capacity"]) == 7, "bỏ làm thêm ngày +1: năng lực về 7 giờ")
    sl = sql(f"select count(*) from production_operation_slots where operation_id = {op} and shift_code <> 'C1' and (start_at at time zone 'Asia/Ho_Chi_Minh')::date = '{D(1)}'")
    sl2 = sql(f"select to_char(min(start_at) at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI') from production_operation_slots where operation_id = {op} and shift_code <> 'C1'")
    check(sl == "0" and sl2 == f"{D(2)} 06:00", f"giờ, ca xếp lại: không còn đoạn làm thêm ngày +1, 3 giờ dư dồn sang khung làm thêm ngày nghỉ +2 ({sl2})")
    call("DELETE", f"/production-ops/overtime/{rows[('CAT', D(1))]['id']}", expect=404)
    check(int(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'work_center_overtime'")) >= 8, "nhật ký: thêm, sửa, bỏ làm thêm giờ")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("work_center_overtime", "period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T347'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
