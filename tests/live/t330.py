import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (272 — chất lượng trong sản xuất): lý do hỏng, cần làm lại, kiểm tại công đoạn chặn công đoạn sau, phiếu không phù hợp, lệnh làm lại, tỷ lệ hỏng, chi phí làm lại,
# kiểm trước khi giao (hoá đơn kiêm xuất kho, nhận gia công), đưa hàng không đạt vào lệnh làm lại.
# Chạy: python tests/live/t330.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-340-shot.js). Đơn vị T330. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state330.json")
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
    print(f"{'OK ' if code == expect else 'BAD'} {method} {path} -> {code} {txt[:300] if code != expect or code >= 400 else ''}")
    if code != expect:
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

if step == "run":
    cid = call("POST", "/companies", {"code": "T330", "name": "Đơn vị thử chất lượng sản xuất", "tax_code": None, "address": "1 Đường Thử", "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Cái", **k: call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    ghe, go, son, ban = I("GHE", "Ghế gỗ", "finished"), I("GO", "Gỗ xẻ", "material", "Thanh"), I("SON", "Sơn phủ", "material", "Lít"), I("BAN", "Bàn gỗ", "finished", qc_delivery=True)
    P = lambda c, n, **k: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": True, "is_supplier": False, "is_employee": False, "is_active": True, **k})["id"]
    kh, khk = P("KH", "Khách thường"), P("KHK", "Khách đòi kiểm", qc_delivery=True)
    check(call("GET", "/partners")[1]["qc_delivery"] is True or call("GET", "/partners")[0]["qc_delivery"] is True, "khách hàng có ô Kiểm trước khi giao")
    for it, q, v in ((go, 1000, 10000000), (son, 100, 5000000), (ban, 50, 25000000)): sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {it}, {k1}, {q}, {v})")
    call("PUT", f"/boms/{ghe}", {"lines": [{"material_id": go, "quantity": 4, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1})
    WC = lambda c, n: call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 50000, "machine_rate": 20000, "overhead_rate": 10000,
                                                    "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, rap, hoan = WC("CAT", "Tổ cắt"), WC("RAP", "Tổ ráp"), WC("HT", "Tổ hoàn thiện")

    # ---- Danh mục lý do, kế hoạch kiểm
    R = lambda c, n, rep, e=200, **k: (call("POST", "/production-ops/defects/reasons", {"code": c, "name": n, "repairable": rep, "note": None, "is_active": True, **k}, expect=e) or {}).get("id")
    nut, lech = R("NUT", "Nứt gỗ", False), R("LECH", "Lệch mộng", True); R("NUT", "Trùng", False, 409); R("", "x", False, 400)
    PL = lambda code, usage, e=200, item=None, **k: (call("POST", "/qc/plans", {"code": code, "name": "Kế hoạch " + code, "item_id": item, "group_id": None, "sampling": "10%", "note": None, "is_active": True, "usage": usage,
                                                                               "criteria": [{"name": "Kích thước", "kind": "measure", "unit": "mm", "min_value": 99, "max_value": 101, "method": None}, {"name": "Bề mặt", "kind": "check", "unit": None, "min_value": None, "max_value": None, "method": None}], **k}, expect=e) or {}).get("id")
    kcd, kgh = PL("KCD", "operation"), PL("KGH", "delivery", item=ban); PL("X1", "receipt", 400); PL("X2", "abc", 400); PL("X3", "delivery", 400, item=ban); PL("KN", "receipt", item=ban)
    check({p["code"]: p["usage"] for p in call("GET", "/qc/plans")} == {"KCD": "operation", "KGH": "delivery", "KN": "receipt"}, "cùng mặt hàng có riêng kế hoạch khi nhập và trước khi giao")
    OPS = lambda q2=False, q3=False, plan=None: {"operations": [{"seq": s, "name": n, "work_center_id": w, "setup_hours": 0, "run_hours": 0.1, "crew": 2, "machines": 1, "move_days": 0, "note": None, "alternatives": [], "qc_required": qc, "qc_plan_id": plan if qc else None}
                                                             for s, n, w, qc in ((10, "Cắt", cat, False), (20, "Ráp", rap, q2), (30, "Hoàn thiện", hoan, q3))]}
    call("PUT", f"/routings/{ghe}", OPS(True, True, kcd), expect=400); call("PUT", f"/routings/{ghe}", OPS(True, False, kgh), expect=400); call("PUT", f"/routings/{ghe}", OPS(True, False, kcd))
    check([o["qc_required"] for o in call("GET", f"/routings/{ghe}")] == [False, True, False], "công đoạn Ráp phải kiểm, công đoạn cuối thì không cho đặt")

    # ---- Lệnh, báo cáo công đoạn có lý do hỏng
    MO = lambda q, **k: call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": q, "note": None}], **k})["id"]
    m1 = MO(100); G = lambda o: call("GET", f"/production-orders/{o}"); ops = {o["seq"]: o for o in G(m1)["operations"]}; check(ops[20]["qc_required"] and ops[20]["qc_plan_id"] == kcd, "lệnh chụp công đoạn phải kiểm")
    RP = lambda seq, good, scrap=0, rework=0, defects=(), e=200, o=None, **k: call("POST", f"/production-ops/{({x['seq']: x for x in G(o)['operations']} if o else ops)[seq]['id']}/reports", {"date": D(0), "good": good, "scrap": scrap, "rework": rework, "machine_hours": None,
                                                                                    "labor_hours": None, "worker": "Tổ A", "note": None, "defects": [{"kind": a, "reason_id": b, "quantity": c} for a, b, c in defects], **k}, expect=e)
    S = lambda o=None: {x["seq"]: x for x in G(o or m1)["operations"]}
    RP(10, 95, 2, 3, [("scrap", nut, 3)], 400); RP(10, 95, 2, 3, [("rework", nut, 1)], 400); RP(10, 95, 2, 3, [("xxx", nut, 1)], 400); RP(10, 95, -1, e=400)
    RP(10, 95, 2, 3, [("scrap", nut, 2), ("rework", lech, 3)]); s = S(); check((N(s[10]["good"]), N(s[10]["scrap"]), N(s[10]["pending_rework"]), N(s[20]["available"])) == (95, 2, 3, 95), "cắt: đạt 95, hỏng 2, chờ làm lại 3")
    check("Nứt gỗ 2" in G(m1)["operation_reports"][0]["defects"] and "Lệch mộng 3 (làm lại)" in G(m1)["operation_reports"][0]["defects"], "báo cáo ghi lý do từng phần")
    call("PUT", "/production-ops/defects/settings", {"reason_required": True}); RP(10, 0, 1, e=400); call("PUT", "/production-ops/defects/settings", {"reason_required": False})
    call("DELETE", f"/production-ops/defects/reasons/{nut}", expect=409); call("PUT", f"/production-ops/defects/reasons/{lech}", {"code": "LECH", "name": "Lệch mộng", "repairable": False, "note": None, "is_active": True}, expect=409)

    # ---- Làm lại ngay trong lệnh
    RP(10, 4, is_rework=True, e=400); RP(10, 2, 1, is_rework=True, rework=1, e=400); RP(10, 1, hours=[{"operation_id": ops[10]["id"], "machine_hours": 1, "labor_hours": None}], e=400)
    RP(10, 2, 1, defects=[("scrap", nut, 1)], is_rework=True, machine_hours=0.5, labor_hours=1); s = S(); check((N(s[10]["good"]), N(s[10]["scrap"]), N(s[10]["pending_rework"])) == (97, 3, 0), "làm lại 3: đạt 2, hỏng 1, không còn chờ")

    # ---- Kiểm tại công đoạn
    r20 = RP(20, 60, 0, 5, [("rework", lech, 5)])["id"]; q = call("GET", "/qc/checks?status=pending"); check([(c["operation_name"], N(c["quantity"]), c["criteria_count"], c["plan_code"]) for c in q] == [("Ráp", 60, 2, "KCD")], "báo cáo Ráp 60: tự có phiếu chờ kiểm theo kế hoạch")
    c1 = q[0]["id"]; RP(30, 1, e=400); check(N(S()[30]["available"]) == 0, "chưa kiểm: hoàn thiện chưa có gì để làm"); check("qc-op" in json.dumps(call("GET", "/todo")), "nhắc ở Việc cần làm")
    DEC = lambda c, a, sc=0, rw=0, rj=0, reason=None, defects=(), e=200, d=0: call("POST", f"/qc/checks/{c}/decide", {"accepted": a, "scrap": sc, "rework": rw, "rejected": rj, "decided_date": D(d), "reason": reason, "defects": [{"kind": x, "reason_id": y, "quantity": z} for x, y, z in defects]}, expect=e)
    DEC(c1, 60, e=400)
    call("PUT", f"/qc/checks/{c1}/results", {"sample_qty": 6, "inspector": "KCS 1", "inspected_date": D(0), "result_note": None, "results": [{"seq": 1, "measured": 100.5, "passed": None, "note": None}, {"seq": 2, "measured": None, "passed": True, "note": None}]})
    check([x["passed"] for x in call("GET", f"/qc/checks/{c1}")["results"]] == [True, True], "chỉ tiêu đo 100,5 trong khoảng 99 – 101: tự xét đạt")
    DEC(c1, 50, 4, 5, e=400); DEC(c1, 50, 4, 6, e=400); DEC(c1, 50, 4, 6, reason="Mộng lỏng", defects=[("scrap", lech, 5)], e=400); DEC(c1, 50, 4, 6, reason="Mộng lỏng", defects=[("scrap", nut, 4), ("rework", lech, 6)])
    s = S(); check((N(s[20]["good"]), N(s[20]["scrap"]), N(s[20]["pending_rework"]), N(s[30]["available"])) == (50, 4, 11, 50), "kết luận đạt 50, hỏng 4, làm lại 6: công đoạn Ráp còn đạt 50, hỏng 4, chờ làm lại 11; hoàn thiện làm được 50")
    RP(30, 48, 3, e=400); RP(30, 48, 2)
    call("POST", f"/qc/checks/{c1}/undecide", expect=400); call("DELETE", f"/production-ops/reports/{r20}", expect=409); adj = [r for r in G(m1)["operation_reports"] if r["qc_check_id"]][0]; check((N(adj["good_qty"]), N(adj["scrap_qty"]), N(adj["rework_qty"])) == (-10, 4, 6), "có dòng điều chỉnh do kiểm"); call("DELETE", f"/production-ops/reports/{adj['id']}", expect=409)
    rw = RP(20, 11, is_rework=True, machine_hours=1, labor_hours=2, hours=[{"operation_id": ops[10]["id"], "machine_hours": 0.5, "labor_hours": 1}])["id"]; kid = [r for r in G(m1)["operation_reports"] if r["parent_id"] == rw]; check(len(kid) == 1 and kid[0]["seq"] == 10 and N(kid[0]["labor_hours"]) == 1, "làm lại quay về công đoạn Cắt: giờ ghi ở đúng tổ Cắt")
    call("DELETE", f"/production-ops/reports/{kid[0]['id']}", expect=409); q = call("GET", "/qc/checks?status=pending"); check([N(c["quantity"]) for c in q] == [11] and N(S()[30]["available"]) == 0, "hàng làm lại cũng phải kiểm lại trước khi đi tiếp")
    DEC(q[0]["id"], 11, e=400); call("PUT", f"/qc/checks/{q[0]['id']}/results", {"sample_qty": None, "inspector": None, "inspected_date": None, "result_note": None, "results": [{"seq": 1, "measured": 100, "passed": None, "note": None}, {"seq": 2, "measured": None, "passed": True, "note": None}]}); DEC(q[0]["id"], 11); check(N(S()[30]["available"]) == 11, "kiểm đạt 11: hoàn thiện làm tiếp được 11")
    call("DELETE", f"/production-ops/reports/{rw}", expect=409)

    # ---- Tắt, bật kiểm trên lệnh
    o2 = MO(10); E = lambda o, on: [{"id": x["id"], "line_id": x["line_id"], "seq": x["seq"], "name": x["name"], "work_center_id": x["work_center_id"], "setup_hours": N(x["setup_hours"]), "run_hours": N(x["run_hours"]), "crew": N(x["crew"]), "machines": x["machines"], "move_days": x["move_days"], "note": None,
                                                             "qc_required": on and x["seq"] == 20, "qc_plan_id": None} for x in G(o)["operations"]]
    call("PUT", f"/production-ops/orders/{o2}", {"operations": E(o2, False)}); RP(10, 10, o=o2); RP(20, 6, o=o2); check(call("GET", "/qc/checks?status=pending") == [], "bỏ Phải kiểm trên lệnh: không lập phiếu kiểm"); call("PUT", f"/production-ops/orders/{o2}", {"operations": E(o2, True)})
    check([N(c["quantity"]) for c in call("GET", "/qc/checks?status=pending")] == [6], "bật lại: báo cáo đã có được đưa vào phiếu chờ kiểm"); call("PUT", f"/production-ops/orders/{o2}", {"operations": E(o2, False)}); check(call("GET", "/qc/checks?status=pending") == [], "tắt: phiếu chờ kiểm tự mất")

    # ---- Phiếu không phù hợp
    pf = call("GET", f"/qc/ncrs/prefill?checkId={c1}"); check((pf["source"], pf["item_id"], N(pf["quantity"]), pf["production_order_id"], pf["qc_check_id"]) == ("operation", ghe, 10, m1, c1), "lập phiếu từ phiếu kiểm: điền sẵn")
    NC = lambda nid=None, e=200, **k: (call("PUT" if nid else "POST", f"/qc/ncrs/{nid}" if nid else "/qc/ncrs", {**{z: pf.get(z) for z in ("source", "title", "item_id", "quantity", "production_order_id", "operation_id", "qc_check_id", "partner_id", "treatment")}, "date": D(0), "description": None, "severity": "major",
                                                                                                                "lot_no": None, "reason_id": lech, "qc_inspection_id": None, "crm_case_id": None, "rework_order_id": None, "treatment_note": None, "root_cause": None, "no_action_reason": None, "owner_id": None, **k}, expect=e) or {}).get("id")
    NC(e=400, title=""); NC(e=400, source="x"); NC(e=400, item_id=1); NC(e=400, date=D(1)); n1 = NC(); g = lambda: call("GET", f"/qc/ncrs/{n1}"); check(g()["ncr"]["ncr_no"] == f"KPH{TODAY:%y%m}-001" and g()["ncr"]["stage"] == "new", "phiếu mới")
    AC = lambda e=200, aid=None, **k: call("PUT" if aid else "POST", f"/qc/ncrs/{n1}/actions" + (f"/{aid}" if aid else ""), {"kind": "correct", "description": "Thay dao phay", "assignee": "Tổ cơ điện", "due_date": D(-1), "done_date": None, "result": None, **k}, expect=e)
    CL = lambda e=200: call("POST", f"/qc/ncrs/{n1}/close", {"date": D(0)}, expect=e); VE = lambda ok, e=200: call("POST", f"/qc/ncrs/{n1}/verify", {"date": D(0), "effective": ok, "note": "Đo 20 chi tiết"}, expect=e)
    CL(409); VE(True, 409); AC(400, kind="x"); AC(400, assignee=""); AC(); check(g()["ncr"]["stage"] == "acting" and "ncr-late" in json.dumps(call("GET", "/todo")), "có việc quá hạn: nhắc ở Việc cần làm"); a1 = g()["actions"][0]["id"]; AC(400, a1, done_date=D(0)); AC(200, a1, done_date=D(0), result="Đã thay")
    check(g()["ncr"]["stage"] == "verifying", "xong việc: chờ kiểm lại"); CL(409); VE(False); check(g()["ncr"]["stage"] == "acting", "kiểm lại chưa hiệu lực: phải thêm việc"); VE(True, 409); AC(description="Huấn luyện tổ ráp", kind="prevent", done_date=D(0), result="Đã học"); VE(True); check(g()["ncr"]["stage"] == "ready", "kiểm lại đạt")
    check("Ghi nguyên nhân" in g()["ncr"]["close_problem"], "chưa có nguyên nhân thì chưa đóng"); CL(409); NC(n1, root_cause="Dao phay mòn"); CL(); check(g()["ncr"]["stage"] == "closed", "đóng phiếu"); NC(n1, 409); call("POST", f"/qc/ncrs/{n1}/reopen"); CL()
    pdf = lambda path: urllib.request.urlopen(urllib.request.Request(B + path, headers=H)).read(); b = pdf(f"/qc/ncrs/{n1}/print.pdf"); check(b[:4] == b"%PDF", "in phiếu"); st["ncr"] = n1
    n2 = NC(no_action_reason="Lỗi đơn lẻ", root_cause="Va đập khi chuyển", treatment="scrap", severity="minor"); call("POST", f"/qc/ncrs/{n2}/close", {"date": D(0)}); check(call("GET", f"/qc/ncrs/{n2}")["ncr"]["status"] == "closed", "lỗi đơn lẻ: ghi lý do không cần khắc phục thì đóng được")
    case = call("POST", "/crm/cases", {"partner_id": kh, "subject": "Ghế lung lay", "priority": "normal", "channel": "phone", "description": "Khách báo 2 ghế lung lay"}); cs = case["id"]; pc = call("GET", f"/qc/ncrs/prefill?caseId={cs}"); check((pc["source"], pc["title"], pc["partner_id"]) == ("customer", "Ghế lung lay", kh), "lập phiếu từ khiếu nại của khách")
    n3 = NC(source="customer", title=pc["title"], crm_case_id=cs, partner_id=kh, qc_check_id=None, production_order_id=None, operation_id=None, treatment=None, quantity=2); check([x["ncr_no"] for x in call("GET", f"/qc/ncrs?caseId={cs}")] == [f"KPH{TODAY:%y%m}-003"], "tra được phiếu theo khiếu nại")

    # ---- Lệnh làm lại từ lệnh gốc
    call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Nhập ghế", "header_account": "154", "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": ghe, "warehouse_id": k1, "quantity": 48, "unit_price": 100000}]})
    RW = lambda e=200, **k: call("POST", "/production-orders/rework", {"of_order_id": m1, "item_id": ghe, "quantity": 2, "order_date": D(0), "due_date": D(5), "seqs": [20, 30], "materials": [{"item_id": son, "per_unit": 0.5}], "ncr_id": n3, **k}, expect=e)
    RW(400, quantity=0); RW(400, item_id=go); RW(400, seqs=[20, 99]); RW(400, materials=[{"item_id": ghe, "per_unit": 1}]); RW(400, item_id=ban); w = RW(); d = G(w["id"])
    check(d["is_rework"] and d["rework_of_id"] == m1 and [(o["seq"], o["qc_required"]) for o in d["operations"]] == [(20, True), (30, False)], "lệnh làm lại gắn lệnh gốc, chỉ hai công đoạn"); check(call("GET", f"/qc/ncrs/{n3}")["ncr"]["rework_order_code"] == w["code"], "phiếu không phù hợp ghi số lệnh làm lại")
    check(sql(f"select string_agg(i.code || ' ' || trim_scale(m.per_unit), ',' order by i.code) from production_order_materials m join items i on i.id = m.material_id where m.order_id = {w['id']}") == "GHE 1,SON 0.5", "vật tư là chính ghế lỗi và sơn thêm")
    r = call("POST", "/mrp/runs", {"date": D(0), "to": D(60), "bucket": "day"}); check(not [x for x in r["orders"] if x["item_code"] in ("GHE", "SON")], "hoạch định: ghế vào và ra lệnh làm lại bù nhau, không đề xuất làm thêm")
    call("PUT", f"/production-orders/{w['id']}", {"code": w["code"], "order_date": D(0), "due_date": D(5), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"id": d["lines"][0]["id"], "item_id": ban, "quantity": 2, "note": None}]}, expect=400)
    call("POST", "/trade-vouchers", {"voucher_type": "XK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Xuất làm lại", "header_account": "621", "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": w["id"],
                                     "lines": [{"item_id": ghe, "warehouse_id": k1, "quantity": 2}, {"item_id": son, "warehouse_id": k1, "quantity": 1}]})
    RP(20, 2, o=w["id"], machine_hours=1, labor_hours=2); qx = call("GET", "/qc/checks?status=pending")[0]["id"]; call("PUT", f"/qc/checks/{qx}/results", {"sample_qty": None, "inspector": None, "inspected_date": None, "result_note": None, "results": [{"seq": 1, "measured": 100, "passed": None, "note": None}, {"seq": 2, "measured": None, "passed": True, "note": None}]}); DEC(qx, 2); RP(30, 2, o=w["id"], machine_hours=0, labor_hours=1)
    rc = {x["order_code"]: x for x in call("GET", f"/production-ops/defects/rework?from={D(0)}&to={D(0)}")}; x = rc[w["code"]]; check((x["source_code"], N(x["good"]), N(x["hour_cost"]), N(x["material_cost"]), N(x["total"])) == (d["rework_of_code"], 2, 180000, 50000, 230000), "lệnh làm lại tốn 230.000: giờ 180.000 (3 công × 50.000 + 1 máy × 30.000), sơn 50.000")
    x = rc[G(m1)["code"]]; check((N(x["good"]), N(x["scrap"]), N(x["labor_hours"]), N(x["machine_hours"]), N(x["hour_cost"])) == (13, 1, 4, 2, 260000), "làm lại trong lệnh gốc: đạt 13, hỏng 1, 4 giờ công, 2 giờ máy, 260.000")

    # ---- Báo cáo tỷ lệ hỏng
    RE = lambda by, **k: call("GET", f"/production-ops/defects/report?from={D(0)}&to={D(0)}&by={by}" + "".join(f"&{a}={b}" for a, b in k.items()))
    z = {x["name"]: x for x in RE("operation", itemId=ghe)["rows"]}; check((N(z["Cắt"]["done"]), N(z["Cắt"]["scrap"]), N(z["Cắt"]["rework"])) == (110, 3, 3) and N(z["Ráp"]["done"]) == 73 and (N(z["Ráp"]["scrap"]), N(z["Ráp"]["rework"])) == (4, 11) and z["Ráp"]["scrap_rate"] == 5.48, "theo công đoạn: cắt 3 / 110, ráp hỏng 4, làm lại 11 trên 73")
    z = {x["name"]: x for x in RE("reason")["rows"]}; check((N(z["Nứt gỗ"]["scrap"]), N(z["Lệch mộng"]["rework"]), N(z["Chưa ghi lý do"]["scrap"])) == (7, 14, 2), "theo lý do: nứt gỗ 7, lệch mộng 14 làm lại, 2 chưa ghi lý do")
    for by in ("center", "asset", "item", "month", "worker", "order"): check(N(sum(N(x["scrap"]) for x in RE(by)["rows"])) == 9, f"gộp theo {by}: tổng hỏng vẫn là 9")
    call("GET", f"/production-ops/defects/report?from={D(0)}&to={D(0)}&by=zzz", expect=400)

    # ---- Kiểm trước khi giao
    HD = lambda item, q, kh_, post, e=200, vid=None, vt="HD", **k: (call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", {"voucher_type": vt, "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "partner_id": kh_, "description": "Giao hàng",
                                                                                                                "header_account": "131" if vt == "HD" else "632", "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": item, "warehouse_id": k1, "quantity": q, "unit_price": 900000, "vat_rate": 8}], **k}, expect=e) or {}).get("id")
    PD = lambda: [(c["kind"], c["item_code"], N(c["quantity"])) for c in call("GET", "/qc/checks?status=pending")]
    v0 = HD(ghe, 5, kh, True); check(v0 and PD() == [], "khách thường, ghế không đòi kiểm: ghi sổ ngay"); HD(ban, 10, kh, True, 400); HD(ghe, 3, khk, True, 400)
    v1 = HD(ban, 10, kh, False); check(PD() == [("delivery", "BAN", 10)], "bàn phải kiểm: lưu nháp có phiếu chờ kiểm"); HD(ban, 12, kh, False, vid=v1); check(PD() == [("delivery", "BAN", 12)], "sửa số lượng: phiếu chờ kiểm đổi theo"); call("POST", f"/trade-vouchers/{v1}/post", expect=400); HD(ban, 10, kh, False, vid=v1)
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)
    c = call("GET", "/qc/checks?status=pending")[0]; check(c["plan_code"] == "KGH" and c["criteria_count"] == 2 and c["partner_code"] == "KH", "phiếu kiểm lấy kế hoạch trước khi giao")
    FILL = lambda i: call("PUT", f"/qc/checks/{i}/results", {"sample_qty": 2, "inspector": "KCS 2", "inspected_date": D(0), "result_note": None, "results": [{"seq": 1, "measured": 100, "passed": None, "note": None}, {"seq": 2, "measured": None, "passed": True, "note": None}]})
    FILL(c["id"]); DEC(c["id"], 8, rj=2, e=400); DEC(c["id"], 8, rj=2, reason="Xước mặt bàn"); call("POST", f"/trade-vouchers/{v1}/post", expect=400); call("POST", f"/qc/checks/{c1}/recheck", expect=400); rc2 = call("POST", f"/qc/checks/{c['id']}/recheck")["id"]; call("POST", f"/qc/checks/{c['id']}/recheck", expect=409); call("POST", f"/qc/checks/{c['id']}/undecide", expect=409)
    call("DELETE", f"/qc/checks/{rc2}"); rc2 = call("POST", f"/qc/checks/{c['id']}/recheck")["id"]; FILL(rc2); DEC(rc2, 2); call("POST", f"/trade-vouchers/{v1}/post"); check(sql(f"select status from vouchers where id = {v1}") == "posted", "kiểm lại 2 cái đạt: đủ 10, ghi sổ được"); call("POST", f"/qc/checks/{rc2}/undecide", expect=409)
    v2 = HD(ghe, 3, khk, False); c = call("GET", "/qc/checks?status=pending")[0]; check(c["item_code"] == "GHE" and c["plan_code"] is None, "khách đòi kiểm: mọi mặt hàng đều phải kiểm"); DEC(c["id"], 2, rj=1, reason="Nứt"); HD(ghe, 2, khk, True, vid=v2); check(sql(f"select status from vouchers where id = {v2}") == "posted", "giảm còn 2 cái đạt: giao được")
    v3 = HD(ban, 1, kh, False); call("DELETE", f"/trade-vouchers/{v3}"); check(PD() == [], "xoá phiếu giao: phiếu chờ kiểm tự mất")

    # ---- Nhận gia công cho khách đòi kiểm
    call("PUT", "/toll-orders/settings", {"enabled": True}); cong = I("CONG", "Tiền công", "service", "Lần"); t = call("POST", "/toll-orders", {"order_no": None, "order_date": D(0), "due_date": None, "material_date": None, "partner_id": khk, "contract_no": None, "currency": "VND", "warehouse_id": k1, "fee_item_id": cong, "scrap_rule": "return", "description": None,
                                                                                                                      "lines": [{"item_id": ghe, "quantity": 10, "price": 50000, "vat_rate": 8, "note": None, "materials": []}]})["id"]
    tp = call("POST", f"/toll-orders/{t}/production-orders", {"order_date": D(0), "due_date": None, "warehouse_id": None, "lines": [{"item_id": ghe, "quantity": 10}]})["id"]; call("PUT", f"/production-ops/orders/{tp}", {"operations": E(tp, False)}); RP(10, 10, o=tp); RP(20, 10, o=tp); RP(30, 10, o=tp)
    check(PD() == [("delivery", "GHE", 10)], "gia công cho khách đòi kiểm: làm xong có phiếu chờ kiểm"); DL = lambda q, e=200: call("POST", f"/toll-orders/{t}/docs", {"kind": "deliver", "date": D(0), "lines": [{"item_id": ghe, "quantity": q}]}, expect=e); DL(5, 400); DEC(call("GET", "/qc/checks?status=pending")[0]["id"], 10); DL(10)
    call("POST", "/production-orders/rework", {"of_order_id": tp, "item_id": ghe, "quantity": 1, "order_date": D(0), "seqs": [], "materials": []}, expect=400)

    # ---- Hàng không đạt khi nhập thành phẩm: đưa vào lệnh làm lại
    call("PUT", f"/items/{ghe}", {"code": "GHE", "name": "Ghế gỗ", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 1000, "qc_required": True})
    nk = call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Nhập TP", "header_account": "154", "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": o2, "lines": [{"item_id": ghe, "warehouse_id": k1, "quantity": 6, "unit_price": 100000}]})["id"]
    i1 = [x for x in call("GET", "/qc/inspections?status=pending")][0]["id"]; call("POST", f"/qc/inspections/{i1}/decide", {"accepted_qty": 4, "rejected_qty": 2, "decided_date": D(0), "reject_reason": "Lệch chân", "rejected_serials": None}); check("rework" in [k["kind"] for k in call("GET", f"/qc/inspections/{i1}")["kinds"]], "xử lý hàng không đạt có cách Đưa vào lệnh làm lại")
    DI = lambda q, e=200, acc="621": call("POST", f"/qc/inspections/{i1}/dispositions", {"kind": "rework", "date": D(0), "quantity": q, "from_warehouse_id": k1, "account": acc, "reason": "Chỉnh chân", "rework": {"seqs": [20, 30], "materials": []}}, expect=e)
    DI(2, 400, None); DI(3, 400); x = DI(2); dd = call("GET", f"/qc/inspections/{i1}")["dispositions"][0]; w2 = dd["production_order_id"]; z = G(w2); check(z["rework_of_id"] == o2 and N(z["lines"][0]["quantity"]) == 2 and sql(f"select production_order_id from vouchers where id = {dd['voucher_id']}") == str(w2), "lập lệnh làm lại 2 ghế gắn lệnh gốc, phiếu xuất gắn lệnh")
    check(sql(f"select string_agg(account || ':' || trim_scale(debit), ',') from ledger_entries where voucher_id = {dd['voucher_id']} and debit > 0").startswith("621:"), "xuất hàng lỗi ghi Nợ 621"); call("DELETE", f"/qc/dispositions/{dd['id']}", expect=204); check(sql(f"select count(*) from production_orders where id = {w2}") == "0", "huỷ xử lý: xoá lệnh làm lại chưa làm gì")
    DI(2); w3 = call("GET", f"/qc/inspections/{i1}")["dispositions"][0]; RP(20, 1, o=w3["production_order_id"]); call("DELETE", f"/qc/dispositions/{w3['id']}", expect=409)
    call("DELETE", f"/production-orders/{w['id']}", expect=409); mods = {m["code"]: m for m in call("GET", "/system/modules")["modules"]}; check(mods["quality"]["has_data"], "đã có phiếu kiểm: phân hệ Kiểm tra chất lượng không tắt được")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"update production_orders set toll_order_id = null where company_id = {cid}; delete from toll_orders where company_id = {cid}; delete from ncrs where company_id = {cid}; delete from crm_cases where company_id = {cid}; delete from qc_dispositions where company_id = {cid}; delete from qc_checks where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "period_jobs", "vouchers", "production_orders", "orders", "boms", "routing_operations", "qc_plans", "defect_reasons", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T330'") == "0" and os.path.exists(SP):
        os.remove(SP)
