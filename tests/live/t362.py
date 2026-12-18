import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình SẢN XUẤT (docs/CHAY_THONG_QUY_TRINH_20261218.md): định mức NVL + quy trình công nghệ + giá thành định mức → đơn bán thành phẩm
# → MRP (lệnh dự kiến thành phẩm, đề nghị mua NVL thiếu) → chuyển thành lệnh sản xuất / đơn mua → nhận NVL theo đơn mua → xuất NVL theo lệnh (621)
# → báo cáo công đoạn (công đoạn cuối lập báo hoàn thành, nhập kho ngay giá tạm tính) → bán thành phẩm theo đơn bán → nhập lại NVL thừa
# → chi phí nhân công, chung → tính giá thành tháng (giản đơn, lấy SL từ lệnh) → giá thực tế cho phiếu nhập, tính lại giá vốn đã bán
# → đối chiếu 621 / 622 / 627 / 154 / 155 / 632, tồn kho – sổ cái, trạng thái lệnh, đơn bán, cân đối.
# Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t362.py run | clean. Đơn vị T362.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state362.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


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
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
F, T = "2026-11-01", "2026-11-30"

if step == "run":
    cid = call("POST", "/companies", {"code": "T362", "name": "Đơn vị thử chạy thông sản xuất", "tax_code": "0109876562", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Công ty thép", "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH1", "name": "Khách hàng một", "is_customer": True, "is_active": True, "payment_terms_days": 30})["id"]
    I = lambda c, n, u, t, **k: call("POST", "/items", dict({"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average"}, **k))["id"]
    nvl1 = I("THEP", "Thép tấm", "Kg", "material", purchase_price=10000)
    nvl2 = I("BULONG", "Bu lông", "Cái", "material", purchase_price=2000)
    tp = I("KE", "Giá kệ", "Cái", "finished", sale_price=300000)

    def gl(acc, partner=None):
        p = f" and partner_id = {partner}" if partner else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def onhand(item):
        r = [x for x in call("GET", f"/inventory/on-hand?date={T}") if x["item_id"] == item]
        return (round(sum(float(x["quantity"]) for x in r), 3), round(sum(float(x["value"]) for x in r)))

    def tv(t, date, lines, partner=None, header=None, extra=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": date,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None,
             "salesperson_id": None, "credit_override": False, "price_only": False, "delivery": False,
             "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                             "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        b.update(extra or {})
        return call("POST", "/trade-vouchers", b)["id"]

    def gv(d, debit, credit, amount, desc):
        return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": None, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                          "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc,
                                                     "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]

    # ---- 0. Danh mục sản xuất: định mức, trung tâm, quy trình, giá thành định mức, nhập kho ngay khi hoàn thành
    call("PUT", f"/boms/{tp}", {"lines": [{"material_id": nvl1, "quantity": 2, "loss_rate": 5, "note": None}, {"material_id": nvl2, "quantity": 4, "loss_rate": 0, "note": None}]})
    WC = lambda c, n: call("POST", "/work-centers", {"code": c, "name": n, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111",
                                                     "queue_days": 0, "labor_rate": 40000, "machine_rate": 20000, "overhead_rate": 10000, "note": None, "is_active": True,
                                                     "asset_ids": [], "exceptions": []})["id"]
    cat, lap = WC("CAT", "Tổ cắt"), WC("LAP", "Tổ lắp")
    OP = lambda seq, n, c, s, r: {"seq": seq, "name": n, "work_center_id": c, "setup_hours": s, "run_hours": r, "crew": 1, "machines": 1, "move_days": 0, "note": None}
    call("PUT", f"/routings/{tp}", {"operations": [OP(10, "Cắt", cat, 1, 0.1), OP(20, "Lắp", lap, 0.5, 0.2)]})
    call("POST", "/standard-costs", {"item_id": tp, "effective_from": "2026-11-01", "material": 30000, "labor": 50000, "machine": 10000, "overhead": 10000, "note": "Định mức"})
    call("PUT", "/system/settings", {"completion_receipt": True})
    tv("MH", "2026-11-02", [{"item_id": nvl1, "quantity": 150, "unit_price": 10000}, {"item_id": nvl2, "quantity": 500, "unit_price": 2000}], ncc, extra={"invoice_no": "101"})

    # ---- 1. Đơn bán 100 kệ giao 25/11
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-11-03", "delivery_date": "2026-11-25", "partner_id": kh, "description": "Đơn kệ",
                                  "status": "open", "currency": "VND", "exchange_rate": 1, "salesperson_id": None, "valid_until": None, "source_order_id": None,
                                  "lines": [{"item_id": tp, "description": None, "quantity": 100, "unit_price": 300000, "discount_rate": None, "discount_amount": None,
                                             "vat_rate": 10, "warehouse_id": None}]})["id"]
    sol = call("GET", f"/orders/{so}")["lines"][0]["id"]

    # ---- 2. MRP: lệnh dự kiến 100 kệ, đề nghị mua 60 kg thép (cần 210 = 2 × 1,05 × 100, có 150); bu lông đủ (cần 400, có 500)
    mr = call("POST", "/mrp/runs", {"date": "2026-11-03", "to": "2026-11-30", "bucket": "day", "use_safety_stock": False, "include_forecasts": True, "consume_forecasts": True,
                                    "include_requests": True, "warehouse_ids": None, "note": "Chạy thông 362"})
    pl = {}
    for o in mr["orders"]:
        pl.setdefault(o["item_code"], []).append(o)
    check([float(o["quantity"]) for o in pl.get("KE", [])] == [100], f"MRP: lệnh dự kiến 100 kệ ({[(o['quantity'], o['need_date'][:10]) for o in pl.get('KE', [])]})")
    check([float(o["quantity"]) for o in pl.get("THEP", [])] == [60], f"MRP: mua 60 kg thép ({[(o['quantity'], o['need_date'][:10]) for o in pl.get('THEP', [])]})")
    check("BULONG" not in pl, f"MRP: bu lông đủ, không đề nghị ({[(o['quantity']) for o in pl.get('BULONG', [])]})")
    mos = call("POST", f"/mrp/runs/{mr['id']}/convert", {"kind": "MO", "lines": [{"id": o["id"]} for o in pl["KE"]], "order_date": "2026-11-03",
                                                         "warehouse_id": wh, "finished_warehouse_id": wh})
    mo = mos[0]["id"]
    pos = call("POST", f"/mrp/runs/{mr['id']}/convert", {"kind": "PO", "lines": [{"id": o["id"], "supplier_id": ncc, "unit_price": 10500} for o in pl["THEP"]],
                                                         "order_date": "2026-11-03"})
    po = pos[0]["id"]
    d = call("GET", f"/production-orders/{mo}")
    d0 = d["order_date"][:10]
    day = lambda n: (datetime.date.fromisoformat(d0) + datetime.timedelta(days=n)).isoformat()
    mat = {m["item_code"]: m for m in d["materials"]}
    check((float(mat["THEP"]["norm_planned"]), float(mat["BULONG"]["norm_planned"])) == (210, 400), f"lệnh: định mức thép 210, bu lông 400 ({mat['THEP']['norm_planned']}, {mat['BULONG']['norm_planned']})")
    ops = {o["seq"]: o for o in d["operations"]}
    check(sorted(ops) == [10, 20] and ops[20]["is_last"], "lệnh chụp 2 công đoạn quy trình")
    check(d["due_date"][:10] <= "2026-11-25" and d0 >= "2026-11-03", f"lệnh: bắt đầu {d0}, xong {d['due_date'][:10]} kịp ngày giao 25/11")
    print(f"    lệnh {d['code']} ngày {d0}")

    # ---- 3. Nhận 60 kg thép theo đơn mua (MRP)
    pol = call("GET", f"/orders/{po}")["lines"][0]
    check(float(pol["quantity"]) == 60 and float(pol["unit_price"]) == 10500, f"đơn mua từ MRP 60 × 10.500 ({pol['quantity']}, {pol['unit_price']})")
    rdate = min(day(0), "2026-11-04") if d0 > "2026-11-04" else d0
    tv("MH", rdate, [{"item_id": nvl1, "quantity": 60, "unit_price": 10500, "order_line_id": pol["id"]}], ncc, extra={"invoice_no": "102", "order_id": po})
    check(onhand(nvl1) == (210, 2130000), f"tồn thép 210 / 2.130.000 ({onhand(nvl1)})")

    # ---- 4. Xuất NVL theo lệnh (như nút Xuất NVL: SL còn phải xuất)
    plan = call("GET", f"/production-orders/{mo}/issue-plan")
    need = {p["item_id"]: float(p["to_issue"]) for p in plan}
    xk = tv("XK", d0, [{"item_id": i, "quantity": q, "vat_rate": None} for i, q in need.items() if q > 0], header="621",
            extra={"production_order_id": mo, "description": f"Xuất NVL lệnh {d['code']}"})
    check(postings(xk) == "621/152:2930000", f"xuất NVL: Nợ 621 / Có 152 thép 2.130.000 + bu lông 800.000 ({postings(xk)})")
    mat = {m["item_code"]: m for m in call("GET", f"/production-orders/{mo}")["materials"]}
    check(float(mat["THEP"]["issued"]) == 210 and float(mat["THEP"]["to_issue"]) == 0, f"lệnh: thép đã xuất 210, còn 0 ({mat['THEP']['issued']}, {mat['THEP']['to_issue']})")

    # ---- 5. Báo cáo công đoạn: cắt 100; lắp 60 rồi 38 + 2 hỏng → công đoạn cuối lập báo hoàn thành, nhập kho ngay giá tạm tính (định mức 100.000)
    R = lambda op, dt, good, scrap=0: call("POST", f"/production-ops/{op}/reports", {"date": dt, "good": good, "scrap": scrap, "machine_hours": None, "labor_hours": None,
                                                                                    "worker": None, "note": None})
    R(ops[10]["id"], day(0), 100)
    r1 = R(ops[20]["id"], day(1), 60)
    r2 = R(ops[20]["id"], day(2), 38, 2)
    check(r1.get("completion_id") and r2.get("completion_id"), "công đoạn cuối lập 2 lần báo hoàn thành")
    d = call("GET", f"/production-orders/{mo}")
    comps = d["completions"]
    check(sorted(float(c["quantity"]) for c in comps) == [38, 60], f"hoàn thành 60 + 38 ({[(c['quantity'], c.get('receipt_no')) for c in comps]})")
    check(all(c.get("receipt_voucher_id") for c in comps), "mỗi lần hoàn thành có phiếu nhập kho thành phẩm")
    check(onhand(tp) == (98, 9800000), f"tồn kệ 98 × 100.000 tạm tính ({onhand(tp)})")
    check(gl("155") == 9800000 and gl("154") == -9800000, f"Nợ 155 / Có 154 9.800.000 tạm tính ({gl('155')}, {gl('154')})")
    print(f"    lệnh: {d['status']} {d.get('percent')}%")

    # ---- 6. Bán 98 kệ theo đơn bán (giá vốn tạm tính)
    hd = tv("HD", "2026-11-25", [{"item_id": tp, "quantity": 98, "unit_price": 300000, "order_line_id": sol}], kh, header="131", extra={"order_id": so})
    check(postings(hd) == "131/33311:2940000 131/5112:29400000 632/155:9800000", f"hoá đơn: 5112 (thành phẩm) 29,4tr, 33311; 632 / 155 tạm tính 9,8tr ({postings(hd)})")

    # ---- 7. Nhập lại 4 bu lông thừa (Nợ 152 / Có 621), kết thúc lệnh (100 kế hoạch, 98 đạt, 2 hỏng)
    nk = tv("NK", "2026-11-26", [{"item_id": nvl2, "quantity": 4, "unit_price": 2000, "vat_rate": None}], header="621",
            extra={"production_order_id": mo, "description": f"Nhập lại NVL thừa lệnh {d['code']}"})
    check(postings(nk) == "152/621:8000", f"nhập lại NVL thừa: Nợ 152 / Có 621 8.000 ({postings(nk)})")
    mat = {m["item_code"]: m for m in call("GET", f"/production-orders/{mo}")["materials"]}
    check(float(mat["BULONG"]["issued"]) == 396, f"lệnh: bu lông đã xuất trừ nhập lại 396 ({mat['BULONG']['issued']})")
    st_mo = call("GET", f"/production-orders/{mo}")["status"]
    print(f"    lệnh sau khi xong công đoạn: {st_mo}")
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    fin = todo.get("production-order-finished")
    check(st_mo == "open" and fin and fin["count"] == 1 and d["code"] in fin["detail"], f"lệnh xong công đoạn cuối chưa kết thúc: giữ Đang thực hiện, Việc cần làm nhắc ({st_mo}, {fin})")
    call("POST", f"/production-orders/{mo}/status", {"status": "done"})
    check(call("GET", f"/production-orders/{mo}")["status"] == "done", "lệnh kết thúc")
    check("production-order-finished" not in {t["key"] for t in call("GET", "/todo")["items"]}, "kết thúc lệnh: hết nhắc")

    # ---- 8. Chi phí tháng: nhân công 6.000.000 (622 / 334), chi phí chung 1.500.000 (6277 / 1111)
    gv("2026-11-30", "622", "3341", 6000000, "Lương công nhân sản xuất tháng 11")
    gv("2026-11-30", "6277", "1111", 1500000, "Điện sản xuất tháng 11")

    # ---- 9. Tính giá thành tháng 11 như màn hình: gợi ý cách tính → lấy SL từ lệnh → xem trước → tính
    sg = call("GET", "/costing/suggest?year=2026&month=11")
    check(sg["mode"] == "simple", f"gợi ý: giản đơn ({sg['mode']}, {sg.get('reasons')})")
    rows = call("GET", "/production-orders/completions?year=2026&month=11")
    check(round(sum(float(r["quantity"]) for r in rows)) == 98, f"SL hoàn thành tháng 98 ({[(r['quantity'], r.get('receipt_no')) for r in rows]})")
    prods = [{"item_id": r["item_id"], "warehouse_id": r["warehouse_id"], "quantity": r["quantity"], "bin_id": None, "coefficient": 1, "norm_cost": None,
              "serials": [], "completion_id": r["completion_id"], "lot_no": r["lot_no"], "expiry_date": r["expiry_date"]} for r in rows]
    body = {"year": 2026, "month": 11, "mode": sg["mode"], "alloc_method": sg["alloc_method"], "wip_method": sg["wip_method"], "shared_basis": sg["shared_basis"],
            "wip_closing": 0, "wip_quantity": 0, "products": prods, "pools": None, "excess": [], "abnormal": [], "excess_account": None, "toll_account": None}
    total = 2130000 + 800000 - 8000 + 6000000 + 1500000
    pv = call("POST", "/costing/preview", body)
    check(round(float(pv["total"])) == total, f"xem trước: giá thành = NVL 2.922.000 + NC 6.000.000 + SXC 1.500.000 = {total:,} ({pv['total']})")
    run = call("POST", "/costing/run", body)
    check(round(float(run["total"])) == total and not run.get("warning"), f"tính giá thành {total:,} ({run})")
    if run.get("gt_voucher_id"):
        check(postings(run["gt_voucher_id"]) == "154/621:2922000 154/622:6000000 154/6277:1500000", f"kết chuyển: Nợ 154 / Có 621, 622, 6277 ({postings(run['gt_voucher_id'])})")
    for acc in ("621", "622", "627", "154"):
        check(gl(acc) == 0, f"{acc} hết số dư ({gl(acc)})")
    check(onhand(tp) == (0, 0) and gl("155") == 0, f"kệ đã bán hết, 155 = 0 ({onhand(tp)}, {gl('155')})")
    check(gl("632") == total, f"giá vốn 632 = giá thành thực tế {total:,} (đã tính lại từ giá tạm tính) ({gl('632')})")
    rec = sql(f"select string_agg(round(t.unit_price)::text, ',' order by t.id) from trade_lines t join production_completions c on c.receipt_voucher_id = t.voucher_id "
              f"where c.order_id = {mo}")
    check(rec == f"{round(total / 98)},{round(total / 98)}", f"phiếu nhập theo lần hoàn thành lấy đơn giá thực tế {total / 98:,.2f} ({rec})")
    card = call("GET", "/reports/cost-card?year=2026&month=11")
    p0 = card["pools"][0] if card.get("pools") else {}
    check(round(float(p0.get("total", 0))) == total, f"thẻ giá thành: tổng {total:,} ({p0.get('total')})")

    # ---- 10. Đối chiếu
    o = [x for x in call("GET", f"/orders?kind=SO&from={F}&to={T}") if x["id"] == so][0]
    check(float(o["invoiced_qty"]) == 98, f"đơn bán: đã lập HĐ 98 / 100 ({o['invoiced_qty']})")
    ss = call("GET", f"/inventory/stock-summary?from={F}&to={T}")
    ssr = ss["rows"] if isinstance(ss, dict) else ss
    check(round(sum(float(r["close_value"]) for r in ssr)) == gl("152") + gl("155"), f"nhập xuất tồn = 152 + 155 ({sum(float(r['close_value']) for r in ssr)}, {gl('152')}, {gl('155')})")
    check(gl("152") == 208000, f"152 còn bu lông 104 × 2.000 = 208.000 ({gl('152')}, tồn {onhand(nvl2)})")
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")
    gross = 29400000 - gl("632")
    print(f"    lãi gộp {gross:,}")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from mrp_runs where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "production_orders", "orders", "routing_operations", "work_centers",
                                                                                     "standard_costs", "boms", "items", "partners", "warehouses", "audit_log", "company_settings"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T362'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
