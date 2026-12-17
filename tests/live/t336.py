import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (282 — xử lý hàng không đạt theo chế độ kế toán): hạ cấp sang mã khác (lệnh lắp ráp một linh kiện, giữ giá gốc, Nợ 154 / Có 154 bằng nhau),
# xuất huỷ có người bồi thường (Nợ 1388 / 334 / Có TK đã ghi khi xuất huỷ), huỷ xử lý xoá chứng từ kèm theo; sản phẩm hỏng không sửa chữa được trong sản xuất có
# người bồi thường (Nợ 1388 / 334 / Có 154 theo vụ việc của lệnh) — giá thành trừ khoản này như thu hồi.
# Chạy: python tests/live/t336.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-346-shot.js). Đơn vị T336.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state336.json")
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
N = lambda x: float(x or 0)
D0 = datetime.date.today().isoformat()
M1 = datetime.date.today().replace(day=1).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T336", "name": "Đơn vị thử hạ cấp, bồi thường", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    w = call("POST", "/warehouses", {"code": "K1", "name": "Kho", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Kg", qc=False: call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 10, "is_active": True, "cost_method": "average", "qc_required": qc})["id"]
    a1, a2, al, dv = I("SON1", "Sơn loại 1", "material", qc=True), I("SON2", "Sơn loại 2", "material"), I("SONL", "Sơn đóng lít", "material", "Lít"), I("DV", "Dịch vụ", "service")
    ghe, thep = I("GHE", "Ghế sắt", "finished", "Cái"), I("THEP", "Thép ống", "material")
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nhà cung cấp sơn", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    nv = call("POST", "/partners", {"code": "NV01", "name": "Thủ kho", "tax_code": None, "is_customer": False, "is_supplier": False, "is_employee": True, "is_active": True})["id"]
    vc = call("POST", "/partners", {"code": "VC", "name": "Nhà vận chuyển", "tax_code": None, "is_customer": False, "is_supplier": True, "is_employee": False, "is_active": True})["id"]
    bal = lambda acc, job=None: N(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'" + (f" and job_id = {job}" if job else "")))
    stock = lambda item: tuple(N(x) for x in sql(f"select coalesce(sum(qty_in - qty_out), 0), coalesce(sum(value_in - value_out), 0) from stock_entries where company_id = {cid} and item_id = {item}").split("|"))

    def tv(t, acc, lines, order=None, job=None, date=D0, partner=None):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
            "contact_person": None, "description": t + " thử 336", "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None,
            "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
            "lines": [{"item_id": i, "warehouse_id": w, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": None,
                       "account": None, "job_id": job, "order_line_id": None, "source_line_id": None, "serials": None} for i, q, p in lines]})["id"]

    # ---- Nhập 100 kg sơn loại 1 phải kiểm: 40 đạt, 60 không đạt
    nk = tv("NK", "331", [(a1, 100, 1000)], partner=ncc)
    i = int(sql(f"select id from qc_inspections where voucher_id = {nk}"))
    call("PUT", f"/qc/inspections/{i}/results", {"sample_qty": 10, "inspector": "Kiểm viên", "inspected_date": D0, "result_note": None, "results": []})
    call("POST", f"/qc/inspections/{i}/decide", {"accepted_qty": 40, "rejected_qty": 60, "decided_date": D0, "reject_reason": "Sai màu", "rejected_serials": None})

    def dispose(kind, qty, expect=200, **kw):
        return call("POST", f"/qc/inspections/{i}/dispositions", dict({"kind": kind, "date": D0, "quantity": qty, "from_warehouse_id": w, "from_bin_id": None, "to_warehouse_id": None,
            "to_bin_id": None, "account": None, "amount": None, "vat_rate": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "reason": None, "serials": None}, **kw), expect)
    det = lambda: call("GET", f"/qc/inspections/{i}")
    check("downgrade" in [k["kind"] for k in det()["kinds"]], "cách xử lý có hạ cấp sang mã khác")

    # ---- Hạ cấp: kiểm đầu vào
    dispose("downgrade", 20, 400)                                   # chưa chọn mã
    dispose("downgrade", 20, 400, to_item_id=a1)                    # trùng mã
    dispose("downgrade", 20, 400, to_item_id=al)                    # khác đơn vị tính
    dispose("downgrade", 20, 400, to_item_id=dv)                    # dịch vụ
    dispose("downgrade", 20, 400, to_item_id=a2, account="632")     # hạ cấp không chọn TK
    dispose("scrap", 5, 400, account="811", to_item_id=a2)          # xuất huỷ không chọn mã hạ cấp
    dispose("downgrade", 20, 400, to_item_id=a2, compensations=[{"account": "1388", "partner_id": nv, "amount": 1000, "note": None}])
    check(sql(f"select count(*) from qc_dispositions where company_id = {cid}") == "0" and sql(f"select count(*) from assembly_orders where company_id = {cid}") == "0", "lỗi đầu vào: không lập gì")

    r = dispose("downgrade", 20, to_item_id=a2, reason="Sai màu, bán như loại 2")
    ao = int(sql(f"select assembly_order_id from qc_dispositions where id = {r['id']}"))
    o = sql(f"select kind || ':' || status || ':' || quantity::int || ':' || product_id from assembly_orders where id = {ao}")
    check(o == f"assemble:done:20:{a2}", "lập lệnh lắp ráp đã thực hiện: 20 kg sơn loại 2")
    check(r["voucher"].startswith("LR") and "XK" in r["voucher"] and "NK" in r["voucher"], f"trả số lệnh kèm phiếu xuất, nhập ({r['voucher']})")
    check(stock(a2) == (20, 20000) and stock(a1) == (80, 80000), "giữ giá gốc: sơn loại 2 nhập 20 kg × 1.000; sơn loại 1 còn 80 kg")
    vs = sql(f"select out_voucher_id || ',' || in_voucher_id from assembly_orders where id = {ao}")
    check(sql(f"select sum(debit) - sum(credit) from ledger_entries where voucher_id in ({vs}) and account like '154%'") == "0.00"
          and sql(f"select sum(debit) from ledger_entries where voucher_id in ({vs}) and account like '154%'") == "20000.00", "Nợ 154 = Có 154 = 20.000 (không lãi lỗ)")
    x = det()["dispositions"][0]
    check((x["kind"], x["to_item_code"], x["assembly_order_id"]) == ("downgrade", "SON2", ao) and x["voucher_id"] is None, "lần xử lý ghi mã hạ cấp và lệnh lắp ráp")
    check([N(l["quantity"]) for l in det()["locations"]] == [40], "hàng không đạt còn khoá 40 kg")
    check(sql(f"select count(*) from qc_inspections where company_id = {cid}") == "1", "mã hạ cấp không phải kiểm: không lập thêm phiếu kiểm")

    # ---- Xuất huỷ có người bồi thường
    C = lambda acc, amt, p=nv: {"account": acc, "partner_id": p, "amount": amt, "note": None}
    dispose("scrap", 30, 400, account="811", compensations=[C("131", 1000)])          # TK không phải 1388 / 334
    dispose("scrap", 30, 400, account="811", compensations=[C("138", 1000)])          # TK tổng hợp
    dispose("scrap", 30, 400, account="811", compensations=[C("1388", 1000, None)])   # thiếu người bồi thường
    dispose("scrap", 30, 400, account="811", compensations=[C("1388", 10.5)])
    dispose("scrap", 30, 400, account="811", compensations=[C("1388", 20000), C("3341", 10001)])   # quá giá trị xuất 30.000
    dispose("concession", 5, 400, compensations=[C("1388", 1000)])
    check(sql(f"select count(*) from qc_dispositions where company_id = {cid}") == "1", "lỗi bồi thường: cả lần xử lý không lập")
    r = dispose("scrap", 30, account="811", reason="Vỡ thùng khi bốc xếp", compensations=[C("1388", 10000, vc), C("3341", 5000)])
    cv = r["compensation_voucher_id"]
    check(" + PK " in r["voucher"], f"lập phiếu xuất huỷ kèm phiếu kế toán bồi thường ({r['voucher']})")
    check(sql(f"select string_agg(account || ':' || debit::int || ':' || credit::int || ':' || coalesce(partner_id, 0), ' ' order by id) from ledger_entries where voucher_id = {cv}")
          == f"1388:10000:0:{vc} 811:0:10000:{vc} 3341:5000:0:{nv} 811:0:5000:{nv}", "Nợ 1388 nhà vận chuyển 10.000, Nợ 3341 thủ kho 5.000 / Có 811")
    check((bal("811"), bal("1388"), bal("334")) == (15000, 10000, 5000), "811 còn 15.000 phần không bồi thường")
    x = det()["dispositions"][1]; check((x["compensation_voucher_id"], N(x["compensation_amount"])) == (cv, 15000), "lần xử lý ghi phiếu bồi thường, 15.000")

    # ---- Huỷ xử lý: xoá chứng từ kèm theo
    call("DELETE", f"/qc/dispositions/{x['id']}", expect=204)
    check(sql(f"select count(*) from vouchers where id = {cv}") == "0" and (bal("811"), bal("1388")) == (0, 0), "huỷ xuất huỷ: xoá phiếu xuất và phiếu bồi thường")
    d1 = det()["dispositions"][0]["id"]
    call("DELETE", f"/qc/dispositions/{d1}", expect=204)
    check(sql(f"select count(*) from assembly_orders where company_id = {cid}") == "0" and stock(a2) == (0, 0) and stock(a1) == (100, 100000) and bal("154") == 0, "huỷ hạ cấp: xoá lệnh lắp ráp và hai phiếu, hàng trở lại khoá")
    check([N(l["quantity"]) for l in det()["locations"]] == [60], "hàng không đạt khoá lại 60 kg")
    r = dispose("downgrade", 20, to_item_id=a2); tv("XK", "632", [(a2, 15, 0)])
    call("DELETE", f"/qc/dispositions/{r['id']}", expect=(400, 409))
    check(sql(f"select count(*) from qc_dispositions where company_id = {cid}") == "1", "sơn loại 2 đã xuất dùng 15 kg: không huỷ được hạ cấp")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        dispose("scrap", 10, account="811", compensations=[C("3341", 4000)])

    # ---- Sản phẩm hỏng trong sản xuất có người bồi thường: Nợ 1388 / 334, Có 154 theo vụ việc của lệnh
    ja = call("POST", "/jobs", {"code": "J1", "name": "Đơn hàng ghế", "is_active": True})["id"]
    tv("NK", "331", [(thep, 1000, 1000)], partner=ncc, date=M1)
    po = call("POST", "/production-orders", {"code": None, "order_date": M1, "due_date": None, "job_id": ja, "warehouse_id": w, "finished_warehouse_id": w, "description": None,
                                            "lines": [{"item_id": ghe, "quantity": 10, "note": None}]})["id"]
    tv("XK", "621", [(thep, 100, 0)], po, ja, date=M1)
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": M1, "posting_date": M1, "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None,
                               "description": "Lương", "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "622", "credit_account": "3341", "amount": 20000, "description": "Lương", "partner_id": None, "job_id": ja}]})
    pod = call("GET", f"/production-orders/{po}")
    call("POST", f"/production-orders/{po}/completions", {"date": D0, "lines": [{"line_id": pod["lines"][0]["id"], "quantity": 10, "note": None}]})
    NC = lambda **k: call("POST", "/qc/ncrs", {"source": "operation", "title": "Ghế cong khung", "item_id": ghe, "quantity": 2, "production_order_id": po, "operation_id": None, "qc_check_id": None,
        "partner_id": None, "treatment": "scrap", "date": D0, "description": None, "severity": "major", "lot_no": None, "reason_id": None, "qc_inspection_id": None, "crm_case_id": None,
        "rework_order_id": None, "treatment_note": None, "root_cause": None, "no_action_reason": None, "owner_id": None, **k})["id"]
    n0, n1, n2 = NC(production_order_id=None), NC(treatment="rework"), NC()
    CP = lambda n, lines, e=200: call("POST", f"/qc/ncrs/{n}/compensation", {"date": D0, "amount": None, "lines": lines}, e)
    CP(n0, [C("1388", 7000)], 400); CP(n1, [C("1388", 7000)], 400); CP(n2, [], 400); CP(n2, [C("154", 7000)], 400)
    CP(n2, [C("3341", 7000)])
    g = call("GET", f"/qc/ncrs/{n2}")["ncr"]; cv = g["compensation_voucher_id"]
    check(N(g["compensation_amount"]) == 7000 and g["compensation_voucher_no"], "phiếu không phù hợp ghi bồi thường 7.000")
    check(sql(f"select string_agg(account || ':' || debit::int || ':' || credit::int || ':' || coalesce(job_id, 0), ' ' order by id) from ledger_entries where voucher_id = {cv}")
          == f"3341:7000:0:0 154:0:7000:{ja}", "Nợ 3341 / Có 154 theo vụ việc của lệnh")
    CP(n2, [C("1388", 1000)], 409)
    call("DELETE", f"/qc/ncrs/{n2}", expect=409)
    call("DELETE", f"/qc/ncrs/{n2}/compensation")
    check(sql(f"select count(*) from vouchers where id = {cv}") == "0" and call("GET", f"/qc/ncrs/{n2}")["ncr"]["compensation_voucher_id"] is None, "xoá bút toán bồi thường")
    CP(n2, [C("1388", 4000, vc), C("3341", 3000)])
    y, m = datetime.date.today().year, datetime.date.today().month
    body = {"year": y, "month": m, "mode": "job", "wip_method": "manual", "wip_closing": 0, "products": [], "excess": [],
            "pools": [{"job_id": ja, "wip_closing": 0, "products": [{"item_id": ghe, "warehouse_id": w, "quantity": 10, "coefficient": 1}]}]}
    pv = call("POST", "/costing/preview", body)
    check((N(pv["total"]), N(pv["recovered"])) == (100000 + 20000 - 7000, 7000), "giá thành 10 ghế = 120.000 − bồi thường 7.000 (trừ như thu hồi)")
    r = call("POST", "/costing/run", body)
    check(N(r["total"]) == 113000 and bal("154", ja) == 0 and bal("155") == 113000, "tính giá thành: 155 = 113.000, 154 của vụ việc hết số dư")
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        save(); print(f"UI cid={cid}|{det()['inspection']['insp_no']}|{g['ncr_no']}", flush=True); input(); sys.exit(0)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from ncrs where company_id = {cid}; delete from qc_dispositions where company_id = {cid}; delete from assembly_orders where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; "
              for t in ("qc_inspections", "period_jobs", "vouchers", "production_orders", "jobs", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T336'") == "0" and os.path.exists(SP):
        os.remove(SP)
