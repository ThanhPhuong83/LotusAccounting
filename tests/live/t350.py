import datetime, json, math, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (295 — biểu đồ p tỷ lệ hỏng từ báo cáo công đoạn, TCVN 9945-2 / ISO 7870-2): nhóm con = trung tâm × ngày, cỡ mẫu = đạt + hỏng + cần làm lại của lần làm đầu,
# không phù hợp = hỏng + cần làm lại; không tính báo cáo làm lại, lệnh làm lại, ngày chỉ có giờ; lọc sản phẩm; chốt giới hạn cho trung tâm / trung tâm × sản phẩm;
# điểm bất thường khi lưu / xoá báo cáo, kết luận / huỷ kết luận kiểm công đoạn; phiếu không phù hợp gắn với điểm. Kết quả API so với cách tính độc lập trong tệp này.
# Chạy: python tests/live/t350.py run | clean (run ui: in "UI cid=<cid>|<số lệnh khung xe>" rồi đợi Enter — ui/erp-360-shot.js). Đơn vị T350. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state350.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8", "replace")
    print(f"{'OK ' if code == expect else 'BAD'} {method} {path} -> {code} {txt[:300] if code != expect or code >= 400 else ''}")
    if code != expect:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


near = lambda a, b, e=1e-9: a is not None and b is not None and abs(float(a) - float(b)) <= e
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
KEY = lambda n: "D" + (TODAY + datetime.timedelta(days=n)).strftime("%Y%m%d")

