import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state043.json")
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


def pk(date, debit, credit, amount, desc, partner=None):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]}


def adj(year, quarter, kind, amount, desc="x", expect=200):
    return call("POST", "/tax/cit-adjustments", {"year": year, "quarter": quarter, "kind": kind, "description": desc, "amount": amount, "account": None, "source": None}, expect=expect)


def raw_post(path, body):
    req = urllib.request.Request(B + path, method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def vals(a):
    return {l["code"]: l["value"] for l in a["lines"]}




def raw_get_full(path):
    req = urllib.request.Request(B + path, headers=H)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.headers.get("Content-Type"), r.read()
    except urllib.error.HTTPError as e:
        return e.code, None, e.read()


def ln(item, price, vat):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": 1, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def tv(t, date, partner, lines):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Ban hang", "header_account": "131",
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


def pkvat(date, amount, base, desc, partner):
    v = pk(date, "131", "33311", amount, desc, partner)
    v["lines"][0]["vat_rate"] = 8
    v["lines"][0]["vat_base"] = base
    return v


if step == "run":
    cid = call("POST", "/companies", {"code": "T043", "name": "Don vi thu giam thue GTGT", "tax_code": "0107777777", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"], [["KH01", "Khach A", "x", "", "0101111111"], ["KH02", "Khach B", "x", "", ""]]), True)
    pid = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"],
                      [["A", "Dich vu sua chua", "Lần", "Dịch vụ", 8], ["B", "Cuoc vien thong", "Tháng", "Dịch vụ", 10], ["C", "Dich vu ve sinh", "Lần", "Dịch vụ", 8]]), True)
    it = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}

    call("POST", "/trade-vouchers", tv("HD", "2026-03-02", pid["KH01"], [ln(it["A"], 100_000_000, 8), ln(it["B"], 50_000_000, 10)]))
    call("POST", "/trade-vouchers", tv("HD", "2026-03-05", pid["KH02"], [ln(it["A"], 40_000_000, 8), ln(it["C"], 20_000_000, 8)]))
    call("POST", "/trade-vouchers", tv("HD", "2026-03-10", pid["KH01"], [ln(it["C"], 30_000_000, 10)]))
    call("POST", "/trade-vouchers", tv("TL", "2026-03-20", pid["KH01"], [ln(it["A"], 10_000_000, 8)]))
    call("POST", "/vouchers", pkvat("2026-03-25", 500_000, 5_000_000, "Phi van chuyen", pid["KH01"]))
    call("POST", "/vouchers", pkvat("2026-03-26", 80_000, None, "Phu thu", pid["KH02"]))
    call("POST", "/trade-vouchers", tv("HD", "2027-01-05", pid["KH01"], [ln(it["A"], 10_000_000, 8)]))

    r = call("GET", "/tax/vat-reduction?from=2026-03-01&to=2026-03-31")
    rows = [(x["code"], x["name"], x["net"], x["vat"], x["reduced"], x["invoices"]) for x in r["rows"]]
    print("   mặt hàng:", rows)
    check(rows == [("A", "Dich vu sua chua", 130e6, 10.4e6, 2.6e6, 3), ("C", "Dich vu ve sinh", 20e6, 1.6e6, 400_000, 1),
                   (None, "Phi van chuyen", 5e6, 500_000, 100_000, 1), (None, "Phu thu", 0, 80_000, 0, 1)],
          "A 100 + 40 − trả lại 10 = 130 → giảm 2,6 tr; C 20 (phần 8%); dòng ghi tay; B (10%) không vào")
    check(all(x["rate_standard"] == 10 and x["rate_reduced"] == 8 for x in r["rows"]) and [x["stt"] for x in r["rows"]] == [1, 2, 3, 4], "thuế suất 10% → 8%, STT")
    check((r["total_net"], r["total_reduced"]) == (155e6, 3.1e6), "tổng giá trị 155 tr, thuế được giảm 3,1 tr")
    inv = [(x["voucher_type"], x["net"], x["reduced"], x["manual"]) for x in r["invoices"]]
    print("   chứng từ:", inv)
    check(inv == [("HD", 100e6, 2e6, False), ("HD", 60e6, 1.2e6, False), ("TL", -10e6, -200_000, False), ("PK", 5e6, 100_000, True), ("PK", 0, 0, True)],
          "theo chứng từ: HĐ 100 / 60 (A + C), trả lại −10, 2 dòng ghi tay")
    check([(m["code"], m["net_reduced"], m["net_standard"]) for m in r["mixed"]] == [("C", 20e6, 30e6)], "C bán cả 8% và 10%")
    w = r["warnings"]
    for x in w: print("   ⚠", x)
    check(len(w) == 3 and "Dich vu ve sinh" in w[0] and "Phi van chuyen" in w[1] and "chưa nhập giá trị chưa thuế" in w[2], "3 cảnh báo: C lẫn thuế suất, thuế ghi tay lệch 8%, dòng thiếu giá trị")
    r2 = call("GET", "/tax/vat-reduction?from=2027-01-01&to=2027-01-31")
    check(r2["total_reduced"] == 200_000 and any("31/12/2026" in x for x in r2["warnings"]), "tháng 01/2027: 8% sau ngày hết chính sách → cảnh báo")
    r3 = call("GET", "/tax/vat-reduction?from=2026-04-01&to=2026-04-30")
    check(r3["rows"] == [] and r3["warnings"] == [] and r3["total_reduced"] == 0, "tháng không bán 8%: trống, không cảnh báo")
    call("GET", "/tax/vat-reduction?from=2026-03-31&to=2026-03-01", expect=400)
    call("GET", "/tax/vat-reduction?from=2025-01-01&to=2026-03-31", expect=400)
    vr = call("GET", "/tax/vat-return?from=2026-03-01&to=2026-03-31")
    check(vr["values"]["32"] == 155e6 + 50e6 + 30e6 - 0 and vr["values"]["33"] == 10.4e6 + 1.6e6 + 500_000 + 80_000 + 5e6 + 3e6,
          "tờ khai 01/GTGT [32] gồm cả 8% và 10% (khớp phụ lục)")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
