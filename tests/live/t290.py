import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: bộ phiếu nháp của lệnh lắp ráp / kiểm kê / gia công đi qua quy trình duyệt rồi ghi sổ cả bộ; NVL thực tế so định mức theo thời kỳ, trừ NVL nhập lại;
# lệnh sản xuất lập từ MRP có kho; tra cứu serial lọc tình trạng.
# Chạy: python -I tests/live/t290.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state290.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def status(*ids):
    return sql(f"select string_agg(status, ',' order by id) from vouchers where id = any(array[{','.join(str(i) for i in ids)}])")


def bal(acc):
    return int(sql(f"select coalesce(sum(debit - credit), 0)::bigint from ledger_entries where company_id = {st['cid']} and account like '{acc}%'"))


def submit(vid):
    return call("POST", "/approvals/submit", {"voucher_id": vid, "cash_request_id": None, "note": None})


def rule(on=True):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']}")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": "Phieu kho", "doc_kind": "voucher", "doc_types": ["XK", "NK", "CK", "CP"], "min_amount": 0, "is_active": on,
                                     "note": None, "auto_post": True, "auto_submit": False, "skip_submitter": True, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


if step == "run":
    cid = call("POST", "/companies", {"code": "T290", "name": "Don vi thu bo phieu nhap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nha cung cap", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "material", "vat_rate": 0, "is_active": True, "cost_method": "average"}
    M = call("POST", "/items", {**base, "code": "M", "name": "Linh kien"})["id"]
    P = call("POST", "/items", {**base, "code": "P", "name": "Thanh pham", "item_type": "finished"})["id"]
    DV = call("POST", "/items", {**base, "code": "DV", "name": "Phi gia cong", "item_type": "service"})["id"]
    S = call("POST", "/items", {**base, "code": "S", "name": "May co serial", "item_type": "goods", "track_serial": True})["id"]

    def tv(t, date, lines, acc=None, post=True, **kw):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": ncc, "partner_name": None, "partner_address": None,
                    "contact_person": None, "description": t, "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": date, "order_id": None,
                    "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1, "lines": [{"warehouse_id": wh, "vat_rate": None, "account": None, **l} for l in lines], **kw})["id"]

    tv("MH", "2026-02-01", [{"item_id": M, "quantity": 1000, "unit_price": 1000}], "331")

    # ---- Lắp ráp: quy trình duyệt phủ XK, NK
    rule()
    o = call("POST", "/assembly-orders", {"kind": "assemble", "order_date": "2026-03-10", "product_id": P, "quantity": 10, "warehouse_id": wh, "description": None,
                                          "lines": [{"item_id": M, "quantity": 100}], "costs": [{"description": "Nhan cong", "account": "3348", "partner_id": None, "amount": 50_000}]})["id"]
    call("POST", f"/assembly-orders/{o}/execute", {"date": "2026-03-10", "post": True}, expect=400)
    r = call("POST", f"/assembly-orders/{o}/execute", {"date": "2026-03-10", "post": False})
    out, inn, cost = r["out_voucher_id"], r["in_voucher_id"], r["cost_voucher_id"]
    row = lambda: [x for x in call("GET", "/assembly-orders?from=2026-01-01&to=2026-12-31") if x["id"] == o][0]
    check(row()["unposted"] and status(out, inn, cost) == "draft,draft,draft", "lệnh có 3 phiếu nháp, danh sách báo chờ ghi sổ")
    call("POST", f"/trade-vouchers/{out}/post", expect=400)
    check(status(out, inn, cost) == "draft,draft,draft" and bal("154") == 0, "chưa duyệt: không phiếu nào ghi sổ")
    # giá xuất đổi sau khi lập nháp (mua thêm lùi ngày giá cao)
    rule(False); tv("MH", "2026-02-02", [{"item_id": M, "quantity": 1000, "unit_price": 3000}], "331"); rule()
    s1 = submit(out)
    check(s1["approved"] and not s1["posted"] and "cần được duyệt" in (s1["post_error"] or ""), f"duyệt phiếu xuất: chờ phiếu nhập ({s1['post_error']})")
    check(sql(f"select total_amount_vnd::bigint from vouchers where id = {out}") == "200000", "gửi duyệt theo giá xuất hiện tại (200.000, không phải 100.000)")
    s2 = submit(inn)
    check(s2["approved"] and s2["posted"] and s2["post_error"] is None, "duyệt phiếu nhập: tự ghi sổ cả bộ")
    check(status(out, inn, cost) == "posted,posted,posted" and bal("154") == 0 and bal("155") == 250_000, f"cả 3 phiếu đã ghi sổ, 154 hết dư, 155 = {bal('155')}")
    check(not row()["unposted"], "danh sách báo đã thực hiện")
    call("POST", f"/trade-vouchers/{inn}/post")                # bấm lại: không đổi gì
    check(bal("155") == 250_000, "ghi sổ lại phiếu đã ghi sổ: không nhân đôi")
    call("POST", f"/trade-vouchers/{inn}/unpost", expect=400)
    call("POST", f"/assembly-orders/{o}/undo", {})
    check(bal("155") == 0 and bal("154") == 0, "huỷ thực hiện được như cũ")

    # ---- Kiểm kê: thừa P, thiếu M
    sid = call("POST", "/stocktakes", {"warehouse_id": wh, "date": "2026-04-30", "description": None, "members": None, "group_id": None, "by_bin": False})["id"]
    call("PUT", f"/stocktakes/{sid}", {"description": None, "members": None, "lines": [{"item_id": M, "actual_qty": 1990, "note": None, "bin_id": None}, {"item_id": P, "actual_qty": 2, "note": None, "bin_id": None}]})
    call("POST", f"/stocktakes/{sid}/finish", {}, expect=400)
    call("POST", f"/stocktakes/{sid}/finish", {"post": False})
    h = call("GET", f"/stocktakes/{sid}")["header"]
    check(h["unposted"] and status(h["surplus_voucher_id"], h["shortage_voucher_id"]) == "draft,draft", "kiểm kê lập phiếu nháp")
    submit(h["surplus_voucher_id"]); s = submit(h["shortage_voucher_id"])
    check(s["posted"] and bal("1381") == 20_000, "duyệt đủ hai phiếu: ghi sổ, 1381 = 20.000")
    check(not call("GET", f"/stocktakes/{sid}")["header"]["unposted"], "biên bản đã xử lý")
    call("POST", f"/stocktakes/{sid}/undo", {})
    check(bal("1381") == 0, "huỷ xử lý kiểm kê")

    # ---- Gia công ngoài: giao, nhận, quyết toán đều lập nháp
    kgc = call("POST", "/warehouses", {"code": "KGC", "name": "Kho gia cong", "address": None, "keeper": None, "inventory_account": None, "partner_id": ncc, "is_active": True, "require_bin": False, "is_subcontract": True})["id"]
    g = call("POST", "/subcontract/orders", {"order_date": "2026-05-01", "due_date": None, "partner_id": ncc, "warehouse_id": kgc, "finished_warehouse_id": wh, "fee_item_id": DV, "wip_account": None,
                                             "job_id": None, "description": None, "lines": [{"id": None, "item_id": P, "quantity": 10, "fee_price": 1000, "note": None, "materials": [{"material_id": M, "per_unit": 5}]}]})["id"]
    t = call("POST", f"/subcontract/orders/{g}/transfers", {"direction": "out", "date": "2026-05-02", "warehouse_id": wh, "note": None, "post": False, "lines": [{"item_id": M, "quantity": 60}]})
    check(submit(t["voucher_id"])["posted"], "phiếu giao NVL: duyệt xong ghi sổ")
    d = call("GET", f"/subcontract/orders/{g}")
    rc = call("POST", f"/subcontract/orders/{g}/receipts", {"date": "2026-05-10", "warehouse_id": wh, "note": None, "post": False, "lines": [{"order_line_id": d["lines"][0]["id"], "quantity": 10, "fee_amount": None}]})
    b = {"date": "2026-05-20", "note": None, "return_warehouse_id": wh, "lines": [{"material_id": M, "treatment": "cost", "quantity": 6}, {"material_id": M, "treatment": "return", "quantity": 4}]}
    call("POST", f"/subcontract/orders/{g}/settle", {**b, "post": False}, expect=400)          # phiếu nhập thành phẩm chưa ghi sổ
    check(not submit(rc["out_voucher_id"])["posted"], "nhận thành phẩm: còn phiếu nhập chờ duyệt")
    check(submit(rc["in_voucher_id"])["posted"] and status(rc["out_voucher_id"], rc["in_voucher_id"], rc["fee_voucher_id"]) == "posted,posted,posted", "ghi sổ phiếu xuất, phí, nhập")
    check(bal("154") == 0 and bal("155") == 110_000, f"155 = 50 × 2.000 + 10.000 ({bal('155')})")
    q = call("POST", f"/subcontract/orders/{g}/settle", {**b, "post": False})
    check(call("GET", f"/subcontract/orders/{g}")["settlement"]["unposted"], "quyết toán lập phiếu nháp (kể cả phần tính vào giá thành)")
    submit(q["return_voucher_id"]); submit(q["out_voucher_id"]); z = submit(q["cost_voucher_id"])
    check(z["posted"] and bal("154") == 0 and bal("155") == 122_000, f"quyết toán ghi sổ: 155 = {bal('155')}, 154 = {bal('154')} ({z['post_error']})")
    check(not call("GET", f"/subcontract/orders/{g}")["settlement"]["unposted"], "quyết toán đã ghi sổ")
    rule(False)

    # ---- NVL thực tế so định mức: định mức theo ngày nhập, trừ NVL nhập lại
    call("PUT", f"/boms/{P}", {"lines": [{"material_id": M, "quantity": 2, "loss_rate": 0}]})
    call("PUT", f"/boms/{P}", {"lines": [{"material_id": M, "quantity": 3, "loss_rate": 0}], "valid_from": "2026-06-16"})
    tv("XK", "2026-06-01", [{"item_id": M, "quantity": 60}], "621")
    tv("NK", "2026-06-20", [{"item_id": M, "quantity": 5, "unit_price": 2000}], "621")
    tv("NK", "2026-06-10", [{"item_id": P, "quantity": 10, "unit_price": 5000}], "154")
    tv("NK", "2026-06-25", [{"item_id": P, "quantity": 10, "unit_price": 5000}], "154")
    u = call("GET", "/reports/material-usage?from=2026-06-01&to=2026-06-30")["materials"]
    check([(float(x["standard_qty"]), float(x["actual_qty"]), int(x["actual_value"])) for x in u] == [(50.0, 55.0, 110_000)], f"định mức 20 + 30 = 50, thực tế 60 − 5 = 55 ({u})")

    # ---- MRP → lệnh sản xuất có kho
    call("POST", "/mrp-forecasts", {"item_id": P, "need_date": "2027-03-01", "quantity": 500, "note": None})
    m = call("POST", "/mrp/runs", {"date": "2026-12-15", "to": "2027-03-31", "bucket": "day", "use_safety_stock": True, "include_forecasts": True, "consume_forecasts": True, "include_requests": True,
                                   "warehouse_ids": None, "note": None})
    mo = [x for x in m["orders"] if x["make"]][0]
    c = call("POST", f"/mrp/runs/{m['id']}/convert", {"kind": "MO", "lines": [{"id": mo["id"]}], "warehouse_id": wh, "finished_warehouse_id": wh})[0]
    x = call("GET", f"/production-orders/{c['id']}")
    check(x["warehouse_id"] == wh and x["finished_warehouse_id"] == wh, "lệnh sản xuất lập từ MRP có kho xuất NVL, kho nhập thành phẩm")

    # ---- Serial: 5.050 chiếc, 1 chiếc cuối danh sách đã bán → lọc "đã xuất" vẫn thấy
    sql(f"""with s as (insert into serials(company_id, item_id, serial_no) select {cid}, {S}, 'S' || lpad(n::text, 5, '0') from generate_series(1, 5050) n returning id),
             o as (insert into item_openings(company_id, item_id, warehouse_id, quantity, value) values ({cid}, {S}, {wh}, 5050, 5050000) returning id)
             insert into opening_serials(opening_id, serial_id) select o.id, s.id from o, s""")
    tv("XK", "2026-07-01", [{"item_id": S, "quantity": 1, "serials": ["S05050"]}], "6422")
    check([x["serial_no"] for x in call("GET", "/serials?status=issued")] == ["S05050"], "lọc serial đã xuất: thấy serial nằm sau dòng 5.000")
    check(len(call("GET", "/serials?status=in_stock")) == 5000 and len(call("GET", "/serials")) == 5000, "trả tối đa 5.000 dòng")
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        so = f"(select id from subcontract_orders where company_id = {cid})"
        for q in (f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}",
                  f"delete from mrp_runs where company_id = {cid}; delete from mrp_forecasts where company_id = {cid}; delete from production_orders where company_id = {cid}",
                  f"delete from stocktakes where company_id = {cid}; delete from assembly_orders where company_id = {cid}",
                  f"update vouchers set subcontract_order_id = null where company_id = {cid}; delete from subcontract_settlements where order_id in {so}; "
                  f"delete from subcontract_receipts where order_id in {so}; delete from subcontract_transfers where order_id in {so}",
                  f"delete from vouchers where company_id = {cid}; delete from subcontract_orders where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from serials where company_id = {cid}",
                  f"delete from item_boms where company_id = {cid}; delete from item_bom_history where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
