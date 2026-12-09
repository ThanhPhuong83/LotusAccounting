import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state019.json")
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


def ln(item, qty, wh, src=None, opening=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": None,
            "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": src, "source_opening_id": opening}


def doc(t, date, lines, header="632"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu 019 {t}", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None}


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T019", "name": "Don vi thu ton theo lo", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    r = imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Tính giá xuất"],
                          [["F1", "Hàng FIFO", "Cái", "Hàng hoá", "Nhập trước xuất trước"], ["D1", "Hàng đích danh", "Cái", "Hàng hoá", "Đích danh"],
                           ["A1", "Hàng bình quân", "Cái", "Hàng hoá", ""]]), True)
    check(r["created"] == 3, "3 mặt hàng")
    ids = dict(x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    head = ["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Số lô", "Ngày nhập lô"]
    bad = [["F1", "K1", 5, 5_000_000, "L-MOI", "01/12/2025"], ["F1", "K1", 5, 6_000_000, "L-CU", "01/11/2025"],
           ["F1", "K1", 1, 1, "L-CU", ""], ["A1", "K1", 1, 1, "", "05/11/2025"]]
    r = imp("item-openings", xlsx(head, bad), False)
    errs = [x["message"] for x in r["rows"] if x["action"] == "error"]
    print("   lỗi:", errs)
    check(r["errors"] == 2 and any("Trùng" in e for e in errs) and any("số lô" in e for e in errs), "trùng lô trong tệp + ngày lô không số lô bị báo lỗi")
    good = [["F1", "K1", 5, 5_000_000, "L-MOI", "01/12/2025"], ["F1", "K1", 5, 6_000_000, "L-CU", "01/11/2025"],
            ["D1", "K1", 2, 2_000_000, "D-A", "01/10/2025"], ["D1", "K1", 3, 4_500_000, "D-B", "01/11/2025"],
            ["A1", "K1", 10, 10_000_000, "", ""]]
    r = imp("item-openings", xlsx(head, good), True)
    check(r["applied"] and r["created"] == 5, "nhập 5 dòng tồn đầu kỳ (F1, D1 theo lô; A1 gộp)")
    check(sql(f"select count(*) from item_openings where company_id = {cid}") == "5", "5 dòng trong item_openings")
    # Cập nhật một lô qua import (khớp theo lô)
    r = imp("item-openings", xlsx(head, [["F1", "K1", 5, 5_500_000, "L-MOI", "01/12/2025"]]), True)
    check(r["updated"] == 1 and sql(f"select value from item_openings where company_id = {cid} and lot_no = 'L-MOI'") == "5500000.00", "cập nhật đúng lô L-MOI")

    # Form: thêm lô mới qua POST, cùng mặt hàng × kho
    call("POST", "/item-openings", {"item_id": int(ids["F1"]), "warehouse_id": wh, "quantity": 1, "value": 2_000_000, "lot_no": "L-RE", "lot_date": "2025-12-20"})
    g = call("GET", "/item-openings")
    f1 = [(r["lot_no"], r["quantity"]) for r in g["rows"] if r["item_code"] == "F1"]
    print("   F1:", f1)
    check(len(f1) == 3, "F1 có 3 lô")

    # FIFO: lô cũ L-CU (01/11, 1.200.000/c) trước → xuất 6 = 5×1.200.000 + 1×1.100.000
    xk = call("POST", "/trade-vouchers", doc("XK", "2026-01-10", [ln(int(ids["F1"]), 6, wh)]))
    v = call("GET", f"/trade-vouchers/{xk['id']}")
    print("   XK FIFO 6:", v["lines"][0]["cost_amount"])
    check(float(v["lines"][0]["cost_amount"]) == 7_100_000, "FIFO lấy lô cũ trước (7.100.000)")

    # Đích danh: danh sách lô hiện số lô
    lots = call("GET", f"/inventory/lots?itemId={ids['D1']}&date=2026-01-31")
    print("   lô D1:", [(l["voucher_no"], str(l["voucher_date"])[:10], l["remaining"]) for l in lots])
    check(any("D-B" in l["voucher_no"] for l in lots) and len(lots) == 2, "lô đích danh hiện số lô")
    ob = [l for l in lots if "D-B" in l["voucher_no"]][0]
    xd = call("POST", "/trade-vouchers", doc("XK", "2026-01-11", [ln(int(ids["D1"]), 2, wh, opening=ob["source_opening_id"])]))
    v = call("GET", f"/trade-vouchers/{xd['id']}")
    print("   XK đích danh:", v["lines"][0]["cost_amount"], v["lines"][0].get("source_opening_label"))
    check(float(v["lines"][0]["cost_amount"]) == 3_000_000 and "D-B" in (v["lines"][0].get("source_opening_label") or ""), "xuất đúng lô D-B (1.500.000/c)")
    # Không giảm lô D-B dưới số đã xuất
    call("POST", "/item-openings", {"item_id": int(ids["D1"]), "warehouse_id": wh, "quantity": 1, "value": 1_500_000, "lot_no": "D-B", "lot_date": "2025-11-01"}, 400)
    # Lô D-A vẫn sửa được
    call("POST", "/item-openings", {"item_id": int(ids["D1"]), "warehouse_id": wh, "quantity": 2, "value": 2_200_000, "lot_no": "D-A", "lot_date": "2025-10-01"})
    # Bình quân: tồn gộp
    xa = call("POST", "/trade-vouchers", doc("XK", "2026-01-12", [ln(int(ids["A1"]), 4, wh)]))
    v = call("GET", f"/trade-vouchers/{xa['id']}")
    check(float(v["lines"][0]["cost_amount"]) == 4_000_000, "bình quân không đổi (4.000.000)")
    oh = {r["item_id"]: r["quantity"] for r in call("GET", "/inventory/on-hand?date=2026-01-31")}
    print("   tồn cuối:", oh)
    check(float(oh[int(ids["F1"])]) == 5 and float(oh[int(ids["D1"])]) == 3, "tồn cuối F1=5, D1=3")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from item_openings"), sql("select count(*) from items"))
    if os.path.exists(SP):
        os.remove(SP)
