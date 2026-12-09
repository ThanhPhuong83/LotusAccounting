import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state036.json")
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


def pk(date, debit, credit, amount, desc, job=None, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": job}]}


if step == "run":
    cid = call("POST", "/companies", {"code": "T036", "name": "Don vi thu Du an", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Chu dau tu A", "x", ""]]), True)
    kh = int(sql(f"select id from partners where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 200_000_000, ""], ["4111", "", "", 200_000_000]]), True)
    j1 = call("POST", "/jobs", {"code": "CT01", "name": "Cong trinh A", "start_date": "2026-01-01", "end_date": "2026-06-30", "is_active": True,
                                "partner_id": kh, "manager": "Anh B", "contract_value": 100_000_000, "status": "active", "note": None})["id"]
    j2 = call("POST", "/jobs", {"code": "VV02", "name": "Vu viec khong HD", "start_date": None, "end_date": None, "is_active": True,
                                "partner_id": None, "manager": None, "contract_value": 0, "status": "done", "note": None})["id"]
    call("POST", "/vouchers", pk("2026-03-10", "621", "1111", 30_000_000, "Vat lieu CT01", j1))
    call("POST", "/vouchers", pk("2026-03-20", "622", "3341", 20_000_000, "Nhan cong CT01", j1))
    call("POST", "/vouchers", pk("2026-03-25", "6277", "1111", 10_000_000, "Thue may CT01", j1))
    call("POST", "/vouchers", pk("2026-03-31", "131", "5113", 40_000_000, "Nghiem thu dot 1 CT01", j1, kh))
    # Tính giá thành theo vụ việc, giữ toàn bộ là dở dang → GT chuyển 62x sang 154 của CT01
    call("POST", "/costing/run", {"year": 2026, "month": 3, "wip_closing": 0, "products": [], "mode": "job", "alloc_method": "coefficient",
                                   "wip_method": "manual", "shared_basis": "direct", "pools": [{"job_id": j1, "wip_closing": 60_000_000, "wip_quantity": None, "products": []}]})
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and job_id = {j1} and account = '154'") == "60000000", "GT: 154 của CT01 = 60tr")

    # ---- Dự toán
    def est(lines, expect=200):
        return call("PUT", f"/projects/{j1}/estimates", {"lines": [{"account": a, "amount": v, "note": None} for a, v in lines]}, expect=expect)
    est([("5113", 1)], 400)
    est([("62", 1), ("621", 1)], 400)
    est([("6299", 1)], 400)
    est([("621", 1), ("621", 2)], 400)
    est([("621", 35_000_000), ("622", 25_000_000), ("627", 10_000_000)])
    e = call("GET", f"/projects/{j1}/estimates")
    act = {x["account"]: (x["amount"], x["actual"], x["rate"]) for x in e["lines"]}
    print("   dự toán:", act, e["other"])
    check(act == {"621": (35e6, 30e6, 85.7), "622": (25e6, 20e6, 80.0), "627": (10e6, 10e6, 100.0)}, "thực hiện theo dự toán (GT không làm mất chi phí 62x)")

    pr = {r["code"]: r for r in call("GET", "/reports/project-progress?asOf=2026-12-08")}
    a = pr["CT01"]
    print("   tiến độ:", {k: a[k] for k in ("contract_value", "estimate", "revenue", "billed_rate", "spent", "cost_rate", "wip", "pl_cost", "profit", "expected_profit", "expected_margin", "warnings")})
    check((a["revenue"], a["billed_rate"], a["spent"], a["cost_rate"], a["wip"], a["expected_profit"], a["expected_margin"]) == (40e6, 40.0, 60e6, 85.7, 60e6, 30e6, 30.0),
          "CT01: xuất HĐ 40%, chi phí 85,7% dự toán, dở dang 60tr, lãi dự kiến 30tr (30%)")
    check("Quá hạn 161 ngày" in a["warnings"] and "Chi phí đi trước" in a["warnings"], "cảnh báo quá hạn + chi phí đi trước doanh thu")
    check(pr["VV02"]["expected_profit"] is None and pr["VV02"]["warnings"] == "", "vụ việc không hợp đồng: không tính lãi dự kiến")

    # ---- Kết chuyển giá vốn
    pv = call("GET", f"/projects/{j1}/cost-transfer?date=2026-12-08&method=revenue")
    print("   đề xuất theo doanh thu:", pv)
    check(pv["target"] == 28e6 and pv["suggested"] == 28e6 and pv["wip154"] == 60e6, "theo doanh thu: 70tr × 40% = 28tr")
    call("GET", f"/projects/{j2}/cost-transfer?method=revenue", expect=400)
    r = call("POST", f"/projects/{j1}/cost-transfer", {"date": "2026-12-08", "method": "revenue"})
    check(sql(f"select debit_account||'/'||credit_account||' '||amount_vnd::bigint||' '||job_id from voucher_lines where voucher_id = {r['id']}") == f"632/154 28000000 {j1}",
          "PK Nợ 632 / Có 154 28tr gắn CT01")
    a = {r["code"]: r for r in call("GET", "/reports/project-progress?asOf=2026-12-08")}["CT01"]
    check(a["pl_cost"] == 28e6 and a["profit"] == 12e6 and a["wip"] == 32e6 and a["spent"] == 60e6, "sau kết chuyển: giá vốn 28tr, lãi 12tr, dở dang 32tr, chi phí theo dự toán không đổi")
    call("POST", f"/projects/{j1}/cost-transfer", {"date": "2026-12-08", "method": "all", "amount": 40_000_000}, expect=400)
    pv = call("GET", f"/projects/{j1}/cost-transfer?date=2026-12-08&method=all")
    check(pv["suggested"] == 32e6, "toàn bộ: còn 32tr")
    call("POST", f"/projects/{j1}/cost-transfer", {"date": "2026-12-08", "method": "all"})
    call("POST", f"/projects/{j1}/cost-transfer", {"date": "2026-12-08", "method": "all"}, expect=400)
    check(call("GET", f"/projects/{j1}/cost-transfer?method=revenue")["suggested"] == 0, "đã kết chuyển vượt tỷ lệ doanh thu: đề xuất 0")
    call("POST", "/vouchers", pk("2026-12-08", "6427", "1111", 1_500_000, "Chi phi khac CT01", j1))
    e = call("GET", f"/projects/{j1}/estimates")
    check([(o["account"], o["actual"]) for o in e["other"]] == [("6427", 1_500_000)], "chi phí ngoài dự toán: chỉ 6427 (giá vốn kết chuyển từ 154 không tính)")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from jobs"), sql("select count(*) from job_estimates"), sql("select count(*) from period_jobs"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
