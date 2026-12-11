import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (128): chi phí dở dang đầu kỳ theo đối tượng tập hợp chi phí và khoản mục — khai báo / kiểm tra / đối chiếu với số dư 154, tính giá thành
# theo vụ việc lấy dở dang đầu kỳ từng đối tượng chia theo khoản mục đã khai, khoá sửa khi đã tính giá thành, tiến độ / kết chuyển giá vốn dự án.
# Chạy: python -I tests/live/t175.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state175.json")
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


def wo(job, m=0, l=0, mc=0, o=0, acc="154", expect=200, wid=None):
    body = {"job_id": job, "account": acc, "material": m, "labor": l, "machine": mc, "overhead": o, "note": None}
    return call("PUT" if wid else "POST", f"/wip-openings/{wid}" if wid else "/wip-openings", body, expect)


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T175", "name": "Don vi thu do dang dau ky", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    item = lambda c: call("POST", "/items", {"code": c, "name": f"San pham {c}", "unit": "Cái", "item_type": "finished", "vat_rate": 10,
                                             "is_active": True, "cost_method": "average"})["id"]
    tp1, tp2 = item("TP1"), item("TP2")
    prod = lambda it, q: {"item_id": it, "warehouse_id": wh, "quantity": q, "coefficient": 1, "norm_cost": None}
    ja = call("POST", "/jobs", {"code": "CT175A", "name": "Cong trinh A", "is_active": True})["id"]
    jb = call("POST", "/jobs", {"code": "DH175B", "name": "Don hang B", "is_active": True})["id"]
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["154", 5_000_000, ""], ["4111", "", 5_000_000]]))
    if step == "ui":
        # Dữ liệu cho tests/live/ui/erp-175-shot.js: chỉ khai công trình A (3tr) — lệch số dư 154 (5tr).
        wo(ja, m=2_000_000, l=1_000_000)
        print("cid", cid)
        sys.exit(0)
    # 1) Khai báo: kiểm tra TK, số, trùng; đối chiếu lệch rồi khớp.
    wo(ja, acc="155", m=1, expect=400)
    wo(ja, expect=400)
    wo(ja, m=-1, expect=400)
    a = wo(ja, m=2_000_000, l=1_000_000)["id"]
    wo(ja, m=1, expect=409)
    ck = call("GET", "/wip-openings/check")
    check(len(ck["rows"]) == 1 and not ck["rows"][0]["matched"] and float(ck["rows"][0]["declared"]) == 3_000_000 and not ck["locked"], "đối chiếu: 3tr ≠ 5tr")
    b = wo(jb, m=1_000_000, o=500_000)["id"]
    wo(jb, m=1_500_000, o=500_000, wid=b)
    check(call("GET", "/wip-openings/check")["rows"][0]["matched"], "đối chiếu: khớp 5tr")
    check(all(x["matched"] for x in call("GET", "/import/opening-check")["wip"]), "màn đối chiếu đầu kỳ có dở dang theo đối tượng")
    lst = {x["job_code"]: x for x in call("GET", "/wip-openings")}
    check(float(lst["DH175B"]["total"]) == 2_000_000 and lst["CT175A"]["job_name"] == "Cong trinh A", "danh sách dở dang đầu kỳ")
    # 2) Dự án: chi phí dở dang gồm phần đầu kỳ.
    pk("2026-01-20", [line("621", "3341", 1_000_000, ja), line("621", "3341", 1_000_000, jb), line("622", "3341", 600_000)])
    prog = {x["code"]: x for x in call("GET", "/reports/project-progress?asOf=2026-01-31")}
    check(float(prog["CT175A"]["wip"]) == 4_000_000 and float(prog["DH175B"]["wip"]) == 3_000_000, f"tiến độ dự án: dở dang A 4tr, B 3tr ({prog['CT175A']['wip']})")
    tr = call("GET", f"/projects/{ja}/cost-transfer?date=2026-01-31")
    check(float(tr["wip154"]) == 3_000_000, f"kết chuyển giá vốn: 154 dự án A gồm đầu kỳ 3tr ({tr['wip154']})")
    # 3) Giá thành theo vụ việc: dở dang đầu kỳ từng đối tượng theo khoản mục đã khai.
    jan = {"year": 2026, "month": 1, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient", "wip_method": "manual",
           "shared_basis": "621", "pools": [{"job_id": ja, "wip_closing": 0, "wip_quantity": 0, "products": [prod(tp1, 10)]},
                                            {"job_id": jb, "wip_closing": 0, "wip_quantity": 0, "products": [prod(tp2, 5)]}]}
    pv = call("POST", "/costing/preview", jan)
    pa, pb = pv["pools"]
    check(els(pa) == [("621", 2_000_000, 1_000_000, 0, 3_000_000), ("622", 1_000_000, 300_000, 0, 1_300_000), ("623", 0, 0, 0, 0), ("627", 0, 0, 0, 0)]
          and pa["total"] == 4_300_000, f"vụ việc A: đầu kỳ 2tr + 1tr theo khoản mục ({els(pa)})")
    check(els(pb)[0][1] == 1_500_000 and els(pb)[3][1] == 500_000 and pb["total"] == 3_300_000, f"vụ việc B: đầu kỳ 1,5tr + 0,5tr ({els(pb)})")
    call("POST", "/costing/run", jan)
    b154 = int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '154%'")))
    check(b154 == -5_000_000, f"154: sổ cái −5tr bù số dư đầu kỳ 5tr ({b154})")
    # 4) Đã tính giá thành: khoá sửa / xoá.
    wo(ja, m=1, l=1, wid=a, expect=409)
    call("DELETE", f"/wip-openings/{a}", expect=409)
    check(call("GET", "/wip-openings/check")["locked"], "đã tính giá thành: khoá")
    call("DELETE", "/costing?year=2026&month=1")
    call("DELETE", f"/wip-openings/{b}")
    check(len(call("GET", "/wip-openings")) == 1, "huỷ giá thành: xoá được")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from costing_elements where company_id = {cid}; delete from period_jobs where company_id = {cid}; delete from wip_openings where company_id = {cid}; "
                  f"delete from opening_balances where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from jobs where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
