import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state037.json")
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


def hd(date, partner, lines, sp=None, order=None, t="HD"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Chung tu", "header_account": "131" if t == "HD" else "331",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": order, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": sp}


def order(kind, date, partner, lines, sp=None, valid=None, src=None, delivery=None):
    return {"kind": kind, "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None, "status": "open",
            "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10} for i, q, p in lines],
            "currency": "VND", "exchange_rate": 1, "valid_until": valid, "salesperson_id": sp, "source_order_id": src}


def pk(date, debit, credit, amount, desc):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": None, "job_id": None}]}


def opp(name, partner, source, value):
    return {"code": None, "name": name, "partner_id": partner, "contact_name": None, "company_name": None, "phone": None, "email": None,
            "source": source, "stage": "new", "expected_value": value, "probability": None, "expected_close": None, "owner_id": None, "note": None}


if step == "run":
    cid = call("POST", "/companies", {"code": "T037", "name": "Don vi thu CRM", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [[f"KH0{i}", f"Khach {i}", "x", ""] for i in range(1, 7)]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["A1", "Hang A", "Cái", "Hàng hoá", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["A1", "K1", 1000, 100_000_000]]), True)
    sales = {"KH01": [("2026-06-01", 10_000_000), ("2026-08-01", 10_000_000), ("2026-10-01", 10_000_000), ("2026-11-20", 10_000_000)],
             "KH02": [("2026-05-01", 1_000_000), ("2026-07-01", 1_000_000), ("2026-09-01", 1_000_000), ("2026-11-25", 1_000_000)],
             "KH03": [("2026-11-01", 2_000_000)], "KH04": [("2026-07-01", 3_000_000)], "KH05": [("2026-03-01", 5_000_000)]}
    for code, lst in sales.items():
        for d, amt in lst:
            call("POST", "/trade-vouchers", hd(d, pid[code], [ln(it, 1, wh, amt)]))

    seg = {r["code"]: r for r in call("GET", "/crm/customer-segments?date=2026-12-08&months=12")}
    print("   hạng:", {k: (v["segment"], v["orders"], v["revenue"], v["recency_days"]) for k, v in seg.items()})
    check({k: v["segment"] for k, v in seg.items()} == {"KH01": "vip", "KH02": "loyal", "KH03": "new", "KH04": "at_risk", "KH05": "lost", "KH06": "none"},
          "VIP / thường xuyên / mới / nguy cơ / rời bỏ / chưa mua")
    check(seg["KH01"]["revenue"] == 40e6 and seg["KH01"]["receivable"] == 44e6 and seg["KH01"]["avg_order"] == 10e6, "KH01: doanh số 40tr, đang nợ 44tr (gồm thuế), 10tr / lần")
    s6 = {r["code"]: r["segment"] for r in call("GET", "/crm/customer-segments?date=2026-12-08&months=6")}
    check(s6["KH02"] == "regular", "kỳ 6 tháng: KH02 chỉ 3 lần mua trong kỳ → bình thường")
    call("GET", "/crm/customer-segments?months=0", expect=400)

    call("POST", "/crm/activities/bulk", {"partner_ids": [], "kind": "call", "subject": "x"}, expect=400)
    call("POST", "/crm/activities/bulk", {"partner_ids": [pid["KH04"]], "kind": "sms", "subject": "x"}, expect=400)
    r = call("POST", "/crm/activities/bulk", {"partner_ids": [pid["KH04"], pid["KH05"]], "kind": "call", "subject": "Goi cham soc", "due_at": "2026-12-09T02:00:00Z"})
    check(r["created"] == 2 and sql(f"select count(*) from crm_activities where company_id = {cid} and subject = 'Goi cham soc' and not done") == "2", "tạo 2 lịch chăm sóc")

    # ---- Cơ hội, báo giá, hiệu quả
    o1 = call("POST", "/crm/opportunities", opp("Don lon KH01", pid["KH01"], "Website", 10_000_000))["id"]
    o2 = call("POST", "/crm/opportunities", opp("KH02 mo rong", pid["KH02"], "Website", 5_000_000))["id"]
    o3 = call("POST", "/crm/opportunities", opp("KH03 thu nghiem", pid["KH03"], "Hoi cho", 8_000_000))["id"]
    call("POST", f"/crm/opportunities/{o2}/stage", {"stage": "lost", "lost_reason": "Gia cao"})
    qt = call("POST", "/orders", order("QT", "2026-12-08", pid["KH03"], [(it, 4, 2_000_000)]))["id"]
    call("POST", f"/crm/opportunities/{o2}/link-order", {"order_id": qt}, expect=404)
    call("POST", f"/crm/opportunities/{o3}/link-order", {"order_id": qt})
    d3 = call("GET", f"/crm/opportunities/{o3}")["opportunity"]
    check(d3["stage"] == "proposal" and d3["probability"] == 50 and d3["order_kind"] == "QT", "gắn báo giá: cơ hội sang Gửi báo giá 50%")
    so = call("POST", "/orders", order("SO", "2026-12-08", pid["KH03"], [(it, 4, 2_000_000)], src=qt))["id"]
    d3 = call("GET", f"/crm/opportunities/{o3}")["opportunity"]
    check(d3["stage"] == "won" and d3["order_id"] == so and d3["order_kind"] == "SO", "báo giá chốt thành đơn → cơ hội Thắng, gắn đơn")
    so1 = call("POST", "/orders", order("SO", "2026-12-08", pid["KH01"], [(it, 5, 2_000_000)]))["id"]
    call("POST", f"/crm/opportunities/{o1}/link-order", {"order_id": so1})

    pf = call("GET", "/crm/performance?from=2026-10-01&to=2026-12-31")
    print("   người phụ trách:", [(o["owner_name"], o["created"], o["won"], o["lost"], o["won_value"]) for o in pf["owners"]])
    ow = pf["owners"][0]
    check(len(pf["owners"]) == 1 and (ow["created"], ow["won"], ow["lost"], ow["won_value"]) == (3, 2, 1, 18e6), "admin: 3 cơ hội, thắng 2 (18tr), thua 1")
    src = {s["source"]: (s["created"], s["won"], s["lost"]) for s in pf["sources"]}
    check(src == {"Website": (2, 1, 1), "Hoi cho": (1, 1, 0)}, "theo nguồn: Website 1 thắng 1 thua, Hội chợ thắng")
    check([(r["reason"], r["count"], r["value"]) for r in pf["reasons"]] == [("Gia cao", 1, 5e6)], "lý do thua: Giá cao 5tr")
    check(call("GET", "/crm/performance?from=2025-01-01&to=2025-12-31")["owners"][0]["created"] == 0, "năm trước: 0 cơ hội mới")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from crm_activities where company_id = {cid}; delete from crm_opportunities where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from orders"), sql("select count(*) from crm_opportunities"), sql("select count(*) from crm_activities"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
