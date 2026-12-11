import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (134): giá thành định mức / kế hoạch theo sản phẩm — danh mục (áp dụng từ ngày, khoản mục), tính giá thành theo tỷ lệ định mức tự lấy giá định mức
# khi để trống, báo cáo so sánh giá thành thực tế với định mức. Chạy: python -I tests/live/t178.py run | ui | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state178.json")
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


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def line(dr, cr, amt, job=None):
    return {"debit_account": dr, "credit_account": cr, "amount": amt, "description": f"CP {dr}", "partner_id": None, "job_id": job,
            "vat_rate": None, "vat_base": None}


def pk(date, lines):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi san xuat",
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def std(item, d, m=0, l=0, mc=0, o=0, expect=200, sid=None):
    b = {"item_id": item, "effective_from": d, "material": m, "labor": l, "machine": mc, "overhead": o, "note": None}
    return call("PUT" if sid else "POST", f"/standard-costs/{sid}" if sid else "/standard-costs", b, expect)


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T178", "name": "Don vi thu gia thanh dinh muc", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    item = lambda c, t="finished": call("POST", "/items", {"code": c, "name": f"San pham {c}", "unit": "Cái", "item_type": t, "vat_rate": 10,
                                                           "is_active": True, "cost_method": "average"})["id"]
    tp1, tp2, tp3, dv = item("TP1"), item("TP2"), item("TP3"), item("DV1", "service")
    pk("2026-01-20", [line("621", "3341", 1_000_000), line("622", "3341", 400_000)])
    prod = lambda it, q, norm=None: {"item_id": it, "warehouse_id": wh, "quantity": q, "coefficient": 1, "norm_cost": norm}
    jan = lambda products: {"year": 2026, "month": 1, "wip_closing": 0, "products": products, "mode": "simple", "alloc_method": "norm",
                            "wip_method": "manual", "shared_basis": "direct", "pools": None}
    if step == "ui":
        std(tp1, "2026-01-01", m=60_000, l=20_000, o=20_000)
        std(tp2, "2026-01-01", m=50_000)
        call("POST", "/costing/run", jan([prod(tp1, 10), prod(tp2, 10)]))
        print("cid", cid)
        sys.exit(0)
    # 1) Danh mục: kiểm tra, lịch sử theo ngày áp dụng.
    std(tp1, "2026-01-01", expect=400)                                   # chưa nhập khoản mục nào
    std(tp1, "2026-01-01", m=1.234, expect=400)                          # quá 2 số lẻ
    std(dv, "2026-01-01", m=1000, expect=400)                            # dịch vụ
    a1 = std(tp1, "2026-01-01", m=60_000, l=20_000, o=20_000)["id"]
    std(tp1, "2026-01-01", m=1, expect=409)
    std(tp1, "2026-03-01", m=70_000, l=25_000, o=25_000)
    std(tp2, "2026-01-01", m=50_000)
    lst = call("GET", "/standard-costs")
    cur = {(x["item_code"], x["effective_from"][:10]): x for x in lst}
    check(float(cur[("TP1", "2026-03-01")]["total"]) == 120_000 and cur[("TP1", "2026-03-01")]["is_current"] and not cur[("TP1", "2026-01-01")]["is_current"],
          "danh mục: tổng, bản đang áp dụng")
    # 2) Tính giá thành tháng 1 theo tỷ lệ định mức: để trống → lấy danh mục (TP1 100.000 — bản 01/01, TP2 50.000).
    pv = call("POST", "/costing/preview", jan([prod(tp1, 10), prod(tp2, 10)]))
    ps = {p["item_id"]: p for p in pv["products"]}
    check(float(ps[tp1]["norm_cost"]) == 100_000 and float(ps[tp2]["norm_cost"]) == 50_000 and float(ps[tp1]["amount"]) == 933_333
          and float(ps[tp2]["amount"]) == 466_667, f"lấy giá định mức theo danh mục ({ps[tp1]['amount']}, {ps[tp2]['amount']})")
    pv = call("POST", "/costing/preview", jan([prod(tp1, 10), prod(tp2, 10, norm=100_000)]))
    check(float({p["item_id"]: p for p in pv["products"]}[tp2]["amount"]) == 700_000, "nhập tay ghi đè danh mục")
    call("POST", "/costing/preview", jan([prod(tp1, 10), prod(tp3, 5)]), expect=400)   # TP3 chưa có định mức
    call("POST", "/costing/run", jan([prod(tp1, 10), prod(tp2, 10)]))
    # 3) Báo cáo so sánh thực tế với định mức.
    cv = {r["item_id"]: r for r in call("GET", "/reports/cost-variance?year=2026")}
    r1 = cv[tp1]
    check(r1["month"] == 1 and float(r1["norm_amount"]) == 1_000_000 and float(r1["variance"]) == -66_667 and float(r1["rate"]) == -6.7
          and float(r1["norm_material"]) == 60_000 and float(r1["unit_cost"]) == 93_333.3, f"so sánh TP1 ({r1['variance']}, {r1['rate']}, {r1['unit_cost']})")
    check(float(cv[tp2]["variance"]) == -33_333, "so sánh TP2")
    check(call("GET", "/reports/cost-variance?year=2026&month=2") == [], "lọc tháng")
    # 4) Sửa / xoá dòng danh mục.
    std(tp1, "2026-01-01", m=60_000, l=20_000, o=30_000, sid=a1)
    check(float(next(x for x in call("GET", "/reports/cost-variance?year=2026") if x["item_id"] == tp1)["norm_unit"]) == 110_000, "định mức sửa → báo cáo theo")
    call("DELETE", f"/standard-costs/{a1}")
    check(next(x for x in call("GET", "/reports/cost-variance?year=2026") if x["item_id"] == tp1)["rate"] is None, "không còn định mức tháng 1 → chưa có ĐM")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from costing_elements where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from standard_costs where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
