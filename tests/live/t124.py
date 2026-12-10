import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: chi phí mua trên hoá đơn mua ngoại tệ — từng dòng chi phí nhập VND hoặc theo loại tiền hoá đơn (USD × tỷ giá hoá đơn): giá nhập kho
# theo VND quy đổi, công nợ nhà cung cấp dịch vụ theo nguyên tệ, tổng hoá đơn không gồm chi phí; số lẻ quá số lẻ loại tiền bị chặn; sửa sang VND.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state124.json")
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
    ok = code == expect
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


COLS = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán", "Chứng từ nhập",
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo", "Loại tiền", "Tỷ giá"]




def mh(costs, vid=None, expect=200):
    body = {"voucher_type": "MH", "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05", "partner_id": st["ncc"],
            "partner_name": None, "partner_address": None, "contact_person": None, "description": "Nhap khau USD", "header_account": "331",
            "invoice_series": "C26TAA", "invoice_no": "INV-USD-1", "invoice_date": "2026-03-05", "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "currency": "USD", "exchange_rate": 25_000, "cost_method": "value",
            "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 10, "unit_price": 100,
                       "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None}],
            "costs": [{"description": d, "account": a, "partner_id": p, "amount": amt, "in_currency": fc} for d, a, p, amt, fc in costs]}
    if vid: return call("PUT", f"/trade-vouchers/{vid}", body, expect=expect)
    return call("POST", "/trade-vouchers", body, expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T124", "name": "Don vi thu chi phi tren HD mua USD", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"], [["NCC01", "Overseas Supplier", "x"], ["FW01", "Forwarder USD", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG1", "Hang mot", "Cái", "Hàng hoá", 10]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"] = pid["NCC01"]; st["item"] = int(sql(f"select id from items where company_id = {cid}")); save()
    # Hàng 10 × 100 USD = 1.000 USD = 25.000.000; cước 80,50 USD (Có 331 FW01, theo USD) + bốc xếp 1.000.000 VND (Có 1111).
    v = mh([("Cuoc tau", "331", pid["FW01"], 80.5, True), ("Boc xep", "1111", None, 1_000_000, False)])["id"]
    c = sql(f"select string_agg(amount||'/'||coalesce(amount_fc::text,'-'), ' ' order by line_no) from trade_costs where voucher_id = {v}")
    check(c == "2012500.00/80.50 1000000.00/-", f"chi phí: 80,50 USD × 25.000 = 2.012.500 VND; bốc xếp VND ({c})")
    stock = sql(f"select value_in from stock_entries where voucher_id = {v}")
    check(stock == "28012500.00", f"giá nhập kho = 25.000.000 + 2.012.500 + 1.000.000 ({stock})")
    fw = sql(f"select sum(credit)||'|'||sum(credit_fc)||'|'||min(currency) from ledger_entries where voucher_id = {v} and account like '331%' and partner_id = {pid['FW01']}")
    check(fw == "2012500.00|80.50|USD", f"công nợ 331 forwarder theo USD 80,50 ({fw})")
    cash = sql(f"select sum(credit)||'|'||coalesce(sum(credit_fc), 0) from ledger_entries where voucher_id = {v} and account = '1111'")
    check(cash.startswith("1000000.00|"), f"bốc xếp Có 1111 VND ({cash})")
    hd = sql(f"select total_amount||'|'||total_amount_vnd from vouchers where id = {v}")
    check(hd == "1000.00|25000000.00", f"tổng hoá đơn (nhà cung cấp hàng) không gồm chi phí ({hd})")
    d = call("GET", f"/trade-vouchers/{v}")
    check([(float(x["amount"]), x["amount_fc"]) for x in d["costs"]] == [(2012500.0, 80.5), (1000000.0, None)], "đọc lại: dòng USD có nguyên tệ, dòng VND không")
    # USD quá 2 số lẻ → chặn; VND có số lẻ → chặn.
    e = mh([("Cuoc tau", "331", pid["FW01"], 80.555, True)], vid=v, expect=400)
    check("2 số lẻ" in json.dumps(e, ensure_ascii=False), "USD 3 số lẻ: chặn")
    mh([("Boc xep", "1111", None, 1000.5, False)], vid=v, expect=400)
    # Sửa: đổi dòng cước sang VND 2.100.000 → hết công nợ USD.
    mh([("Cuoc tau", "331", pid["FW01"], 2_100_000, False)], vid=v)
    fw = sql(f"select sum(credit)||'|'||coalesce(sum(credit_fc), 0)||'|'||min(currency) from ledger_entries where voucher_id = {v} and account like '331%' and partner_id = {pid['FW01']}")
    check(fw.startswith("2100000.00|0") and fw.endswith("|VND"), f"sửa sang VND: công nợ forwarder VND ({fw})")
    # Nhập Excel hoá đơn mua USD: cước 50,25 USD (cột Chi phí theo loại tiền HĐ = x) + bốc xếp 300.000 VND.
    COLS = ["Loại chứng từ", "Số chứng từ", "Ngày", "Mã đối tượng", "Mã hàng", "Số lượng", "Đơn giá", "Loại tiền", "Tỷ giá", "Chi phí mua (VND)",
            "TK Có chi phí", "Đối tượng chi phí", "Chi phí theo loại tiền HĐ"]
    rows = [["MH", "MHXL1", "06/03/2026", "NCC01", "HANG1", 5, 100, "USD", 25_000, "", "", "", ""],
            ["MH", "MHXL1", "06/03/2026", "NCC01", "", "", "", "USD", 25_000, 50.25, "331", "FW01", "x"],
            ["MH", "MHXL1", "06/03/2026", "NCC01", "", "", "", "USD", 25_000, 300_000, "1111", "", ""]]
    r = call("POST", "/trade-import?apply=true", files=("mh.xlsx", xlsx(COLS, rows), "application/octet-stream"))
    vx = sql(f"select id from vouchers where company_id = {cid} and voucher_no = 'MHXL1'")
    c = sql(f"select string_agg(amount||'/'||coalesce(amount_fc::text,'-'), ' ' order by line_no) from trade_costs where voucher_id = {vx or 0}")
    check(r["applied"] and c == "1256250.00/50.25 300000.00/-", f"nhập Excel: chi phí USD 50,25 × 25.000 = 1.256.250 + VND 300.000 ({c})")
    rows[1][12] = ""
    r = call("POST", "/trade-import?apply=false", files=("mh.xlsx", xlsx(COLS, [[*x[:1], "MHXL2", *x[2:]] for x in rows]), "application/octet-stream"))
    check(r["errors"] == 1, "chi phí VND có số lẻ (50,25) mà không đánh dấu loại tiền hoá đơn: báo lỗi")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
