import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state033.json")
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


def stockdoc(t, date, lines, header):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Xuat", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None}


def asset(code, name, cost, start, months, cat, dept, exp="6424"):
    return {"kind": "fixed", "code": code, "name": name, "category": cat, "asset_account": "2112", "dep_account": "2141", "expense_account": exp,
            "department": dept, "job_id": None, "original_cost": cost, "start_date": start, "months": months, "accumulated_opening": 0,
            "disposal_date": None, "note": None, "prorate_by_day": False}


if step == "run":
    cid = call("POST", "/companies", {"code": "T033", "name": "Don vi thu Tai san", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    a1 = call("POST", "/assets", asset("TS1", "May may", 12_000_000, "2026-01-01", 12, "May moc", "Xuong"))["id"]
    a2 = call("POST", "/assets", asset("TS2", "May tinh", 6_000_000, "2026-03-01", 6, "Thiet bi VP", "Van phong"))["id"]
    for m in (1, 2):
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
    call("POST", f"/assets/{a1}/transfer", {"date": "2026-03-01", "department": "Kho", "expense_account": "6422", "job_id": None, "reason": "Dieu chuyen"})
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 3})
    call("POST", f"/assets/{a2}/disposal", {"date": "2026-04-25"})
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 4})
    print("   khấu hao TS2:", sql(f"select string_agg(month||':'||amount::bigint, ' ' order by month) from depreciation_lines where asset_id = {a2}"))

    mv = {r["code"]: r for r in call("GET", "/reports/asset-movement?kind=fixed&from=2026-03-01&to=2026-04-30")}
    for k, r in mv.items():
        print("  ", k, [r[x] for x in ("open_cost", "increase_cost", "reval_cost", "decrease_cost", "close_cost", "open_acc", "increase_acc", "depreciation", "reval_acc", "decrease_acc", "close_acc", "close_residual")])
    t1, t2 = mv["TS1"], mv["TS2"]
    check((t1["open_cost"], t1["close_cost"], t1["open_acc"], t1["depreciation"], t1["close_acc"], t1["close_residual"]) == (12e6, 12e6, 2e6, 2e6, 4e6, 8e6),
          "TS1: đầu kỳ 12tr / hao mòn 2tr, khấu hao 2tr, cuối kỳ còn lại 8tr")
    check((t2["open_cost"], t2["increase_cost"], t2["decrease_cost"], t2["close_cost"], t2["depreciation"], t2["decrease_acc"], t2["close_acc"]) == (0, 6e6, 6e6, 0, 1e6, 1e6, 0)
          and t2["reval_cost"] == 0 and t2["reval_acc"] == 0, "TS2: tăng 6tr trong kỳ, khấu hao tháng 3 1tr (tháng ghi giảm không trích), ghi giảm 6tr / hao mòn 1tr, cuối kỳ 0")
    check(call("GET", "/reports/asset-movement?kind=tool") == [], "CCDC: rỗng")
    mv2 = {r["code"]: r for r in call("GET", "/reports/asset-movement?kind=fixed&from=2026-05-01&to=2026-05-31")}
    check(list(mv2) == ["TS1"], "tháng 5: TS2 đã ghi giảm không còn")

    dd = call("GET", "/reports/depreciation-by-department?kind=fixed&from=2026-01-01&to=2026-04-30")
    agg = {}
    for r in dd:
        agg[(r["code"], r["department"], r["expense_account"])] = agg.get((r["code"], r["department"], r["expense_account"]), 0) + r["amount"]
    print("   theo bộ phận:", agg)
    check(agg == {("TS1", "Xuong", "6424"): 2e6, ("TS1", "Kho", "6422"): 2e6, ("TS2", "Van phong", "6424"): 1e6},
          "TS1 tháng 1–2 ở Xưởng / 6424, tháng 3–4 ở Kho / 6422 sau điều chuyển")

    # ---- Kiểm kê tài sản
    call("POST", "/asset-counts", {"date": "2026-04-30", "kind": "fixed", "department": "Xuong"}, expect=400)
    c = call("POST", "/asset-counts", {"date": "2026-04-30", "kind": "fixed", "description": "Kiem ke 30/4", "members": "KT, Thu kho"})
    check(c["count_no"].startswith("KT") and c["lines"] == 1, "biên bản KT: chỉ TS1 (TS2 đã ghi giảm)")
    c2 = call("POST", "/asset-counts", {"date": "2026-04-10", "kind": "fixed", "department": "kho"})
    check(c2["lines"] == 1, "lọc bộ phận không phân biệt hoa thường")
    c3 = call("POST", "/asset-counts", {"date": "2026-04-10", "kind": "fixed"})
    check(c3["lines"] == 2, "ngày 10/4: còn cả TS2")
    cid1 = c["id"]
    call("POST", f"/asset-counts/{cid1}/finish", expect=400)
    call("PUT", f"/asset-counts/{cid1}", {"description": "x", "members": "y", "lines": [{"asset_id": a1, "status": "lost"}]}, expect=400)
    call("PUT", f"/asset-counts/{cid1}", {"description": "x", "members": "y", "lines": [{"asset_id": a2, "status": "ok"}]}, expect=400)
    call("PUT", f"/asset-counts/{cid1}", {"description": "Kiem ke 30/4", "members": "KT, Thu kho", "lines": [{"asset_id": a1, "status": "damaged", "location": "Kho A", "note": "Hong motor"}]})
    lst = [x for x in call("GET", "/asset-counts?from=2026-01-01&to=2026-12-31") if x["id"] == cid1][0]
    check((lst["lines"], lst["checked"], lst["damaged"]) == (1, 1, 1), "danh sách: 1 hỏng")
    call("POST", f"/asset-counts/{cid1}/finish")
    call("PUT", f"/asset-counts/{cid1}", {"description": None, "members": None, "lines": []}, expect=400)
    call("DELETE", f"/asset-counts/{cid1}", expect=400)
    call("DELETE", f"/asset-counts/{c2['id']}")
    d = call("GET", f"/asset-counts/{cid1}")
    check(d["header"]["status"] == "done" and d["lines"][0]["location"] == "Kho A", "chi tiết biên bản đã chốt")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from depreciation_lines where company_id = {cid}; delete from asset_counts where company_id = {cid}; update fixed_assets set increase_voucher_id = null, disposal_voucher_id = null where company_id = {cid}; delete from asset_revaluations where asset_id in (select id from fixed_assets where company_id = {cid}); delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from fixed_assets"), sql("select count(*) from period_jobs"), sql("select count(*) from asset_counts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
