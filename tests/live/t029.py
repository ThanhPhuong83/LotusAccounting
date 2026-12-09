import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state029.json")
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


def hd(date, partner, lines, sp=None, order=None):
    return {"voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban hang", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp}


def order(kind, date, partner, lines, sp=None, valid=None, src=None, delivery=None):
    return {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": "open",
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10} for i, q, p in lines],
            "currency": "VND", "exchange_rate": 1, "valid_until": valid, "salesperson_id": sp, "source_order_id": src}


if step == "run":
    cid = call("POST", "/companies", {"code": "T029", "name": "Don vi thu Ban hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Nhân viên"],
                         [["KH01", "Khach A", "x", "", ""], ["KH02", "Khach B", "x", "", ""], ["NCC01", "NCC", "", "x", ""],
                          ["NV01", "Nguyen Van Ban", "", "", "x"], ["NV02", "Tran Thi Hang", "", "", "x"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    check(sql(f"select count(*) from partners where company_id = {cid} and is_employee") == "2", "2 nhân viên")
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Mã nhóm hàng"],
                      [["A1", "Hang A", "Cái", "Hàng hoá", "NHOMA"], ["B1", "Hang B", "Cái", "Hàng hoá", ""]]), True)
    it = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["A1", "K1", 100, 10_000_000], ["B1", "K1", 50, 5_000_000]]), True)

    # ---- Báo giá
    call("POST", "/orders", order("QT", "2026-12-01", pid["NCC01"], [(it["A1"], 10, 200_000)]), expect=400)
    call("POST", "/orders", order("QT", "2026-12-01", pid["KH01"], [(it["A1"], 10, 200_000)], sp=pid["KH02"]), expect=400)
    call("POST", "/orders", order("QT", "2026-12-01", pid["KH01"], [(it["A1"], 10, 200_000)], valid="2026-11-30"), expect=400)
    qid = call("POST", "/orders", order("QT", "2026-12-01", pid["KH01"], [(it["A1"], 10, 200_000), (it["B1"], 5, 300_000)], sp=pid["NV01"], valid="2026-12-31"))["id"]
    q = [x for x in call("GET", "/orders?kind=QT&from=2026-01-01&to=2026-12-31") if x["id"] == qid][0]
    print("   báo giá:", q["order_no"], q["valid_until"], q["salesperson_name"], q["total_amount"])
    check(q["order_no"].startswith("QT") and str(q["valid_until"]).startswith("2026-12-31") and q["salesperson_name"] == "Nguyen Van Ban"
          and q["total_amount"] == 3_850_000, "báo giá: số QT, hiệu lực, NV bán hàng, tổng 3,5tr + 10% VAT")
    check(len(call("GET", "/orders?kind=SO&from=2026-01-01&to=2026-12-31")) == 0, "báo giá không lẫn vào đơn đặt hàng")
    ov = call("GET", "/credit/overview")
    kh01 = [x for x in (ov if isinstance(ov, list) else ov.get("rows", [])) if x.get("code", x.get("partner_code")) == "KH01"]
    check(all(x.get("open_orders", 0) == 0 for x in kh01), "báo giá không tính vào đơn đang mở của hạn mức nợ")

    # ---- Chuyển thành đơn
    call("POST", "/orders", order("SO", "2026-12-05", pid["KH02"], [(it["A1"], 10, 200_000)], src=qid), expect=400)
    call("POST", "/orders", order("QT", "2026-12-05", pid["KH01"], [(it["A1"], 10, 200_000)], src=qid), expect=400)
    so = call("POST", "/orders", order("SO", "2026-12-05", pid["KH01"], [(it["A1"], 10, 200_000), (it["B1"], 5, 300_000)], sp=pid["NV01"], src=qid,
                                       delivery="2026-12-06"))["id"]
    call("POST", "/orders", order("SO", "2026-12-05", pid["KH01"], [(it["A1"], 1, 200_000)], src=qid), expect=409)
    q = [x for x in call("GET", "/orders?kind=QT&from=2026-01-01&to=2026-12-31") if x["id"] == qid][0]
    s = [x for x in call("GET", "/orders?kind=SO&from=2026-01-01&to=2026-12-31") if x["id"] == so][0]
    check(q["status"] == "done" and q["converted_order_no"] == s["order_no"] and s["source_order_no"] == q["order_no"], "báo giá chốt → đơn, hai chiều liên kết")

    # ---- Hoá đơn bán có NV bán hàng
    lines = call("GET", f"/orders/{so}")["lines"]
    ola = [l for l in lines if l["item_id"] == it["A1"]][0]["id"]
    call("POST", "/trade-vouchers", hd("2026-12-08", pid["KH01"], [ln(it["A1"], 6, wh, 200_000, ola)], sp=pid["KH02"], order=so), expect=400)
    call("POST", "/trade-vouchers", hd("2026-12-08", pid["KH01"], [ln(it["A1"], 6, wh, 200_000)], order=qid), expect=400)
    h1 = call("POST", "/trade-vouchers", hd("2026-12-08", pid["KH01"], [ln(it["A1"], 6, wh, 200_000, ola)], sp=pid["NV01"], order=so))["id"]
    h2 = call("POST", "/trade-vouchers", hd("2026-12-08", pid["KH02"], [ln(it["B1"], 2, wh, 400_000)], sp=pid["NV02"]))["id"]
    check(sql(f"select salesperson_id from vouchers where id = {h1}") == str(pid["NV01"]), "hoá đơn lưu NV bán hàng")
    check(call("GET", f"/trade-vouchers/{h1}")["header"]["salesperson_id"] == pid["NV01"], "chi tiết hoá đơn trả NV bán hàng")
    reg = call("GET", "/trade-vouchers/lines?type=HD&from=2026-12-01&to=2026-12-31")
    by = {}
    for r in reg:
        by[r["salesperson_name"]] = by.get(r["salesperson_name"], 0) + r["net_amount"]
    print("   doanh số theo NV:", by)
    check(by == {"Nguyen Van Ban": 1_200_000, "Tran Thi Hang": 800_000}, "doanh số theo NV: 1,2tr / 0,8tr")

    # ---- Tình hình thực hiện đơn
    call("GET", "/reports/order-progress?kind=QT", expect=400)
    pr = call("GET", "/reports/order-progress?kind=SO&from=2026-12-01&to=2026-12-31")
    print("   tiến độ:", [(r["item_code"], r["quantity"], r["invoiced_qty"], r["remaining_qty"], r["remaining_value"], r["days_late"], r["vouchers"]) for r in pr])
    a = [r for r in pr if r["item_code"] == "A1"][0]
    b = [r for r in pr if r["item_code"] == "B1"][0]
    check(len(pr) == 2 and a["invoiced_qty"] == 6 and a["remaining_qty"] == 4 and a["remaining_value"] == 800_000 and a["invoiced_value"] == 1_200_000,
          "A1: đặt 10, đã HĐ 6, còn 4 (800 nghìn)")
    check(b["invoiced_qty"] == 0 and b["remaining_value"] == 1_500_000 and a["days_late"] > 0 and a["salesperson_name"] == "Nguyen Van Ban", "B1 chưa HĐ; trễ hạn giao 06/12")
    check(len(call("GET", "/reports/order-progress?kind=SO&from=2026-12-01&to=2026-12-31&status=done")) == 0, "lọc trạng thái")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from mail_settings"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
