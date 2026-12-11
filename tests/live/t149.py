import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (110): giá thành theo khoản mục — thẻ tính giá thành S37-DN (dở dang đầu kỳ / phát sinh / cuối kỳ / giá thành theo 621, 622, 623, 627;
# chia cho từng sản phẩm), dở dang nhập tay (chia theo chi phí) và theo NVL trực tiếp (chia theo đầu kỳ + NVL), đầu kỳ lấy theo cuối kỳ tháng trước,
# tính lại / huỷ không để dòng thừa, theo vụ việc có chi phí chung; sổ chi phí SXKD S36-DN (154 chia theo khoản mục đối ứng, 627 theo TK chi tiết, lọc vụ việc).
# Chạy: python -I tests/live/t149.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state149.json")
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


def els(pool):
    return [(e["element"], e["wip_open"], e["cost"], e["wip_close"], e["product_cost"]) for e in pool["elements"]]


if step == "run":
    cid = call("POST", "/companies", {"code": "T149", "name": "Don vi thu gia thanh khoan muc", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    item = lambda c: call("POST", "/items", {"code": c, "name": f"San pham {c}", "unit": "Cái", "item_type": "finished", "vat_rate": 10,
                                             "is_active": True, "cost_method": "average"})["id"]
    tp1, tp2 = item("TP1"), item("TP2")
    prod = lambda it, q, coef=1: {"item_id": it, "warehouse_id": wh, "quantity": q, "coefficient": coef, "norm_cost": None}

    # Tháng 1 giản đơn, dở dang nhập tay 1,6tr: chia theo chi phí 10 : 4 : 0 : 2.
    pk("2026-01-20", [line("621", "3341", 10_000_000), line("622", "3341", 4_000_000), line("6271", "3341", 2_000_000)])
    jan = {"year": 2026, "month": 1, "wip_closing": 1_600_000, "products": [prod(tp1, 100), prod(tp2, 50, 2)], "mode": "simple",
           "alloc_method": "coefficient", "wip_method": "manual"}
    pv = call("POST", "/costing/preview", jan)
    check(els(pv["pools"][0]) == [("621", 0, 10_000_000, 1_000_000, 9_000_000), ("622", 0, 4_000_000, 400_000, 3_600_000), ("623", 0, 0, 0, 0),
                                  ("627", 0, 2_000_000, 200_000, 1_800_000)], f"xem trước tháng 1 theo khoản mục: {els(pv['pools'][0])}")
    call("POST", "/costing/run", jan)
    c1 = call("GET", "/reports/cost-card?year=2026&month=1")
    p = c1["pools"][0]
    check(c1["run"] and c1["has_elements"] and p["total"] == 14_400_000 and els(p) == els(pv["pools"][0]), "thẻ tháng 1 khớp xem trước")
    pr = {x["item_code"]: x for x in p["products"]}
    check(pr["TP1"]["elements"] == [4_500_000, 1_800_000, 0, 900_000] and pr["TP2"]["elements"] == [4_500_000, 1_800_000, 0, 900_000]
          and pr["TP1"]["unit_elements"] == [45_000, 18_000, 0, 9_000] and pr["TP2"]["unit_cost"] == 144_000,
          f"chia cho sản phẩm: TP1 {pr['TP1']['elements']}, TP2 {pr['TP2']['elements']} (đơn vị {pr['TP2']['unit_cost']})")

    # Tháng 2 dở dang theo NVL: (1,6 + 6) × 20 / 100 = 1,52tr; đầu kỳ theo cuối kỳ tháng 1; chia theo đầu kỳ + NVL (7 : 0,4 : 0 : 0,2).
    pk("2026-02-20", [line("621", "3341", 6_000_000), line("622", "3341", 3_000_000), line("6271", "3341", 1_000_000)])
    feb = {"year": 2026, "month": 2, "wip_closing": 0, "wip_quantity": 20, "products": [prod(tp1, 80)], "mode": "simple",
           "alloc_method": "coefficient", "wip_method": "material"}
    call("POST", "/costing/run", feb)
    call("POST", "/costing/run", feb)   # tính lại: không nhân đôi dòng khoản mục
    check(sql(f"select count(*) from costing_elements where company_id = {cid} and month = 2") == "4", "tính lại tháng 2: vẫn 4 dòng khoản mục")
    p = call("GET", "/reports/cost-card?year=2026&month=2")["pools"][0]
    exp = [("621", 1_000_000, 6_000_000, 1_400_000, 5_600_000), ("622", 400_000, 3_000_000, 80_000, 3_320_000), ("623", 0, 0, 0, 0),
           ("627", 200_000, 1_000_000, 40_000, 1_160_000)]
    check(els(p) == exp and p["wip_close"] == 1_520_000 and p["total"] == 10_080_000, f"tháng 2: {els(p)}")
    check(p["products"][0]["unit_cost"] == 126_000 and p["products"][0]["unit_elements"] == [70_000, 41_500, 0, 14_500], "TP1 tháng 2: 126.000 / cái")

    # Tháng 3 theo vụ việc, chi phí chung 622 phân bổ theo 621 (2 : 1).
    ja = call("POST", "/jobs", {"code": "A149", "name": "Don hang A", "is_active": True})["id"]
    jb = call("POST", "/jobs", {"code": "B149", "name": "Don hang B", "is_active": True})["id"]
    pk("2026-03-20", [line("621", "3341", 2_000_000, ja), line("621", "3341", 1_000_000, jb), line("622", "3341", 900_000)])
    mar = {"year": 2026, "month": 3, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient", "wip_method": "manual",
           "shared_basis": "621", "pools": [{"job_id": ja, "wip_closing": 0, "wip_quantity": 0, "products": [prod(tp1, 10)]},
                                            {"job_id": jb, "wip_closing": 0, "wip_quantity": 0, "products": [prod(tp2, 5)]}]}
    call("POST", "/costing/run", mar)
    c3 = call("GET", "/reports/cost-card?year=2026&month=3")
    a, b = c3["pools"]
    check(a["job_code"] == "A149" and [e["product_cost"] for e in a["elements"]] == [2_000_000, 600_000, 0, 0]
          and [e["product_cost"] for e in b["elements"]] == [1_000_000, 300_000, 0, 0], "theo vụ việc: 622 chung chia 0,6 / 0,3tr")

    # Huỷ tháng 3 → không còn dòng khoản mục; tháng chưa tính → run = false.
    call("DELETE", "/costing?year=2026&month=3")
    check(sql(f"select count(*) from costing_elements where company_id = {cid} and month = 3") == "0", "huỷ tính giá thành: xoá khoản mục")
    check(call("GET", "/reports/cost-card?year=2026&month=3")["run"] is False, "tháng chưa tính: run = false")
    call("GET", "/reports/cost-card?year=2026&month=13", expect=400)

    # Sổ chi phí SXKD S36-DN.
    s154 = call("GET", "/reports/production-cost-ledger?account=154&from=2026-01-01&to=2026-02-28")
    check(s154["by_contra"] and s154["total_debit"]["by"] == {"621": 16_000_000, "622": 7_000_000, "627": 3_000_000}
          and s154["total_credit"]["total"] == 24_480_000 and s154["closing"]["total"] == 1_520_000,
          f"154: Nợ theo khoản mục {s154['total_debit']['by']}, Có {s154['total_credit']['total']}, cuối kỳ {s154['closing']['total']}")
    s627 = call("GET", "/reports/production-cost-ledger?account=627&from=2026-01-01&to=2026-02-28")
    check(any(c["key"] == "6271" for c in s627["columns"]) and s627["total_debit"]["by"] == {"6271": 3_000_000}
          and s627["total_credit"]["total"] == 3_000_000 and s627["closing"]["by"]["6271"] == 0, "627: chia theo TK chi tiết, kết chuyển hết")
    s621 = call("GET", f"/reports/production-cost-ledger?account=621&from=2026-03-01&to=2026-03-31&jobId={ja}")
    check(s621["total_debit"]["total"] == 2_000_000 and len(s621["debits"]) == 1, "621 lọc vụ việc A: 2tr")
    s154m = call("GET", "/reports/production-cost-ledger?account=154&from=2026-03-01&to=2026-03-31")
    check(s154m["opening"]["total"] == 1_520_000, "154 tháng 3: đầu kỳ 1,52tr")
    call("GET", "/reports/production-cost-ledger?account=999&from=2026-01-01&to=2026-01-31", expect=400)
    call("GET", "/reports/production-cost-ledger?account=154&from=2026-02-01&to=2026-01-31", expect=400)
    print("XONG t149")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
