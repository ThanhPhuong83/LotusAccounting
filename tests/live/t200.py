# Thử live (153): serial trên phiếu tự lập — lệnh lắp ráp / tháo dỡ (serial hàng chính + từng linh kiện, kiểm khi lưu, ghi sổ thiếu serial bị chặn,
# hàng đích danh chia lô thì serial chia theo thứ tự, huỷ thực hiện kiểm chuỗi serial), nhập kho thành phẩm do Tính giá thành lập (serial từng thành phẩm,
# tính lại sau khi serial đã bán vẫn được nếu giữ serial đó).
# Chạy: python -I tests/live/t200.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state200.json")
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





def order(kind, product, qty, lines, serials=None, expect=200, oid=None, date="2026-01-10"):
    b = {"kind": kind, "order_date": date, "product_id": product, "quantity": qty, "warehouse_id": W, "bin_id": None,
         "description": None, "lines": lines, "serials": serials}
    return call("PUT" if oid else "POST", f"/assembly-orders/{oid}" if oid else "/assembly-orders", b, expect=expect)


def ln(item, qty, serials=None):
    return {"item_id": item, "quantity": qty, "warehouse_id": W, "bin_id": None, "serials": serials}


def execute(oid, expect=200, post=True):
    return call("POST", f"/assembly-orders/{oid}/execute", {"date": None, "post": post}, expect=expect)


def status(item):
    return {x["serial_no"]: x["status"] for x in call("GET", f"/serials?itemId={item}")}


def vserials(vid):
    return [(float(l["quantity"]), sorted(l.get("serials") or [])) for l in call("GET", f"/trade-vouchers/{vid}")["lines"]]


