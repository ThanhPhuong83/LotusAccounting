# Thử live (140): đơn vị tính quy đổi — khai đơn vị (thùng = 24 chai…), mua / bán / đơn hàng theo đơn vị quy đổi: số lượng kho theo đơn vị cơ bản, thành tiền
# đúng theo số đã nhập (không lệch do làm tròn đơn giá), tính lại giá giữ nguyên thành tiền, lập hoá đơn từ đơn theo phần còn lại, hoá đơn điện tử theo đơn vị đã nhập.
# Chạy: python -I tests/live/t182.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state182.json")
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


def tv(t, date, lines, partner, order=None, post=True, expect=200):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 182", "header_account": None, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": order, "attachments_count": 0, "post": post, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None,
         "lines": [dict({"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                         "discount_amount": None, "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def lines_of(vid):
    return {l["line_no"]: l for l in call("GET", f"/trade-vouchers/{vid}")["lines"]}


def stock():
    return float(sql(f"select coalesce(sum(qty_in - qty_out), 0) from stock_entries where company_id = {st['cid']} and item_id = {st['item']}") or 0)


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T182", "name": "Don vi thu don vi quy doi", "tax_code": "0101112225", "address": "1 Duong Thu, Ha Noi",
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế", "Địa chỉ"],
                         [["KH01", "Khach mot", "", "x", "0300000001", "2 Duong Mua"], ["NCC01", "Nha cung cap", "x", "", "0300000009", "3 Duong Ban"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "NUOC", "name": "Nuoc suoi 500ml", "unit": "Chai", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    units = lambda us, expect=200: call("PUT", f"/items/{st['item']}/units", {"units": us}, expect)
    U = lambda u, f, s=False, p=False: {"unit": u, "factor": f, "is_sale_default": s, "is_purchase_default": p, "barcode": None}
    units([U("Thùng", 24, p=True), U("Lốc", 6, s=True), U("Gói", 0.5)])
    if step == "ui":
        tv("MH", "2026-03-01", [{"uom": "Thùng", "quantity": 10, "unit_price": 120_000}], pid["NCC01"])
        print("cid", cid)
        sys.exit(0)
    # 1) Khai đơn vị: kiểm tra.
    units([U("chai", 2)], expect=400)
    units([U("Thùng", 0)], expect=400)
    units([U("Thùng", 1)], expect=400)
    units([U("Thùng", 24), U("thùng", 12)], expect=400)
    units([U("Thùng", 24, s=True), U("Lốc", 6, s=True)], expect=400)
    u = call("GET", f"/items/{st['item']}/units")
    check(u["base_unit"] == "Chai" and [x["unit"] for x in u["units"]] == ["Gói", "Lốc", "Thùng"], f"đơn vị đã khai ({u['units']})")
    check(len(call("GET", "/item-units")) == 3, "danh sách đơn vị của đơn vị")
    # 2) Mua theo thùng: 100 thùng × 100.001 = 10.000.100 (đơn giá / chai 4.166,71 × 2.400 sẽ ra 10.000.104 — thành tiền phải theo số đã nhập).
    mh = tv("MH", "2026-03-01", [{"uom": "Thùng", "quantity": 100, "unit_price": 100_001}], pid["NCC01"])
    l = lines_of(mh)[1]
    check(float(l["quantity"]) == 2400 and float(l["amount"]) == 10_000_100 and l["uom"] == "Thùng" and float(l["uom_factor"]) == 24
          and float(l["uom_qty"]) == 100 and float(l["uom_price"]) == 100_001 and float(l["unit_price"]) == 4166.71, f"dòng mua theo thùng ({l['quantity']}, {l['amount']})")
    check(stock() == 2400, "tồn kho theo chai")
    # 3) Bán: thùng + lốc + chai; đơn vị lạ, quy đổi quá 3 số lẻ → lỗi.
    tv("HD", "2026-03-05", [{"uom": "Hộp", "quantity": 1, "unit_price": 1}], pid["KH01"], expect=400)
    tv("HD", "2026-03-05", [{"uom": "Gói", "quantity": 0.001, "unit_price": 1}], pid["KH01"], expect=400)
    hd = tv("HD", "2026-03-05", [{"uom": "Thùng", "quantity": 3, "unit_price": 150_000}, {"uom": "Lốc", "quantity": 2, "unit_price": 40_000},
                                 {"uom": "chai", "quantity": 5, "unit_price": 7_000}], pid["KH01"])
    ls = lines_of(hd)
    check([float(ls[i]["quantity"]) for i in (1, 2, 3)] == [72, 12, 5] and [float(ls[i]["amount"]) for i in (1, 2, 3)] == [450_000, 80_000, 35_000]
          and ls[3]["uom"] is None and float(ls[3]["unit_price"]) == 7_000, f"bán: số lượng kho, thành tiền ({[ls[i]['amount'] for i in (1, 2, 3)]})")
    check(stock() == 2400 - 89, "xuất kho theo chai")
    # 4) Tính lại giá xuất kho: thành tiền giữ nguyên theo đơn vị đã nhập.
    call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    check(float(lines_of(mh)[1]["amount"]) == 10_000_100 and float(lines_of(hd)[2]["amount"]) == 80_000, "tính lại giá: thành tiền giữ nguyên")
    cogs = float(sql(f"select sum(cost_amount) from trade_lines where voucher_id = {hd}"))
    check(round(cogs) == round(89 * 10_000_100 / 2400), f"giá vốn theo chai bình quân ({cogs})")
    # 5) Đơn đặt hàng theo thùng → hoá đơn phần còn lại.
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-03-06", "delivery_date": None, "partner_id": pid["KH01"],
                                  "description": "Don thung", "status": "open",
                                  "lines": [{"item_id": st["item"], "description": None, "quantity": 5, "unit_price": 150_000, "discount_rate": None,
                                             "discount_amount": None, "vat_rate": 10, "uom": "Thùng"}]})["id"]
    ol = call("GET", f"/orders/{so}")["lines"][0]
    check(float(ol["quantity"]) == 120 and float(ol["amount"]) == 750_000 and ol["uom"] == "Thùng" and float(ol["uom_qty"]) == 5, "đơn hàng theo thùng")
    h2 = tv("HD", "2026-03-07", [{"uom": "Thùng", "quantity": 2, "unit_price": 150_000, "order_line_id": ol["id"]}], pid["KH01"], order=so)
    ol = call("GET", f"/orders/{so}")["lines"][0]
    check(float(ol["invoiced_qty"]) == 48, "đã lập hoá đơn 2 thùng = 48 chai")
    # 6) Hoá đơn điện tử theo đơn vị đã nhập.
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    e = call("POST", "/einvoices/prepare", {"voucher_id": hd})["id"]
    x = call("GET", f"/einvoices/{e}/xml", raw=True).decode("utf-8")
    check("<DVTinh>Thùng</DVTinh>" in x and "<SLuong>3</SLuong>" in x and "<DGia>150000</DGia>" in x and "<DVTinh>Lốc</DVTinh>" in x
          and "<DVTinh>Chai</DVTinh>" in x and "<ThTien>80000</ThTien>" in x, "XML hoá đơn theo thùng / lốc / chai")
    pdf = call("GET", f"/trade-vouchers/{hd}/pdf", raw=True)
    check(pdf[:4] == b"%PDF" and len(pdf) > 1000, "in chứng từ có đơn vị quy đổi")
    # 7) Bỏ đơn vị khỏi danh mục: chứng từ cũ giữ đơn vị đã lập.
    units([U("Thùng", 24, p=True)])
    check(lines_of(hd)[2]["uom"] == "Lốc", "chứng từ cũ giữ đơn vị Lốc")
    tv("HD", "2026-03-08", [{"uom": "Lốc", "quantity": 1, "unit_price": 40_000}], pid["KH01"], expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoices where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
