import datetime, json, math, os, random, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (294 — biểu đồ kiểm soát số khuyết tật c / u, TCVN 9945-2 / ISO 7870-2): kế hoạch kiểm Ghi số khuyết tật + đơn vị kiểm; phiếu kiểm nhập kho, phiếu kiểm
# trước khi giao ghi số khuyết tật theo loại (danh mục lý do hỏng) hoặc tổng nhập tay, số đơn vị kiểm (trống = cỡ mẫu); biểu đồ c (c̄ ± 3√c̄), u (ū = Σc / Σn,
# giới hạn theo n từng lô), cảnh báo số đơn vị kiểm khác nhau ở biểu đồ c; chốt đường tâm c / u; điểm bất thường p, c, u riêng trên cùng phiếu.
# Kết quả API so với cách tính độc lập trong tệp này.
# Chạy: python tests/live/t349.py run | clean (run ui: in "UI cid=<cid>|<mã kế hoạch>|<số phiếu lô 20>" rồi đợi Enter — ui/erp-359-shot.js). Đơn vị T349.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state349.json")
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
            code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8", "replace")
    good = code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


near = lambda a, b, tol=1e-6: a is not None and b is not None and abs(float(a) - float(b)) <= tol
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
D0 = datetime.date.today().isoformat()
DAY = lambda k: (datetime.date(2026, 11, 1) + datetime.timedelta(days=k)).isoformat()   # lô k: ngày 01/11 + k

