import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (300 — ghim cả chuỗi công đoạn trên bảng giờ, ca): thả công đoạn đầu kèm chain → công đoạn sau ghim nối tiếp lúc công đoạn trước xong, cùng cách thả (chèn đẩy việc
# khác, chỉ giờ trống vào khoảng trống); trung tâm chưa gán ca dừng chuỗi; bỏ ghim cả chuỗi; nhật ký ghi "theo chuỗi".
# Chạy: python tests/live/t355.py run | clean (run ui: in "UI cid=<cid>|<ngày mai>|<mã lệnh ghế>" rồi đợi Enter — ui/erp-365-shot.js). Đơn vị T355.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state355.json")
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
    cid = call("POST", "/companies", {"code": "T355", "name": "Đơn vị thử ghim cả chuỗi", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    IT = lambda c, n: call("POST", "/items", {"code": c, "name": n, "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    ban, ghe = IT("BAN", "Bàn"), IT("GHE", "Ghế")
    WC = lambda c, n: call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 7, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                                     "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, may, dong = WC("CAT", "Tổ cắt"), WC("MAY", "Tổ may"), WC("DONG", "Tổ đóng gói")
    OP = lambda seq, n, w, h: {"seq": seq, "name": n, "work_center_id": w, "setup_hours": 0, "run_hours": h, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}
    call("PUT", f"/routings/{ban}", {"operations": [OP(10, "May", may, 0.03)]})
    call("PUT", f"/routings/{ghe}", {"operations": [OP(10, "Cắt", cat, 0.02), OP(20, "May", may, 0.01), OP(30, "Đóng gói", dong, 0.01)]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Ca ngày", "start": "08:00", "end": "16:00", "break_minutes": 0, "work_center_ids": [cat, may], "breaks": [{"start": "12:00", "end": "13:00"}]}]})
    def MO(it):
        m = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                               "priority": 3, "lines": [{"item_id": it, "quantity": 100, "note": None}]})["id"]
        g = call("GET", f"/production-orders/{m}")
        for o in g["operations"]:
            call("PUT", f"/production-ops/{o['id']}/move", {"date": D(1), "work_center_id": None})
        return [o["id"] for o in g["operations"]], g["code"]
    (x,), cx = MO(ban)                                                         # Bàn: May 3 giờ
    (cut, sew, pack), cg = MO(ghe)                                             # Ghế: Cắt 2, May 1, Đóng gói 1 (DONG chưa gán ca)
    SL = lambda o: sql(f"select coalesce(string_agg(to_char(start_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI') || '-' || to_char(end_at at time zone 'Asia/Ho_Chi_Minh', 'HH24:MI'), ', ' order by start_at), '') "
                       f"from production_operation_slots where operation_id = {o}")
    PINNED = lambda: sql(f"select coalesce(string_agg(seq::text || case when shift_pin_overlap then 'c' else '' end, ',' order by seq), '') from production_order_operations where line_id = (select line_id from production_order_operations where id = {cut}) and shift_pin_at is not null")
    check((SL(x), SL(cut), SL(sew), SL(pack)) == ("08:00-11:00", "08:00-10:00", "11:00-12:00", ""), f"tự xếp: bàn May 8–11, ghế Cắt 8–10, May chờ máy 11–12, Đóng gói không có ca ({SL(x)} | {SL(cut)} | {SL(sew)})")
    PIN = lambda op, hhmm, mode=None, chain=True, expect=200: call("PUT", f"/production-ops/{op}/pin", {"start": T(1, hhmm), "work_center_id": None, "chain": chain, **({"mode": mode} if mode else {})}, expect=expect)

    # ---- Chèn cả chuỗi từ Cắt 13:00
    r = PIN(cut, "13:00")
    check([(c["seq"], c["start"][11:16], c["end"][11:16]) for c in r["chain"]] == [(20, "15:00", "16:00")], f"chuỗi: May ghim 15–16 lúc Cắt xong ({r['chain']})")
    check(any("Đóng gói" in n and "chưa gán ca" in n for n in r["notes"]), f"dừng chuỗi ở Đóng gói (DONG chưa gán ca) ({r['notes']})")
    check((SL(cut), SL(sew), PINNED()) == ("13:00-15:00", "15:00-16:00", "10,20"), f"Cắt 13–15, May 15–16, ghim 10, 20 ({SL(cut)} | {SL(sew)} | {PINNED()})")

    # ---- Chèn cả chuỗi từ Cắt 8:00: May 10–11 đẩy bàn ra sau khung ghim
    r = PIN(cut, "08:00")
    check((SL(cut), SL(sew), SL(x)) == ("08:00-10:00", "10:00-11:00", "11:00-12:00, 13:00-15:00"), f"chèn: May ghế 10–11, bàn dời 11–15 ({SL(sew)} | {SL(x)})")

    # ---- Chỉ giờ trống cả chuỗi: bỏ ghim trước để bàn về 8–11, rồi Cắt 8:00 gap → May vào khoảng trống 11–12, bàn giữ nguyên
    d = call("DELETE", f"/production-ops/{cut}/pin?chain=true")
    check(d["cleared"] == 2 and PINNED() == "", f"bỏ ghim cả chuỗi: 2 công đoạn ({d}, {PINNED()})")
    check(SL(x) == "08:00-11:00", f"bàn về 8–11 ({SL(x)})")
    r = PIN(cut, "08:00", "gap")
    check((SL(cut), SL(sew), SL(x)) == ("08:00-10:00", "11:00-12:00", "08:00-11:00"), f"chỉ giờ trống: May ghế 11–12, bàn giữ nguyên ({SL(sew)} | {SL(x)})")
    check(any("Công đoạn 20: Chỉ giờ trống" in n for n in r["notes"]), f"lưu ý của công đoạn sau ghi số công đoạn ({r['notes']})")

    # ---- Cho chồng cả chuỗi
    r = PIN(cut, "08:00", "overlap")
    check((SL(sew), SL(x), PINNED()) == ("10:00-11:00", "08:00-11:00", "10c,20c"), f"cho chồng: May ghế 10–11 chồng bàn, bàn không dời ({SL(sew)} | {SL(x)} | {PINNED()})")
    check(any("Công đoạn 20: Cho chồng" in n for n in r["notes"]), f"lưu ý chạy chồng của công đoạn 20 ({r['notes']})")

    # ---- Không chuỗi: chỉ Cắt đổi, May giữ ghim
    r = PIN(cut, "13:00", chain=False)
    check(r["chain"] == [] and SL(cut) == "13:00-15:00" and PINNED() == "10,20c", f"không kéo chuỗi: chỉ Cắt ({PINNED()})")
    check(any("Công đoạn 20 May" in n and "ghim kèm cả công đoạn sau" in n for n in r["notes"]), f"lưu ý: May đã ghim trước khi Cắt xong ({r['notes']})")

    if ui:
        call("DELETE", f"/production-ops/{cut}/pin?chain=true")
        save(); print(f"UI cid={cid}|{D(1)}|{cg}", flush=True)
        try: input()
        except EOFError: pass
        sys.exit(0)

    # ---- Bỏ ghim
    call("DELETE", f"/production-ops/{sew}/pin")
    check(PINNED() == "10", "bỏ ghim không chuỗi: chỉ May")
    call("DELETE", f"/production-ops/{sew}/pin", expect=400)
    x2 = call("DELETE", f"/production-ops/{pack}/pin?chain=true", expect=400)
    check("các công đoạn sau không ghim" in x2["message"], f"bỏ chuỗi khi không còn ghim: báo ({x2['message']})")
    au = sql(f"select count(*) from audit_log where company_id = {cid} and action = 'op-pin' and detail like '%theo chu%'")
    check(au == "4", f"nhật ký: 4 lần ghim theo chuỗi ({au})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T355'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
