import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state038.json")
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


if step == "run":
    cid = call("POST", "/companies", {"code": "T038", "name": "Don vi thu Tro ly AI", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"],
                         [["NCC01", "NCC khong MST", "", "x", ""], ["NCC02", "NCC Hai", "", "x", "0101234567"], ["KH01", "Khach A", "x", "", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT", "Tồn tối thiểu"], [["A1", "Hang A", "Cái", "Hàng hoá", 10, 500]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["A1", "K1", 100, 10_000_000]]), True)
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 10_000_000, ""], ["4111", "", "", 10_000_000]]), True)

    def doc(t, d, partner, qty, price, series=None, no=None):
        x = hd(d, partner, [ln(it, qty, wh, price)], t=t)
        x["invoice_series"], x["invoice_no"] = series, no
        return call("POST", "/trade-vouchers", x)["id"]
    doc("MH", "2026-11-05", pid["NCC01"], 1, 1_000_000, None, "0001")
    m2 = doc("MH", "2026-11-06", pid["NCC02"], 1, 1_000_000, "C26TAA", "0005")
    m3 = doc("MH", "2026-11-07", pid["NCC02"], 1, 1_000_000, "c26taa", " 0005")
    h1 = doc("HD", "2026-11-10", pid["KH01"], 2, 50_000, "1C26TAA", "0010")
    doc("HD", "2026-11-11", pid["KH01"], 2, 300_000, "1C26TAA", "0010")
    pc = call("POST", "/vouchers", {**pk("2026-11-15", "6422", "1111", 25_000_000, "Chi tam ung lon"), "voucher_type": "PC"})["id"]
    call("POST", "/vouchers", {**pk("2026-10-01", "6422", "3388", 1_000_000, "Nhap chua ghi so"), "post": False})

    an = call("GET", "/reports/voucher-anomalies?from=2026-11-01&to=2026-11-30")
    cnt = {s["rule"]: s["count"] for s in an["summary"]}
    print("   bất thường:", cnt)
    check(cnt == {"dup_purchase_invoice": 2, "dup_sales_invoice": 2, "negative_cash": 1, "below_cost": 1, "purchase_missing_info": 1, "old_draft": 1, "large_cash_payment": 1},
          "đủ 7 loại dấu hiệu (trùng HĐ mua không phân biệt hoa thường / khoảng trắng)")
    neg = [r for r in an["rows"] if r["rule"] == "negative_cash"][0]
    check(neg["amount"] == -15_000_000 and neg["voucher_date"].startswith("2026-11-15"), "quỹ 1111 âm 15tr từ 15/11")
    bc = [r for r in an["rows"] if r["rule"] == "below_cost"][0]
    check(bc["voucher_id"] == h1 and bc["amount"] == 152_427, "bán 2 cái giá 50 nghìn dưới giá vốn bình quân ≈126 nghìn/cái: lỗ 152.427")
    check({r["voucher_id"] for r in an["rows"] if r["rule"] == "dup_purchase_invoice"} == {m2, m3}, "trùng hoá đơn mua đúng 2 chứng từ của NCC02")
    check([r["rule"] for r in call("GET", "/reports/voucher-anomalies?from=2026-10-01&to=2026-10-31")["rows"]] == ["old_draft"], "tháng 10: chỉ có chứng từ nháp tồn lâu")

    # ---- Công cụ trợ lý (chạy trực tiếp, không gọi AI)
    def tool(name, inp, expect_error=False):
        r = call("POST", f"/assistant/tools/{name}", inp)
        check(r["is_error"] == expect_error, f"công cụ {name}{' báo lỗi tham số' if expect_error else ''}: {r['content'][:90]}")
        return None if expect_error else json.loads(r["content"])
    ag = tool("debt_aging", {"account": "131", "as_of": "2026-12-08"})
    check(ag["total_balance"] == 770_000 and ag["buckets"][0]["bucket"] == "trong hạn", "tuổi nợ 131: 2 HĐ = 110 nghìn + 660 nghìn")
    tool("debt_aging", {"account": "999"}, expect_error=True)
    cp = tool("cash_position", {"as_of": "2026-11-30"})
    check(cp["cash"] == -15_000_000, "tồn quỹ −15tr")
    tool("payroll_summary", {"year": 2026})
    tool("project_status", {"status": "all"})
    cs = tool("customer_segments", {})
    check(any(c["segment"] == "new" for c in cs["counts"]), "phân hạng: KH01 khách mới")
    ia = tool("inventory_alerts", {"idle_days": 30})
    check(len(ia["below_min_stock"]) == 1 and ia["below_min_stock"][0]["code"] == "A1", "A1 dưới tồn tối thiểu 500")
    td = tool("tax_deadlines", {"period": "Q", "count": 3})
    check(len(td["deadlines"]) == 3, "3 hạn thuế sắp tới")
    va = tool("voucher_anomalies", {"from": "2026-11-01", "to": "2026-11-30"})
    check(len(va["summary"]) == 7 and len(va["items"]) == 9 and va["items"][0]["severity"] == "high", "công cụ soát xét: 7 loại, 9 dòng, mức cao trước")
    tool("find_accounts", {"query": "111"})

    # ---- Nhận xét tài chính
    d = call("GET", "/assistant/insights/data?from=2026-11-01&to=2026-11-30")
    check(d["cash"]["cash"] == -15_000_000 and d["receivables"]["total"] == 770_000 and len(d["income_statement"]) > 0 and len(d["anomalies"]) == 7,
          "số liệu gửi AI: B02, tiền, công nợ, bất thường")
    call("GET", "/assistant/insights/data?from=2025-01-01&to=2026-11-30", expect=400)
    st_ = call("GET", "/assistant/status")
    if not st_["configured"]:
        call("POST", "/assistant/insights", {"from": "2026-11-01", "to": "2026-11-30"}, expect=503)
    else:
        print("   (máy chủ đã có khoá Claude API — bỏ qua gọi AI thật để không tốn phí)")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
