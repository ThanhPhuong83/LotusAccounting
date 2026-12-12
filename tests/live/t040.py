import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state040.json")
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
    cid = call("POST", "/companies", {"code": "T040", "name": "Don vi thu TNDN", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", ""], ["NCC01", "NCC", "", "x", "0101234567"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["A1", "Hang A", "Cái", "Hàng hoá", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 500_000_000, ""], ["4111", "", "", 500_000_000]]), True)
    call("POST", "/vouchers", pk("2026-02-10", "131", "5113", 100_000_000, "Doanh thu dich vu", None, pid["KH01"]))
    call("POST", "/vouchers", pk("2026-03-05", "6422", "1111", 10_000_000, "Phạt chậm nộp thuế quý 4/2025"))
    call("POST", "/vouchers", pk("2026-03-06", "6427", "1111", 20_000_000, "Chi phi dich vu mua ngoai"))
    call("POST", "/vouchers", pk("2026-03-07", "1111", "515", 5_000_000, "Cổ tức được chia từ Công ty B"))
    m = hd("2026-03-08", pid["NCC01"], [ln(it, 1, wh, 10_000_000)], t="MH"); m["header_account"] = "1111"
    mh = call("POST", "/trade-vouchers", m)["id"]

    sg = call("GET", "/tax/cit-adjustments/suggest?year=2026&quarter=1")
    print("   gợi ý:", [(x["kind"], x["amount"], x["source"].split(":")[0]) for x in sg])
    by = {x["source"].split(":")[0]: x for x in sg}
    check(set(by) == {"penalty", "cash_purchase", "dividend"} and by["penalty"]["amount"] == 10e6 and by["cash_purchase"]["amount"] == 10e6 and by["dividend"]["amount"] == 5e6
          and by["dividend"]["kind"] == "exempt", "3 gợi ý: phạt 10tr, HĐ mua trả tiền mặt 10tr (chi phí), cổ tức 5tr (miễn thuế)")
    check(by["cash_purchase"]["voucher_type"] == "MH" and by["penalty"]["voucher_type"] == "PK", "gợi ý kèm loại chứng từ để mở đúng màn")
    check(call("GET", "/tax/cit-adjustments/suggest?year=2026&quarter=2") == [], "quý 2: không có gợi ý")
    def adj(kind, amount, desc="x", quarter=1, source=None, account=None, expect=200):
        return call("POST", "/tax/cit-adjustments", {"year": 2026, "quarter": quarter, "kind": kind, "description": desc, "amount": amount, "account": account, "source": source}, expect=expect)
    for x in (by["penalty"], by["dividend"]):
        adj(x["kind"], x["amount"], x["description"], source=x["source"], account=x["account"])
    adj("nondeductible", 10_000_000, source=by["penalty"]["source"], expect=409)
    check([x["source"].split(":")[0] for x in call("GET", "/tax/cit-adjustments/suggest?year=2026&quarter=1")] == ["cash_purchase"], "gợi ý đã nhận không hiện lại")
    adj("bogus", 1, expect=400); adj("nontaxable", 0, expect=400); adj("nontaxable", 1, quarter=5, expect=400); adj("nontaxable", 1, desc="  ", expect=400)
    nt = adj("nontaxable", 3_000_000, "Hoan nhap khoan chi phi da loai")["id"]
    call("PUT", f"/tax/cit-adjustments/{nt}", {"year": 2026, "quarter": 1, "kind": "nontaxable", "description": "Hoan nhap chi phi da loai nam truoc", "amount": 2_000_000})

    call("PUT", "/tax/cit-losses", {"losses": [{"loss_year": 2024, "amount": 1}, {"loss_year": 2024, "amount": 2}]}, expect=400)
    call("PUT", "/tax/cit-losses", {"losses": [{"loss_year": 2024, "amount": 30_000_000, "note": "QT 2024"}, {"loss_year": 2019, "amount": 100_000_000}]})
    check(call("GET", "/tax/cit-losses?year=2026")["available"] == 30e6, "lỗ còn được chuyển 2026: chỉ lỗ 2024 (2019 quá 5 năm)")
    adj("loss", 50_000_000, "Chuyen lo 2024", expect=400)
    adj("loss", 30_000_000, "Chuyen lo 2024")

    c = call("GET", "/tax/cit?year=2026&quarter=1")
    print("   TNDN Q1:", {k: c[k] for k in ("ytd_profit", "adjust_add", "adjust_less", "taxable", "exempt", "loss_used", "loss_available", "taxable_income", "ytd_tax")})
    check((c["ytd_profit"], c["adjust_add"], c["adjust_less"], c["taxable"], c["exempt"], c["loss_used"], c["taxable_income"], c["ytd_tax"])
          == (75e6, 10e6, 2e6, 83e6, 5e6, 30e6, 48e6, 9_600_000), "75 + 10 − 2 = 83; − miễn 5 − lỗ 30 = 48; × 20% = 9,6tr")
    r = call("POST", "/tax/cit", {"year": 2026, "quarter": 1})
    check(sql(f"select amount_vnd::bigint from voucher_lines where voucher_id = {r['id']}") == "9600000", "bút toán 8211 / 3334 9,6tr")
    c2 = call("GET", "/tax/cit?year=2026&quarter=2")
    check(c2["taxable_income"] == 48e6 and c2["to_record"] == 0, "quý 2 luỹ kế như quý 1, không phải ghi thêm")
    lst = call("GET", "/tax/cit-adjustments?year=2026")
    check(len(lst["rows"]) == 4 and len(lst["kinds"]) == 8, "4 dòng điều chỉnh, 8 loại (166 thêm rpt_adjust → B6)")
    call("DELETE", f"/tax/cit-adjustments/{nt}")
    check(call("GET", "/tax/cit?year=2026&quarter=1")["ytd_tax"] == 10_000_000, "xoá điều chỉnh giảm 2tr → thuế 10tr")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from cit_adjustments"), sql("select count(*) from cit_losses"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
