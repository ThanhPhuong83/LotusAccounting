# Thử live (147): hoạch định nhu cầu vật tư (MRP) — đơn bán, dự báo (trừ đơn bán cùng tháng), lệnh sản xuất đang làm (thành phẩm còn phải làm, NVL còn
# phải xuất, đã hoàn thành chưa nhập kho), đơn mua còn phải nhận, đề nghị mua chưa đặt, tồn an toàn, SL đặt tối thiểu / bội số, định mức 2 cấp, lệnh trễ;
# chuyển lệnh dự kiến thành lệnh sản xuất / đơn mua / đề nghị mua, chạy lại thấy nguồn mới; định mức vòng lặp. Chạy: python -I tests/live/t190.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state190.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def trade(t, date, lines, partner=None, header=None, order=None, order_id=None, expect=200):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": order_id, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "production_order_id": order,
         "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": ol} for it, q, p, ol in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 else r


def order(kind, partner, lines, date, delivery, expect=200):
    b = {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": f"{kind} thu 190",
         "status": "open", "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": it, "quantity": q, "unit_price": p, "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10}
                   for it, q, p in lines]}
    r = call("POST", "/orders", b, expect)
    return r["id"] if isinstance(r, dict) else None


def run(expect=200, **kw):
    b = dict({"date": "2026-12-14", "to": "2027-02-28", "bucket": "day", "use_safety_stock": True, "include_forecasts": True, "consume_forecasts": True,
              "include_requests": True, "warehouse_ids": None, "note": None}, **kw)
    return call("POST", "/mrp/runs", b, expect)


def planned(r, code):
    return [(float(o["quantity"]), o["need_date"][:10], o["release_date"][:10], o["late"]) for o in r["orders"] if o["item_code"] == code]


