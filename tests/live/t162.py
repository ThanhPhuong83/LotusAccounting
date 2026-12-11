import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: menu bán hàng (giảm giá hàng bán), biểu đồ bán hàng (doanh thu thuần, giá vốn, lãi gộp, khách hàng / mặt hàng, phải thu), lãi lỗ theo đơn đặt hàng
# (hàng trả lại theo dòng hoá đơn gốc về đúng đơn). Chạy: python -I tests/live/t162.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state162.json")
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


if step == "run":
    cid = call("POST", "/companies", {"code": "T162", "name": "Don vi thu bieu do ban hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap", "x", ""], ["KH01", "Khach A", "", "x"],
                                                                                         ["KH02", "Khach B", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"] = pid["NCC01"]
    st["A"] = call("POST", "/items", {"code": "A162", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["B"] = call("POST", "/items", {"code": "B162", "name": "Hang B", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    mh("2026-01-05", [("A", 100, 100_000, 10), ("B", 100, 50_000, 10)], later=False, inv="0000001")   # giá vốn A 100.000, B 50.000

    so = order(pid["KH01"], [("A", 10, 150_000), ("B", 10, 80_000)])
    ol = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{so}")["lines"]}
    hd1 = sale("HD", "2026-02-10", [("A", 10, 150_000, ol[st["A"]], None), ("B", 10, 80_000, ol[st["B"]], None)], pid["KH01"], order_id=so)   # 2,3tr; vốn 1,5tr
    hd2 = sale("HD", "2026-03-05", [("A", 5, 140_000, None, None)], pid["KH02"])                                                           # 0,7tr; vốn 0,5tr
    src = {l["item_id"]: l["id"] for l in call("GET", f"/trade-vouchers/{hd1}")["lines"]}
    sale("TL", "2026-02-20", [("A", 2, 150_000, None, src[st["A"]])], pid["KH01"])                 # trả 2 A: −300k, vốn −200k
    tlg = sale("TL", "2026-03-10", [("B", 10, 10_000, None, None)], pid["KH01"], price_only=True)   # giảm giá B: −100k, không vốn

    # 1) Danh sách giảm giá hàng bán: chỉ chứng từ chỉ giảm giá.
    lst = call("GET", "/trade-vouchers?type=TL&from=2026-01-01&to=2026-12-31&priceOnly=true")
    rows = lst["rows"] if isinstance(lst, dict) else lst
    check([r["id"] for r in rows] == [tlg], "giảm giá hàng bán: chỉ chứng từ đánh dấu giảm giá")

    # 2) Biểu đồ bán hàng.
    d = call("GET", "/reports/sales-dashboard?from=2026-01-01&to=2026-03-31")
    check(d["kpi"]["net"] == 2_600_000 and d["kpi"]["cost"] == 1_800_000 and d["kpi"]["invoices"] == 2 and d["kpi"]["partners"] == 2,
          f"doanh thu thuần 2,3 + 0,7 − 0,3 − 0,1 = 2,6tr; giá vốn 1,5 + 0,5 − 0,2 = 1,8tr ({d['kpi']})")
    m = {x["month"]: (x["net"], x["cost"]) for x in d["months"]}
    check(m == {"2026-02": (2_000_000, 1_300_000), "2026-03": (600_000, 500_000)}, f"theo tháng ({m})")
    check([(p["code"], p["net"], p["cost"]) for p in d["partners"]] == [("KH01", 1_900_000, 1_300_000), ("KH02", 700_000, 500_000)], f"khách hàng ({d['partners']})")
    check([(i["code"], i["qty"], i["net"], i["cost"]) for i in d["items"]] == [("A162", 13, 1_900_000, 1_300_000), ("B162", 10, 700_000, 500_000)],
          f"mặt hàng: A 15 − 2 trả = 13 cái, B 10 cái; giảm giá B trừ doanh thu, không giá vốn ({d['items']})")
    check(d["balance"] == round(2_600_000 * 1.1), f"phải thu 131 = doanh thu + thuế ({d['balance']})")
    check(call("GET", "/reports/purchase-dashboard?from=2026-01-01&to=2026-03-31")["kpi"]["net"] == 15_000_000, "biểu đồ mua hàng vẫn đúng (15tr)")

    # 3) Lãi lỗ theo đơn hàng: dòng hoá đơn theo đơn, hàng trả lại theo dòng hoá đơn gốc → cùng đơn.
    L = call("GET", "/trade-vouchers/lines?type=HD,TL&from=2026-01-01&to=2026-12-31")
    by = {}
    for r in L:
        k = -1 if r["voucher_type"] == "TL" else 1
        o = r["order_no"] or "-"
        a = by.setdefault(o, [0, 0])
        a[0] += k * r["net_amount"]; a[1] += k * (r["gross_profit"] or 0)
    so_no = sql(f"select order_no from orders where id = {so}")
    check(by[so_no][0] == 2_000_000, f"đơn {so_no}: doanh số 2,3 − 0,3 = 2,0tr ({by})")
    check(by[so_no][1] == 700_000, f"lãi gộp đơn {so_no} = 0,7tr")
    check(by["-"] == [600_000, 100_000], f"bán không theo đơn: doanh số 0,7 − 0,1 = 0,6tr; lãi gộp 0,2 − 0,1 (giảm giá không giá vốn) = 0,1tr ({by['-']})")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
