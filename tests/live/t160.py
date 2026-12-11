import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: biểu đồ mua hàng — giá trị mua (hoá đơn mua đã ghi sổ − trả lại, không nháp), theo tháng, nhà cung cấp / mặt hàng nhiều nhất, phải trả theo tuổi nợ,
# hàng chờ hoá đơn. Chạy: python -I tests/live/t160.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state160.json")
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



if step == "run":
    cid = call("POST", "/companies", {"code": "T160", "name": "Don vi thu bieu do mua hang", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Mã số thuế"], [["NCC01", "Cong ty cung cap A", "x", "0101234567"],
                                                                                         ["NCC02", "Cong ty cung cap B", "x", "0107654321"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"], st["ncc2"] = pid["NCC01"], pid["NCC02"]
    st["A"] = call("POST", "/items", {"code": "A160", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["B"] = call("POST", "/items", {"code": "B160", "name": "Hang B", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    mh("2026-01-15", [("A", 10, 100_000, 10)], later=False, inv="0000001")                       # 1.000.000 NCC1
    mh("2026-02-10", [("B", 4, 500_000, 10)], later=False, inv="0000002", partner=st["ncc2"])   # 2.000.000 NCC2
    mh("2026-02-20", [("A", 5, 100_000, 10)])                                                    # 500.000 NCC1, chưa có hoá đơn
    mh("2026-03-01", [("A", 1, 100_000, 10)], later=False, inv="0000003", post=False)            # nháp: không tính
    # Trả lại 2 cái B cho NCC2 (−1.000.000).
    call("POST", "/trade-vouchers", {"voucher_type": "TM", "voucher_no": None, "voucher_date": "2026-02-25", "posting_date": "2026-02-25", "partner_id": st["ncc2"],
        "partner_name": None, "partner_address": None, "contact_person": None, "description": "Tra lai", "header_account": "331", "invoice_series": None,
        "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
        "lines": [{"item_id": st["B"], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                   "discount_amount": None, "account": None, "job_id": None, "quantity": 2, "unit_price": 500_000, "order_line_id": None}]})
    d = call("GET", "/reports/purchase-dashboard?from=2026-01-01&to=2026-03-31")
    check(d["kpi"]["net"] == 2_500_000 and d["kpi"]["invoices"] == 3 and d["kpi"]["suppliers"] == 2, f"KPI: mua 1tr + 2tr + 0,5tr − trả 1tr = 2,5tr, 3 hoá đơn, 2 NCC ({d['kpi']})")
    m = {x["month"]: x["net"] for x in d["months"]}
    check(len(d["months"]) == 2 and m == {"2026-01": 1_000_000, "2026-02": 1_500_000}, f"theo tháng: T1 1tr, T2 2tr + 0,5tr − 1tr ({m})")
    check([(s["code"], s["net"], s["invoices"]) for s in d["suppliers"]] == [("NCC01", 1_500_000, 2), ("NCC02", 1_000_000, 1)], f"nhà cung cấp ({d['suppliers']})")
    check([(i["code"], i["qty"], i["net"]) for i in d["items"]] == [("A160", 15, 1_500_000), ("B160", 2, 1_000_000)], f"mặt hàng ({d['items']})")
    # 331: 1,1tr + 2,2tr + 0,5tr − 1,1tr = 2,7tr (hạn = ngày chứng từ → quá hạn tại 31/03).
    check(d["payable"] == 2_700_000 and d["overdue"] == 2_700_000 and sum(a["amount"] for a in d["aging"]) == 2_700_000, f"phải trả 2,7tr, quá hạn ({d['payable']}, {d['overdue']})")
    check(d["pending_invoices"] == 1 and d["pending_net"] == 500_000, "hàng chờ hoá đơn: 1 hoá đơn mua 500.000")
    d2 = call("GET", "/reports/purchase-dashboard?from=2026-02-01&to=2026-02-28")
    check(d2["kpi"]["net"] == 1_500_000 and len(d2["months"]) == 2, "kỳ tháng 2: 1,5tr; biểu đồ tháng vẫn 12 tháng đến T2")
    call("GET", "/reports/purchase-dashboard?from=2026-03-01&to=2026-02-01", expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
