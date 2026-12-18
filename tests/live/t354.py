import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (299 — cách thả trên bảng giờ, ca): chèn (việc khác dời ra sau), chỉ giờ trống (khoảng trống đầu tiên đủ cho cả công đoạn, việc khác giữ nguyên; lỗ trống do ghim
# để lại), cho chồng (đúng giờ, việc khác không dời, báo chạy chồng, xếp lại vẫn giữ, bảng ghi pin_overlap); cách thả sai bị chặn; bỏ ghim xoá cờ cho chồng; nhật ký.
# Chạy: python tests/live/t354.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>|<mã A>|<mã B>|<mã C>" rồi đợi Enter — ui/erp-364-shot.js). Đơn vị T354.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state354.json")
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
    ui = len(sys.argv) > 2 and sys.argv[2] == "ui"
    cid = call("POST", "/companies", {"code": "T354", "name": "Đơn vị thử cách thả giờ, ca", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    cat = call("POST", "/work-centers", {"code": "CAT", "name": "Tổ cắt", "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                         "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.01, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [cat], "breaks": [{"start": "12:00", "end": "13:00"}]}]})
    def MO(qty):
        m = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                               "priority": 3, "lines": [{"item_id": ghe, "quantity": qty, "note": None}]})["id"]
        g = call("GET", f"/production-orders/{m}")
        op = g["operations"][0]["id"]
        call("PUT", f"/production-ops/{op}/move", {"date": D(1), "work_center_id": None})
        return op, g["code"]
    (a, ca), (b, cb), (c, cc) = MO(300), MO(200), MO(100)                       # Cắt: A 3 giờ, B 2 giờ, C 1 giờ
    SL = lambda o: sql(f"select string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI'), ', ' order by start_at) "
                       f"from production_operation_slots where operation_id = {o}")
    ALL = lambda: (SL(a), SL(b), SL(c))
    check(ALL() == ("08:00-11:00", "11:00-12:00, 13:00-14:00", "14:00-15:00"), f"tự xếp: A 8–11, B 11–14 (qua nghỉ trưa), C 14–15 ({ALL()})")
    PIN = lambda op, hhmm, mode=None, expect=200: call("PUT", f"/production-ops/{op}/pin", {"start": T(1, hhmm), "work_center_id": None, **({"mode": mode} if mode else {})}, expect=expect)

    # ---- Chèn (mặc định): ghim A 9:00 → lỗ trống 8–9, B, C dời ra sau
    r = PIN(a, "09:00")
    check(ALL() == ("09:00-12:00", "13:00-15:00", "15:00-16:00"), f"chèn A 9:00: lỗ 8–9 (B 2 giờ không vừa), B 13–15, C 15–16 ({ALL()})")
    x = PIN(c, "09:00", "abc", expect=400)
    check("Cách thả" in x["message"], f"chặn cách thả sai ({x['message']})")

    # ---- Chỉ giờ trống
    r = PIN(c, "13:00", "gap")
    check(r["start"][11:16] == "15:00" and any("Chỉ giờ trống" in n and "15:00" in n for n in r["notes"]), f"C chỉ giờ trống từ 13:00: B đang 13–15 → 15:00, có lưu ý ({r['notes']})")
    check(ALL() == ("09:00-12:00", "13:00-15:00", "15:00-16:00"), f"việc khác giữ nguyên ({ALL()})")
    r = PIN(c, "08:00", "gap")
    check(r["start"][11:16] == "08:00" and r["notes"] == [] and ALL() == ("09:00-12:00", "13:00-15:00", "08:00-09:00"), f"C chỉ giờ trống 8:00: vào lỗ 8–9 ({ALL()})")
    r = PIN(b, "08:00", "gap")
    check(r["start"][11:16] == "13:00" and SL(b) == "13:00-15:00", f"B 2 giờ chỉ giờ trống 8:00: lỗ 8–9 đã có C, 9–12 A → 13:00 ({SL(b)})")
    call("DELETE", f"/production-ops/{b}/pin")
    check(sql(f"select shift_pin_at is null from production_order_operations where id = {b}") == "t", "bỏ ghim B")

    # ---- So với chèn: C chèn 13:00 đẩy B
    r = PIN(c, "13:00", "insert")
    check(ALL() == ("09:00-12:00", "14:00-16:00", "13:00-14:00"), f"C chèn 13:00: B dời 14–16 ({ALL()})")

    # ---- Cho chồng: C 13:00 chạy chồng B, B không dời
    r = PIN(c, "13:00", "overlap")
    check(ALL() == ("09:00-12:00", "13:00-15:00", "13:00-14:00"), f"C cho chồng 13:00: B về 13–15, không dời ({ALL()})")
    check(any("chạy chồng với" in n and cb in n and "vượt 1 máy" in n for n in r["notes"]), f"lưu ý chạy chồng với B ({r['notes']})")
    check(sql(f"select shift_pin_overlap from production_order_operations where id = {c}") == "t", "lưu cờ cho chồng")
    call("POST", "/production-ops/schedule/shifts", {})
    check(ALL() == ("09:00-12:00", "13:00-15:00", "13:00-14:00"), f"xếp giờ, ca lại: giữ cho chồng ({ALL()})")
    bd = {s["order_code"]: s for s in call("GET", f"/production-ops/board/shifts?from={D(1)}&days=1")["slots"]}
    check(bd[cc]["pin_overlap"] is True and bd[ca]["pin_overlap"] is False and bd[cb]["pin_at"] is None, "bảng giờ, ca: C ghim cho chồng, A ghim chèn, B tự xếp")
    # Ghim chèn A sang 13:00: cho chồng không giữ chỗ → A 13–16, B dời sau A (sáng hôm sau)
    r = PIN(a, "13:00")
    check(SL(a) == "13:00-16:00" and SL(c) == "13:00-14:00", f"chèn A 13:00 dù C cho chồng ở đó: A 13–16, C vẫn 13–14 ({SL(a)} | {SL(c)})")
    check(SL(b) == "08:00-10:00", f"B tự xếp vào 8–10 (trước khung A) ({SL(b)})")

    if ui:
        save(); print(f"UI cid={cid}|{D(1)}|{ca}|{cb}|{cc}", flush=True)
        try: input()
        except EOFError: pass
        sys.exit(0)

    # ---- Bỏ ghim xoá cờ cho chồng
    call("DELETE", f"/production-ops/{c}/pin")
    check(sql(f"select shift_pin_at is null and not shift_pin_overlap from production_order_operations where id = {c}") == "t", "bỏ ghim C: hết ghim, hết cờ cho chồng")
    r = PIN(c, "15:00", "overlap")
    call("PUT", f"/production-ops/{c}/move", {"date": D(2), "work_center_id": None})
    check(sql(f"select shift_pin_at is null and not shift_pin_overlap from production_order_operations where id = {c}") == "t", "dời ngày: bỏ ghim và cờ cho chồng")
    au = sql(f"select string_agg(detail, ' | ' order by id) from audit_log where company_id = {cid} and action = 'op-pin'")
    check(au.count("chỉ giờ trống") == 3 and au.count("cho chồng") == 2, f"nhật ký ghi cách thả ({au[:300]})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T354'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
