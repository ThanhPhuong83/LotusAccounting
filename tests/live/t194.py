# Thử live (150): vị trí trong kho trên phiếu tự lập — lệnh lắp ráp / tháo dỡ (vị trí hàng chính + từng linh kiện, kiểm vị trí thuộc kho, tồn vị trí không âm,
# kho bắt buộc ghi vị trí chặn khi thực hiện), nhập kho thành phẩm do Tính giá thành lập (vị trí từng thành phẩm).
# Chạy: python -I tests/live/t194.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state194.json")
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



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def imp(kind, headers, rows, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false",
                files=(f"{kind}.xlsx", xlsx(headers, rows), "application/octet-stream"))




def order(kind, product, qty, wh, bin_id, lines, expect=200):
    return call("POST", "/assembly-orders", {"kind": kind, "order_date": "2026-01-10", "product_id": product, "quantity": qty, "warehouse_id": wh, "bin_id": bin_id,
                                             "description": None, "lines": lines}, expect=expect)


def ln(item, qty, wh, bin_id):
    return {"item_id": item, "quantity": qty, "warehouse_id": wh, "bin_id": bin_id}


def binq():
    rows = call("GET", "/reports/bin-stock?date=2026-12-31")
    return {(x["bin_code"] or "-", x["item_code"]): float(x["quantity"]) for x in rows}