def costing(serials, expect=200):
    run = {"year": 2026, "month": 1, "wip_closing": 0, "mode": "simple", "alloc_method": "coefficient", "wip_method": "manual", "shared_basis": "direct",
           "products": [{"item_id": I["TP"], "warehouse_id": None, "quantity": 2, "coefficient": 1, "norm_cost": None, "bin_id": None, "serials": serials}]}
    return call("POST", "/costing/run", run, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T200", "name": "Don vi thu serial lap rap gia thanh", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    W = int(sql(f"select id from warehouses where company_id = {cid} order by id limit 1"))
    k1 = sql(f"select code from warehouses where id = {W}")
    call("POST", "/partners", {"code": "KH01", "name": "Khach mot", "is_customer": True, "is_active": True})
    call("POST", "/partners", {"code": "NCC01", "name": "NCC mot", "is_supplier": True, "is_active": True})
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    I = {}
    I["LK"] = call("POST", "/items", dict(base, code="LK", name="Linh kien serial", track_serial=True))["id"]
    I["OC"] = call("POST", "/items", dict(base, code="OC", name="Oc vit"))["id"]
    I["SP"] = call("POST", "/items", dict(base, code="SP", name="May lap rap", track_serial=True, warranty_months=12))["id"]
    I["BO"] = call("POST", "/items", dict(base, code="BO", name="Bo khong serial"))["id"]
    I["DD"] = call("POST", "/items", dict(base, code="DD", name="Linh kien dich danh", track_serial=True, cost_method="specific"))["id"]
    I["TP"] = call("POST", "/items", dict(base, code="TP", name="Thanh pham serial", item_type="finished", track_serial=True))["id"]
    imp("item-openings", ["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Danh sách serial"],
        [["LK", k1, 4, 4_000_000, "L1,L2,L3,L4"], ["OC", k1, 10, 100_000, None], ["TP", k1, 3, 1_500_000, "O1,O2,O3"]])
    r = call("POST", f"/trade-import?apply=true&post=true", files=("ct.xlsx", xlsx(
        ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Mã hàng", "Mã kho", "Mã kho nhận", "Số lượng", "Đơn giá", "Thuế suất GTGT", "Chứng từ gốc", "Serial"],
        [["MH", "MH01", "02/01/2026", "NCC01", "DD", k1, None, 2, 1_000_000, 10, None, "P1,P2"],
         ["MH", "MH02", "03/01/2026", "NCC01", "DD", k1, None, 2, 1_200_000, 10, None, "P3,P4"]]), "application/octet-stream"))
    check(r["applied"], "mua 2 lô hàng đích danh có serial")

    # 1) Kiểm khi lưu lệnh: serial cho hàng không theo dõi serial, nhiều serial hơn số lượng, trùng.
    order("assemble", I["BO"], 1, [ln(I["OC"], 1)], serials=["X1"], expect=400)
    order("assemble", I["SP"], 1, [ln(I["OC"], 1)], serials=["S1", "S2"], expect=400)
    order("assemble", I["SP"], 1, [ln(I["OC"], 1, ["Z1"])], expect=400)
    order("assemble", I["SP"], 2, [ln(I["LK"], 1, ["L1", "L2"])], expect=400)
    order("assemble", I["SP"], 2, [ln(I["LK"], 2, ["L1", "L1"])], expect=400)

    # 2) Lắp ráp: lệnh lưu thiếu serial được (nháp), ghi sổ khi thực hiện thì chặn; đủ serial → phiếu xuất / nhập mang serial.
    o1 = order("assemble", I["SP"], 2, [ln(I["LK"], 2, ["L1", "L2"]), ln(I["OC"], 4)], serials=["S1"])["id"]
    d = call("GET", f"/assembly-orders/{o1}")
    check(d["serials"] == ["S1"] and d["track_serial"] and d["lines"][0]["serials"] == ["L1", "L2"] and d["lines"][0]["track_serial"]
          and not d["lines"][1]["track_serial"], "lệnh lưu serial hàng chính + linh kiện")
    execute(o1, expect=400)
    check(sql(f"select status from assembly_orders where id = {o1}") == "draft", "thiếu serial thành phẩm: lệnh chưa thực hiện")
    order("assemble", I["SP"], 2, [ln(I["LK"], 2), ln(I["OC"], 4)], serials=["S1", "S2"], oid=o1)
    execute(o1, expect=400)
    check(sql(f"select status from assembly_orders where id = {o1}") == "draft", "thiếu serial linh kiện: lệnh chưa thực hiện")
    order("assemble", I["SP"], 2, [ln(I["LK"], 2, ["L1", "L9"]), ln(I["OC"], 4)], serials=["S1", "S2"], oid=o1)
    execute(o1, expect=400)
    order("assemble", I["SP"], 2, [ln(I["LK"], 2, ["L1", "L2"]), ln(I["OC"], 4)], serials=["S1", "S2"], oid=o1)
    x = execute(o1)
    check(vserials(x["out_voucher_id"]) == [(2.0, ["L1", "L2"]), (4.0, [])], f"phiếu xuất linh kiện mang serial {vserials(x['out_voucher_id'])}")
    check(vserials(x["in_voucher_id"]) == [(2.0, ["S1", "S2"])], "phiếu nhập hàng lắp ráp mang serial")
    s = status(I["LK"])
    check(s == {"L1": "issued", "L2": "issued", "L3": "in_stock", "L4": "in_stock"}, f"linh kiện L1/L2 đã xuất {s}")
    check(status(I["SP"]) == {"S1": "in_stock", "S2": "in_stock"}, "S1/S2 đang tồn")
    # Thực hiện chưa ghi sổ: thiếu serial vẫn lưu (bổ sung trên phiếu rồi ghi sổ).
    o0 = order("assemble", I["SP"], 1, [ln(I["LK"], 1)])["id"]
    x0 = execute(o0, post=False)
    check(sql(f"select posted_at is null from vouchers where id = {x0['in_voucher_id']}") == "t", "thực hiện chưa ghi sổ: không cần serial")
    call("DELETE", f"/assembly-orders/{o0}")

    # 3) Tháo dỡ (ngày sau — cùng ngày thì nhập tính trước xuất): lấy S1 ra, linh kiện L1 nhập lại; huỷ lắp ráp khi S1 đã tháo → chặn; huỷ tháo dỡ trả lại.
    order("disassemble", I["SP"], 1, [ln(I["LK"], 1, ["L3"])], serials=["S1"], date="2026-01-15")
    o2 = call("GET", "/assembly-orders")[0]["id"]
    x2 = execute(o2, expect=400)
    order("disassemble", I["SP"], 1, [ln(I["LK"], 1, ["L1"]), ln(I["OC"], 2)], serials=["S1"], oid=o2, date="2026-01-15")
    x2 = execute(o2)
    check(vserials(x2["out_voucher_id"]) == [(1.0, ["S1"])], "phiếu xuất tháo dỡ mang serial hàng")
    check(status(I["SP"]) == {"S1": "issued", "S2": "in_stock"} and status(I["LK"])["L1"] == "in_stock", "tháo dỡ: S1 xuất, L1 về kho")
    call("POST", f"/assembly-orders/{o1}/undo", {}, expect=400)
    call("POST", f"/assembly-orders/{o2}/undo", {})
    check(status(I["SP"])["S1"] == "in_stock" and status(I["LK"])["L1"] == "issued", "huỷ tháo dỡ: S1 về kho, L1 đã xuất")
    call("POST", f"/assembly-orders/{o1}/undo", {})
    check(status(I["LK"])["L1"] == "in_stock" and all(v == "new" for v in status(I["SP"]).values()), f"huỷ lắp ráp: linh kiện về kho {status(I['SP'])}")

    # 4) Hàng đích danh: dòng linh kiện tự chia lô → serial chia theo thứ tự.
    o3 = order("assemble", I["BO"], 1, [ln(I["DD"], 3, ["P1", "P2", "P3"])])["id"]
    x3 = execute(o3)
    check(vserials(x3["out_voucher_id"]) == [(2.0, ["P1", "P2"]), (1.0, ["P3"])], f"chia lô + serial {vserials(x3['out_voucher_id'])}")
    d = call("GET", f"/assembly-orders/{o3}")
    check([l["serials"] for l in d["lines"]] == [["P1", "P2"], ["P3"]], "lệnh sau chia lô giữ serial từng dòng")

    # 5) Tính giá thành: thành phẩm có serial; thiếu → chặn; tính lại sau khi đã bán serial ở tháng sau vẫn được nếu giữ serial đó.
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-01-20", "posting_date": "2026-01-20", "partner_id": None,
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                               "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "622", "credit_account": "3341", "amount": 1000000, "description": "CP 622", "partner_id": None,
                                          "job_id": None, "vat_rate": None, "vat_base": None}]})
    costing(["F1"], expect=400)
    costing(["F1", "F1"], expect=400)
    r = costing(["F1", "F2"])
    check(vserials(r["nk_voucher_id"]) == [(2.0, ["F1", "F2"])], "phiếu nhập thành phẩm mang serial")
    info = call("GET", "/costing?year=2026&month=1")
    check(info["run"]["detail"]["products"][0]["serials"] == ["F1", "F2"], "kết quả tính lưu serial (mở lại màn)")
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    hd = call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": "2026-02-05", "posting_date": "2026-02-05", "partner_id": kh,
        "partner_name": None, "partner_address": None, "contact_person": None, "description": "Ban F1", "header_account": None, "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": I["TP"], "warehouse_id": W, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 1, "unit_price": 900000, "serials": ["F1"]}]})["id"]
    check({k: v for k, v in status(I["TP"]).items() if k[0] == "F"} == {"F1": "sold", "F2": "in_stock"}, "F1 đã bán tháng 2")
    # Kho còn hàng khác nên tồn không âm; bỏ F1 (đã bán sau) khỏi lượt tính lại → chuỗi serial gãy → chặn.
    r2 = costing(["F2", "F3"], expect=400)
    check("F1" in r2["message"], f"chặn vì F1: {r2['message']}")
    r2 = costing(["F1", "F2"])
    check(r2["nk_voucher_id"] != r["nk_voucher_id"] and vserials(r2["nk_voucher_id"]) == [(2.0, ["F1", "F2"])], "tính lại giữ serial đã bán → được")
    check({k: v for k, v in status(I["TP"]).items() if k[0] == "F"} == {"F1": "sold", "F2": "in_stock"}, "chuỗi serial vẫn đúng sau tính lại")
    call("POST", "/period-end/undo", {"job": "costing", "year": 2026, "month": 1}, expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from costing_elements where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from assembly_orders where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from item_openings where company_id = {cid}; delete from serials where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
