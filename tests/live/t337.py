import datetime, json, math, os, random, subprocess, sys, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (283 — biểu đồ kiểm soát Shewhart): chỉ tiêu định lượng có cỡ nhóm con n (ghi đủ n giá trị, giá trị đo = trung bình, đạt khi mọi giá trị trong giới hạn),
# biểu đồ X̄-R (n = 5), I-MR (n = 1), p (lô kiểm theo AQL); giới hạn thử, chốt giới hạn (loại nhóm con đã rõ nguyên nhân), phép kiểm nguyên nhân đặc biệt,
# Cp / Cpk / Pp / Ppk; phiếu kiểm trước khi giao cũng ghi n giá trị. Kết quả API so với cách tính độc lập trong tệp này.
# Chạy: python tests/live/t337.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-347-shot.js). Đơn vị T337.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state337.json")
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
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {urllib.parse.unquote(path)[:140]} -> {code} {txt[:300] if not good or code >= 400 else ''}")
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
    cid = call("POST", "/companies", {"code": "T337", "name": "Đơn vị thử biểu đồ kiểm soát", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    it = call("POST", "/items", {"code": "ONG", "name": "Ống thép D50", "unit": "Cái", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average", "qc_required": True, "qc_delivery": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp ống", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH", "name": "Khách mua ống", "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True})["id"]
    CR = lambda name, kind, n=None, lo=None, hi=None, unit=None: {"name": name, "kind": kind, "unit": unit, "min_value": lo, "max_value": hi, "method": None, "subgroup_size": n}
    PLAN = lambda crit, e=200, code="KONG", usage="receipt", aql=1.0: call("POST", "/qc/plans", {"code": code, "name": "Kiểm ống " + code, "item_id": it, "group_id": None, "sampling": None, "note": None,
        "is_active": True, "criteria": crit, "usage": usage, "aql": aql, "inspection_level": "II" if aql else None, "switching": True}, expect=e)
    PLAN([CR("Đường kính", "measure", 26, 49.5, 50.5, "mm")], 400)
    PLAN([CR("Đường kính", "measure", 0, 49.5, 50.5, "mm")], 400)
    pid = PLAN([CR("Đường kính", "measure", 5, 49.5, 50.5, "mm"), CR("Độ dày", "measure", None, 1.8, 2.2, "mm"), CR("Bề mặt", "check", 5)])["id"]
    check([c["subgroup_size"] for c in call("GET", f"/qc/plans/{pid}")["criteria"]] == [5, 1, 1], "kế hoạch: đường kính n = 5, độ dày n = 1, định tính luôn 1")

    def lot(k, qty=500):
        v = call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": DAY(k), "posting_date": DAY(k), "partner_id": ncc, "partner_name": None, "partner_address": None,
            "contact_person": None, "description": f"Lô {k}", "header_account": "331", "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None,
            "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": it, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "vat_rate": None,
            "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": qty, "unit_price": 50000, "order_line_id": None, "source_line_id": None, "serials": None}]})["id"]
        return int(sql(f"select id from qc_inspections where voucher_id = {v}"))
    ins = lambda i: call("GET", f"/qc/inspections/{i}")

    def res(i, k, dia, thick, defect, e=200, extra=None):
        q = ins(i)["inspection"]
        rs = extra or [{"seq": 1, "measured": None, "passed": None, "note": None, "values": dia}, {"seq": 2, "measured": thick, "passed": None, "note": None, "values": None},
                       {"seq": 3, "measured": None, "passed": True, "note": None, "values": None}]
        return call("PUT", f"/qc/inspections/{i}/results", {"sample_qty": q["sample_qty"], "inspector": "KCS", "inspected_date": DAY(k), "result_note": None, "results": rs, "defectives": defect}, e)

    # ---- Dữ liệu: 25 lô, đường kính ~ 50,00 ± 0,05 (5 ống / lô), độ dày ~ 2,00 ± 0,03; lô 22 lệch tâm +0,3 (vẫn trong giới hạn yêu cầu); lô 24 có một ống 50,6.
    rnd = random.Random(337)
    DIA = [[round(rnd.gauss(50, 0.05) + (0.3 if k == 22 else 0), 3) for _ in range(5)] for k in range(25)]
    DIA[24][2] = 50.6
    THK = [round(rnd.gauss(2.0, 0.03), 3) for _ in range(25)]
    DEF = [rnd.choice([0, 0, 0, 1]) for _ in range(25)]
    lots = []
    for k in range(25):
        i = lot(k)
        if k == 0:
            res(i, k, DIA[k][:4], THK[k], 0, 400)                                    # thiếu giá trị
            res(i, k, None, THK[k], 0, 400, extra=[{"seq": 1, "measured": 50.0, "passed": None, "note": None, "values": None}])   # n = 5 mà ghi một giá trị
            res(i, k, None, THK[k], 0, 400, extra=[{"seq": 2, "measured": None, "passed": None, "note": None, "values": [2.0]}])  # n = 1 mà ghi nhóm giá trị
            res(i, k, None, THK[k], 0, 400, extra=[{"seq": 3, "measured": None, "passed": None, "note": None, "values": [1, 2, 3, 4, 5]}])  # định tính
            res(i, k, [50, 50, 50, 50, 50.0000001], THK[k], 0, 400)                  # quá 6 số lẻ
        res(i, k, DIA[k], THK[k], DEF[k])
        lots.append(i)
    r0 = ins(lots[0])["results"][0]
    check([float(v) for v in r0["values"]] == DIA[0] and near(r0["measured"], round(sum(DIA[0]) / 5, 6)) and r0["passed"] is True and r0["subgroup_size"] == 5,
          "phiếu kiểm lưu đủ 5 giá trị, giá trị đo = trung bình, đạt")
    r24 = ins(lots[24])["results"][0]
    check(r24["passed"] is False and 49.5 <= float(r24["measured"]) <= 50.5, "lô 24: trung bình trong giới hạn nhưng một ống 50,6 → không đạt")
    res(lots[1], 1, None, THK[1], DEF[1], extra=[{"seq": 1, "measured": None, "passed": None, "note": None, "values": None}])
    check(ins(lots[1])["results"][0]["values"] is None and ins(lots[1])["results"][0]["measured"] is None, "bỏ trống cả nhóm: xoá giá trị đã ghi")
    res(lots[1], 1, DIA[1], THK[1], DEF[1])

    # ---- Cách tính độc lập (bảng hằng số n = 5: A2 0,577, D3 0, D4 2,114, d2 2,326; I-MR: E2 = 3/1,128, D4 3,267)
    def xr(groups):
        xb = sum(sum(g) / 5 for g in groups) / len(groups); rb = sum(max(g) - min(g) for g in groups) / len(groups)
        return xb, xb + 0.577 * rb, xb - 0.577 * rb, rb, 2.114 * rb, rb / 2.326
    def sd(xs):
        m = sum(xs) / len(xs); return math.sqrt(sum((x - m) ** 2 for x in xs) / (len(xs) - 1))

    opt = call("GET", f"/qc/spc/options?planId={pid}")
    check([(c["name"], c["chart"]) for c in opt["criteria"]] == [("Đường kính", "xbar_r"), ("Độ dày", "i_mr")] and opt["p_available"] and [x["code"] for x in opt["items"]] == ["ONG"] and len(opt["tests"]) == 8,
          "tuỳ chọn: đường kính X̄-R, độ dày I-MR, có biểu đồ p, 8 phép kiểm")
    Q = lambda crit, **kw: call("GET", f"/qc/spc?planId={pid}&criterion={urllib.parse.quote(crit)}" + "".join(f"&{k}={urllib.parse.quote(str(v))}" for k, v in kw.items()))
    check(Q("Đường kính")["tests"] == [1, 2, 5, 6], "chưa chốt giới hạn: bật sẵn phép kiểm 1, 2, 5, 6")
    s = Q("Đường kính", tests="1")
    xb, ucl, lcl, rb, rucl, sig = xr(DIA)
    t = s["trial"]
    check(s["chart"] == "xbar_r" and len(s["points"]) == 25 and s["skipped"] == 0 and s["limits"] == [] and t["subgroups"] == 25, "X̄-R: 25 nhóm con, chưa chốt giới hạn")
    check(near(t["center"], xb) and near(t["ucl"], ucl) and near(t["lcl"], lcl) and near(t["disp_center"], rb) and near(t["disp_ucl"], rucl) and near(t["disp_lcl"], 0) and near(t["sigma"], sig),
          f"giới hạn thử khớp cách tính độc lập: X̿ {xb:.4f}, UCL {ucl:.4f}, LCL {lcl:.4f}, R̄ {rb:.4f}")
    p22 = s["points"][22]
    check(p22["tests"] == [1] and p22["x"] > ucl and near(p22["disp"], max(DIA[22]) - min(DIA[22])), "lô 22 lệch tâm: vượt UCL, phép kiểm 1")
    out = [k for k in range(25) if abs(sum(DIA[k]) / 5 - xb) > (ucl - xb)]
    check([k for k, p in enumerate(s["points"]) if 1 in p["tests"]] == out, f"điểm vượt giới hạn đúng như tính độc lập ({out})")
    check(all(p["tests"] in ([], [1]) for p in s["points"]), "chỉ chọn phép kiểm 1: không đánh dấu phép khác")
    allv = [v for g in DIA for v in g]
    cap = s["capability"]
    check(near(cap["cp"], 1.0 / (6 * sig)) and near(cap["cpk"], min(50.5 - sum(allv) / 125, sum(allv) / 125 - 49.5) / (3 * sig)) and near(cap["pp"], 1.0 / (6 * sd(allv)))
          and cap["values"] == 125 and cap["out_of_spec"] == 1, f"Cp {cap['cp']:.3f}, Cpk {cap['cpk']:.3f}, Pp {cap['pp']:.3f}: khớp; 1 giá trị ngoài yêu cầu")
    check(Q("Đường kính", tests="1,2,3,4,5,6,7,8")["tests"] == [1, 2, 3, 4, 5, 6, 7, 8], "chọn đủ 8 phép kiểm")

    # ---- Chốt giới hạn
    FZ = lambda e=200, **kw: call("POST", "/qc/spc/limits", dict({"plan_id": pid, "criterion": "Đường kính", "item_id": None, "effective_from": DAY(20), "data_from": DAY(0), "data_to": DAY(19),
                                                                    "excluded": [], "tests": [1, 2, 5, 6], "note": "Quá trình ổn định 20 lô đầu"}, **kw), expect=e)
    FZ(400, note=" "); FZ(400, tests=[9]); FZ(400, excluded=["I999999"]); FZ(400, data_from=DAY(10), data_to=DAY(5)); FZ(400, excluded=[f"I{lots[22]}"])   # lô 22 ngoài khoảng 0–19
    a = FZ()["id"]
    FZ(409)
    xa = xr(DIA[:20])
    s = Q("Đường kính")
    check(s["tests"] == [1, 2, 5, 6], "không chọn phép kiểm: dùng bộ phép kiểm của lần chốt gần nhất")
    check(all(p["limit_id"] == (a if k >= 20 else None) for k, p in enumerate(s["points"])), "từ 21/11 dùng giới hạn đã chốt, trước đó dùng giới hạn thử")
    check(near(s["points"][24]["cl"], xa[0]) and near(s["points"][24]["ucl"], xa[1]) and near(s["points"][24]["ducl"], xa[4]) and s["trial"]["subgroups"] == 20 and near(s["trial"]["center"], xa[0]),
          "giới hạn chốt = tính từ 20 lô đầu")
    keep = [g for k, g in enumerate(DIA) if k != 22]
    b = FZ(effective_from=DAY(23), data_to=DAY(24), excluded=[f"I{lots[22]}"], note="Loại lô 22: nhà cung cấp đổi khuôn, đã khắc phục")["id"]
    s = Q("Đường kính")
    xbk = xr(keep)
    check([p["limit_id"] for p in s["points"]][19:] == [None, a, a, a, b, b] and near(s["points"][23]["cl"], xbk[0]) and near(s["points"][23]["ucl"], xbk[1]),
          "bộ thứ hai (loại lô 22) áp từ 24/11, giới hạn tính từ 24 lô còn lại")
    check(s["points"][22]["excluded_in"] == b and s["limits"][1]["subgroups"] == 24 and s["limits"][1]["excluded"] == [{"key": f"I{lots[22]}", "no": ins(lots[22])["inspection"]["insp_no"]}],
          "lô 22 ghi là bị loại khỏi bộ giới hạn thứ hai")
    call("DELETE", f"/qc/spc/limits/{b}")
    check([l["id"] for l in Q("Đường kính")["limits"]] == [a], "xoá bộ giới hạn")

    # ---- Điểm bất thường lúc ghi kết quả (284): chỉ xét nhóm con thuộc bộ giới hạn đã chốt (bộ a từ 21/11, phép kiểm 1, 2, 5, 6)
    sg = lambda k, **kw: res(lots[k], k, kw.get("dia", DIA[k]), THK[k], DEF[k]) or {}
    r = sg(22)
    check([(x["criterion"], x["tests"]) for x in r["spc_signals"]] == [("Đường kính", [1])] and "ngoài giới hạn kiểm soát" in r["spc_signals"][0]["message"], "ghi lại lô 22: báo điểm bất thường đường kính, phép kiểm 1")
    check(sg(21)["spc_signals"] == [] and sg(5)["spc_signals"] == [], "lô 21 trong giới hạn, lô 5 chưa có bộ giới hạn chốt: không báo")
    check(sql(f"select count(*) from qc_spc_signals where company_id = {cid}") == "1", "một điểm bất thường đang mở")
    check(sg(22, dia=DIA[21])["spc_signals"] == [] and sql(f"select count(*) from qc_spc_signals where company_id = {cid}") == "0", "sửa số đo về bình thường: điểm bất thường tự xoá")
    sg(22)
    todo = [t for t in call("GET", "/todo")["items"] if t["key"] == "spc-open"]
    check(len(todo) == 1 and todo[0]["count"] == 1 and todo[0]["route"] == "inventory/spc", "việc cần làm: 1 điểm bất thường chưa xử lý")
    sl = call("GET", "/qc/spc/signals?status=open")["rows"]
    no22 = ins(lots[22])["inspection"]["insp_no"]
    check(len(sl) == 1 and sl[0]["doc_no"] == no22 and sl[0]["tests"] == [1] and sl[0]["chart"] == "xbar_r", "danh sách điểm bất thường: phiếu lô 22")
    sid = sl[0]["id"]
    NCR = lambda insp: call("POST", "/qc/ncrs", {"source": "receipt", "title": "Đường kính lệch tâm", "item_id": it, "quantity": None, "production_order_id": None, "operation_id": None, "qc_check_id": None,
        "partner_id": ncc, "treatment": None, "date": D0, "description": None, "severity": "major", "lot_no": None, "reason_id": None, "qc_inspection_id": insp, "crm_case_id": None,
        "rework_order_id": None, "treatment_note": None, "root_cause": None, "no_action_reason": None, "owner_id": None})["id"]
    n22, n21 = NCR(lots[22]), NCR(lots[21])
    check([x["id"] for x in call("GET", f"/qc/spc/signals/{sid}/ncrs")] == [n22], "phiếu không phù hợp gắn được: chỉ phiếu lập từ lô 22")
    SG = lambda e=200, **kw: call("PUT", f"/qc/spc/signals/{sid}", dict({"cause_group": "machine", "cause": "Nhà cung cấp đổi khuôn", "action": "Yêu cầu hiệu chỉnh khuôn, kiểm 100% lô kế tiếp", "ncr_id": None, "close": True}, **kw), e)
    SG(400, cause=" "); SG(400, cause_group="x"); SG(400, ncr_id=n21)
    SG(close=False, cause_group=None, action=None)
    check(sql(f"select status || ':' || cause from qc_spc_signals where id = {sid}") == "open:Nhà cung cấp đổi khuôn", "ghi nguyên nhân, chưa đóng")
    SG(ncr_id=n22)
    check(sql(f"select status || ':' || cause_group || ':' || ncr_id from qc_spc_signals where id = {sid}") == f"closed:machine:{n22}", "đóng: nhóm máy móc, gắn phiếu không phù hợp")
    pt = Q("Đường kính")["points"][22]["signal"]
    check(pt["status"] == "closed" and pt["cause_group_name"] == "Máy móc, thiết bị" and pt["ncr_no"], "biểu đồ: điểm lô 22 ghi đã xử lý, nguyên nhân, phiếu không phù hợp")
    check(not [t for t in call("GET", "/todo")["items"] if t["key"] == "spc-open"], "hết việc cần làm khi đã đóng")
    sg(22)
    check(sql(f"select status || ':' || cause_group from qc_spc_signals where id = {sid}") == "closed:machine", "ghi lại kết quả vẫn vi phạm: giữ tình trạng đã đóng")
    c3 = FZ(effective_from=DAY(24), note="Thử bộ tạm")["id"]
    r = sg(24)
    check([x["criterion"] for x in r["spc_signals"]] == ["Đường kính"] and sql(f"select limit_id from qc_spc_signals where inspection_id = {lots[24]}") == str(c3), "lô 24 theo bộ tạm từ 25/11: báo điểm bất thường")
    call("DELETE", f"/qc/spc/limits/{c3}")
    check(sql(f"select count(*) from qc_spc_signals where inspection_id = {lots[24]}") == "0" and sql(f"select status from qc_spc_signals where id = {sid}") == "closed",
          "xoá bộ giới hạn: điểm đang mở của bộ đó bị xoá, điểm đã đóng giữ lại")

    # ---- I-MR: độ dày
    s = Q("Độ dày", tests="1")
    mr = [abs(THK[k] - THK[k - 1]) for k in range(1, 25)]; mrb = sum(mr) / 24; m = sum(THK) / 25
    t = s["trial"]
    check(s["chart"] == "i_mr" and near(t["center"], m) and near(t["ucl"], m + 3 * mrb / 1.128) and near(t["disp_center"], mrb) and near(t["disp_ucl"], 3.267 * mrb),
          f"I-MR: X̄ {m:.4f}, MR̄ {mrb:.4f}, UCL = X̄ + 3·MR̄/1,128, MR UCL = 3,267·MR̄")
    check(s["points"][0]["disp"] is None and near(s["points"][5]["disp"], mr[4]), "độ rộng di động từ điểm thứ hai")

    # ---- Biểu đồ p (lô kiểm theo AQL)
    s = Q("", tests="1")
    n_ = [float(p["sample"]) for p in s["points"]]
    pbar = sum(DEF) / sum(n_)
    check(s["chart"] == "p" and len(s["points"]) == 25 and near(s["trial"]["center"], pbar) and all(near(p["x"], DEF[k] / n_[k]) for k, p in enumerate(s["points"])), f"p̄ = {pbar:.4f}, p từng lô = số không phù hợp / cỡ mẫu")
    k0 = 3
    check(near(s["points"][k0]["ucl"], min(1, pbar + 3 * math.sqrt(pbar * (1 - pbar) / n_[k0]))) and near(s["points"][k0]["lcl"], 0), "UCL theo cỡ mẫu từng lô, LCL âm lấy 0")

    # ---- Bộ lọc
    check(len(Q("Đường kính", **{"from": DAY(10), "to": DAY(14)})["points"]) == 5 and len(Q("Đường kính", source="op")["points"]) == 0
          and len(Q("Đường kính", partnerId=ncc)["points"]) == 25 and len(Q("Đường kính", partnerId=kh)["points"]) == 0, "lọc theo ngày, nguồn, nhà cung cấp")
    call("GET", f"/qc/spc?planId={pid}&criterion={urllib.parse.quote('Không có')}", expect=400)
    call("GET", "/qc/spc?planId=999999", expect=404)

    # ---- Phiếu kiểm trước khi giao: cũng ghi n giá trị
    kg = PLAN([CR("Đường kính", "measure", 3, 49.5, 50.5, "mm")], code="KGH", usage="delivery", aql=None)["id"]
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": D0, "posting_date": D0, "partner_id": kh, "description": "Giao ống", "header_account": "131",
        "attachments_count": 0, "post": False, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": it, "warehouse_id": wh, "quantity": 10, "unit_price": 70000, "vat_rate": 10}]})
    c = call("GET", "/qc/checks?status=pending")[0]["id"]
    CK = lambda vals, e=200: call("PUT", f"/qc/checks/{c}/results", {"sample_qty": 3, "inspector": "KCS", "inspected_date": D0, "result_note": None,
                                                                     "results": [{"seq": 1, "measured": None, "passed": None, "note": None, "values": vals}]}, e)
    CK([50, 50.1], 400)
    CK([50.01, 49.98, 50.04])
    r = call("GET", f"/qc/checks/{c}")["results"][0]
    check([float(v) for v in r["values"]] == [50.01, 49.98, 50.04] and near(r["measured"], 50.01) and r["passed"] is True, "phiếu kiểm giao hàng: 3 giá trị, trung bình 50,01, đạt")
    s = call("GET", f"/qc/spc?planId={kg}&criterion={urllib.parse.quote('Đường kính')}")
    check(len(s["points"]) == 1 and s["points"][0]["source"] == "delivery" and s["points"][0]["partner_code"] == "KH" and s["trial"] is None, "biểu đồ của kế hoạch giao hàng: 1 nhóm con, chưa đủ để tính giới hạn")
    call("POST", "/qc/spc/limits", {"plan_id": kg, "criterion": "Đường kính", "item_id": None, "effective_from": D0, "data_from": D0, "data_to": D0, "excluded": [], "tests": [1], "note": "Thử"}, expect=400)
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        sg(24)   # điểm bất thường chưa xử lý cho màn hình
        save(); print(f"UI cid={cid}|KONG|{ins(lots[24])['inspection']['insp_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from qc_level_events where company_id = {cid}; delete from ncrs where company_id = {cid}; delete from qc_spc_signals where company_id = {cid}; delete from qc_spc_limits where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; "
              for t in ("qc_checks", "qc_inspections", "vouchers", "qc_plans", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T337'") == "0" and os.path.exists(SP):
        os.remove(SP)
