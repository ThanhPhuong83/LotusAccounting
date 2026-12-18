import datetime, json, time, uuid, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (291 — xếp lại giờ, ca theo tiến độ xưởng): trigger ghi thay đổi khi trạm bắt đầu / tạm dừng / kết thúc, báo cáo công đoạn, công đoạn kết thúc; tác vụ nền
# "shift-replan" xếp lại cho đơn vị đặt tự động; việc đang chạy giữ máy trước lệnh gấp, trừ phần đã chạy, chạy quá giờ thì đánh dấu; chế độ bấm tay chỉ nhắc.
# Ca 00:00–24:00 để kết quả không phụ thuộc giờ chạy thử (tránh chạy lúc 23:00–24:00: việc vắt sang ngày sau).
# Chạy: python tests/live/t345.py run | clean (run ui: in "UI cid=<cid>|<hôm nay>|<số lệnh gấp>" rồi đợi Enter — ui/erp-355-shot.js). Đơn vị T345.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state345.json")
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
    cid = call("POST", "/companies", {"code": "T345", "name": "Đơn vị thử xếp lại giờ, ca", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    cat = call("POST", "/work-centers", {"code": "CAT", "name": "Tổ cắt", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0,
                                         "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.01, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    call("PUT", "/shopfloor/settings", {"enabled": True})
    check(call("GET", "/production-ops/settings")["shift_replan"] == "auto", "mặc định: tự xếp lại giờ, ca")
    call("PUT", "/production-ops/settings", {"horizon_days": 14, "shift_replan": "x"}, expect=400)
    MO = lambda q, prio: call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(6), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                                           "priority": prio, "lines": [{"item_id": ghe, "quantity": q, "note": None}]})["id"]
    m1, m2 = MO(40, 1), MO(20, 3)                           # lệnh gấp 0,4 giờ; lệnh thường 0,2 giờ
    op = {m: call("GET", f"/production-orders/{m}")["operations"][0]["id"] for m in (m1, m2)}
    code = {m: call("GET", f"/production-orders/{m}")["code"] for m in (m1, m2)}
    ev = lambda: int(sql(f"select count(*) from shift_replan_events where company_id = {cid}"))
    call("PUT", f"/production-ops/{op[m1]}/move", {"date": D(0), "work_center_id": None}); call("PUT", f"/production-ops/{op[m2]}/move", {"date": D(0), "work_center_id": None})
    check(ev() == 0, "chưa khai ca: thay đổi không ghi vào hàng đợi")
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C24", "name": "Ca cả ngày", "start": "00:00", "end": "00:00", "break_minutes": 0, "work_center_ids": [cat], "breaks": []}]})
    call("POST", "/production-ops/schedule/shifts", {})
    ps = lambda m: VN("planned_start_at", "production_order_operations", op[m]); pe = lambda m: VN("planned_end_at", "production_order_operations", op[m])
    check(ps(m1) is not None and ps(m1) <= pe(m1) <= ps(m2), f"xếp giờ, ca: lệnh gấp trước ({ps(m1)}–{pe(m1)}), lệnh thường sau ({ps(m2)}–{pe(m2)})")

    def replan():
        call("POST", "/admin/ops/jobs/shift-replan/run", {}, expect=202)
        for _ in range(40):
            if ev() == 0: return True
            time.sleep(0.5)
        return False

    # ---- Trạm bắt đầu lệnh thường 8 phút trước: giữ máy, lệnh gấp chờ
    call("POST", "/shopfloor/workers", {"code": "NV1", "name": "Công nhân Một", "team": "Tổ cắt", "pin": "1234"})
    tc = {"X-Station-Token": call("POST", "/shopfloor/stations", {"code": "TCAT", "name": "Trạm cắt", "kind": "station", "work_center_id": cat, "asset_id": None})["token"]}
    call("POST", "/station/login", {"code": "NV1", "pin": "1234"}, h=tc)
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op[m2], "at": AT(-8)}, h=tc)
    check(sql(f"select string_agg(reason, ',') from shift_replan_events where company_id = {cid}") == "station", "trạm bắt đầu việc: ghi một thay đổi")
    check(replan(), "tác vụ nền xếp lại, hàng đợi trống")
    now = sql("select to_char(now() at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI')")
    check(ps(m2) == VN("started_at", "shopfloor_runs", sql(f"select id from shopfloor_runs where run_key = '{key}'")) and abs(MIN(now, pe(m2)) - 4) <= 1.01 and ps(m1) >= pe(m2),
          f"việc đang chạy giữ máy: bắt đầu thực tế {ps(m2)}, còn 12 − 8 = 4 phút (xong {pe(m2)}, bây giờ {now}); lệnh gấp sau đó ({ps(m1)})")
    b = call("GET", f"/production-ops/board/shifts?from={D(0)}&days=1")
    check(any(s["running"] and s["order_code"] == code[m2] for s in b["slots"]) and b["pending"]["count"] == 0 and b["replan"] == "auto", "bảng giờ, ca: đoạn đang chạy, không có thay đổi chờ")

    # ---- Chạy quá giờ: tạm dừng 2 phút rồi chạy tiếp, lượt đã bắt đầu 20 phút trước
    sql(f"update shopfloor_runs set started_at = now() - interval '20 minutes' where run_key = '{key}'")
    call("POST", f"/station/runs/{key}/pause", {"client_id": U(), "at": AT(-3)}, h=tc); call("POST", f"/station/runs/{key}/resume", {"client_id": U(), "at": AT(-1)}, h=tc)
    check(ev() == 2, "tạm dừng, chạy tiếp: ghi thay đổi")
    check(replan(), "xếp lại")
    b = call("GET", f"/production-ops/board/shifts?from={D(0)}&days=1")
    check(sql(f"select shift_overrun from production_order_operations where id = {op[m2]}") == "t" and [o["order_code"] for o in b["overrun"]] == [code[m2]],
          "chạy 18 phút (trừ 2 phút dừng) > 12 phút dự kiến: đánh dấu chạy quá giờ, bảng giờ, ca liệt kê")
    check(abs(MIN(sql("select to_char(now() at time zone 'Asia/Ho_Chi_Minh', 'YYYY-MM-DD HH24:MI')"), ps(m1))) <= 1.01, f"lệnh gấp không bị treo: bắt đầu bây giờ ({ps(m1)})")

    # ---- Trạm kết thúc, báo đủ 20: công đoạn ra khỏi giờ, ca
    call("POST", f"/station/runs/{key}/finish", {"client_id": U(), "at": AT(0), "good": 20, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc)
    check(set(sql(f"select string_agg(distinct reason, ',') from shift_replan_events where company_id = {cid}").split(",")) == {"station", "report"}, "kết thúc lượt: ghi thay đổi của trạm và báo cáo công đoạn")
    check(replan(), "xếp lại")
    check(sql(f"select planned_start_at is null and not shift_overrun from production_order_operations where id = {op[m2]}") == "t", "lệnh thường làm xong: không còn giờ, ca, bỏ dấu chạy quá giờ")

    # ---- Chế độ bấm tay: chỉ nhắc
    call("PUT", "/production-ops/settings", {"horizon_days": 14, "shift_replan": "manual"})
    before = pe(m1)
    call("POST", f"/production-ops/{op[m1]}/reports", {"date": D(0), "good": 30, "scrap": 0, "machine_hours": 0.3, "labor_hours": 0.3, "worker": "NV1", "note": None})
    call("POST", "/admin/ops/jobs/shift-replan/run", {}, expect=202); time.sleep(3)
    b = call("GET", f"/production-ops/board/shifts?from={D(0)}&days=1")
    check(ev() == 1 and b["pending"]["count"] == 1 and b["replan"] == "manual" and pe(m1) == before, "bấm tay: tác vụ nền không xếp, bảng giờ, ca nhắc 1 thay đổi")
    call("POST", "/production-ops/schedule/shifts", {})
    check(ev() == 0 and abs(MIN(ps(m1), pe(m1)) - 6) <= 1.01, f"bấm Xếp giờ, ca: hết nhắc, lệnh gấp còn 10 ghế = 6 phút ({ps(m1)}–{pe(m1)})")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        # Bảng giờ, ca cho kiểm giao diện: lệnh gấp đang chạy ở trạm, một thay đổi chờ (chế độ bấm tay).
        k2 = U(); call("POST", "/station/runs", {"client_id": k2, "operation_id": op[m1], "at": AT(-1)}, h=tc)
        call("POST", "/production-ops/schedule/shifts", {})
        call("POST", f"/station/runs/{k2}/pause", {"client_id": U(), "at": AT(0)}, h=tc)
        save(); print(f"UI cid={cid}|{D(0)}|{code[m1]}", flush=True); input(); sys.exit(0)
    call("PUT", "/production-ops/settings", {"horizon_days": 14, "shift_replan": "auto"})

    # ---- Kết thúc công đoạn, huỷ lệnh cũng ghi thay đổi
    call("POST", f"/production-ops/{op[m1]}/close", {"closed": True})
    check(sql(f"select reason from shift_replan_events where company_id = {cid} order by id desc limit 1") == "close", "kết thúc công đoạn: ghi thay đổi")
    check(replan() and sql(f"select planned_start_at is null from production_order_operations where id = {op[m1]}") == "t", "xếp lại: công đoạn đã kết thúc không còn giờ")
    check(any(j["key"] == "shift-replan" for j in call("GET", "/admin/ops/status")["jobs"]), "tác vụ nền có trong danh sách vận hành")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; "
                  f"delete from shopfloor_shifts where company_id = {cid}; delete from shift_replan_events where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T345'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
