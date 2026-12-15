import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state030.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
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


def imp(kind, content, apply, replace=False):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace={'true' if replace else 'false'}", files=(f"{kind}.xlsx", content))



def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

def ln(item, qty, wh, price=None, ol=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None, "order_line_id": ol,
            "source_line_id": None, "source_opening_id": None}


def hd(date, partner, lines, sp=None, order=None, t="HD"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Chung tu", "header_account": "131" if t == "HD" else "331",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp}


def order(kind, date, partner, lines, sp=None, valid=None, src=None, delivery=None):
    return {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": "open",
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10} for i, q, p in lines],
            "currency": "VND", "exchange_rate": 1, "valid_until": valid, "salesperson_id": sp, "source_order_id": src}


if step == "run":
    cid = call("POST", "/companies", {"code": "T030", "name": "Don vi thu Mua hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"],
                         [["KH01", "Khach A", "x", ""], ["NCC01", "NCC Mot", "", "x"], ["NCC02", "NCC Hai", "", "x"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Tồn tối thiểu", "Tồn tối đa"],
                      [["A1", "Hang A", "Cái", "Hàng hoá", 10, 50], ["B1", "Hang B", "Cái", "Hàng hoá", 20, ""], ["C1", "Hang C", "Cái", "Hàng hoá", 5, 30],
                       ["S1", "Dich vu", "Lần", "Dịch vụ", 5, ""]]), True)
    check(sql(f"select max_stock from items where company_id = {cid} and code = 'A1'") == "50.000", "nhập Excel cột Tồn tối đa")
    it = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    a = [x for x in call("GET", "/items") if x["code"] == "A1"][0]
    call("PUT", f"/items/{a['id']}", {**a, "max_stock": 5}, expect=400)
    call("PUT", f"/items/{a['id']}", {**a, "supplier_id": pid["KH01"]}, expect=400)
    call("PUT", f"/items/{a['id']}", {**a, "supplier_id": pid["NCC01"]})
    check([x for x in call("GET", "/items") if x["code"] == "A1"][0]["supplier_name"] == "NCC Mot", "gán NCC thường mua cho A1")
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["A1", "K1", 8, 400_000], ["B1", "K1", 30, 3_000_000], ["C1", "K1", 10, 100_000]]), True)
    call("POST", "/trade-vouchers", hd("2026-12-02", pid["NCC02"], [ln(it["B1"], 10, wh, 100_000)], t="MH"))
    call("POST", "/trade-vouchers", hd("2026-12-03", pid["NCC01"], [ln(it["B1"], 5, wh, 120_000)], t="MH"))
    call("POST", "/trade-vouchers", hd("2026-12-04", pid["NCC02"], [ln(it["A1"], 2, wh, 50_000)], t="MH"))
    call("POST", "/orders", order("SO", "2026-12-05", pid["KH01"], [(it["A1"], 6, 90_000), (it["B1"], 30, 150_000)]))
    call("POST", "/orders", order("PO", "2026-12-05", pid["NCC01"], [(it["A1"], 2, 50_000)]))

    re_ = call("GET", "/purchase/reorder")
    got = {r["item_code"]: (r["on_hand"], r["on_order"], r["reserved"], r["available"], r["suggest_qty"], r["supplier_code"], r["unit_price"]) for r in re_}
    print("   gợi ý:", got)
    check(set(got) == {"A1", "B1"}, "chỉ A1, B1 dưới tồn tối thiểu (C1 đủ, dịch vụ bỏ qua)")
    check(got["A1"][:5] == (10, 2, 6, 6, 44) and got["A1"][5] == "NCC01" and got["A1"][6] == 50_000,
          "A1: tồn 10 + đặt mua 2 − đặt bán 6 = 6 → đặt 44 lên tối đa 50; NCC thường mua NCC01, giá lần trước 50 nghìn")
    check(got["B1"][3:] == (15, 5, "NCC01", 120_000), "B1: khả dụng 15 → đặt 5 lên tối thiểu 20; NCC lần mua gần nhất")

    # Hoá đơn bán nháp theo đơn: chưa xuất kho → vẫn tính là hàng đặt bán chưa giao (chỉ chứng từ đã ghi sổ mới trừ).
    so_a1 = int(sql(f"select ol.id from order_lines ol join orders o on o.id = ol.order_id where o.company_id = {cid} and o.kind = 'SO' and ol.item_id = {it['A1']}"))
    so_id = int(sql(f"select id from orders where company_id = {cid} and kind = 'SO'"))
    dr = call("POST", "/trade-vouchers", {**hd("2026-12-06", pid["KH01"], [ln(it["A1"], 6, wh, 90_000, so_a1)], order=so_id), "post": False})["id"]
    a1 = [r for r in call("GET", "/purchase/reorder") if r["item_code"] == "A1"][0]
    check((a1["reserved"], a1["suggest_qty"]) == (6, 44), "hoá đơn bán nháp theo đơn: đặt bán chưa giao vẫn 6, gợi ý vẫn 44")
    call("DELETE", f"/trade-vouchers/{dr}")
    call("POST", "/purchase/reorder/orders", {"order_date": "2026-12-08", "items": [{"item_id": it["A1"], "supplier_id": None, "quantity": 44, "unit_price": 50_000}]}, expect=400)
    call("POST", "/purchase/reorder/orders", {"order_date": "2026-12-08", "items": [{"item_id": it["A1"], "supplier_id": pid["NCC01"], "quantity": 1, "unit_price": 1},
                                                                               {"item_id": it["A1"], "supplier_id": pid["NCC01"], "quantity": 1, "unit_price": 1}]}, expect=400)
    call("POST", "/purchase/reorder/orders", {"order_date": "2026-12-08", "items": [{"item_id": it["A1"], "supplier_id": pid["KH01"], "quantity": 1, "unit_price": 1}]}, expect=400)
    before = sql(f"select count(*) from orders where company_id = {cid}")
    res = call("POST", "/purchase/reorder/orders", {"order_date": "2026-12-08", "delivery_date": "2026-12-15",
        "items": [{"item_id": it["A1"], "supplier_id": pid["NCC01"], "quantity": 44, "unit_price": 50_000}, {"item_id": it["B1"], "supplier_id": pid["NCC02"], "quantity": 5, "unit_price": 100_000}]})
    print("   đơn:", res)
    check(len(res) == 2 and [r["supplier_code"] for r in res] == ["NCC01", "NCC02"] and res[0]["total"] == 2_200_000 and res[1]["total"] == 500_000,
          "2 đơn mua theo NCC, thuế theo mặt hàng (nhập không ghi thuế suất = KCT)")
    check(int(sql(f"select count(*) from orders where company_id = {cid}")) == int(before) + 2, "đã lưu 2 đơn")
    check(call("GET", "/purchase/reorder") == [], "sau khi đặt: hết gợi ý")
    pr = call("GET", "/reports/order-progress?kind=PO&from=2026-12-01&to=2026-12-31")
    check(len(pr) == 3 and sum(r["remaining_qty"] for r in pr) == 51, "tình hình đơn mua: 3 dòng, còn 51")

    pp = call("GET", "/reports/purchase-prices?from=2026-12-01&to=2026-12-31")
    b = sorted((r["supplier_code"], r["avg_price"], r["best_avg"], r["suppliers"]) for r in pp if r["item_code"] == "B1")
    print("   giá B1:", b)
    check(b == [("NCC01", 120_000, 100_000, 2), ("NCC02", 100_000, 100_000, 2)], "giá mua B1: NCC02 rẻ nhất 100 nghìn, NCC01 120 nghìn")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
