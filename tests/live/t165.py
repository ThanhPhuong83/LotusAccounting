import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: biểu đồ kho — giá trị tồn cuối kỳ, nhập / xuất trong kỳ và theo tháng (không tính chuyển kho), tồn theo kho, mặt hàng tồn lớn nhất, hàng chậm luân
# chuyển, dưới tồn tối thiểu. Chạy: python -I tests/live/t165.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state165.json")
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



def mh(date, lines, later=True, partner=None, inv=None, currency="VND", rate=1, is_import=False, costs=None, expect=200, vid=None, post=True):
    b = {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner or st["ncc"],
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Mua hang {date}",
         "header_account": "331", "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": post, "currency": currency, "exchange_rate": rate, "cost_method": "value", "invoice_later": later,
         "is_import": is_import, "costs": costs,
         "lines": [{"item_id": st[it], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": vr, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": p, "order_line_id": None} for it, q, p, vr in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return (vid or r["id"]) if expect == 200 else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account, amount), '') "
               f"from voucher_lines where voucher_id = {vid}")


def bal(acc):
    return int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'")))


def vat_in(f, t):
    return [(r["voucher_no"][:2], r["invoice_no"], r["net"], r["vat"]) for r in call("GET", f"/tax/vat-list?side=in&from={f}&to={t}")["rows"]]




def order(partner, lines, date="2026-02-01"):
    b = {"kind": "SO", "order_no": None, "order_date": date, "delivery_date": None, "partner_id": partner, "description": "Don thu", "status": "open",
         "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": st[it], "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10,
                                                           "quantity": q, "unit_price": p} for it, q, p in lines]}
    return call("POST", "/orders", b)["id"]


def sale(t, date, lines, partner, price_only=False, order_id=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": f"{t} {date}", "header_account": "131", "invoice_series": None, "invoice_no": None, "invoice_date": None,
         "due_date": None, "order_id": order_id, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "price_only": price_only,
         "lines": [{"item_id": st[it], "warehouse_id": None if price_only else st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": p, "order_line_id": ol,
                    "source_line_id": src} for it, q, p, ol, src in lines]}
    return call("POST", "/trade-vouchers", b)["id"]



def ck(date, item, qty, frm, to):
    b = {"voucher_type": "CK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None, "partner_address": None,
         "contact_person": None, "description": "Chuyen kho", "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": st[item], "warehouse_id": frm, "to_warehouse_id": to, "description": None, "vat_rate": None, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": qty, "unit_price": None, "order_line_id": None}]}
    return call("POST", "/trade-vouchers", b)["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T165", "name": "Don vi thu bieu do kho", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap", "x", ""], ["KH01", "Khach A", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"] = pid["NCC01"]
    item = lambda code, mn=0: call("POST", "/items", {"code": code, "name": f"Hang {code}", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                                       "cost_method": "average", "min_stock": mn})["id"]
    st["A"], st["B"], st["C"] = item("A165", 100), item("B165"), item("C165")
    st["wh"] = k1 = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    k2 = call("POST", "/warehouses", {"code": "K2", "name": "Kho phu", "address": None, "keeper": None, "inventory_account": None, "partner_id": None, "is_active": True})["id"]
    mh("2026-01-05", [("C", 5, 20_000, 10)], later=False, inv="0000001")
    mh("2026-01-10", [("A", 100, 100_000, 10)], later=False, inv="0000002")
    mh("2026-02-10", [("B", 10, 50_000, 10)], later=False, inv="0000003")
    sale("HD", "2026-03-15", [("A", 30, 150_000, None, None)], pid["KH01"])
    ck("2026-04-01", "A", 10, k1, k2)

    d = call("GET", "/reports/inventory-dashboard?from=2026-01-01&to=2026-04-30")
    check((d["stock_value"], d["items_in_stock"], d["value_in"], d["value_out"]) == (7_600_000, 3, 10_600_000, 3_000_000),
          f"tồn 7,6tr (A 70 × 100k + B 0,5 + C 0,1), 3 mặt hàng; nhập 10,6tr, xuất 3tr (không tính chuyển kho) ({d['stock_value']}, {d['value_in']}, {d['value_out']})")
    m = {x["month"]: (x["value_in"], x["value_out"]) for x in d["months"]}
    check(m == {"2026-01": (10_100_000, 0), "2026-02": (500_000, 0), "2026-03": (0, 3_000_000)}, f"theo tháng, tháng 4 chỉ có chuyển kho → không có ({m})")
    check([(w["code"], w["value"]) for w in d["warehouses"]] == [(sql(f"select code from warehouses where id = {k1}"), 6_600_000), ("K2", 1_000_000)], f"tồn theo kho ({d['warehouses']})")
    check([(i["code"], i["value"]) for i in d["items"]] == [("A165", 7_000_000), ("B165", 500_000), ("C165", 100_000)], "mặt hàng tồn lớn nhất")
    check([(x["code"], x["idle_days"]) for x in d["slow"]] == [("C165", 115)] and d["slow_count"] == 1 and d["slow_value"] == 100_000,
          f"chậm luân chuyển: chỉ C (115 ngày không xuất; chuyển kho không tính là xuất) ({d['slow']})")
    check(d["below_min"] == 1, "dưới tồn tối thiểu: A (70 < 100)")
    d2 = call("GET", "/reports/inventory-dashboard?from=2026-01-01&to=2026-02-28")
    check(d2["stock_value"] == 10_600_000 and d2["value_out"] == 0, "tại 28/02: tồn 10,6tr, chưa xuất")
    call("GET", "/reports/inventory-dashboard?from=2026-05-01&to=2026-04-01", expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
