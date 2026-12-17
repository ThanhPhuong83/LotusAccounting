import datetime, json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (271 — nhận gia công cho khách): bật / tắt, đơn và định mức vật tư khách giao, sổ vật tư của khách (không bút toán, không vào tồn kho), lệnh sản xuất, nhắc khách giao vật tư,
# thành phẩm không nhập kho, giao hàng, hoá đơn tiền công, giá thành ghi thẳng giá vốn, quyết toán vật tư và phần dùng quá mức, bản in.
# Chạy: python tests/live/t329.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-339-shot.js). Đơn vị T329. Ngày tính theo hôm nay.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state329.json")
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
    cid = call("POST", "/companies", {"code": "T329", "name": "Đơn vị thử nhận gia công", "tax_code": None, "address": "1 Đường Thử", "phone": None, "email": None, "director": "Giám đốc thử", "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho xưởng may", "address": None, "is_active": True})["id"]
    I = lambda c, n, t, u="Cái", **k: call("POST", "/items", {"code": c, "name": n, "unit": u, "item_type": t, "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 1000, **k})["id"]
    ao, vai, chi, cong, quan, vun = I("AO", "Áo sơ mi", "finished"), I("VAI", "Vải kate", "material", "m"), I("CHI", "Chỉ may", "material", "Cuộn"), I("CONG", "Tiền công gia công", "service", "Lần"), I("QUAN", "Quần tây", "finished"), I("VUN", "Vải vụn", "material", "kg")
    P = lambda c, n, kh=True: call("POST", "/partners", {"code": c, "name": n, "tax_code": None, "is_customer": kh, "is_supplier": not kh, "is_employee": False, "is_active": True})["id"]
    kh, kh2, ncc = P("KH", "Công ty May Khách"), P("KH2", "Khách khác"), P("NCC", "Nhà cung cấp", False)
    call("PUT", f"/boms/{ao}", {"lines": [{"material_id": vai, "quantity": 2, "loss_rate": 3, "note": None, "fixed_loss": 0, "substitutes": []}, {"material_id": chi, "quantity": 0.1, "loss_rate": 0, "note": None, "fixed_loss": 0, "substitutes": []}], "reason": "thử", "base_quantity": 1})
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {chi}, {k1}, 100, 1000000)")
    wc = call("POST", "/work-centers", {"code": "MAY", "name": "Chuyền may", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0, "overhead_rate": 0,
                                        "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", f"/routings/{ao}", {"operations": [{"seq": 10, "name": "May", "work_center_id": wc, "setup_hours": 0, "run_hours": 0.05, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": []}]})
    M = lambda it, q, loss=0, s=True: {"item_id": it, "per_unit": q, "loss_rate": loss, "supplied": s}
    L = lambda it, q, p, *m, vat=8: {"item_id": it, "quantity": q, "price": p, "vat_rate": vat, "note": None, "materials": list(m)}
    def SAVE(lines, oid=None, e=200, **k):
        return call("PUT" if oid else "POST", f"/toll-orders/{oid}" if oid else "/toll-orders", {"order_no": None, "order_date": D(0), "due_date": D(10), "material_date": D(1), "partner_id": kh, "contract_no": "HĐGC 01", "currency": "VND", "warehouse_id": k1,
                                                                                                 "fee_item_id": cong, "scrap_rule": "return", "description": None, "lines": lines, **k}, expect=e)
    G = lambda o: call("GET", f"/toll-orders/{o}")
    ledger = lambda: sql(f"select count(*)||'/'||coalesce(sum(debit),0) from ledger_entries where company_id = {cid}")
    std = L(ao, 500, 40000, M(vai, 2, 3), M(chi, 0.1, 0, False))

    # ---- Chưa bật
    me = call("GET", "/data-scope/me"); check("costing/toll-orders" in me["hidden_screens"] and "toll" in me["modules_off"], "chưa bật: màn ẩn"); SAVE([std], e=400)
    call("PUT", "/toll-orders/settings", {"enabled": True}); me = call("GET", "/data-scope/me"); check("costing/toll-orders" not in me["hidden_screens"] and "toll" not in me["modules_off"], "bật: màn hiện")

    # ---- Đơn
    check({(x["item_id"], N(x["per_unit"]), N(x["loss_rate"])) for x in call("GET", f"/toll-orders/bom/{ao}")} == {(vai, 2, 3), (chi, 0.1, 0)}, "lấy định mức sản xuất để điền")
    SAVE([], e=400); SAVE([std, std], e=400); SAVE([std], e=400, partner_id=ncc); SAVE([std], e=400, fee_item_id=ao); SAVE([L(cong, 1, 1)], e=400); SAVE([L(ao, 5, 1, M(ao, 1))], e=400); SAVE([L(ao, 5, 1, M(vai, 0))], e=400); SAVE([L(ao, 5, 1, vat=7)], e=400)
    SAVE([std], e=400, due_date=D(-1)); SAVE([std], e=400, currency="XXX")
    o = SAVE([std])["id"]; d = G(o); check(d["order_no"] == f"NGC{TODAY:%y%m}-001" and d["job_code"] == d["order_no"] and N(d["materials"][0]["need"]) == 1030, "đơn 500 áo: có vụ việc riêng, cần khách giao 1.030 m vải")
    x = SAVE([L(quan, 10, 1000)])["id"]; call("POST", f"/toll-orders/{x}/cancel"); call("DELETE", f"/toll-orders/{x}/settle"); check(G(x)["status"] == "open", "huỷ đơn chưa dùng, mở lại"); call("DELETE", f"/toll-orders/{x}")
    check(sql(f"select count(*) from jobs where company_id = {cid}") == "1", "xoá đơn thì xoá vụ việc của đơn")

    # ---- Lệnh sản xuất
    PO = lambda q, it=ao, e=200, oid=None: call("POST", f"/toll-orders/{oid or o}/production-orders", {"order_date": D(0), "due_date": None, "warehouse_id": None, "lines": [{"item_id": it, "quantity": q}]}, expect=e)
    PO(501, e=400); PO(1, quan, e=400); p = PO(500); p1 = p["id"]; PO(1, e=400)
    m = call("GET", f"/production-orders/{p1}"); check(m["toll_order_no"] == d["order_no"] and m["job_id"] == d["job_id"], "lệnh sản xuất gắn đơn gia công, dùng vụ việc của đơn")
    check(sql(f"select string_agg(i.code || ' ' || trim_scale(m.per_unit), ',') from production_order_materials m join items i on i.id = m.material_id where m.order_id = {p1}") == "CHI 0.1", "định mức xuất kho của lệnh chỉ có chỉ may của đơn vị, không có vải khách")
    check([z["name"] for z in m["operations"]] == ["May"], "công đoạn, lịch dùng chung")
    r = call("POST", "/mrp/runs", {"date": D(0), "to": D(60), "bucket": "day"}); check(not [z for z in r["orders"] if z["item_code"] == "VAI"], "hoạch định không đề xuất mua vải của khách")
    it = {z["item_code"]: z for z in r["items"]}; check("AO" not in it or not [l for l in it["AO"]["lines"] if N(l["supply"]) > 0], "áo đang làm cho khách không là nguồn của đơn vị")
    SCH = lambda: json.dumps(call("POST", "/production-ops/schedule/preview", {"mode": "forward", "order_ids": [p1]})["materials"], ensure_ascii=False)
    check(SCH() == "[]", "khách hẹn giao trước ngày bắt đầu may: xếp lịch không nhắc")
    todo = call("GET", "/todo"); check("toll-material" not in json.dumps(todo), "chưa quá ngày hẹn giao vật tư: chưa nhắc")
    sql(f"update toll_orders set material_date = current_date - 1 where id = {o}"); check("toll-material" in json.dumps(call("GET", "/todo")), "quá ngày hẹn: nhắc ở Việc cần làm"); tx = SCH(); check("Khách chưa giao, đơn " + d["order_no"] in tx and "1030" in tx and '"overdue": true' in tx, "xếp lịch: nhắc khách chưa giao 1.030 m vải, đã quá hẹn")

    # ---- Vật tư của khách
    before = ledger()
    DOC = lambda kind, it, q, e=200, oid=None, lot=None, **k: call("POST", f"/toll-orders/{oid or o}/docs", {"kind": kind, "date": D(0), "lines": [{"item_id": it, "quantity": q, "lot_no": lot, "spec": k.pop("spec", None), "unit_value": k.pop("price", None)}], **k}, expect=e)
    DOC("receive", chi, 5, 400); DOC("receive", vai, -1, 400); DOC("xxx", vai, 1, 400); DOC("carry_in", vai, 1, 400); DOC("receive", vai, 1, 400, date=D(1)); DOC("receive", vai, 1, 400, date=D(-1))
    a1 = DOC("receive", vai, 1050, partner_doc="PX 15", person="Anh Giao", spec="Khổ 1,6 m, loại A"); check(a1["doc_no"] == f"HGC{TODAY:%y%m}-001", "nhận 1.050 m vải")
    DOC("use", vai, 10, 400); DOC("use", vai, 1051, 400, production_order_id=p1); u1 = DOC("use", vai, 1045, production_order_id=p1); DOC("restore", vai, 1046, 400, production_order_id=p1); DOC("restore", vai, 5, production_order_id=p1)
    call("DELETE", f"/toll-orders/docs/{a1['id']}", expect=400); DOC("loss", vai, 1, 400)
    s = G(o)["stock"]; check([(N(z["quantity"]), z["spec"]) for z in s] == [(10, "Khổ 1,6 m, loại A")], "đưa vào sản xuất 1.045, nhập lại 5: còn 10 m")
    check(ledger() == before and sql(f"select count(*) from stock_entries where company_id = {cid} and item_id = {vai}") == "0", "không bút toán, không vào tồn kho")
    call("DELETE", f"/production-orders/{p1}", expect=409); call("POST", f"/production-orders/{p1}/status", {"status": "cancelled"}, expect=409)
    bv = sql(f"select v.id from bom_versions v join boms b on b.id = v.bom_id where b.product_id = {ao} and v.status = 'active'"); check(call("GET", f"/boms/versions/{bv}/orders") == [], "màn định mức không cho đưa bản mới vào lệnh gia công"); call("POST", f"/boms/versions/{bv}/apply", {"line_ids": [m["lines"][0]["id"]]}, expect=409)
    ox = SAVE([L(quan, 10, 1000)])["id"]; px = PO(10, quan, oid=ox)["id"]; call("POST", f"/production-orders/{px}/status", {"status": "cancelled"}); py = PO(10, quan, oid=ox)["id"]; call("POST", f"/production-orders/{px}/status", {"status": "open"}, expect=409)
    call("DELETE", f"/production-orders/{py}"); call("DELETE", f"/production-orders/{px}"); call("DELETE", f"/toll-orders/{ox}")
    call("PUT", "/toll-orders/settings", {"enabled": False}, expect=409); call("DELETE", f"/toll-orders/{o}", expect=409); call("POST", f"/toll-orders/{o}/cancel", expect=409)
    SAVE([L(ao, 500, 40000, M(chi, 0.1, 0, False))], o, 400); SAVE([L(ao, 499, 40000, M(vai, 2, 3))], o, 400); SAVE([std], o, 400, partner_id=kh2); SAVE([std], o, due_date=D(12))

    # ---- Vật tư phụ của đơn vị, chi phí
    call("POST", "/trade-vouchers", {"voucher_type": "XK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "partner_id": None, "description": "Xuất chỉ", "header_account": "621", "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                     "production_order_id": p1, "lines": [{"item_id": chi, "warehouse_id": k1, "quantity": 50, "vat_rate": None, "account": None, "unit_price": None, "job_id": d["job_id"]}]})
    PK = lambda acc, amt, job: call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": D(0), "posting_date": D(0), "description": "Chi phí", "currency": "VND", "exchange_rate": 1, "attachments_count": 0, "post": True,
                                                          "lines": [{"debit_account": acc, "credit_account": "1111", "amount": amt, "description": None, "partner_id": None, "job_id": job}]})
    PK("622", 7000000, d["job_id"]); PK("6278", 2500000, None)

    # ---- Hoàn thành, giao hàng
    sql(f"update company_settings set completion_receipt = true where company_id = {cid}")
    op = m["operations"][0]["id"]; DONE = lambda q: call("POST", f"/production-ops/{op}/reports", {"date": D(0), "good": q, "scrap": 0, "machine_hours": None, "labor_hours": None, "worker": None, "note": None})
    DOC("deliver", ao, 1, 400); DONE(400); DONE(100); check(sql(f"select count(*) from production_completions where receipt_voucher_id is not null and order_id = {p1}") == "0" and sql(f"select count(*) from stock_entries where company_id = {cid} and item_id = {ao}") == "0", "hoàn thành 500 áo: không nhập kho đơn vị, kể cả khi bật nhập kho lúc báo hoàn thành")
    y, mo = TODAY.year, TODAY.month; check(call("GET", f"/production-orders/completions?year={y}&month={mo}") == [], "màn tính giá thành không lấy áo của khách làm thành phẩm nhập kho")
    DOC("deliver", vai, 1, 400); dl = DOC("deliver", ao, 400, person="Chị Nhận"); DOC("deliver", ao, 101, 400)
    g = G(o)["lines"][0]; check((N(g["completed"]), N(g["delivered"]), N(g["waiting"]), N(g["to_invoice"])) == (500, 400, 100, 400), "giao 400, còn 100 chờ giao, 400 chờ lập hoá đơn")
    cl = sql(f"select id from production_operation_reports where order_id = {p1} and completion_id = (select id from production_completions where order_id = {p1} and quantity = 400)"); call("DELETE", f"/production-ops/reports/{cl}", expect=400)
    sk = {z["kind"]: z for z in call("GET", f"/toll-orders/stock?date={D(0)}")}; check((N(sk["material"]["quantity"]), N(sk["product"]["quantity"]), sk["material"]["partner_code"]) == (10, 100, "KH"), "hàng của khách đang giữ: 10 m vải, 100 áo"); check(call("GET", f"/toll-orders/stock?date={D(-1)}") == [], "xem tại ngày trước đó: chưa có")

    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}", flush=True); input(); sys.exit(0)

    # ---- Hoá đơn tiền công
    INV = lambda q, e=200: call("POST", f"/toll-orders/{o}/invoices", {"date": D(0), "exchange_rate": None, "lines": [{"item_id": ao, "quantity": q}]}, expect=e)
    check("toll-invoice" in json.dumps(call("GET", "/todo")), "nhắc đã giao chưa lập hoá đơn"); INV(401, 400); v = INV(400); check(N(G(o)["lines"][0]["to_invoice"]) == 0, "lập hoá đơn 400 áo"); INV(1, 400)
    call("DELETE", f"/toll-orders/docs/{dl['id']}", expect=409); check(sql(f"select status || ' ' || trim_scale(total_amount) from vouchers where id = {v['voucher_id']}") == "draft 17280000", "hoá đơn nháp 400 × 40.000 + thuế 8% = 17.280.000")
    call("POST", f"/trade-vouchers/{v['voucher_id']}/post"); check(sql(f"select string_agg(account || ':' || trim_scale(debit) || ':' || trim_scale(credit), ' ' order by account) from ledger_entries where voucher_id = {v['voucher_id']} and account like '511%'").endswith(":0:16000000"), "ghi sổ: doanh thu chỉ là tiền gia công 16.000.000")

    # ---- Giá thành: phần đã giao ghi giá vốn
    J = d["job_id"]; CI = lambda mode="job", e=200, wip=0, path="preview", **k: call("POST", f"/costing/{path}", {"year": y, "month": mo, "wip_closing": 0, "products": [], "mode": mode, "shared_basis": "622", "pools": [{"job_id": J, "wip_closing": wip, "wip_quantity": None, "products": []}], **k}, expect=e)
    CI("simple", 400); CI(e=400, pools=[]); CI(e=400, pools=[{"job_id": J, "wip_closing": 0, "products": [{"item_id": ao, "warehouse_id": k1, "quantity": 1, "coefficient": 1}]}]); CI("step", 400); CI(e=400, toll_account="511")
    c = CI()["pools"][0]; check((N(c["total"]), N(c["wip_suggested"]), c["toll_order_no"]) == (10000000, 2000000, d["order_no"]), "chi phí 500.000 chỉ + 7.000.000 công + 2.500.000 chung = 10.000.000; gợi ý dở dang 100/500 = 2.000.000")
    CI(wip=2000000, path="run"); bal = lambda a: N(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{a}%'")); check((bal("632"), bal("154"), bal("155")) == (8000000, 2000000, 0), "chạy giá thành: Nợ 632 8.000.000, 154 còn 2.000.000, không có thành phẩm nhập kho")

    # ---- Quyết toán
    ST = lambda e=200, **k: call("POST", f"/toll-orders/{o}/settle", {"date": D(0), "over": [], "debit_account": None, "credit_account": None, "note": None, **k}, expect=e)
    ST(400); DOC("deliver", ao, 100, 400); call("DELETE", f"/costing?year={y}&month={mo}"); check(bal("632") == 0, "tháng đã tính giá thành: không giao thêm được, huỷ tính giá thành trước")
    call("POST", f"/production-orders/{p1}/status", {"status": "done"}); ST(400); DOC("deliver", ao, 100); ST(400); INV(100)
    pdf = lambda path: urllib.request.urlopen(urllib.request.Request(B + path, headers=H)).read()[:4] == b"%PDF"
    check(pdf(f"/toll-orders/{o}/statement.pdf"), "in đối chiếu tạm")
    o2 = SAVE([L(quan, 10, 60000, M(vai, 1.5))])["id"]; o3 = SAVE([L(quan, 10, 60000, M(vai, 1.5))], partner_id=kh2)["id"]
    DOC("carry_out", vai, 3, 400, other_order_id=o3); DOC("carry_out", vai, 3, 400); c2 = DOC("carry_out", vai, 3, other_order_id=o2); check(N(G(o2)["stock"][0]["quantity"]) == 3, "chuyển 3 m sang đơn khác của cùng khách")
    ci = G(o2)["docs"][0]; call("DELETE", f"/toll-orders/docs/{ci['id']}", expect=409); DOC("return", vai, 3, oid=o2); call("DELETE", f"/toll-orders/docs/{c2['id']}", expect=400); rt = G(o2)["docs"][1]; call("DELETE", f"/toll-orders/docs/{rt['id']}"); call("DELETE", f"/toll-orders/docs/{c2['id']}"); check(G(o2)["docs"] == [], "xoá phiếu chuyển: hai đơn về như cũ")
    DOC("keep", vai, 4, 400, account="711"); DOC("keep", vai, 4, 400, price=5000); kp = DOC("keep", vai, 4, price=5000, account="711"); check(sql(f"select trim_scale(qty_in) from stock_entries where company_id = {cid} and item_id = {vai}") == "4" and bal("711") == -20000, "phần được giữ 4 m nhập kho đơn vị, ghi Có 711 20.000")
    call("DELETE", f"/trade-vouchers/{kp['voucher_id']}", expect=409); call("DELETE", f"/toll-orders/docs/{kp['id']}"); check(bal("711") == 0 and sql(f"select count(*) from stock_entries where company_id = {cid} and item_id = {vai}") == "0", "xoá phiếu được giữ: bỏ luôn phiếu nhập")
    DOC("return", vai, 10); DOC("scrap", vun, 12.5)
    b = [z for z in G(o)["materials"] if z["item_code"] == "VAI"][0]; check([N(b[q]) for q in ("received", "norm", "allowed", "used", "returned", "remaining", "over")] == [1050, 1000, 1030, 1040, 10, 0, 10], "đối chiếu: nhận 1.050, được dùng 1.030, dùng 1.040, trả 10, vượt 10 m")
    ST(400); ST(400, over=[{"item_id": vai, "amount": 300000, "reason": "Cắt lỗi"}]); se = ST(over=[{"item_id": vai, "amount": 300000, "reason": "Cắt lỗi"}], debit_account="632", credit_account="3388", note="Đã ký biên bản")
    check(sql(f"select string_agg(account || ':' || trim_scale(debit) || ':' || trim_scale(credit), ' ' order by account) from ledger_entries where voucher_id = {se['voucher_id']}") == "3388:0:300000 632:300000:0", "bồi thường 300.000: Nợ 632 / Có 3388")
    z = G(o); check(z["status"] == "done" and z["settlement"]["detail"][0]["reason"] == "Cắt lỗi" and N(z["settlement"]["detail"][0]["over"]) == 10, "đã quyết toán, lưu cách xử lý"); check(pdf(f"/toll-orders/{o}/statement.pdf") and pdf(f"/toll-orders/docs/{dl['id']}/print.pdf"), "in biên bản quyết toán, phiếu giao nhận")
    call("POST", f"/production-orders/{p1}/status", {"status": "open"}, expect=409); call("DELETE", f"/production-ops/reports/{cl}", expect=409)
    DOC("receive", vai, 1, 409); SAVE([std], o, 409); call("DELETE", f"/vouchers/{se['voucher_id']}", expect=409); call("DELETE", f"/toll-orders/{o}/settle"); check(G(o)["status"] == "open" and sql(f"select count(*) from vouchers where id = {se['voucher_id']}") == "0", "huỷ quyết toán: bỏ phiếu bồi thường, mở lại đơn")
    ST(over=[{"item_id": vai, "amount": 0, "reason": "Khách chấp nhận"}]); check(G(o)["settlement"]["voucher_id"] is None, "khách chấp nhận: không bút toán")
    check(call("GET", "/toll-orders?status=done")[0]["order_no"] == d["order_no"], "danh sách theo tình trạng")

    # ---- Số dư vật tư của khách từ Excel
    import io, openpyxl, uuid as _u
    def up(rows):
        wb = openpyxl.Workbook(); ws = wb.active
        for r in rows: ws.append(r)
        buf = io.BytesIO(); wb.save(buf); bd = "----t329" + _u.uuid4().hex
        body = (f"--{bd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"sd.xlsx\"\r\nContent-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + buf.getvalue() + f"\r\n--{bd}--\r\n".encode()
        req = urllib.request.Request(B + "/toll-orders/opening/import", method="POST", headers={**H, "Content-Type": f"multipart/form-data; boundary={bd}"}, data=body)
        return json.loads(urllib.request.urlopen(req).read())
    no4 = SAVE([std])["id"]; n4 = G(no4)["order_no"]
    r = up([["Số đơn", "Mã vật tư", "Số lượng", "Số lô"], [n4, "VAI", 120, "SD-01"], ["KHONG-CO", "VAI", 5, None], [n4, "CHI", 0, None]])
    check(r["applied"] is False and r["errors"] == 2 and not G(no4)["docs"], "số dư từ Excel có dòng lỗi: không ghi gì")
    r = up([["Số đơn", "Mã vật tư", "Số lượng", "Số lô"], [n4, "VAI", 120, "SD-01"]])
    d4 = G(no4); check(r["applied"] and len(d4["docs"]) == 1 and d4["docs"][0]["kind"] == "receive" and N(d4["materials"][0]["received"]) == 120, "số dư vật tư của khách: một phiếu nhận 120 m vải, lô SD-01")
    call("DELETE", f"/toll-orders/docs/{d4['docs'][0]['id']}"); call("DELETE", f"/toll-orders/{no4}")

    # ---- Sửa hoá đơn tiền công thì số đã lập hoá đơn phải khớp
    call("DELETE", f"/toll-orders/{o2}"); call("DELETE", f"/toll-orders/{o3}"); call("PUT", "/toll-orders/settings", {"enabled": False}); check("toll" in call("GET", "/data-scope/me")["modules_off"], "hết đơn mở thì tắt được")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"update production_orders set toll_order_id = null where company_id = {cid}; delete from toll_orders where company_id = {cid}; " + "".join(f"delete from {t} where company_id = {cid}; " for t in ("mrp_runs", "period_jobs", "vouchers", "production_orders", "orders", "boms", "routing_operations", "work_centers", "item_openings", "items", "partners", "warehouses", "audit_log")) + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if sql("select count(*) from companies where code = 'T329'") == "0" and os.path.exists(SP):
        os.remove(SP)
