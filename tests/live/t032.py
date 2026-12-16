import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state032.json")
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


def stockdoc(t, date, lines, header):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Xuat", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None}


if step == "run":
    cid = call("POST", "/companies", {"code": "T032", "name": "Don vi thu Gia thanh", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho NVL"], ["K2", "Kho thành phẩm"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại"],
                      [["M1", "Vai", "m", "Nguyên vật liệu"], ["M2", "Chi", "cuộn", "Nguyên vật liệu"], ["P1", "Ao so mi", "Cái", "Thành phẩm"],
                       ["P2", "Quan", "Cái", "Thành phẩm"], ["S1", "Gia cong", "Lần", "Dịch vụ"]]), True)
    it = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    wh = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["M1", "K1", 100, 10_000_000], ["M2", "K1", 50, 1_000_000]]), True)

    # ---- Định mức
    call("PUT", f"/boms/{it['P1']}", {"lines": [{"material_id": it["M1"], "quantity": 2}, {"material_id": it["M1"], "quantity": 1}]}, expect=400)
    call("PUT", f"/boms/{it['P1']}", {"lines": [{"material_id": it["P1"], "quantity": 2}]}, expect=400)
    call("PUT", f"/boms/{it['P1']}", {"lines": [{"material_id": it["S1"], "quantity": 2}]}, expect=400)
    call("PUT", f"/boms/{it['P1']}", {"lines": [{"material_id": it["M1"], "quantity": 2, "loss_rate": 100}]}, expect=400)
    call("PUT", f"/boms/{it['P1']}", {"lines": [{"material_id": it["M1"], "quantity": 0}]}, expect=400)
    call("PUT", f"/boms/{it['P1']}", {"lines": [{"material_id": it["M1"], "quantity": 2, "loss_rate": 5}, {"material_id": it["M2"], "quantity": 1}]})
    call("PUT", f"/boms/{it['P2']}", {"lines": [{"material_id": it["M1"], "quantity": 1}]})
    b = call("GET", "/boms")
    check(len(b) == 3 and [x["gross_quantity"] for x in b if x["product_code"] == "P1" and x["material_code"] == "M1"] == [2.1], "3 dòng định mức, M1 cho P1 = 2 × 1,05")
    call("PUT", f"/boms/{it['P2']}", {"reason": "Thử đổi", "lines": [{"material_id": it["M1"], "quantity": 1.2}]})
    check(sql(f"select trim_scale(quantity) from bom_norms where product_id = {it['P2']}") == "1.2", "sửa định mức = thay toàn bộ dòng")

    # ---- NVL cần xuất
    ex = {r["item_code"]: (r["quantity"], r["on_hand"], r["shortage"]) for r in call("POST", "/boms/explode", {"warehouse_id": wh["K1"], "products": [{"item_id": it["P1"], "quantity": 10}, {"item_id": it["P2"], "quantity": 5}]})}
    print("   NVL cần:", ex)
    check(ex == {"M1": (27, 100, 0), "M2": (10, 50, 0)}, "M1 = 10×2,1 + 5×1,2 = 27; M2 = 10")
    ex = {r["item_code"]: r["shortage"] for r in call("POST", "/boms/explode", {"warehouse_id": wh["K1"], "products": [{"item_id": it["P1"], "quantity": 100}]})}
    check(ex == {"M1": 110, "M2": 50}, "kế hoạch lớn: thiếu M1 110, M2 50")
    call("POST", "/boms/explode", {"products": [{"item_id": it["M2"], "quantity": 1}]}, expect=400)
    call("POST", "/boms/explode", {"products": []}, expect=400)

    # ---- Phát sinh tháng 11: xuất NVL 621, nhân công 622, tính giá thành
    call("POST", "/trade-vouchers", stockdoc("XK", "2026-11-10", [ln(it["M1"], 30, wh["K1"]), ln(it["M2"], 9, wh["K1"])], "621"))
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-11-20", "posting_date": "2026-11-20", "partner_id": None,
        "partner_name": None, "partner_address": None, "contact_person": None, "description": "Luong CN", "currency": "VND", "exchange_rate": 1,
        "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": "622", "credit_account": "3341", "amount": 5_000_000, "description": "Luong", "partner_id": None, "job_id": None}]})
    body = {"year": 2026, "month": 11, "wip_closing": 0, "mode": "simple", "alloc_method": "coefficient", "wip_method": "manual",
            "products": [{"item_id": it["P1"], "warehouse_id": wh["K2"], "quantity": 10, "coefficient": 1}, {"item_id": it["P2"], "warehouse_id": wh["K2"], "quantity": 5, "coefficient": 1}]}
    call("POST", "/costing/run", body)

    mu = call("GET", "/reports/material-usage?from=2026-11-01&to=2026-11-30")
    m = {x["item_code"]: (x["standard_qty"], x["actual_qty"], x["diff_qty"], x["standard_value"], x["actual_value"], x["diff_value"]) for x in mu["materials"]}
    print("   NVL thực tế / định mức:", m, [(p["item_code"], p["quantity"], p["has_bom"]) for p in mu["products"]])
    check(m["M1"] == (27, 30, 3, 2_700_000, 3_000_000, 300_000) and m["M2"] == (10, 9, -1, 200_000, 180_000, -20_000),
          "M1 vượt 3 m (300 nghìn), M2 tiết kiệm 1 cuộn (20 nghìn)")
    check(len(mu["products"]) == 2 and all(p["has_bom"] for p in mu["products"]), "thành phẩm nhập kho P1 10, P2 5")

    ch = call("GET", "/reports/cost-history?year=2026")
    print("   giá thành:", ch["months"], [(p["item_code"], p["quantity"], p["amount"], p["unit_cost"]) for p in ch["products"]])
    mo = ch["months"][0]
    check(len(ch["months"]) == 1 and mo["month"] == 11 and mo["c621"] == 3_180_000 and mo["c622"] == 5_000_000 and mo["total"] == 8_180_000,
          "tháng 11: 621 = 3,18tr, 622 = 5tr, tổng giá thành 8,18tr")
    p1 = [p for p in ch["products"] if p["item_code"] == "P1"][0]
    check(p1["quantity"] == 10 and round(p1["amount"] + [p for p in ch["products"] if p["item_code"] == "P2"][0]["amount"]) == 8_180_000, "giá thành P1 + P2 = tổng")
    check(call("GET", "/reports/cost-history?year=2025")["months"] == [], "năm chưa tính: rỗng")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from stocktakes where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from items"), sql("select count(*) from boms"),
          sql("select count(*) from period_jobs"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
