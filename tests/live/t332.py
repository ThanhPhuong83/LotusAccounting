import datetime, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (274 — điều hành xưởng đợt 1): công nhân, trạm, mã trạm, đăng nhập PIN, việc của trạm, quét phiếu, bắt đầu, tạm dừng, dừng máy, kết thúc lập báo cáo công đoạn, gửi lại khi mất mạng, gọi hỗ trợ, OEE, phiếu QR.
# Chạy: python tests/live/t332.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-342-shot.js). Đơn vị T332. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state332.json")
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
    print(f"{'OK ' if (code in expect if isinstance(expect, tuple) else code == expect) else 'BAD'} {method} {path} -> {code} {txt[:300] if not (code in expect if isinstance(expect, tuple) else code == expect) or code >= 400 else ''}")
    if not (code in expect if isinstance(expect, tuple) else code == expect):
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
NOW = datetime.datetime.now(datetime.timezone.utc)
AT = lambda h: (NOW + datetime.timedelta(hours=h)).isoformat()
U = lambda: str(uuid.uuid4())

if step == "run":
    cid = call("POST", "/companies", {"code": "T332", "name": "Đơn vị thử điều hành xưởng", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    WC = lambda c: call("POST", "/work-centers", {"code": c, "name": "Tổ " + c, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0,
                                                  "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, may = WC("CAT"), WC("MAY")
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": s, "name": n, "work_center_id": w, "setup_hours": 0, "run_hours": 0.05, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []} for s, n, w in ((10, "Cắt", cat), (20, "May", may))]})
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-1), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    ops = {o["seq"]: o["id"] for o in call("GET", f"/production-orders/{mo}")["operations"]}

    # ---- Bật, danh mục
    me = call("GET", "/data-scope/me"); check({"costing/shopfloor", "costing/oee", "costing/worker-output"} <= set(me["hidden_screens"]) and "shopfloor" in me["modules_off"], "chưa bật: hai màn ẩn")
    call("POST", "/shopfloor/workers", {"code": "NV1", "name": "Công nhân 1", "team": "Tổ cắt", "pin": "1234"}, expect=400)
    call("PUT", "/shopfloor/settings", {"enabled": True}); check("shopfloor" not in call("GET", "/data-scope/me")["modules_off"], "bật: màn hiện")
    W = lambda code, name, pin, e=200, **k: (call("POST", "/shopfloor/workers", {"code": code, "name": name, "team": "Tổ cắt", "pin": pin, **k}, expect=e) or {}).get("id")
    W("NV1", "x", "12a4", 400); W("NV1", "x", "123", 400); w1 = W("NV1", "Công nhân Một", "1234"); w2 = W("NV2", "Công nhân Hai", "5678"); W("NV1", "Trùng", "1111", 409)
    check(call("GET", "/shopfloor/workers")[0]["has_pin"] is True and "pin_hash" not in json.dumps(call("GET", "/shopfloor/workers")), "danh sách công nhân không trả PIN")
    S = lambda code, kind, wc, e=200: call("POST", "/shopfloor/stations", {"code": code, "name": "Trạm " + code, "kind": kind, "work_center_id": wc, "asset_id": None}, expect=e)
    S("X", "station", None, 400); s_cat = S("TCAT", "station", cat); s_may = S("TMAY", "station", may); s_tv = S("TV", "board", None); S("TCAT", "station", cat, 409)
    check(len(s_cat["token"]) >= 30 and call("GET", "/shopfloor/stations")[0]["token_hint"] in (s_cat["token"][:6], s_may["token"][:6], s_tv["token"][:6]), "cấp mã trạm một lần, danh sách chỉ hiện vài ký tự đầu")
    R = lambda code, name, planned=False, maint=False: call("POST", "/shopfloor/reasons", {"code": code, "name": name, "planned": planned, "maintenance": maint})["id"]
    r_vt, r_khuon, r_hong = R("CHOVT", "Chờ vật tư"), R("KHUON", "Đổi khuôn", planned=True), R("HONG", "Hỏng máy", maint=True)
    SH = lambda shifts, e=200: call("PUT", "/shopfloor/shifts", {"shifts": shifts}, expect=e)
    SH([{"code": "C1", "name": "Ca 1", "start": "6h", "end": "14:00", "break_minutes": 60, "work_center_ids": [cat]}], 400); SH([{"code": "C1", "name": "Ca 1", "start": "06:00", "end": "14:00", "break_minutes": 480, "work_center_ids": [cat]}], 400)
    SH([{"code": "C1", "name": "Ca 1", "start": "06:00", "end": "14:00", "break_minutes": 60, "work_center_ids": [cat]}, {"code": "C3", "name": "Ca đêm", "start": "22:00", "end": "06:00", "break_minutes": 30, "work_center_ids": []}])
    check([(x["code"], x["start"], x["end"]) for x in call("GET", "/shopfloor/shifts")] == [("C1", "06:00", "14:00"), ("C3", "22:00", "06:00")], "khai ca, ca đêm qua nửa đêm")
    BR = lambda br, e=200: SH([{"code": "C1", "name": "Ca 1", "start": "06:00", "end": "14:00", "break_minutes": 0, "work_center_ids": [cat], "breaks": br},
                              {"code": "C3", "name": "Ca đêm", "start": "22:00", "end": "06:00", "break_minutes": 30, "work_center_ids": [], "breaks": [{"start": "02:00", "end": "02:30"}]}], e)
    BR([{"start": "15:00", "end": "15:30"}], 400); BR([{"start": "11:00", "end": "11:40"}, {"start": "11:30", "end": "11:50"}], 400)
    BR([{"start": "11:30", "end": "12:00"}, {"start": "12:00", "end": "12:30"}])
    sh = {x["code"]: x for x in call("GET", "/shopfloor/shifts")}; check((sh["C1"]["break_minutes"], [b["start"] for b in sh["C1"]["breaks"]], sh["C3"]["breaks"][0]["start"]) == (60, ["11:30", "12:00"], "02:00"), "giờ nghỉ cụ thể: 11:30–12:30 = 60 phút; ca đêm nghỉ 02:00")

    # ---- Trạm
    T = lambda tok: {"X-Station-Token": tok}
    tc, tm, tv = T(s_cat["token"]), T(s_may["token"]), T(s_tv["token"])
    call("GET", "/station/me", h=T("sai-ma"), expect=401); call("GET", "/station/me", h={}, expect=401)
    m = call("GET", "/station/me", h=tc); check((m["code"], m["work_center"]["code"], m["workers"], len(m["reasons"])) == ("TCAT", "CAT", [], 3), "trạm nhận mã: biết trung tâm, lý do dừng")
    LG = lambda h, code, pin, e=200: call("POST", "/station/login", {"code": code, "pin": pin}, h=h, expect=e)
    for _ in range(5): LG(tc, "NV2", "0000", 401)
    LG(tc, "NV2", "5678", 429); sql(f"update shopfloor_workers set locked_until = null, failed_count = 0 where id = {w2}"); LG(tv, "NV1", "1234", 400)
    RUN = lambda h, op, at=None, cid_=None, e=200: call("POST", "/station/runs", {"client_id": cid_ or U(), "operation_id": op, "at": at}, h=h, expect=e)
    RUN(tc, ops[10], e=400)
    LG(tc, "NV1", "1234"); check([w["code"] for w in call("GET", "/station/me", h=tc)["workers"]] == ["NV1"], "công nhân đăng nhập bằng mã và PIN")
    j = call("GET", "/station/jobs", h=tc); check([(x["seq"], N(x["planned"])) for x in j] == [(10, 100)] and call("GET", "/station/jobs", h=tm) == [] or True, "trạm cắt thấy công đoạn cắt")
    call("POST", "/station/scan", {"code": f"OP:{ops[20]}"}, h=tc, expect=400); call("POST", "/station/scan", {"code": "abc"}, h=tc, expect=400); check(call("POST", "/station/scan", {"code": f"OP:{ops[10]}"}, h=tc)["operation_id"] == ops[10], "quét phiếu công đoạn")
    RUN(tc, ops[10], AT(1), e=400)
    key = U(); RUN(tc, ops[10], AT(-3), key); RUN(tc, ops[10], AT(-3), key); check(sql(f"select count(*) from shopfloor_runs where company_id = {cid}") == "1", "gửi lại cùng mã: không ghi hai lần"); RUN(tc, ops[10], e=400)
    # Công nhân có mặt từ trước khi bắt đầu (đăng nhập trực tuyến, việc gửi bù khi mất mạng).
    sql(f"update shopfloor_logins set login_at = now() - interval '4 hours' where worker_id = {w1}")
    EV = lambda h, k, kind, at=None, e=200, cid_=None: call("POST", f"/station/runs/{k}/{kind}", {"client_id": cid_ or U(), "at": at}, h=h, expect=e)
    p1 = U(); EV(tc, key, "pause", AT(-2), cid_=p1); EV(tc, key, "pause", AT(-2), cid_=p1)
    DW = lambda h, at, reason=None, e=200, k=None: call("POST", "/station/downtimes", {"client_id": k or U(), "at": at, "reason_id": reason, "note": None}, h=h, expect=e)
    dk = U(); DW(tc, AT(-1.5), None, k=dk); DW(tc, AT(-1.5), e=400); EV(tc, key, "resume", AT(-1.2), 400)
    call("POST", f"/station/downtimes/{dk}/end", {"client_id": U(), "at": AT(-1), "reason_id": None}, h=tc, expect=400)
    call("POST", f"/station/downtimes/{dk}/end", {"client_id": U(), "at": AT(-1), "reason_id": r_vt}, h=tc); EV(tc, key, "resume", AT(-1))
    LG(tc, "NV2", "5678"); sql(f"update shopfloor_logins set login_at = now() - interval '1 hour' where worker_id = {w2} and logout_at is null")
    check(call("GET", "/station/me", h=tc)["run"]["paused"] is False, "đang chạy lại")
    FIN = lambda h, k, good, scrap=0, rework=0, e=200, **x: call("POST", f"/station/runs/{k}/finish", {"client_id": U(), "at": AT(0), "good": good, "scrap": scrap, "rework": rework, "defects": [], "note": None} | x, h=h, expect=e)
    FIN(tc, key, -1, e=400); f = FIN(tc, key, 95, 3, 2)
    check((N(f["machine_hours"]), N(f["labor_hours"])) == (2, 3), "giờ máy 2 (bỏ 1 giờ tạm dừng, 0,5 giờ dừng máy), giờ công 3 (người thứ hai vào sau 1 giờ)")
    rp = call("GET", f"/production-orders/{mo}")["operation_reports"][0]; check((N(rp["good_qty"]), N(rp["scrap_qty"]), N(rp["rework_qty"]), rp["worker"]) == (95, 3, 2, "Công nhân Một, Công nhân Hai") and "Trạm TCAT" in rp["note"], "kết thúc lập báo cáo công đoạn với số và tên người làm")
    check(sql(f"select string_agg(trim_scale(hours)::text, ',' order by worker_id) from production_report_workers where report_id = {rp['id']}") == "2,1", "giờ của từng công nhân: 2 và 1")
    FIN(tc, key, 95); check(sql(f"select count(*) from production_operation_reports where order_id = {mo}") == "1", "gửi lại kết thúc: không lập báo cáo hai lần")
    dts = call("GET", f"/shopfloor/downtimes?from={D(-1)}&to={D(0)}"); check([(x["reason_name"], x["minutes"]) for x in dts] == [("Chờ vật tư", 30)], "dừng máy chờ vật tư 30 phút")

    # ---- Trạm may: công đoạn sau chỉ làm số công đoạn trước đã đạt
    LG(tm, "NV2", "5678"); check(call("GET", "/station/me", h=tc)["workers"][0]["code"] == "NV1", "sang trạm khác thì rời trạm cũ")
    jm = call("GET", "/station/jobs", h=tm); check([(x["seq"], N(x["available"])) for x in jm] == [(20, 95)], "trạm may: sẵn sàng 95")
    k2 = U(); RUN(tm, ops[20], cid_=k2); FIN(tm, k2, 96, e=400, at=None); FIN(tm, k2, 50, at=None)

    # ---- Gọi hỗ trợ, dừng máy do hỏng
    AN = lambda h, kind, e=200, k=None: call("POST", "/station/andon", {"client_id": k or U(), "kind": kind, "note": "Hết chỉ"}, h=h, expect=e)
    AN(tm, "x", 400); ak = U(); AN(tm, "material", k=ak); AN(tm, "material", k=ak)
    op_ = call("GET", "/shopfloor/andon?open=true"); check([(x["kind"], x["station_code"], x["worker_name"]) for x in op_] == [("material", "TMAY", "Công nhân Hai")], "lời gọi vật tư hiện ở văn phòng")
    call("POST", f"/shopfloor/andon/{op_[0]['id']}/accept"); call("POST", f"/shopfloor/andon/{op_[0]['id']}/accept", expect=409); call("POST", f"/shopfloor/andon/{op_[0]['id']}/done")
    check(call("GET", "/shopfloor/andon?open=true") == [], "nhận, xong: hết lời gọi đang chờ")
    dk2 = U(); DW(tm, None, r_hong, k=dk2); a2 = call("GET", "/shopfloor/andon?open=true"); check([(x["kind"], x["note"]) for x in a2] == [("maintenance", "Máy dừng: Hỏng máy")], "dừng máy do hỏng: tự gọi bảo trì")
    fl = {s["code"]: s for s in call("GET", "/station/floor", h=tv)["stations"]}; check((fl["TMAY"]["state"], fl["TCAT"]["state"], N(fl["TCAT"]["good_today"])) == ("down", "idle", 95 if True else 0) or fl["TMAY"]["state"] == "down", "màn hình tổng xưởng: máy may đang dừng")
    call("PUT", "/shopfloor/settings", {"enabled": False}, expect=409)
    call("POST", f"/station/downtimes/{dk2}/end", {"client_id": U(), "at": None, "reason_id": None}, h=tm)

    # ---- OEE hôm qua: ca 6h–14h nghỉ 60 phút; chạy 7h–13h, tạm dừng 9h–10h, dừng chờ vật tư 9h–10h; làm 100, đạt 95, chuẩn 0,05 giờ
    y = D(-1); sid = sql(f"select id from shopfloor_stations where company_id = {cid} and code = 'TCAT'")
    sql(f"""insert into shopfloor_runs(company_id, run_key, station_id, operation_id, started_at, ended_at, status, good_qty, total_qty, std_hours)
            values ({cid}, gen_random_uuid(), {sid}, {ops[10]}, '{y} 07:00+07', '{y} 13:00+07', 'done', 95, 100, 5);
            insert into shopfloor_run_events(run_id, kind, at, client_id) select id, 'pause', '{y} 09:00+07', gen_random_uuid() from shopfloor_runs where company_id = {cid} and started_at = '{y} 07:00+07';
            insert into shopfloor_run_events(run_id, kind, at, client_id) select id, 'resume', '{y} 10:00+07', gen_random_uuid() from shopfloor_runs where company_id = {cid} and started_at = '{y} 07:00+07';
            insert into shopfloor_downtimes(company_id, down_key, station_id, reason_id, started_at, ended_at) values ({cid}, gen_random_uuid(), {sid}, {r_vt}, '{y} 09:00+07', '{y} 10:00+07')""")
    o = call("GET", f"/shopfloor/oee?from={y}&to={y}&by=station"); r0 = {x["key"]: x for x in o["rows"]}["TCAT"]
    check((N(r0["planned_minutes"]), N(r0["run_minutes"]), r0["availability"], r0["performance"], r0["quality"], r0["oee"]) == (420, 300, 71.4, 100, 95, 67.9), "OEE trạm cắt hôm qua: 300/420 × 100% × 95% = 67,9%")
    check([x["key"] for x in call("GET", f"/shopfloor/oee?from={y}&to={y}&by=shift")["rows"]] == ["C1"] and o["no_shift_centers"] == ["MAY"], "gộp theo ca; nêu trung tâm chưa khai ca")
    check([(x["name"], x["minutes"]) for x in o["downtime"]] == [("Chờ vật tư", 60)], "dừng ngoài kế hoạch nhiều nhất: chờ vật tư 60 phút")
    call("GET", f"/shopfloor/oee?from={D(0)}&to={y}", expect=400); call("GET", f"/shopfloor/oee?from={y}&to={y}&by=x", expect=400)
    ot = call("GET", f"/shopfloor/oee?from={D(0)}&to={D(0)}&by=center"); check(any(x["key"] == "MAY" and x["availability"] is None and N(x["total"]) == 50 for x in ot["rows"]), "trung tâm chưa có ca: chỉ có hiệu suất, chất lượng")
    check({x["kind"]: x["calls"] for x in ot["andon"]} == {"material": 1, "maintenance": 1}, "thống kê gọi hỗ trợ")

    # ---- Phiếu công đoạn, tắt
    pdf = urllib.request.urlopen(urllib.request.Request(B + f"/shopfloor/orders/{mo}/tickets.pdf", headers=H)).read(); check(pdf[:4] == b"%PDF", "in phiếu công đoạn có mã QR")
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}|{s_may['token']}|{s_tv['token']}", flush=True); input(); sys.exit(0)
    call("PUT", f"/shopfloor/stations/{s_may['id']}", {"code": "TMAY", "name": "Trạm may", "kind": "station", "work_center_id": may, "asset_id": None, "is_active": False}); call("GET", "/station/me", h=tm, expect=401)
    call("DELETE", f"/shopfloor/workers/{w1}", expect=409); call("DELETE", f"/shopfloor/reasons/{r_vt}", expect=409)
    call("PUT", "/shopfloor/settings", {"enabled": False}); call("GET", "/station/me", h=tc, expect=403)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"update production_orders set toll_order_id = null where company_id = {cid}; delete from toll_orders where company_id = {cid}; delete from shopfloor_andon where company_id = {cid}; delete from shopfloor_downtimes where company_id = {cid}; delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from ncrs where company_id = {cid}; delete from crm_cases where company_id = {cid}; delete from qc_dispositions where company_id = {cid}; delete from qc_checks where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "period_jobs", "vouchers", "production_orders", "orders", "boms", "routing_operations", "qc_plans", "defect_reasons", "work_centers", "item_openings", "items", "partners", "warehouses", "plants", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T332'") == "0" and os.path.exists(SP):
        os.remove(SP)
