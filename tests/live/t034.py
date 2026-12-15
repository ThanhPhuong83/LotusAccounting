import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state034.json")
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
    cid = call("POST", "/companies", {"code": "T034", "name": "Don vi thu Thue", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["KH01", "Khach A", "x", ""], ["NCC01", "NCC Mot", "", "x"]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["A1", "Hang A", "Cái", "Hàng hoá", 10]]), True)
    it = int(sql(f"select id from items where company_id = {cid}"))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán"], [["NH01", "0011001234567", "Vietcombank", "1121"]]), True)
    bank = int(sql(f"select id from bank_accounts where company_id = {cid}"))
    imp("opening-balances", xlsx(["Tài khoản", "Mã đối tượng", "Dư Nợ", "Dư Có"], [["1111", "", 100_000_000, ""], ["1121", "", 100_000_000, ""], ["4111", "", "", 200_000_000]]), True)

    def mh(date, qty, price, header):
        d = hd(date, pid["NCC01"], [ln(it, qty, wh, price)], t="MH")
        d["header_account"] = header
        return call("POST", "/trade-vouchers", d)["id"]
    m1 = mh("2026-01-10", 10, 1_000_000, "331")
    m2 = mh("2026-01-15", 3, 2_000_000, "1111")
    mh("2026-01-20", 1, 3_000_000, "331")
    call("POST", "/trade-vouchers", hd("2026-02-10", pid["KH01"], [ln(it, 5, wh, 3_000_000)]))
    call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": pid["NCC01"], "cash_account": "1121", "bank_account_id": bank, "date": "2026-02-01",
                                         "items": [{"invoice_voucher_id": m1, "amount": 6_000_000}]})
    call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": pid["NCC01"], "cash_account": "1111", "date": "2026-02-02",
                                         "items": [{"invoice_voucher_id": m1, "amount": 5_000_000}]})
    call("POST", "/vouchers", pk("2026-03-05", "6422", "1331", 100_000, "Thue GTGT khong duoc khau tru"))

    # ---- Hoá đơn mua ≥ 5 triệu
    nc = call("GET", "/tax/noncash-payments?from=2026-01-01&to=2026-03-31")
    rows = {r["voucher_id"]: r for r in nc["rows"]}
    print("   ≥5tr:", [(r["voucher_no"], r["total"], r["paid_bank"], r["paid_cash"], r["unpaid"], r["status"], r["vat_at_risk"]) for r in nc["rows"]])
    check(len(rows) == 2 and rows[m1]["paid_bank"] == 6e6 and rows[m1]["paid_cash"] == 5e6 and rows[m1]["status"] == "cash" and rows[m1]["vat_at_risk"] == 454_545,
          "HĐ 11tr: 6tr chuyển khoản + 5tr tiền mặt → rủi ro thuế 1tr × 5/11 = 454.545")
    check(rows[m2]["paid_cash"] == 6.6e6 and rows[m2]["status"] == "cash" and rows[m2]["vat_at_risk"] == 600_000, "HĐ 6,6tr trả tiền mặt ngay (Có 1111) → mất 600 nghìn thuế")
    check(len(call("GET", "/tax/noncash-payments?from=2026-01-01&to=2026-03-31&threshold=20000000")["rows"]) == 0, "ngưỡng 20tr: không có")

    # ---- Đối chiếu GTGT
    rc = call("GET", "/tax/vat-reconcile?from=2026-01-01&to=2026-03-31")
    print("   tháng:", rc["months"])
    print("   lệch:", [(x["side"], x["voucher_no"], x["list_vat"], x["gl_vat"], x["reason"]) for x in rc["issues"]])
    check(len(rc["issues"]) == 1 and rc["issues"][0]["side"] == "in" and rc["issues"][0]["gl_vat"] == -100_000 and rc["issues"][0]["list_vat"] == 0,
          "chỉ PK Nợ 6422 / Có 1331 lệch (sổ cái −100 nghìn, bảng kê không có)")
    mi = [m for m in rc["months"] if m["side"] == "in" and m["month"] == 1][0]
    check(mi["list_vat"] == mi["gl_vat"] == 1_900_000, "tháng 1 thuế đầu vào sổ cái = bảng kê = 1,9tr")

    # ---- TNDN tạm tính
    c1 = call("GET", "/tax/cit?year=2026&quarter=1")
    print("   TNDN Q1:", c1)
    check(c1["ytdTax"] if "ytdTax" in c1 else c1["ytd_tax"] == round(max(c1["ytd_profit"], 0) * 0.2), "thuế tạm tính = 20% lợi nhuận luỹ kế")
    check(c1["ytd_profit"] > 0 and c1["recorded"] == 0 and c1["to_record"] == c1["ytd_tax"], "chưa ghi nhận → cần lập đủ")
    call("GET", "/tax/cit?year=2026&quarter=5", expect=400)
    r = call("POST", "/tax/cit", {"year": 2026, "quarter": 1})
    check(sql(f"select debit_account||'/'||credit_account||' '||amount_vnd::bigint||' '||voucher_date from voucher_lines l join vouchers v on v.id = l.voucher_id where v.id = {r['id']}")
          == f"8211/3334 {int(c1['ytd_tax'])} 2026-03-31", "PK Nợ 8211 / Có 3334 ngày 31/03")
    c1b = call("GET", "/tax/cit?year=2026&quarter=1")
    check(c1b["recorded"] == c1["ytd_tax"] and c1b["to_record"] == 0 and c1b["ytd_profit"] == c1["ytd_profit"], "đã ghi nhận; lợi nhuận trước thuế không đổi")
    call("POST", "/tax/cit", {"year": 2026, "quarter": 1}, expect=400)
    c2 = call("GET", "/tax/cit?year=2026&quarter=2&rate=15")
    check(c2["to_record"] == round(c1["ytd_profit"] * 0.15) - c1["ytd_tax"] and c2["to_record"] < 0, "quý 2 thuế suất 15%: điều chỉnh giảm")

    # ---- Lịch nộp thuế
    cm = call("GET", "/tax/calendar?year=2026&period=M")
    cq = call("GET", "/tax/calendar?year=2026&period=Q")
    check(len(cm) == 17 and len(cq) == 9, "theo tháng 17 hạn, theo quý 9 hạn (2026 bỏ lệ phí môn bài)")
    q4 = [x for x in call("GET", "/tax/calendar?year=2027&period=M") if "TNDN quý 4/2026" in x["title"]][0]
    check(q4["due_date"].startswith("2027-02-01"), "tạm nộp TNDN quý 4/2026 (lịch năm 2027) hạn 30/01/2027 (thứ Bảy) → 01/02/2027")
    check(not [x for x in cm if "quý 4/2026" in x["title"]] and [x for x in cm if "quý 4/2025" in x["title"]], "lịch 2026: có hạn quý 4/2025, không có quý 4/2026")
    check([x for x in cm if "tháng 01/2026" in x["title"]][0]["due_date"].startswith("2026-02-20"), "GTGT tháng 1 hạn 20/02")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from items"), sql("select count(*) from debt_settlements"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