def ids_of(r, code):
    return [o["id"] for o in r["orders"] if o["item_code"] == code]


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T190", "name": "Don vi thu MRP", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    for code, name, kind in (("KH01", "Khach mot", "c"), ("NCC01", "NCC chan ban", "s"), ("NCC02", "NCC van go", "s"), ("NV01", "Nhan vien mua", "e")):
        call("POST", "/partners", {"code": code, "name": name, "is_customer": kind == "c", "is_supplier": kind == "s", "is_employee": kind == "e", "is_active": True})
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["pid"] = pid; save()

    def item(code, typ, **kw):
        return call("POST", "/items", dict({"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": typ, "vat_rate": 10, "is_active": True,
                                            "cost_method": "average"}, **kw))["id"]
    # 1) Thông số hoạch định trên mặt hàng.
    call("POST", "/items", {"code": "X1", "name": "x", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "lead_time_days": 400}, expect=400)
    call("POST", "/items", {"code": "X1", "name": "x", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "supply_type": "xx"}, expect=400)
    call("POST", "/items", {"code": "X1", "name": "x", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "order_multiple": -1}, expect=400)
    ban = item("BAN", "finished", lead_time_days=2)
    mat = item("MAT", "finished", lead_time_days=1)
    chan = item("CHAN", "material", lead_time_days=3, supplier_id=pid["NCC01"])
    van = item("VAN", "material", lead_time_days=7, min_order_qty=20, order_multiple=5, supplier_id=pid["NCC02"])
    oc = item("OC", "material", min_stock=100, order_multiple=50, supplier_id=pid["NCC01"])
    dv = item("DV", "service")
    st["items"] = {"BAN": ban, "MAT": mat, "CHAN": chan, "VAN": van, "OC": oc}; save()
    it = {x["code"]: x for x in call("GET", "/items")}
    check(it["VAN"]["lead_time_days"] == 7 and float(it["VAN"]["min_order_qty"]) == 20 and it["BAN"]["supply_type"] == "auto", "thông số hoạch định lưu đúng")
    call("PUT", f"/boms/{ban}", {"lines": [{"material_id": mat, "quantity": 1, "loss_rate": 0, "note": None},
                                           {"material_id": chan, "quantity": 4, "loss_rate": 0, "note": None},
                                           {"material_id": oc, "quantity": 8, "loss_rate": 0, "note": None}]})
    call("PUT", f"/boms/{mat}", {"lines": [{"material_id": van, "quantity": 1.5, "loss_rate": 0, "note": None}]})

    # 2) Dữ liệu: tồn, lệnh sản xuất đang làm (đã xuất một phần NVL, báo hoàn thành 1), đơn mua đã nhận một phần, đơn bán, dự báo, đề nghị mua.
    trade("MH", "2026-12-01", [(ban, 2, 1_000_000, None), (mat, 1, 300_000, None), (chan, 10, 50_000, None), (oc, 50, 1_000, None)], partner=pid["NCC01"])
    mo1 = call("POST", "/production-orders", {"code": None, "order_date": "2026-12-10", "due_date": "2026-12-20", "job_id": None, "warehouse_id": None,
                                              "finished_warehouse_id": None, "description": "Lenh dang lam", "lines": [{"item_id": ban, "quantity": 3, "note": None}]})["id"]
    trade("XK", "2026-12-11", [(chan, 4, None, None)], header="621", order=mo1)
    line1 = call("GET", f"/production-orders/{mo1}")["lines"][0]["id"]
    call("POST", f"/production-orders/{mo1}/completions", {"date": "2026-12-12", "lines": [{"line_id": line1, "quantity": 1, "note": None}]})
    po1 = order("PO", pid["NCC01"], [(chan, 20, 50_000)], "2026-12-05", "2027-01-02")
    pol = call("GET", f"/orders/{po1}")["lines"][0]["id"]
    trade("MH", "2026-12-08", [(chan, 5, 50_000, pol)], partner=pid["NCC01"], order_id=po1)
    so1 = order("SO", pid["KH01"], [(ban, 12, 2_000_000)], "2026-12-01", "2027-01-04")
    pr1 = order("PR", pid["NV01"], [(van, 6, 100_000)], "2026-12-10", "2027-01-20")
    st["orders"] = [po1, so1, pr1]; save()
    call("POST", "/mrp-forecasts", {"item_id": ban, "need_date": "2027-01-25", "quantity": 0, "note": None}, expect=400)
    call("POST", "/mrp-forecasts", {"item_id": dv, "need_date": "2027-01-25", "quantity": 5, "note": None}, expect=400)
    fc = call("POST", "/mrp-forecasts", {"item_id": ban, "need_date": "2027-01-25", "quantity": 20, "note": "Du bao thang 1"})["id"]
    check(any(f["id"] == fc and f["item_code"] == "BAN" for f in call("GET", "/mrp-forecasts")), "danh sách dự báo")

    # 3) Chạy MRP.
    run(to="2026-12-01", expect=400)
    run(bucket="year", expect=400)
    r = run()
    st["runs"] = [r["id"]]; save()
    check(planned(r, "BAN") == [(7.0, "2027-01-04", "2027-01-02", False), (8.0, "2027-01-25", "2027-01-23", False)],
          f"BAN: 2 + 1 chưa nhập kho + 2 còn làm − 12 đơn bán → SX 7; dự báo 20 − 12 = 8 → SX 8 ({planned(r, 'BAN')})")
    check(planned(r, "CHAN") == [(10.0, "2027-01-02", "2026-12-30", False), (32.0, "2027-01-23", "2027-01-20", False)],
          f"CHAN: 11 − 8 còn xuất + 15 đơn mua − 28 → mua 10; − 32 → mua 32 ({planned(r, 'CHAN')})")
    check(planned(r, "MAT") == [(2.0, "2026-12-14", "2026-12-14", True), (7.0, "2027-01-02", "2027-01-01", False), (8.0, "2027-01-23", "2027-01-22", False)],
          f"MAT: thiếu 2 cho lệnh đang làm (trễ), 7, 8 ({planned(r, 'MAT')})")
    check(planned(r, "OC") == [(100.0, "2026-12-14", "2026-12-14", False), (50.0, "2027-01-02", "2027-01-02", False), (50.0, "2027-01-23", "2027-01-23", False)],
          f"OC: tồn an toàn 100, bội số 50 ({planned(r, 'OC')})")
    check(planned(r, "VAN") == [(20.0, "2026-12-14", "2026-12-14", True)],
          f"VAN: 3 m² cho MAT trễ → tối thiểu 20; đề nghị mua 6 đủ bù kỳ sau ({planned(r, 'VAN')})")
    ib = {x["item_code"]: x for x in r["items"]}
    check(ib["BAN"]["level"] == 0 and ib["MAT"]["level"] == 1 and ib["VAN"]["level"] == 2 and float(ib["BAN"]["on_hand"]) == 2, "cấp định mức, tồn")
    kinds = [l["kind"] for l in ib["BAN"]["lines"]]
    check("WIP" in kinds and "MO" in kinds and "FC" in kinds and "SO" in kinds, f"diễn biến BAN có đủ loại ({kinds})")
    check(any(w.startswith("3 lệnh dự kiến đã trễ") or "trễ" in w for w in r["warnings"]), f"cảnh báo trễ ({r['warnings']})")
    so = [o for o in r["orders"] if o["item_code"] == "CHAN"][0]
    check(so["supplier_code"] == "NCC01" and float(so["unit_price"]) == 50_000, "mua dự kiến: NCC thường mua, giá gần nhất")
    r2 = run(include_requests=False, include_forecasts=False)
    st["runs"].append(r2["id"]); save()
    check(planned(r2, "BAN") == [(7.0, "2027-01-04", "2027-01-02", False)], "không tính dự báo: chỉ lệnh cho đơn bán")
    check([q for q, *_ in planned(r2, "VAN")] == [20.0], f"không tính đề nghị mua, không dự báo: VAN chỉ 20 ({planned(r2, 'VAN')})")
    r3 = run(include_requests=False)
    st["runs"].append(r3["id"]); save()
    check([q for q, *_ in planned(r3, "VAN")] == [20.0, 20.0], f"không tính đề nghị mua: VAN thêm 20 ngày 22/01 ({planned(r3, 'VAN')})")
    r4 = run(bucket="week")
    st["runs"].append(r4["id"]); save()
    check(planned(r4, "BAN")[0][1] == "2027-01-04", "gộp tuần: ngày cần là thứ Hai")
    wh2 = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho trong", "is_active": True})["id"]
    r5 = run(warehouse_ids=[wh2])
    st["runs"].append(r5["id"]); save()
    check(all(float(x["on_hand"]) == float(x["demand"]) == 0 for x in r5["items"]) and any("Chưa ghi kho" in w and "đơn bán" in w for w in r5["warnings"]), "chọn kho trống: không tính tồn kho khác, đơn chưa ghi kho; có nêu ra")

    # 4) Chuyển lệnh dự kiến.
    rid = r["id"]
    call("POST", f"/mrp/runs/{rid}/convert", {"kind": "PO", "lines": [{"id": i} for i in ids_of(r, "BAN")]}, expect=400)
    call("POST", f"/mrp/runs/{rid}/convert", {"kind": "MO", "lines": [{"id": i} for i in ids_of(r, "CHAN")]}, expect=400)
    call("POST", f"/mrp/runs/{rid}/convert", {"kind": "PR", "lines": [{"id": i} for i in ids_of(r, "VAN")]}, expect=400)   # thiếu người đề nghị
    call("POST", f"/mrp/runs/{r2['id']}/convert", {"kind": "MO", "lines": [{"id": i} for i in ids_of(r, "BAN")]}, expect=400)
    mos = call("POST", f"/mrp/runs/{rid}/convert", {"kind": "MO", "lines": [{"id": i} for i in ids_of(r, "BAN")], "order_date": "2026-12-14"})
    check(len(mos) == 2, f"lập 2 lệnh sản xuất ({[m['no'] for m in mos]})")
    m1 = call("GET", f"/production-orders/{mos[0]['id']}")
    check(m1["order_date"][:10] == "2027-01-02" and m1["due_date"][:10] == "2027-01-04" and float(m1["lines"][0]["quantity"]) == 7,
          "lệnh SX: ngày lập = ngày bắt đầu, hoàn thành = ngày cần")
    call("POST", f"/mrp/runs/{rid}/convert", {"kind": "MO", "lines": [{"id": ids_of(r, "BAN")[0]}]}, expect=409)
    pos = call("POST", f"/mrp/runs/{rid}/convert", {"kind": "PO", "lines": [{"id": i} for i in ids_of(r, "CHAN")], "order_date": "2026-12-14"})
    check(len(pos) == 1, "CHAN cùng NCC: một đơn mua")
    pdet = call("GET", f"/orders/{pos[0]['id']}")
    check(float(pdet["lines"][0]["quantity"]) == 42 and pdet["header"]["delivery_date"][:10] == "2027-01-02" and pdet["header"]["kind"] == "PO",
          "đơn mua gộp 42, ngày giao = ngày cần sớm nhất")
    prs = call("POST", f"/mrp/runs/{rid}/convert", {"kind": "PR", "lines": [{"id": i, "quantity": 25} for i in ids_of(r, "VAN")], "order_date": "2026-12-14",
                                                     "requester_id": pid["NV01"]})
    check(float(call("GET", f"/orders/{prs[0]['id']}")["lines"][0]["quantity"]) == 25, "đề nghị mua theo SL sửa")
    st["orders"] += [pos[0]["id"], prs[0]["id"]]; save()
    det = call("GET", f"/mrp/runs/{rid}")
    conv = {o["item_code"]: o for o in det["orders"] if o["order_no"] or o["production_order_code"]}
    check(set(conv) == {"BAN", "CHAN", "VAN"} and conv["CHAN"]["order_kind"] == "PO" and conv["VAN"]["order_kind"] == "PR", "lệnh dự kiến ghi chứng từ đã lập")
    lst = {x["id"]: x for x in call("GET", "/mrp/runs")}
    check(lst[rid]["converted"] == 5 and lst[rid]["planned"] == 11, f"danh sách lần chạy: 5/11 đã chuyển ({lst[rid]['converted']}/{lst[rid]['planned']})")

    # 5) Chạy lại: lệnh / đơn vừa lập là nguồn đã có.
    r6 = run()
    st["runs"].append(r6["id"]); save()
    check(not planned(r6, "BAN") and not planned(r6, "CHAN") and not planned(r6, "VAN"), "chạy lại: BAN, CHAN, VAN đã đủ")
    check(len(planned(r6, "MAT")) == 3 and len(planned(r6, "OC")) == 3, "MAT, OC vẫn còn lệnh dự kiến")
    # Xoá đơn mua đã lập → lệnh dự kiến trở lại chưa chuyển.
    call("DELETE", f"/orders/{pos[0]['id']}")
    st["orders"].remove(pos[0]["id"]); save()
    check(all(o["order_id"] is None for o in call("GET", f"/mrp/runs/{rid}")["orders"] if o["item_code"] == "CHAN"), "xoá đơn mua: lệnh dự kiến chưa chuyển")

    # 6) Định mức vòng lặp.
    call("PUT", f"/boms/{van}", {"lines": [{"material_id": ban, "quantity": 1, "loss_rate": 0, "note": None}]})
    code, msg = None, None
    try:
        urllib.request.urlopen(urllib.request.Request(B + "/mrp/runs", method="POST", headers=dict(H, **{"Content-Type": "application/json"}),
                                                      data=json.dumps({"date": "2026-12-14", "to": "2027-02-28"}).encode()))
    except urllib.error.HTTPError as ex:
        code, msg = ex.code, json.loads(ex.read().decode())["message"]
    check(code == 400 and msg.endswith(": BAN, MAT, VAN."), f"định mức vòng lặp: chỉ nêu mặt hàng trong vòng ({msg})")
    call("PUT", f"/boms/{van}", {"lines": []})
    if step == "ui":
        print("cid", cid, "run", r6["id"])
        sys.exit(0)
    call("DELETE", f"/mrp/runs/{r5['id']}")
    st["runs"].remove(r5["id"]); save()
    call("DELETE", f"/mrp-forecasts/{fc}")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from mrp_runs where company_id = {cid}; delete from mrp_forecasts where company_id = {cid}; "
                  f"delete from production_orders where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from item_boms where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
