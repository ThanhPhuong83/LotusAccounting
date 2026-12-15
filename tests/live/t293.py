import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (TODO đợt 7 — thuế): lịch thuế xếp theo năm của hạn nộp; thuế tài nguyên giữ vụ việc khi sửa, hạn nộp lùi ngày nghỉ;
# phụ lục giảm thuế theo mặt hàng trừ dòng ghi giảm / bút toán huỷ; hoá đơn phải thanh toán không dùng tiền mặt gồm dòng thuế trên phiếu chi,
# cộng hoá đơn cùng ngày cùng người bán; quyết toán TNDN: E lấy tới hạn quý 4 đã lùi ngày nghỉ, có E2/E3/G2/G3; ghi chú lãi vay đầu kỳ tối đa 250.
# Chạy: python -I tests/live/t293.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state293.json")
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



def vch(t, date, lines, partner=None, post=True):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": t + " " + date,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": post,
                                      "lines": [{"description": None, "partner_id": None, "job_id": None, "vat_rate": None, "vat_base": None, **l} for l in lines]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T293", "name": "Don vi thu thue dot 7", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    # ---- Lịch thuế: hạn tháng 12/2026 (20/01/2027) nằm ở lịch 2027, không ở lịch 2026
    c26 = call("GET", "/tax/calendar?year=2026&period=M")
    c27 = call("GET", "/tax/calendar?year=2027&period=M")
    check(all(r["due_date"][:4] == "2026" for r in c26), "lịch 2026: mọi hạn trong năm 2026")
    check(any(r["due_date"][:10] == "2027-01-20" and "12/2026" in r["title"] for r in c27), "lịch 2027 có hạn 20/01/2027 của tháng 12/2026")
    # ---- Thuế tài nguyên: vụ việc giữ khi sửa; hạn 20/06/2026 (thứ bảy) lùi sang 22/06
    job = call("POST", "/jobs", {"code": "VV1", "name": "Vu viec 1", "is_active": True})["id"]
    line = {"resource": "Cat", "unit": "m3", "quantity": 10, "price": 100000, "rate": 10, "tax": None, "account": None, "job_id": job}
    rt = call("POST", "/resource-tax", {"period": "2026-05-01", "description": None, "lines": [line]})["id"]
    call("PUT", f"/resource-tax/{rt}", {"period": "2026-05-01", "description": "sua", "lines": [{**line, "quantity": 12}]})
    d = call("GET", f"/resource-tax/{rt}")
    check(d["lines"][0]["job_id"] == job, "sửa tờ khai tài nguyên: giữ vụ việc")
    check(sql(f"select count(*) from voucher_lines l join vouchers v on v.id = l.voucher_id where v.company_id = {cid} and l.credit_account like '3336%' and l.job_id = {job}") == "1",
          "phiếu kế toán mới có vụ việc trên dòng chi phí")
    r = [x for x in call("GET", "/resource-tax?year=2026") if x["id"] == rt][0]
    check(r["due_date"][:10] == "2026-06-22", f"hạn nộp 20/06/2026 thứ bảy → 22/06 ({r['due_date']})")
    # ---- Giao dịch liên kết: ghi chú lãi vay đầu kỳ tối đa 250
    call("PUT", "/rpt/interest-opening", {"lines": [{"origin_year": 2024, "amount": 1000, "note": "x" * 251}]}, expect=400)
    # ---- Phụ lục giảm thuế: dòng ghi giảm 8% và bút toán huỷ trừ ở bảng Theo mặt hàng
    cus = call("POST", "/partners", {"code": "K1", "name": "Khach K1", "tax_code": "0102000001", "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    sup = call("POST", "/partners", {"code": "N1", "name": "NCC N1", "tax_code": "0101000001", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    sv = call("POST", "/items", {"code": "DV", "name": "Dich vu", "unit": "Lan", "item_type": "service", "vat_rate": 8, "is_active": True})["id"]
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05", "partner_id": cus, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": "HD", "header_account": "131", "invoice_series": None, "invoice_no": None,
         "invoice_date": None, "due_date": "2026-03-05", "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": sv, "quantity": 1, "unit_price": 10000, "vat_rate": 8, "account": None}]})
    vch("PT", "2026-03-01", [{"debit_account": "1111", "credit_account": "4111", "amount": 50000000}])
    vch("PC", "2026-03-10", [{"debit_account": "33311", "credit_account": "1111", "amount": 40, "vat_rate": 8, "vat_base": 500, "description": "Giam gia DV"}], cus)
    pt = vch("PT", "2026-03-12", [{"debit_account": "1111", "credit_account": "33311", "amount": 80, "vat_rate": 8, "vat_base": 1000, "description": "Thu them DV"}], cus)
    call("POST", f"/vouchers/{pt}/reverse", {"date": "2026-03-20", "description": "Huy"})
    red = call("GET", "/tax/vat-reduction?from=2026-03-01&to=2026-03-31")
    by_item = sum(float(x["net"]) for x in red["rows"])
    by_inv = sum(float(x["net"]) for x in red["invoices"])
    check(by_item == 9500 and by_inv == 9500, f"giảm thuế: theo mặt hàng = theo chứng từ = 10.000 − 500 ({by_item} / {by_inv})")
    # ---- Không dùng tiền mặt: dòng thuế trên phiếu chi; cộng cùng ngày cùng người bán
    for amt in (3000000, 3000000):
        vch("PC", "2026-03-15", [{"debit_account": "6422", "credit_account": "1111", "amount": amt},
                                 {"debit_account": "1331", "credit_account": "1111", "amount": amt // 10, "vat_rate": 10, "vat_base": amt}], sup)
    nc = [x for x in call("GET", "/tax/noncash-payments?from=2026-03-01&to=2026-03-31&threshold=5000000")["rows"] if x["voucher_type"] == "PC"]
    check(len(nc) == 2 and all(float(x["paid_cash"]) == 3300000 and float(x["same_day_total"]) == 6600000 and x["status"] == "cash" for x in nc),
          f"hai phiếu chi 3,3 tr cùng ngày cùng NCC: kê cả hai, tiền mặt, cộng 6,6 tr ({[(x['paid_cash'], x['same_day_total']) for x in nc]})")
    nc2 = call("GET", "/tax/noncash-payments?from=2026-03-01&to=2026-03-31&threshold=7000000")["rows"]
    check(not [x for x in nc2 if x["voucher_type"] == "PC"], "ngưỡng 7 tr: không kê")
    # ---- Quyết toán TNDN: hạn quý 4 năm 2026 = 30/01/2027 (thứ bảy) → 01/02/2027
    vch("PC", "2026-01-30", [{"debit_account": "3334", "credit_account": "1111", "amount": 111000}])
    vch("PC", "2026-04-20", [{"debit_account": "3334", "credit_account": "1111", "amount": 222000}])
    vch("PT", "2027-01-05", [{"debit_account": "1111", "credit_account": "4111", "amount": 5000000}])
    vch("PC", "2027-02-01", [{"debit_account": "3334", "credit_account": "1111", "amount": 444000}])
    a26 = {l["code"]: l for l in call("GET", "/tax/cit-annual?year=2026")["lines"]}
    check(float(a26["E1"]["value"]) == 666000, f"E1 năm 2026 = 222.000 + 444.000 (nộp 01/02/2027 do lùi ngày nghỉ), bỏ 30/01/2026 ({a26['E1']['value']})")
    check(all(k in a26 for k in ("E2", "E3", "G2", "G3")) and a26["G"]["formula"] == "G1+G2+G3", "có dòng E2, E3, G2, G3")
    a27 = {l["code"]: l for l in call("GET", "/tax/cit-annual?year=2027")["lines"]}
    check(float(a27["E1"]["value"]) == 0, f"E1 năm 2027 không lấy tiền nộp 01/02/2027 ({a27['E1']['value']})")
    print("DONE")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from resource_tax_lines where return_id in (select id from resource_tax_returns where company_id = {cid}); delete from resource_tax_returns where company_id = {cid}",
                  f"delete from rpt_interest_opening where company_id = {cid}",
                  f"update vouchers set reversal_of = null where company_id = {cid}; delete from vouchers where company_id = {cid}",
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from jobs where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
