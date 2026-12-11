import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (105): mã thống kê trên dòng báo giá / đơn đặt hàng / đơn mua — chi tiết đơn trả mã; lập đơn từ báo giá, lập hoá đơn từ đơn mang mã
# (doanh thu theo mã); đơn đã lập hoá đơn vẫn đổi được mã (không đổi được số lượng); mã đơn vị khác → chặn; mã đang dùng ở đơn → không xoá được.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state140.json")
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


def order(kind, partner, lines, expect=200, oid=None, **kw):
    b = {"kind": kind, "order_no": None, "order_date": "2026-02-01", "delivery_date": None, "partner_id": partner, "description": f"{kind} thu 140",
         "status": "open", "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": st["item"], "description": None, "discount_rate": None,
                                                                             "discount_amount": None, "vat_rate": 10, **x} for x in lines], **kw}
    return call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect=expect)


def codes(oid):
    return [l["stat_code_code"] for l in call("GET", f"/orders/{oid}")["lines"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T140", "name": "Don vi thu ma thong ke don hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    code = lambda c, name: call("POST", "/stat-codes", {"code": c, "name": name, "parent_id": None, "is_active": True})["id"]
    on, ch = code("ON", "Online"), code("CH", "Cua hang")
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap", "x", ""], ["KH01", "Khach le", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H140", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()

    # Đơn mua có mã → lập hoá đơn mua.
    po = order("PO", pid["NCC01"], [{"quantity": 10, "unit_price": 100_000, "stat_code_id": ch}])["id"]
    check(codes(po) == ["CH"], "đơn mua: chi tiết trả mã thống kê")
    # Báo giá 2 dòng (ON, CH) → đơn đặt hàng từ báo giá (web chép dòng kèm mã).
    qt = order("QT", pid["KH01"], [{"quantity": 2, "unit_price": 200_000, "stat_code_id": on}, {"quantity": 3, "unit_price": 200_000, "stat_code_id": ch}])["id"]
    check(codes(qt) == ["ON", "CH"], "báo giá: mã từng dòng")
    q = call("GET", f"/orders/{qt}")
    so = order("SO", pid["KH01"], [{"quantity": l["quantity"], "unit_price": l["unit_price"], "stat_code_id": l["stat_code_id"]} for l in q["lines"]],
               source_order_id=qt)["id"]
    check(codes(so) == ["ON", "CH"], "đơn đặt hàng lập từ báo giá giữ mã")
    # Hoá đơn bán từ đơn: mỗi dòng mang order_line_id + mã của dòng đơn.
    call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_no": None, "voucher_date": "2026-02-02", "posting_date": "2026-02-02",
                                     "partner_id": pid["NCC01"], "partner_name": None, "partner_address": None, "contact_person": None, "description": "MH",
                                     "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                     "order_id": po, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                     "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": l["quantity"],
                                                "unit_price": l["unit_price"], "order_line_id": l["id"], "stat_code_id": l["stat_code_id"]}
                                               for l in call("GET", f"/orders/{po}")["lines"]]})
    s = call("GET", f"/orders/{so}")
    hd = call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": "2026-02-05", "posting_date": "2026-02-05",
                                          "partner_id": pid["KH01"], "partner_name": None, "partner_address": None, "contact_person": None, "description": "HD",
                                          "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                          "order_id": so, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                          "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                     "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": l["quantity"],
                                                     "unit_price": l["unit_price"], "order_line_id": l["id"], "stat_code_id": l["stat_code_id"]} for l in s["lines"]]})["id"]
    rev = sql(f"select string_agg(s.code||'='||l.credit::bigint, ',' order by s.code) from ledger_entries l join stat_codes s on s.id = l.stat_code_id "
              f"where l.voucher_id = {hd} and l.account like '511%'")
    check(rev == "CH=600000,ON=400000", f"hoá đơn lập từ đơn: doanh thu theo mã của dòng đơn ({rev})")

    # Đơn đã lập hoá đơn: đổi mã được, đổi số lượng không.
    lines = [{"quantity": l["quantity"], "unit_price": l["unit_price"], "stat_code_id": on} for l in s["lines"]]
    order("SO", pid["KH01"], lines, oid=so)
    check(codes(so) == ["ON", "ON"], "đơn đã lập hoá đơn: đổi mã thống kê được")
    order("SO", pid["KH01"], [{**lines[0], "quantity": 1}, lines[1]], oid=so, expect=400)

    # Mã của đơn vị khác → chặn; mã đang dùng ở đơn → không xoá.
    H["X-Company-Id"] = "1"
    other = call("POST", "/stat-codes", {"code": "T140X", "name": "x", "parent_id": None, "is_active": True})["id"]
    st["other"] = other; save()
    H["X-Company-Id"] = str(cid)
    order("QT", pid["KH01"], [{"quantity": 1, "unit_price": 1_000, "stat_code_id": other}], expect=400)
    only = code("DON", "Chi o don")
    order("QT", pid["KH01"], [{"quantity": 1, "unit_price": 1_000, "stat_code_id": only}])
    call("DELETE", f"/stat-codes/{only}", expect=409)
    # Cho ui/erp-140-shot.js: một đơn đặt hàng mở chưa lập hoá đơn, mã CH (tổng 55.000).
    order("SO", pid["KH01"], [{"quantity": 1, "unit_price": 50_000, "stat_code_id": ch}], description="Don cho UI 140")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from stat_codes where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("other"):
        print(sql(f"delete from stat_codes where id = {st['other']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from stat_codes"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
