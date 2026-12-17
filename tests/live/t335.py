import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (281 — kiểm theo lô lấy mẫu TCVN 7790-1 / ISO 2859-1): kế hoạch kiểm khai AQL, mức kiểm; phiếu kiểm khi nhập áp chữ mã, cỡ mẫu, Ac/Re theo cỡ lô và mức độ kiểm;
# số đơn vị không phù hợp; quy tắc chuyển đổi thường → ngặt → ngừng → cho kiểm lại → thường → (điểm chuyển đổi) → kiểm giảm cần người có thẩm quyền; kiểm 100% khi cỡ mẫu ≥ cỡ lô.
# Chạy: python tests/live/t335.py run | clean. Đơn vị T335.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state335.json")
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
D0 = datetime.date.today().isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T335", "name": "Đơn vị thử lấy mẫu AQL", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    it = call("POST", "/items", {"code": "OC", "name": "Ốc vít", "unit": "Cái", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average", "qc_required": True})["id"]
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp ốc", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    ck = {"name": "Ren đúng bước", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": "Dưỡng ren"}
    PLAN = lambda aql, level="II", e=200, pid=None: call("PUT" if pid else "POST", f"/qc/plans/{pid}" if pid else "/qc/plans", {"code": "KOC", "name": "Kiểm ốc", "item_id": it, "group_id": None, "sampling": None,
        "note": None, "is_active": True, "criteria": [ck], "usage": "receipt", "aql": aql, "inspection_level": level, "switching": True}, expect=e)
    PLAN(0.7, e=400); PLAN(1.0, "IV", e=400)
    pid = PLAN(1.0)["id"]; p = call("GET", f"/qc/plans/{pid}")["plan"]; check((float(p["aql"]), p["inspection_level"], p["switching"]) == (1.0, "II", True), "kế hoạch kiểm: AQL 1,0, mức kiểm II")

    n_ = [0]
    def lot(qty=2000):
        n_[0] += 1
        v = call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": D0, "posting_date": D0, "partner_id": ncc, "partner_name": None, "partner_address": None, "contact_person": None,
            "description": f"Lô {n_[0]}", "header_account": "331", "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
            "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": it, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "vat_rate": None, "discount_rate": None, "discount_amount": None,
            "account": None, "job_id": None, "quantity": qty, "unit_price": 1000, "order_line_id": None, "source_line_id": None, "serials": None}]})["id"]
        return int(sql(f"select id from qc_inspections where voucher_id = {v}"))
    def ins(i): return call("GET", f"/qc/inspections/{i}")["inspection"]
    def res(i, defectives, e=200, sample=None):
        return call("PUT", f"/qc/inspections/{i}/results", {"sample_qty": sample if sample is not None else ins(i)["sample_qty"], "inspector": "Kiểm viên", "inspected_date": D0, "result_note": None,
                                                           "results": [{"seq": 1, "measured": None, "passed": True, "note": None}], "defectives": defectives}, e)
    def dec(i, ok, e=200):
        q = float(ins(i)["quantity"])
        return call("POST", f"/qc/inspections/{i}/decide", {"accepted_qty": q if ok else 0, "rejected_qty": 0 if ok else q, "decided_date": D0, "reject_reason": None if ok else "Lô không đạt AQL", "rejected_serials": None}, e)
    def run(defectives, ok=None):
        i = lot(); res(i, defectives); dec(i, defectives <= ins(i)["ac"] if ok is None else ok); return i
    def level(): return [x for x in call("GET", "/qc/levels") if x["item_id"] == it][0]

    # ---- Phương án lấy mẫu theo cỡ lô: 2.000 cái, mức II → chữ mã K, cỡ mẫu 125, AQL 1,0 thường → Ac 3, Re 4
    i1 = lot(); q = ins(i1)
    check((q["sample_letter"], float(q["sample_qty"]), q["ac"], q["re"], q["severity"], q["full_inspection"]) == ("K", 125, 3, 4, "normal", False), "lô 2.000: chữ mã K, cỡ mẫu 125, Ac 3 / Re 4, kiểm thường")
    res(i1, 200, 400); dec(i1, True, 400)
    res(i1, 2); dec(i1, True)
    i5 = lot(5); check(ins(i5)["full_inspection"] and float(ins(i5)["sample_qty"]) == 5, "lô 5 cái: cỡ mẫu ≥ cỡ lô → kiểm 100%")
    res(i5, None); dec(i5, True)

    # ---- 2 trong 5 lô không đạt → kiểm ngặt (K, AQL 1,0 ngặt → Ac 2 / Re 3)
    run(5); run(1); run(4)
    lv = level(); check(lv["severity"] == "tightened", "2 trong 5 lô liên tiếp không đạt: chuyển kiểm ngặt")
    i = lot(); check((ins(i)["severity"], ins(i)["ac"], ins(i)["re"]) == ("tightened", 2, 3), "phiếu sau kiểm ngặt: Ac 2 / Re 3")
    res(i, 3); dec(i, False)
    for d in (3, 5, 6, 9): run(d)
    lv = level(); check(lv["discontinued"] and lv["tightened_rejected"] == 5, "cộng dồn 5 lô không đạt khi kiểm ngặt: ngừng kiểm")
    i = lot(); res(i, 0); dec(i, True, 409)
    call("POST", "/qc/levels/decision", {"plan_id": pid, "item_id": it, "partner_id": ncc, "kind": "resume", "reason": ""}, 400)
    call("POST", "/qc/levels/decision", {"plan_id": pid, "item_id": it, "partner_id": ncc, "kind": "reduced", "reason": "Thử"}, 400)
    call("POST", "/qc/levels/decision", {"plan_id": pid, "item_id": it, "partner_id": ncc, "kind": "resume", "reason": "Nhà cung cấp đã thay dao cán ren"})
    check(level()["severity"] == "tightened" and not level()["discontinued"], "cho kiểm lại: bắt đầu bằng kiểm ngặt")
    dec(i, True)

    # ---- 5 lô liên tiếp đạt khi kiểm ngặt → kiểm thường
    for _ in range(4): run(0)
    lv = level(); check((lv["severity"], lv["switching_score"]) == ("normal", 0), "5 lô liên tiếp đạt khi kiểm ngặt: về kiểm thường, điểm chuyển đổi 0")

    # ---- Điểm chuyển đổi: Ac 3 (≥ 2) nên mỗi lô +3 khi vẫn đạt với AQL chặt hơn một bậc (0,65 → Ac 2)
    run(3)
    check(level()["switching_score"] == 0, "lô đạt với Ac 3 nhưng không đạt ở AQL 0,65 (3 > 2): điểm về 0")
    for _ in range(10): run(2)
    lv = level(); check((lv["switching_score"], lv["eligible_reduced"]) == (30, True), "10 lô vẫn đạt ở AQL 0,65: điểm 30, đủ điều kiện kiểm giảm")
    check(lot() and ins(int(sql(f"select max(id) from qc_inspections where company_id = {cid}")))["severity"] == "normal", "đủ điểm nhưng chưa có quyết định: vẫn kiểm thường")
    i = int(sql(f"select max(id) from qc_inspections where company_id = {cid}")); res(i, 0); dec(i, True)
    call("POST", "/qc/levels/decision", {"plan_id": pid, "item_id": it, "partner_id": ncc, "kind": "reduced", "reason": "Sản xuất ổn định 3 tháng"})
    i = lot(); check((ins(i)["severity"], float(ins(i)["sample_qty"]), ins(i)["ac"], ins(i)["re"]) == ("reduced", 50, 2, 3), "người có thẩm quyền cho kiểm giảm: cỡ mẫu 50, Ac 2 / Re 3")
    res(i, 3); dec(i, False)
    check(level()["severity"] == "normal", "một lô không đạt khi kiểm giảm: về kiểm thường")
    check(sql(f"select count(*) from qc_level_events where company_id = {cid}") == "2" and "Mức độ kiểm" in sql(f"select string_agg(detail, '|') from audit_log where company_id = {cid}"), "quyết định có căn cứ, ghi nhật ký")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        i = lot(); save(); print(f"UI cid={cid}|{ins(i)['insp_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from qc_level_events where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; " for t in ("qc_dispositions", "qc_inspections", "vouchers", "qc_plans", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T335'") == "0" and os.path.exists(SP):
        os.remove(SP)
