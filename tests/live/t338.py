import datetime, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (285 — đo kiểm tại trạm xưởng): cấu hình đo trên quy trình công nghệ (kế hoạch, sản phẩm đầu, định kỳ, khi kết thúc), trạm biết lúc đo / đến hạn,
# sản phẩm đầu chưa đạt hoặc lắp khuôn sau khi đo thì chưa kết thúc lượt được, phải đo khi kết thúc; phiếu đo vào biểu đồ kiểm soát, điểm bất thường báo ngay ở trạm.
# Chạy: python tests/live/t338.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-348-shot.js). Đơn vị T338.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state338.json")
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
    print(f"{'OK ' if good else 'BAD'} {method} {urllib.parse.unquote(path)[:120]} -> {code} {txt[:300] if not good or code >= 400 else ''}")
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
NOW = datetime.datetime.now(datetime.timezone.utc)
AT = lambda h: (NOW + datetime.timedelta(hours=h)).isoformat()
U = lambda: str(uuid.uuid4())

if step == "run":
    cid = call("POST", "/companies", {"code": "T338", "name": "Đơn vị thử đo kiểm tại trạm", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    khuon = call("POST", "/assets", {"kind": "tool", "code": "KHUON1", "name": "Khuôn ghế", "category": "May moc", "asset_account": "242", "dep_account": "242", "expense_account": "6274", "department": "Xuong",
                                     "job_id": None, "original_cost": 24_000_000, "start_date": "2026-01-01", "months": 24, "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False})["id"]
    cat = call("POST", "/work-centers", {"code": "CAT", "name": "Tổ cắt", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                         "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", f"/shopfloor/tools/{khuon}", {"cavities": 1, "life": 10000, "warn_pct": 90})
    W = lambda code, name, pin: call("POST", "/shopfloor/workers", {"code": code, "name": name, "team": "Tổ cắt", "pin": pin})["id"]
    w1, w2 = W("NV1", "Công nhân Một", "1234"), W("NV2", "Công nhân Hai", "5678")
    tc = {"X-Station-Token": call("POST", "/shopfloor/stations", {"code": "TCAT", "name": "Trạm cắt", "kind": "station", "work_center_id": cat, "asset_id": None})["token"]}
    PLAN = lambda code, usage, crit: call("POST", "/qc/plans", {"code": code, "name": "Kế hoạch " + code, "item_id": None if usage == "operation" else ghe, "group_id": None, "sampling": None, "note": None,
                                                            "is_active": True, "criteria": crit, "usage": usage, "aql": None, "inspection_level": None, "switching": True})["id"]
    crit = [{"name": "Chiều dài", "kind": "measure", "unit": "mm", "min_value": 499, "max_value": 501, "method": "Thước cặp", "subgroup_size": 3},
            {"name": "Bề mặt", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": None, "subgroup_size": None}]
    kcd, knh = PLAN("KCD", "operation", crit), PLAN("KNH", "receipt", crit)

    # ---- Quy trình: cấu hình đo tại trạm
    OPS = lambda **k: {"operations": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.01, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": [], **k}]}
    call("PUT", f"/routings/{ghe}", OPS(sample_first=True), expect=400)
    call("PUT", f"/routings/{ghe}", OPS(sample_plan_id=knh), expect=400)
    call("PUT", f"/routings/{ghe}", OPS(sample_plan_id=kcd, sample_minutes=3), expect=400)
    call("PUT", f"/routings/{ghe}", OPS(sample_plan_id=kcd, sample_first=True, sample_minutes=30, sample_at_finish=True))
    r0 = call("GET", f"/routings/{ghe}")[0]
    check((r0["sample_plan_id"], r0["sample_first"], r0["sample_minutes"], r0["sample_at_finish"]) == (kcd, True, 30, True), "quy trình: kế hoạch đo KCD, sản phẩm đầu, mỗi 30 phút, khi kết thúc")
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-1), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    op10 = call("GET", f"/production-orders/{mo}")["operations"][0]["id"]

    # ---- Trạm: lượt làm
    call("POST", "/station/login", {"code": "NV1", "pin": "1234"}, h=tc)
    sql(f"update shopfloor_logins set login_at = now() - interval '3 hours' where worker_id = {w1}")
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op10, "at": AT(-2)}, h=tc)
    sm = call("GET", "/station/me", h=tc)["sampling"]
    check(sm["plan_code"] == "KCD" and sm["first"] and not sm["first_ok"] and "sản phẩm đầu" in sm["finish_block"] and [c["subgroup_size"] for c in sm["criteria"]] == [3, 1],
          "trạm biết: phải đo sản phẩm đầu, 2 chỉ tiêu (chiều dài 3 giá trị)")
    check(sm["next_due"][:16] == (NOW + datetime.timedelta(hours=-2, minutes=30)).isoformat()[:16].replace("+00:00", ""), f"đến hạn đo định kỳ: 30 phút sau khi bắt đầu ({sm['next_due']})")
    SMP = lambda kind, length, surface=True, at=None, e=200, cid_=None, worker=None: call("POST", f"/station/runs/{key}/samples", {"client_id": cid_ or U(), "at": at, "kind": kind, "worker_id": worker,
        "results": [{"seq": 1, "measured": None, "passed": None, "note": None, "values": length}, {"seq": 2, "measured": None, "passed": surface, "note": None, "values": None}], "note": None}, h=tc, expect=e)
    FIN = lambda e=200, k=None, good=90: call("POST", f"/station/runs/{k or key}/finish", {"client_id": U(), "at": AT(0), "good": good, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc, expect=e)
    SMP("x", [500, 500, 500], e=400); SMP("first", [500, 500], e=400); SMP("first", [500, 500, 500], None, e=400); SMP("first", [500, 500, 500], worker=w2, e=400)
    SMP("first", [500, 500, 500], at=AT(-2.5), e=400)                                       # trước giờ bắt đầu lượt
    check(sql(f"select count(*) from qc_station_samples where company_id = {cid}") == "0", "lỗi đầu vào: không ghi phiếu đo")
    r = SMP("first", [502, 500, 500], at=AT(-1.8))
    check(r["passed"] is False and r["failed"] == ["Chiều dài"] and r["sample_no"].startswith("DT"), f"sản phẩm đầu {r['sample_no']}: một giá trị 502 → không đạt")
    FIN(409)
    check("chưa đạt" in call("GET", "/station/me", h=tc)["sampling"]["finish_block"], "sản phẩm đầu chưa đạt: chưa kết thúc được")
    c1 = U(); r = SMP("first", [500.1, 499.9, 500.0], at=AT(-1.7), cid_=c1); r2 = SMP("first", [500.1, 499.9, 500.0], at=AT(-1.7), cid_=c1)
    check(r["passed"] and r2["sample_no"] == r["sample_no"] and sql(f"select count(*) from qc_station_samples where company_id = {cid}") == "2", "đo lại đạt; gửi lại cùng mã không ghi hai lần")
    check(call("GET", "/station/me", h=tc)["sampling"]["first_ok"], "sản phẩm đầu đã đạt")
    call("POST", "/station/tools/mount", {"client_id": U(), "code": "KH:KHUON1", "at": AT(-1.0)}, h=tc)
    sm = call("GET", "/station/me", h=tc)["sampling"]
    check(not sm["first_ok"] and "lắp khuôn" in sm["finish_block"], "lắp khuôn trong lượt: phải đo lại sản phẩm đầu")
    FIN(409)
    SMP("first", [500.2, 500.0, 499.8], at=AT(-0.9))
    SMP("periodic", [500.0, 500.1, 499.9], at=AT(-0.5)); SMP("adhoc", [499.9, 500.0, 500.2], at=AT(-0.3))
    sm = call("GET", "/station/me", h=tc)["sampling"]
    check(sm["first_ok"] and "khi kết thúc" in sm["finish_block"] and sm["next_due"][:16] == (NOW + datetime.timedelta(hours=-0.3, minutes=30)).isoformat()[:16], "đo định kỳ, đo thêm; còn phải đo khi kết thúc; hạn kế tiếp 30 phút sau lần đo cuối")
    FIN(409)
    SMP("finish", [500.0, 499.9, 500.1], surface=False, at=AT(-0.1))
    FIN()
    check(sql(f"select count(*) from production_operation_reports where order_id = {mo}") == "1", "đã đo khi kết thúc (bề mặt không đạt vẫn ghi): kết thúc lượt, lập báo cáo")
    call("POST", f"/station/runs/{key}/samples", {"client_id": U(), "at": None, "kind": "adhoc", "worker_id": None, "results": [], "note": None}, h=tc, expect=409)

    # ---- Văn phòng: danh sách, chi tiết, biểu đồ
    ls = call("GET", "/qc/station-samples")
    check(len(ls) == 6 and [x["kind"] for x in ls][::-1] == ["first", "first", "first", "periodic", "adhoc", "finish"] and ls[0]["worker_code"] == "NV1" and ls[0]["station_code"] == "TCAT",
          "danh sách phiếu đo: 6 lần, người đo NV1, trạm TCAT")
    check(len(call("GET", "/qc/station-samples?failedOnly=true")) == 2, "lọc phiếu không đạt: 2")
    dt = call("GET", f"/qc/station-samples/{ls[-1]['id']}")
    check([float(v) for v in dt["results"][0]["values"]] == [502, 500, 500] and dt["results"][0]["passed"] is False and dt["kind_name"] == "Sản phẩm đầu", "chi tiết: 3 giá trị đo, không đạt")
    s = call("GET", f"/qc/spc?planId={kcd}&criterion={urllib.parse.quote('Chiều dài')}&tests=1")
    check(s["chart"] == "xbar_r" and len(s["points"]) == 6 and all(p["source"] == "station" and p["key"].startswith("S") for p in s["points"]), "biểu đồ X̄-R của chỉ tiêu chiều dài: 6 nhóm con đo tại trạm")
    check(len(call("GET", f"/qc/spc?planId={kcd}&criterion={urllib.parse.quote('Chiều dài')}&source=station")["points"]) == 6 and call("GET", f"/qc/spc/options?planId={kcd}")["items"][0]["code"] == "GHE",
          "lọc nguồn Đo tại trạm; mặt hàng có số đo")

    # ---- Chốt giới hạn, lượt sau: số đo bất thường báo ngay ở trạm
    call("POST", "/qc/spc/limits", {"plan_id": kcd, "criterion": "Chiều dài", "item_id": None, "effective_from": D(0), "data_from": D(-1), "data_to": D(0), "excluded": [], "tests": [1, 2, 5, 6], "note": "Thử"})
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op10, "at": AT(-0.05)}, h=tc)
    r = SMP("first", [500.0, 500.1, 499.9])
    check(r["passed"] and r["spc_signals"] == [], "lượt 2, sản phẩm đầu bình thường: không báo")
    r = SMP("adhoc", [500.8, 500.9, 500.7])
    check(r["passed"] and [x["criterion"] for x in r["spc_signals"]] == ["Chiều dài"] and "ngoài giới hạn kiểm soát" in r["spc_signals"][0]["message"], "số đo trong yêu cầu nhưng vượt giới hạn kiểm soát: trạm thấy cảnh báo ngay")
    sg = call("GET", "/qc/spc/signals?status=open")["rows"]
    check(len(sg) == 1 and sg[0]["doc"] == "sample" and sg[0]["doc_no"] == r["sample_no"], "điểm bất thường ghi theo phiếu đo tại trạm")
    pf = call("GET", f"/qc/ncrs/prefill?sampleId={r['id']}")
    check(pf["source"] == "operation" and pf["production_order_id"] == mo and pf["operation_id"] == op10, "lập phiếu không phù hợp từ phiếu đo: điền sẵn lệnh, công đoạn")
    nid = call("POST", "/qc/ncrs", {"source": "operation", "title": pf["title"], "item_id": ghe, "quantity": None, "production_order_id": mo, "operation_id": op10, "qc_check_id": None, "partner_id": None,
                                    "treatment": None, "date": D(0), "description": None, "severity": "minor", "lot_no": None, "reason_id": None, "qc_inspection_id": None, "crm_case_id": None,
                                    "rework_order_id": None, "treatment_note": None, "root_cause": None, "no_action_reason": None, "owner_id": None})["id"]
    check([x["id"] for x in call("GET", f"/qc/spc/signals/{sg[0]['id']}/ncrs")] == [nid], "phiếu không phù hợp cùng lệnh gắn được")
    call("PUT", f"/qc/spc/signals/{sg[0]['id']}", {"cause_group": "machine", "cause": "Dao mòn", "action": "Thay dao, đo lại", "ncr_id": nid, "close": True})
    check(sql(f"select status from qc_spc_signals where id = {sg[0]['id']}") == "closed", "đóng điểm bất thường của phiếu đo")
    pts = call("GET", f"/qc/spc?planId={kcd}&criterion={urllib.parse.quote('Chiều dài')}")["points"]
    check([p["signal"]["status"] for p in pts if p.get("signal")] == ["closed"] and pts[-1]["signal"]["cause_group_name"] == "Máy móc, thiết bị", "biểu đồ: điểm đo tại trạm ghi đã xử lý, nguyên nhân máy móc")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}|{tc['X-Station-Token']}|{r['sample_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from qc_spc_signals where company_id = {cid}; delete from qc_spc_limits where company_id = {cid}; delete from qc_station_samples where company_id = {cid}; delete from ncrs where company_id = {cid}; "
                  f"delete from shopfloor_tool_mounts where company_id = {cid}; delete from shopfloor_downtimes where company_id = {cid}; "
                  f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; delete from qc_checks where company_id = {cid}; "
                  f"delete from asset_auto_meters a using fixed_assets f where f.id = a.asset_id and f.company_id = {cid}; delete from asset_meter_readings where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "qc_plans", "work_centers", "fixed_assets", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T338'") == "0" and os.path.exists(SP):
        os.remove(SP)
