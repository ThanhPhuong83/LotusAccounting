import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (giảm giá hàng mua): chi phí mua hàng đánh dấu giảm giá — nhà cung cấp giảm 200.000 + thuế 20.000 cho lô 10 cái đã bán 4: Nợ 331 / Có 1561 120.000
# (6 cái còn tồn), Nợ 331 / Có 632 80.000 (4 cái đã bán), Nợ 331 / Có 1331 20.000; giá trị kho giảm → bán 6 cái sau giá vốn 80.000 / cái; bảng kê mua vào kê âm,
# 01/GTGT, đối chiếu GTGT, S11 khớp; tính lại giá xuất giữ nguyên. Không đổi CSDL. Chạy: python -I tests/live/t155.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state155.json")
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


def trade(t, date, lines, partner=None, header=None, price_only=False, costs=None, expect=200, inv=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": header, "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "price_only": price_only, "cost_method": "value",
         "costs": costs, "lines": [{"item_id": st["item"], "warehouse_id": wh, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": None, "source_line_id": src} for q, p, wh, src in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account), '') from voucher_lines where voucher_id = {vid}")


def bal(acc):
    return int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'")))


if step == "run":
    cid = call("POST", "/companies", {"code": "T155", "name": "Don vi thu giam gia hang mua", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap", "x", ""], ["KH01", "Khach 1", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H155", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    mh = trade("MH", "2026-03-01", [(10, 100_000, wh, None)], partner=pid["NCC01"], header="331", inv="0000001")
    trade("HD", "2026-03-05", [(4, 200_000, wh, None)], partner=pid["KH01"], header="131", inv="0000101")
    src = call("GET", f"/trade-vouchers/{mh}")["lines"][0]["id"]
    trade("MH", "2026-03-06", [(1, 1, wh, None)], partner=pid["NCC01"], header="331", price_only=True, expect=400)

    gm = trade("CP", "2026-03-10", [(10, None, wh, src)], partner=pid["NCC01"], header="331", price_only=True, inv="0000002",
               costs=[{"description": "Giam gia theo HD dieu chinh", "account": None, "partner_id": None, "amount": 200_000, "vat_rate": 10}])
    check(gl(gm) == "331/1331:20000 331/1561:120000 331/632:80000", f"bút toán giảm giá hàng mua: {gl(gm)}")
    check(sql(f"select value_in::bigint || '/' || value_out::bigint from stock_entries where voucher_id = {gm}") == "0/120000", "giảm giá trị kho 120.000 (6 cái còn tồn)")
    check(bal("331") == -880_000, f"phải trả 1.100.000 − 220.000 = {-bal('331')}")
    d = call("GET", f"/trade-vouchers/{gm}")
    check(d["header"]["price_only"] and float(d["costs"][0]["amount"]) == 200_000, "chi tiết: đánh dấu giảm giá, số giảm lưu dương")
    hd2 = trade("HD", "2026-03-20", [(6, 200_000, wh, None)], partner=pid["KH01"], header="131", inv="0000102")
    check("632/1561:480000" in gl(hd2), f"bán 6 cái sau giảm giá: giá vốn 80.000 / cái ({gl(hd2)})")
    check(bal("632") == 800_000 and bal("1561") == 0, f"tổng giá vốn 10 × 100.000 − 200.000 = {bal('632')}, kho hết")

    vin = [r for r in call("GET", "/tax/vat-list?side=in&from=2026-03-01&to=2026-03-31")["rows"]]
    print("   ", [(r["voucher_no"], r["net"], r["vat"]) for r in vin])
    check(sorted((r["net"], r["vat"]) for r in vin) == [(-200_000, -20_000), (1_000_000, 100_000)], "bảng kê mua vào: hoá đơn điều chỉnh giảm kê âm")
    vr = call("GET", "/tax/vat-return?from=2026-03-01&to=2026-03-31")
    check(vr["values"]["25"] == 80_000 and not any("133" in w for w in vr["warnings"]), f"01/GTGT: thuế đầu vào được khấu trừ 80.000 ({vr['values']['25']})")
    rec = call("GET", "/tax/vat-reconcile?from=2026-03-01&to=2026-03-31")
    check(not rec["issues"], f"đối chiếu GTGT sổ cái – bảng kê: không lệch ({rec['issues'][:2]})")
    s11 = {a["account"]: a for a in call("GET", "/inventory/stock-by-account?from=2026-03-01&to=2026-03-31")["accounts"]}
    check(s11["1561"]["diff_close"] == 0 and s11["1561"]["close_value"] == 0, "S11: 1561 khớp sổ cái")
    # Phiếu kế toán: hoá đơn điều chỉnh giảm thuế đầu vào (Có 1331 có thuế suất) kê âm; bút toán khấu trừ không phải dòng thuế.
    def pk(lines, expect=200):
        return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-03-25", "posting_date": "2026-03-25",
                                          "partner_id": pid["NCC01"], "partner_name": None, "partner_address": None, "contact_person": None,
                                          "description": "Dieu chinh giam", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                                          "header_account": None, "attachments_count": 0, "post": True, "lines": lines}, expect=expect)
    pk([{"debit_account": "331", "credit_account": "1331", "amount": 5_000, "description": "Giam thue", "partner_id": None, "job_id": None,
         "vat_rate": 10, "vat_base": 50_000, "invoice_series": "C26TAA", "invoice_no": "0000003", "invoice_date": "2026-03-25"},
        {"debit_account": "331", "credit_account": "6427", "amount": 50_000, "description": "Giam chi phi", "partner_id": None, "job_id": None}])
    pk([{"debit_account": "33311", "credit_account": "1331", "amount": 1_000, "description": "Khau tru", "partner_id": None, "job_id": None, "vat_rate": 10}], expect=400)
    vin = [r for r in call("GET", "/tax/vat-list?side=in&from=2026-03-01&to=2026-03-31")["rows"] if r["voucher_no"].startswith("PK")]
    check([(r["net"], r["vat"], r["invoice_no"]) for r in vin] == [(-50_000, -5_000, "0000003")], "phiếu kế toán điều chỉnh giảm: kê âm")
    check(not call("GET", "/tax/vat-reconcile?from=2026-03-01&to=2026-03-31")["issues"], "đối chiếu GTGT vẫn không lệch")

    call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    check(gl(gm) == "331/1331:20000 331/1561:120000 331/632:80000" and bal("632") == 800_000 and bal("1561") == 0, "tính lại giá xuất: giữ nguyên")
    print("XONG t155")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