if step == "run":
    cid = call("POST", "/companies", {"code": "T349", "name": "Đơn vị thử biểu đồ c / u", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    it = call("POST", "/items", {"code": "KINH", "name": "Tấm kính 5 ly", "unit": "Tấm", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average", "qc_required": True, "qc_delivery": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp kính", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách mua kính", "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})["id"]
    R = lambda code, name: call("POST", "/production-ops/defects/reasons", {"code": code, "name": name, "repairable": False, "note": None, "is_active": True})["id"]
    xuoc, bot, me = R("XUOC", "Vết xước"), R("BOT", "Bọt khí"), R("ME", "Mẻ cạnh")
    CR = [{"name": "Bề mặt", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": None, "subgroup_size": 1}]
    PLAN = lambda e=200, code="KKINH", usage="receipt", aql=1.0, unit="tấm", count=True: call("POST", "/qc/plans", {"code": code, "name": "Kiểm kính " + code, "item_id": it, "group_id": None,
        "sampling": None, "note": None, "is_active": True, "criteria": CR, "usage": usage, "aql": aql, "inspection_level": "II" if aql else None, "switching": True,
        "count_defects": count, "defect_unit": unit}, expect=e)
    PLAN(400, unit="x" * 31)
    pid = PLAN()["id"]
    pl = call("GET", f"/qc/plans/{pid}")["plan"]
    check(pl["count_defects"] is True and pl["defect_unit"] == "tấm", "kế hoạch: ghi số khuyết tật, đơn vị kiểm tấm")
    opt = call("GET", f"/qc/spc/options?planId={pid}")
    check(opt["p_available"] and opt["c_available"] and opt["defect_unit"] == "tấm" and opt["criteria"] == [], "tuỳ chọn biểu đồ: có p (AQL) và c / u (ghi số khuyết tật)")

    def lot(k, qty=500):
        v = call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": DAY(k), "posting_date": DAY(k), "partner_id": ncc, "partner_name": None, "partner_address": None,
            "contact_person": None, "description": f"Lô {k}", "header_account": "331", "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None,
            "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": it, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "vat_rate": None,
            "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": qty, "unit_price": 50000, "order_line_id": None, "source_line_id": None, "serials": None}]})["id"]
        return int(sql(f"select id from qc_inspections where voucher_id = {v}"))
    ins = lambda i: call("GET", f"/qc/inspections/{i}")

    def res(i, k, defect, rows, total=None, units=None, e=200, sample="aql"):
        q = ins(i)["inspection"]
        return call("PUT", f"/qc/inspections/{i}/results", {"sample_qty": q["sample_qty"] if sample == "aql" else sample, "inspector": "KCS", "inspected_date": DAY(k), "result_note": None,
            "results": [{"seq": 1, "measured": None, "passed": True, "note": None, "values": None}], "defectives": defect,
            "nonconformities": total, "inspected_units": units, "defect_counts": [{"reason_id": r, "count": c} for r, c in rows]}, e)

    # ---- Dữ liệu: 20 lô 500 tấm, AQL 1,0 mức II → cỡ mẫu 50. Số khuyết tật mỗi lô 2–10 chia theo loại; lô 12–19 kiểm số tấm khác cỡ mẫu (u có ý nghĩa).
    rnd = random.Random(349)
    CNT, UNITS, DEF, ROWS = [], [], [], []
    for k in range(20):
        a, b = rnd.randint(1, 6), rnd.randint(0, 4)
        ROWS.append([(xuoc, a)] + ([(bot, b)] if b else []))
        CNT.append(a + b)
        UNITS.append(None if k < 12 else [40, 60, 45, 55][k % 4])
        DEF.append(rnd.choice([0, 0, 1]))
    lots = []
    for k in range(20):
        i = lot(k)
        if k == 0:
            check(ins(i)["inspection"]["sample_qty"] == 50 and ins(i)["inspection"]["count_defects"] is True, "phiếu lô 0: cỡ mẫu 50 theo AQL, kế hoạch ghi số khuyết tật")
            res(i, k, 0, [(xuoc, 0)], e=400)                          # số 0
            res(i, k, 0, [(xuoc, 2), (xuoc, 1)], e=400)               # trùng loại
            res(i, k, 0, [(999999, 2)], e=400)                         # loại không thuộc đơn vị
            res(i, k, 0, [], total=-1, e=400)                          # tổng âm
            res(i, k, 0, [], total=3, units=0, e=400)                  # đơn vị kiểm 0
            res(i, k, 0, [], total=3, units=1.0001, e=400)             # quá 3 số lẻ
            res(i, k, 0, [], total=3, sample=None, e=400)              # không cỡ mẫu, không đơn vị kiểm
            res(i, k, DEF[k], [], total=CNT[k])                        # lô 0: chỉ ghi tổng
            h = ins(i)
            check(h["inspection"]["nonconformities"] == CNT[0] and near(h["inspection"]["inspected_units"], 50) and h["defect_counts"] == [], "lô 0: tổng nhập tay, số đơn vị kiểm = cỡ mẫu")
            lots.append(i)
            continue
        res(i, k, DEF[k], ROWS[k], total=999, units=UNITS[k])          # tổng nhập tay bị bỏ khi có dòng theo loại
        lots.append(i)
    h = ins(lots[13])
    check(h["inspection"]["nonconformities"] == CNT[13] and near(h["inspection"]["inspected_units"], 60)
          and [(x["code"], x["count"]) for x in h["defect_counts"]] == sorted([("XUOC" if r == xuoc else "BOT", c) for r, c in ROWS[13]]), "lô 13: tổng = cộng theo loại, 60 tấm kiểm, chi tiết theo loại")
    res(lots[5], 5, DEF[5], [])
    check(ins(lots[5])["inspection"]["nonconformities"] is None and ins(lots[5])["inspection"]["inspected_units"] is None and ins(lots[5])["defect_counts"] == [], "bỏ trống: xoá số khuyết tật")
    res(lots[5], 5, DEF[5], ROWS[5])

    n_ = [50 if u is None else u for u in UNITS]
    Q = lambda chart, **kw: call("GET", f"/qc/spc?planId={pid}&criterion=&chart={chart}" + "".join(f"&{k}={urllib.parse.quote(str(v))}" for k, v in kw.items()))

    # ---- Biểu đồ c
    s = Q("c", tests="1")
    cbar = sum(CNT) / 20
    check(s["chart"] == "c" and s["subgroup_size"] is None and len(s["points"]) == 20 and [p["x"] for p in s["points"]] == CNT and near(s["trial"]["center"], cbar),
          f"biểu đồ c: 20 lô, điểm = số khuyết tật, c̄ = {cbar:.2f}")
    ucl, lcl = cbar + 3 * math.sqrt(cbar), max(0, cbar - 3 * math.sqrt(cbar))
    check(all(near(p["ucl"], ucl) and near(p["lcl"], lcl) and near(p["cl"], cbar) for p in s["points"]), f"giới hạn c: UCL {ucl:.3f}, LCL {lcl:.3f} (âm lấy 0) — như nhau mọi lô")
    check(s["varying_units"] is True and Q("c", to=DAY(11))["varying_units"] is False, "biểu đồ c: số tấm kiểm khác nhau → nhắc dùng u; 12 lô đầu cùng 50 tấm thì không nhắc")
    d13 = s["points"][13]
    check(d13["defect_detail"] == ", ".join(f"{c} {n}" for c, n in sorted([("XUOC" if r == xuoc else "BOT", c) for r, c in ROWS[13]])) and near(d13["units"], 60) and d13["nonconformities"] == CNT[13],
          "điểm lô 13: chi tiết theo loại, số tấm kiểm")
    check(s["points"][0]["defect_detail"] is None, "lô 0 ghi tổng: không có chi tiết theo loại")

    # ---- Biểu đồ u
    s = Q("u", tests="1")
    ubar = sum(CNT) / sum(n_)
    check(s["chart"] == "u" and near(s["trial"]["center"], ubar) and all(near(p["x"], CNT[k] / n_[k]) for k, p in enumerate(s["points"])), f"biểu đồ u: ū = Σc / Σn = {ubar:.4f}, u từng lô = c / n")
    check(all(near(p["ucl"], ubar + 3 * math.sqrt(ubar / n_[k])) and near(p["lcl"], max(0, ubar - 3 * math.sqrt(ubar / n_[k]))) for k, p in enumerate(s["points"])),
          "giới hạn u theo số tấm kiểm từng lô")
    check(s["points"][12]["ucl"] > s["points"][13]["ucl"], "lô kiểm ít tấm hơn (40) có UCL rộng hơn lô 60 tấm")
    check("varying_units" in s and s["varying_units"] is False, "biểu đồ u không nhắc")
    check(len(Q("p")["points"]) == 20 and len(Q("c", **{"from": DAY(10), "to": DAY(14)})["points"]) == 5 and len(Q("c", source="op")["points"]) == 0, "biểu đồ p vẫn có; lọc ngày, nguồn")

    # ---- Chốt giới hạn c, u, p; lô 20 nhiều khuyết tật → ba điểm bất thường riêng
    FZ = lambda chart, e=200, **kw: call("POST", "/qc/spc/limits", dict({"plan_id": pid, "criterion": "", "chart": chart, "item_id": None, "effective_from": DAY(20), "data_from": DAY(0), "data_to": DAY(19),
                                                                          "excluded": [], "tests": [1], "note": "Quá trình ổn định"}, **kw), expect=e)
    FZ("c", data_from=DAY(25), data_to=DAY(26), e=400)                         # khoảng không có dữ liệu
    lc = FZ("c", excluded=[f"I{lots[3]}"])["id"]
    lu, lp = FZ("u")["id"], FZ("p")["id"]
    FZ("c", e=409)
    cb2 = (sum(CNT) - CNT[3]) / 19
    s = Q("c")
    check(len(s["limits"]) == 1 and near(s["limits"][0]["center"], cb2) and s["limits"][0]["ucl"] is None and s["limits"][0]["subgroups"] == 19 and s["trial"]["subgroups"] == 20,
          f"chốt c: loại lô 3, c̄ = {cb2:.3f}, chỉ lưu đường tâm")
    check(sql(f"select string_agg(chart || ':' || coalesce(subgroup_size::text, '-') || ':' || criterion, ',' order by chart) from qc_spc_limits where plan_id = {pid}") == "c:-:,p:-:,u:-:",
          "ba bộ giới hạn thuộc tính: criterion rỗng, không cỡ nhóm con")
    i20 = lot(20)
    r = res(i20, 20, 6, [(xuoc, 25), (bot, 10), (me, 5)])
    sig = sorted((x["chart"], x["tests"]) for x in r["spc_signals"])
    check(sig == [("c", [1]), ("p", [1]), ("u", [1])], "lô 20: điểm bất thường p, c, u cùng phiếu")
    msgs = {x["chart"]: x["message"] for x in r["spc_signals"]}
    check(msgs["c"].startswith("Số khuyết tật của lô:") and msgs["u"].startswith("Số khuyết tật trên một đơn vị:"), "thông báo theo biểu đồ")
    check(sql(f"select string_agg(chart || ':' || round(value, 4)::float8::text, ',' order by chart) from qc_spc_signals where inspection_id = {i20}") == f"c:40,p:0.12,u:0.8", "lưu giá trị từng biểu đồ")
    sl = call("GET", f"/qc/spc/signals?status=open&planId={pid}")["rows"]
    check(sorted(x["chart"] for x in sl) == ["c", "p", "u"], "danh sách điểm bất thường: 3 dòng, có biểu đồ")
    pc = Q("c")["points"][20]
    check(pc["signal"]["status"] == "open" and pc["limit_id"] == lc and near(pc["ucl"], cb2 + 3 * math.sqrt(cb2)), "biểu đồ c: điểm lô 20 có dấu, theo bộ đã chốt")
    check(Q("u")["points"][20]["signal"]["status"] == "open" and Q("p")["points"][20]["signal"]["status"] == "open", "biểu đồ u, p: điểm lô 20 có dấu riêng")
    r = res(i20, 20, 6, [(xuoc, 3)])
    check(sorted(x["chart"] for x in r["spc_signals"]) == ["p"] and sql(f"select string_agg(chart, ',') from qc_spc_signals where inspection_id = {i20}") == "p",
          "sửa còn 3 khuyết tật: điểm c, u tự mất, p giữ")
    call("DELETE", f"/qc/spc/limits/{lu}")
    r = res(i20, 20, 6, [(xuoc, 25), (bot, 10), (me, 5)])
    check(sorted(x["chart"] for x in r["spc_signals"]) == ["c", "p"], "xoá bộ u: chỉ còn c, p")

    # ---- Phiếu kiểm trước khi giao: ghi số khuyết tật theo loại, không AQL
    kg = PLAN(code="KGH", usage="delivery", aql=None, unit=None)["id"]
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": D0, "posting_date": D0, "partner_id": kh, "description": "Giao kính", "header_account": "131",
        "attachments_count": 0, "post": False, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": it, "warehouse_id": wh, "quantity": 10, "unit_price": 70000, "vat_rate": 10}]})
    c = call("GET", "/qc/checks?status=pending")[0]["id"]
    CK = lambda rows, sample=None, units=None, e=200: call("PUT", f"/qc/checks/{c}/results", {"sample_qty": sample, "inspector": "KCS", "inspected_date": D0, "result_note": None,
        "results": [{"seq": 1, "measured": None, "passed": True, "note": None, "values": None}], "nonconformities": None, "inspected_units": units,
        "defect_counts": [{"reason_id": r, "count": n} for r, n in rows]}, e)
    CK([(me, 2)], e=400)                                                       # không cỡ mẫu
    CK([(me, 2), (xuoc, 1)], sample=5)
    d = call("GET", f"/qc/checks/{c}")
    check(d["check"]["nonconformities"] == 3 and near(d["check"]["inspected_units"], 5) and [x["code"] for x in d["defect_counts"]] == ["ME", "XUOC"] and d["check"]["defect_unit"] is None,
          "phiếu kiểm giao hàng: 3 khuyết tật theo loại, 5 đơn vị")
    check(call("GET", "/qc/checks?status=pending")[0]["nonconformities"] == 3, "danh sách phiếu kiểm có số khuyết tật")
    s = call("GET", f"/qc/spc?planId={kg}&criterion=&chart=u")
    check(len(s["points"]) == 1 and s["points"][0]["source"] == "delivery" and near(s["points"][0]["x"], 0.6) and s["points"][0]["defect_detail"] == "ME 2, XUOC 1", "biểu đồ u của kế hoạch giao hàng: 1 điểm 0,6")
    check(call("GET", f"/qc/spc/options?planId={kg}")["p_available"] is False, "kế hoạch không AQL: không có biểu đồ p")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}|KKINH|{ins(i20)['inspection']['insp_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from qc_level_events where company_id = {cid}; delete from ncrs where company_id = {cid}; delete from qc_spc_signals where company_id = {cid}; delete from qc_spc_limits where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; "
              for t in ("qc_checks", "qc_inspections", "vouchers", "qc_plans", "defect_reasons", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T349'") == "0" and os.path.exists(SP):
        os.remove(SP)