if step == "run":
    cid = call("POST", "/companies", {"code": "T350", "name": "Đơn vị thử tỷ lệ hỏng công đoạn", "tax_code": None, "address": "1 Đường Thử", "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Cái": call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 1000})["id"]
    khung, gia, thep = I("KHUNG", "Khung xe", "finished"), I("GIA", "Giá kệ", "finished"), I("THEP", "Thép ống", "material", "Kg")
    for it in (khung, gia):
        call("PUT", f"/boms/{it}", {"lines": [{"material_id": thep, "quantity": 2, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1})
    WC = lambda c, n: call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 50000, "machine_rate": 20000,
                                                    "overhead_rate": 10000, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    han, son, dg = WC("HAN", "Tổ hàn"), WC("SON", "Tổ sơn"), WC("DG", "Tổ đóng gói")
    R = lambda c, n, rep: call("POST", "/production-ops/defects/reasons", {"code": c, "name": n, "repairable": rep, "note": None, "is_active": True})["id"]
    ro, nut = R("RO", "Rỗ khí mối hàn", True), R("NUT", "Nứt mối hàn", False)
    kson = call("POST", "/qc/plans", {"code": "KSON", "name": "Kiểm sơn", "item_id": None, "group_id": None, "sampling": "5 chiếc", "note": None, "is_active": True, "usage": "operation",
                                      "criteria": [{"name": "Bề mặt sơn", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": None}]})["id"]
    for it in (khung, gia):
        call("PUT", f"/routings/{it}", {"operations": [{"seq": s, "name": n, "work_center_id": w, "setup_hours": 0, "run_hours": 0.01, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": [],
                                                        "qc_required": qc, "qc_plan_id": kson if qc else None} for s, n, w, qc in ((10, "Hàn", han, False), (20, "Sơn", son, True), (30, "Đóng gói", dg, False))]})
    MO = lambda it: call("POST", "/production-orders", {"code": None, "order_date": D(-25), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None,
                                                        "lines": [{"item_id": it, "quantity": 9000, "note": None}]})["id"]
    m1, m2, m3 = MO(khung), MO(gia), MO(khung)
    OPS = lambda o: {x["seq"]: x["id"] for x in call("GET", f"/production-orders/{o}")["operations"]}
    o1, o2, o3 = OPS(m1), OPS(m2), OPS(m3)
    RP = lambda op, d, good, scrap=0, rework=0, e=200, **k: call("POST", f"/production-ops/{op}/reports", {"date": D(d), "good": good, "scrap": scrap, "rework": rework, "machine_hours": None, "labor_hours": None,
                                                                                                         "worker": "Tổ A", "note": None, "defects": [], **k}, expect=e)

    # ---- 20 ngày báo cáo ở tổ hàn (D-21 … D-2): khung mỗi ngày, giá kệ ngày chẵn
    SC = [2, 1, 3, 0, 2, 4, 1, 2, 3, 1, 0, 2, 9, 1, 2, 3, 2, 1, 2, 3]
    RW = [1, 0, 1, 2, 0, 1, 1, 0, 2, 1, 1, 0, 1, 2, 1, 0, 1, 1, 0, 1]
    days = {}
    for k in range(20):
        d = -21 + k
        n = 100 + (k % 3) * 20
        RP(o1[10], d, n - SC[k] - RW[k], SC[k], RW[k], defects=[{"kind": "scrap", "reason_id": nut, "quantity": SC[k]}] if SC[k] else [])
        days.setdefault(d, {"n": 0, "x": 0, "k": 0})
        days[d]["n"] += n; days[d]["x"] += SC[k] + RW[k]; days[d]["k"] += n
        if k % 2 == 0:
            RP(o2[10], d, 49, 1, 0)
            days[d]["n"] += 50; days[d]["x"] += 1
    # Không tính: báo cáo làm lại (D-12), lệnh làm lại (D-5), ngày chỉ có giờ (D-1).
    RP(o1[10], -12, 1, is_rework=True, machine_hours=0.5, labor_hours=0.5)
    sql(f"update production_orders set is_rework = true where id = {m3}")
    RP(o3[10], -5, 0, 40)
    RP(o1[10], -1, 0, 0, 0, machine_hours=2, labor_hours=2)

    opt = call("GET", f"/qc/spc/wc-options?workCenterId={han}")
    check([i["code"] for i in opt["items"]] == ["GIA", "KHUNG"], "trung tâm Tổ hàn: sản phẩm đã báo (giá kệ, khung xe)")
    call("GET", "/qc/spc?byWorkCenter=true", expect=400)
    call("GET", f"/qc/spc/wc-options?workCenterId=999999", expect=404)
    S = lambda **q: call("GET", "/qc/spc?byWorkCenter=true&" + "&".join(f"{a}={b}" for a, b in q.items()))
    r = S(workCenterId=han)
    pts = r["points"]
    pbar = sum(v["x"] for v in days.values()) / sum(v["n"] for v in days.values())
    check(r["chart"] == "p" and r["chart_name"] == "Tỷ lệ hỏng công đoạn (p)" and len(pts) == 20, "biểu đồ p: 20 ngày (không tính làm lại, lệnh làm lại, ngày chỉ có giờ)")
    check(near(r["trial"]["center"], pbar), f"p̄ thử = Σ(hỏng + làm lại) / Σ đã làm = {pbar:.6f}")
    ok = True
    for p in pts:
        d = (datetime.date.fromisoformat(p["date"][:10]) - TODAY).days
        v = days[d]; sg = math.sqrt(pbar * (1 - pbar) / v["n"])
        ok &= p["key"] == KEY(d) and p["doc"] == "day" and near(p["sample"], v["n"]) and near(p["defectives"], v["x"]) and near(p["x"], v["x"] / v["n"]) \
            and near(p["ucl"], pbar + 3 * sg) and near(p["lcl"], max(0, pbar - 3 * sg)) and near(p["cl"], pbar)
    check(ok, "từng ngày: cỡ mẫu, số không phù hợp, p, giới hạn p̄ ± 3√(p̄(1−p̄)/n) theo cỡ mẫu ngày đó khớp tính tay")
    d12 = next(p for p in pts if p["key"] == KEY(-9))
    check(d12["tests"] == [1] and d12["defect_detail"] == "NUT 9" and near(d12["scrap"], 10) and near(d12["rework"], 1), "ngày D-9 (khung hỏng 9 + giá kệ 1): ngoài giới hạn, lý do NUT 9 (giá kệ không ghi lý do)")
    rk = S(workCenterId=han, itemId=khung)
    pk = sum(100 + (k % 3) * 20 for k in range(20)); xk = sum(SC) + sum(RW)
    check(len(rk["points"]) == 20 and near(rk["trial"]["center"], xk / pk) and all(p["item_code"] == "KHUNG" for p in rk["points"]), "lọc sản phẩm khung xe: p̄ chỉ của khung")
    check(len(S(workCenterId=han, **{"from": D(-10), "to": D(-6)})["points"]) == 5, "lọc khoảng ngày")
    check(sql(f"select count(*) from qc_spc_signals where company_id = {cid}") == "0", "chưa chốt giới hạn: báo cáo không ghi điểm bất thường")

    # ---- Chốt giới hạn cho trung tâm (loại D-9 đã rõ nguyên nhân)
    FZ = lambda e=200, **k: call("POST", "/qc/spc/limits", {"plan_id": None, "work_center_id": han, "criterion": "", "item_id": None, "effective_from": D(0), "data_from": D(-21), "data_to": D(-2),
                                                        "excluded": [KEY(-9)], "tests": [1, 2, 5, 6], "note": "Quá trình ổn định 20 ngày, loại D-9 do đổi que hàn", **k}, expect=e)
    FZ(400, note=""); FZ(400, plan_id=1); FZ(400, work_center_id=None); FZ(400, excluded=["D19000101"]); FZ(404, work_center_id=999999)
    lid = FZ()["id"]; FZ(409)
    used = {d: v for d, v in days.items() if d != -9}
    pf = sum(v["x"] for v in used.values()) / sum(v["n"] for v in used.values())
    r = S(workCenterId=han)
    check(len(r["limits"]) == 1 and near(r["limits"][0]["center"], pf) and r["limits"][0]["subgroups"] == 19 and r["limits"][0]["excluded"][0]["no"] == (TODAY + datetime.timedelta(days=-9)).strftime("%d/%m/%Y"),
          f"chốt: p̄ = {pf:.6f} từ 19 ngày, ghi ngày đã loại")
    check(next(p for p in r["points"] if p["key"] == KEY(-9))["excluded_in"] == lid, "điểm D-9 đánh dấu đã loại")

    # ---- Báo cáo hôm nay vượt giới hạn → điểm bất thường
    a = RP(o1[10], 0, 40, 15, 5)
    sg0 = math.sqrt(pf * (1 - pf) / 60)
    check(len(a["spc_signals"]) == 1 and "Tổ hàn" not in a["spc_signals"][0]["message"] and "HAN" in a["spc_signals"][0]["message"] and "quá 3σ" in a["spc_signals"][0]["message"],
          "báo cáo 40 / 15 / 5 (p = 1/3): cảnh báo điểm bất thường của trung tâm")
    t = next(p for p in S(workCenterId=han)["points"] if p["key"] == KEY(0))
    check(near(t["x"], 20 / 60) and near(t["ucl"], pf + 3 * sg0) and t["limit_id"] == lid and t["signal"]["status"] == "open", "điểm hôm nay theo giới hạn đã chốt, có điểm bất thường chưa xử lý")
    sigs = call("GET", f"/qc/spc/signals?workCenterId={han}")["rows"]
    check(len(sigs) == 1 and sigs[0]["doc"] == "day" and sigs[0]["plan_code"] == "HAN" and sigs[0]["doc_no"] == TODAY.strftime("%d/%m/%Y") and sigs[0]["chart"] == "p" and sigs[0]["item_id"] is None
          and sigs[0]["report_id"] == a["id"], "danh sách điểm bất thường: trung tâm HAN, ngày hôm nay, báo cáo nhiều hỏng nhất")
    check(call("GET", f"/qc/spc/signals?planId={kson}")["rows"] == [], "lọc theo kế hoạch kiểm: không lẫn điểm của trung tâm")
    # Báo cáo lớn cùng ngày kéo p về gần p̄ → hết vi phạm, điểm bị xoá; xoá báo cáo đó → vi phạm lại.
    n_ok = round(20 / pf) - 60
    b = RP(o2[10], 0, n_ok, 0, 0)
    t = next(p for p in S(workCenterId=han)["points"] if p["key"] == KEY(0))
    check(b["spc_signals"] == [] and t["tests"] == [] and "signal" not in t and sql(f"select count(*) from qc_spc_signals where company_id = {cid}") == "0",
          f"thêm {n_ok} đạt cùng ngày: p = {20 / (60 + n_ok):.4f} trong giới hạn, điểm bất thường bị xoá")
    call("DELETE", f"/production-ops/reports/{b['id']}")
    check(sql(f"select count(*) from qc_spc_signals where company_id = {cid} and work_center_id = {han} and subgroup_date = '{D(0)}'") == "1", "xoá báo cáo đó: vi phạm lại, ghi lại điểm bất thường")
    c = RP(o1[10], 0, 1, is_rework=True)
    check(c["spc_signals"] == [], "báo cáo làm lại không xét tỷ lệ hỏng lần đầu")

    # ---- Bộ giới hạn riêng cho khung xe: báo cáo khung ghi hai điểm (trung tâm, sản phẩm)
    lk = FZ(item_id=khung, excluded=[KEY(-9)])["id"]
    d = RP(o1[10], 0, 10, 4, 0)
    check(len(d["spc_signals"]) == 2 and sorted(x["item_id"] or 0 for x in d["spc_signals"]) == [0, khung] and "sản phẩm KHUNG" in d["spc_signals"][1]["message"], "có bộ riêng của khung: cảnh báo cả trung tâm và theo sản phẩm")
    e = RP(o2[10], 0, 5, 3, 0)
    check(len(e["spc_signals"]) == 1 and e["spc_signals"][0]["item_id"] is None, "báo cáo giá kệ: chỉ điểm của cả trung tâm (giá kệ không có bộ riêng)")
    tk = next(p for p in S(workCenterId=han, itemId=khung)["points"] if p["key"] == KEY(0))
    check(near(tk["x"], 24 / 74) and tk["limit_id"] == lk and tk["signal"]["status"] == "open", "biểu đồ khung: điểm hôm nay theo bộ riêng")

    # ---- Phiếu không phù hợp gắn với điểm bất thường; đóng điểm
    sig = next(x for x in call("GET", f"/qc/spc/signals?workCenterId={han}")["rows"] if x["item_id"] is None)
    pre = call("GET", f"/qc/ncrs/prefill?reportId={sig['report_id']}")
    NC = lambda **k: call("POST", "/qc/ncrs", {**{z: pre.get(z) for z in ("source", "title", "item_id", "quantity", "production_order_id", "operation_id", "qc_check_id", "partner_id", "treatment")}, "date": D(0),
                                               "description": None, "severity": "major", "lot_no": None, "reason_id": ro, "qc_inspection_id": None, "crm_case_id": None, "rework_order_id": None, "treatment_note": None,
                                               "root_cause": None, "no_action_reason": None, "owner_id": None, **k})["id"]
    n1 = NC()
    check([x["id"] for x in call("GET", f"/qc/spc/signals/{sig['id']}/ncrs")] == [n1], "phiếu không phù hợp lập từ báo cáo ở trung tâm ngày đó gắn được")
    SG = lambda e=200, **k: call("PUT", f"/qc/spc/signals/{sig['id']}", {"cause_group": "machine", "cause": "Máy hàn tụt dòng", "action": "Thay bộ điều khiển", "ncr_id": n1, "close": True, **k}, expect=e)
    SG(400, cause=None)
    son_rp = RP(o1[20], -3, 20, 0, 0)["id"]
    n2 = call("POST", "/qc/ncrs", {**{z: (call("GET", f"/qc/ncrs/prefill?reportId={son_rp}")).get(z) for z in ("source", "title", "item_id", "quantity", "production_order_id", "operation_id", "qc_check_id", "partner_id", "treatment")},
                                   "date": D(0), "description": None, "severity": "minor", "lot_no": None, "reason_id": None, "qc_inspection_id": None, "crm_case_id": None, "rework_order_id": None, "treatment_note": None,
                                   "root_cause": None, "no_action_reason": None, "owner_id": None})["id"]
    SG(400, ncr_id=n2)
    SG()
    x = next(x for x in call("GET", f"/qc/spc/signals?workCenterId={han}&status=closed")["rows"])
    check(x["id"] == sig["id"] and x["ncr_no"] and x["cause_group_name"] == "Máy móc, thiết bị", "đóng điểm: nhóm nguyên nhân máy móc, gắn phiếu không phù hợp")

    # ---- Kiểm tại công đoạn sơn: kết luận phần không đạt đổi tỷ lệ hỏng của ngày kết luận
    RP(o1[20], -2, 25, 1, 0)
    lson = call("POST", "/qc/spc/limits", {"plan_id": None, "work_center_id": son, "criterion": "", "item_id": None, "effective_from": D(0), "data_from": D(-3), "data_to": D(-2), "excluded": [], "tests": [1],
                                           "note": "Thử"})["id"]
    f = RP(o1[20], 0, 30, 0, 0)
    check(f["spc_signals"] == [], "sơn hôm nay đạt 30: không bất thường")
    chk = next(q for q in call("GET", "/qc/checks?status=pending") if N(q["quantity"]) == 30)["id"]
    call("PUT", f"/qc/checks/{chk}/results", {"sample_qty": 5, "inspector": "KCS", "inspected_date": D(0), "result_note": None, "results": [{"seq": 1, "measured": None, "passed": False, "note": None, "values": None}]})
    call("POST", f"/qc/checks/{chk}/decide", {"accepted": 18, "scrap": 4, "rework": 8, "rejected": 0, "decided_date": D(0), "reason": "Sơn chảy", "defects": []})
    ts = next(p for p in S(workCenterId=son)["points"] if p["key"] == KEY(0))
    check(near(ts["sample"], 30) and near(ts["defectives"], 12) and ts["tests"] == [1] and ts["signal"]["status"] == "open", "kết luận không đạt 12 / 30: dòng điều chỉnh vào ngày kết luận, ghi điểm bất thường")
    call("POST", f"/qc/checks/{chk}/undecide")
    ts = next(p for p in S(workCenterId=son)["points"] if p["key"] == KEY(0))
    check(near(ts["defectives"], 0) and "signal" not in ts, "huỷ kết luận: về 0, điểm bất thường bị xoá")

    # ---- Xoá bộ giới hạn: điểm chưa xử lý của bộ đó bị xoá, điểm đã đóng giữ lại
    call("DELETE", f"/qc/spc/limits/{lk}")
    left = call("GET", f"/qc/spc/signals?workCenterId={han}&status=")["rows"]
    check([(x["item_id"], x["status"]) for x in left] == [(None, "closed")], "xoá bộ riêng của khung: điểm chưa xử lý theo bộ đó mất, điểm đã đóng của trung tâm giữ lại")
    check(len(call("GET", f"/qc/spc/signals?status=")["rows"]) == 1, "danh sách chung có điểm của trung tâm")
    log = sql(f"select string_agg(detail, ' | ') from audit_log where company_id = {cid} and entity = 'qc_spc_limits'")
    check("tỷ lệ hỏng công đoạn" in log, "nhật ký chốt giới hạn tỷ lệ hỏng công đoạn")
    st["lson"] = lson
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}|{call('GET', f'/production-orders/{m1}')['code']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from qc_spc_signals where company_id = {cid}; delete from qc_spc_limits where company_id = {cid}; delete from ncrs where company_id = {cid}; delete from qc_checks where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "boms", "routing_operations", "qc_plans", "defect_reasons", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T350'") == "0" and os.path.exists(SP):
        os.remove(SP)