if step == "run":
    cid = call("POST", "/companies", {"code": "T194", "name": "Don vi thu vi tri phieu tu lap", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", ["Mã kho", "Tên kho"], [["KHO2", "Kho hai"]])
    imp("items", ["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Giá mua"], [["LK1", "Linh kien 1", "Cái", "Hàng hoá", 100000], ["LK2", "Linh kien 2", "Cái", "Hàng hoá", 50000],
                                                                         ["SP", "San pham", "Bộ", "Thành phẩm", ""]])
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    W = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouses where company_id = {cid}").splitlines())}
    imp("item-openings", ["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["LK1", "KHO1", 10, 1000000], ["LK2", "KHO1", 10, 500000]])
    imp("warehouse-bins", ["Mã kho", "Mã vị trí"], [["KHO1", "A1"], ["KHO1", "A2"], ["KHO2", "B1"]])
    r = imp("bin-placements", ["Mã kho", "Mã vị trí", "Mã hàng", "Số lượng"], [["KHO1", "A1", "LK1", 10], ["KHO1", "A2", "LK2", 10]])
    check(r["applied"], "xếp linh kiện vào A1 / A2")
    BN = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from warehouse_bins where company_id = {cid}").splitlines())}

    # 1) Lệnh lắp ráp: kiểm vị trí thuộc kho.
    order("assemble", I["SP"], 2, W["KHO1"], BN["B1"], [ln(I["LK1"], 2, W["KHO1"], BN["A1"])], expect=400)
    order("assemble", I["SP"], 2, W["KHO1"], BN["A2"], [ln(I["LK1"], 2, W["KHO1"], BN["B1"])], expect=400)
    r = order("assemble", I["SP"], 2, W["KHO1"], BN["A2"], [ln(I["LK1"], 2, W["KHO1"], BN["A1"]), ln(I["LK2"], 4, W["KHO1"], BN["A2"])])
    d = call("GET", f"/assembly-orders/{r['id']}")
    check(d["bin_code"] == "A2" and [l["bin_code"] for l in d["lines"]] == ["A1", "A2"], "lệnh lưu vị trí hàng chính + linh kiện")
    lst = call("GET", "/assembly-orders")
    check(lst[0]["bin_code"] == "A2", "danh sách lệnh có vị trí")
    x = call("POST", f"/assembly-orders/{r['id']}/execute", {"date": None, "post": True})
    xk = sql(f"select string_agg(b.code, ',' order by l.line_no) from trade_lines l join warehouse_bins b on b.id = l.bin_id where l.voucher_id = {x['out_voucher_id']}")
    nk = sql(f"select string_agg(b.code, ',' order by l.line_no) from trade_lines l join warehouse_bins b on b.id = l.bin_id where l.voucher_id = {x['in_voucher_id']}")
    check(xk == "A1,A2" and nk == "A2", f"phiếu xuất / nhập mang vị trí ({xk} / {nk})")
    q = binq()
    check(q.get(("A1", "LK1")) == 8 and q.get(("A2", "LK2")) == 6 and q.get(("A2", "SP")) == 2, f"tồn vị trí sau lắp ráp {q}")

    # 2) Lấy linh kiện ở vị trí không có hàng → chặn (kho vẫn đủ).
    r2 = order("assemble", I["SP"], 1, W["KHO1"], None, [ln(I["LK1"], 1, W["KHO1"], BN["A2"])])
    e = call("POST", f"/assembly-orders/{r2['id']}/execute", {"date": None, "post": True}, expect=400)
    check(sql(f"select status from assembly_orders where id = {r2['id']}") == "draft", "vị trí thiếu hàng: lệnh không thực hiện")
    # 3) Kho bắt buộc ghi vị trí: lệnh không ghi vị trí bị chặn khi thực hiện.
    sql(f"update warehouses set require_bin = true where id = {W['KHO1']}")
    r3 = order("assemble", I["SP"], 1, W["KHO1"], BN["A2"], [ln(I["LK1"], 1, W["KHO1"], None)])
    call("POST", f"/assembly-orders/{r3['id']}/execute", {"date": None, "post": True}, expect=400)
    call("PUT", f"/assembly-orders/{r3['id']}", {"kind": "assemble", "order_date": "2026-01-10", "product_id": I["SP"], "quantity": 1, "warehouse_id": W["KHO1"],
                                                "bin_id": BN["A2"], "description": None, "lines": [ln(I["LK1"], 1, W["KHO1"], BN["A1"])]})
    call("POST", f"/assembly-orders/{r3['id']}/execute", {"date": None, "post": True})
    sql(f"update warehouses set require_bin = false where id = {W['KHO1']}")
    call("DELETE", f"/assembly-orders/{r2['id']}")

    # 4) Tháo dỡ: lấy SP ở A2, linh kiện để về A1.
    r4 = order("disassemble", I["SP"], 1, W["KHO1"], BN["A2"], [ln(I["LK1"], 1, W["KHO1"], BN["A1"]), ln(I["LK2"], 2, W["KHO1"], BN["A1"])])
    call("POST", f"/assembly-orders/{r4['id']}/execute", {"date": None, "post": True})
    q = binq()
    check(q.get(("A1", "LK1")) == 8 and q.get(("A1", "LK2")) == 2 and q.get(("A2", "SP")) == 2, f"tồn vị trí sau tháo dỡ {q}")
    call("POST", f"/assembly-orders/{r4['id']}/undo", {})
    q = binq()
    check(q.get(("A1", "LK2")) is None and q.get(("A2", "SP")) == 3, f"huỷ thực hiện trả lại vị trí {q}")

    # 5) Tính giá thành: thành phẩm nhập kho vào vị trí chọn.
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-01-20", "posting_date": "2026-01-20", "partner_id": None,
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                               "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "622", "credit_account": "3341", "amount": 1000000, "description": "CP 622", "partner_id": None,
                                          "job_id": None, "vat_rate": None, "vat_base": None}]})
    run = {"year": 2026, "month": 1, "wip_closing": 0, "mode": "simple", "alloc_method": "coefficient", "wip_method": "manual", "shared_basis": "direct",
           "products": [{"item_id": I["SP"], "warehouse_id": None, "quantity": 5, "coefficient": 1, "norm_cost": None, "bin_id": BN["B1"]}]}
    call("POST", "/costing/run", run, expect=400)
    run["products"][0]["bin_id"] = BN["A1"]
    r = call("POST", "/costing/run", run)
    nk = sql(f"select string_agg(b.code, ',') from trade_lines l join warehouse_bins b on b.id = l.bin_id where l.voucher_id = {r['nk_voucher_id']}")
    check(nk == "A1" and binq().get(("A1", "SP")) == 5, f"nhập thành phẩm tính giá thành vào A1 ({nk})")
    info = call("GET", "/costing?year=2026&month=1")
    check(info["run"]["detail"]["products"][0]["bin_id"] == BN["A1"], "kết quả tính lưu vị trí (mở lại màn)")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from costing_elements where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from bin_moves where company_id = {cid}; "
                  f"delete from item_openings where company_id = {cid}; delete from warehouse_bins where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
