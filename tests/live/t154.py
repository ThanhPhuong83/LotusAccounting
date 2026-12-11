import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (114): giảm giá hàng bán — chứng từ hàng bán bị trả lại đánh dấu chỉ giảm giá: Nợ 5213 / Có 131, Nợ 33311 / Có 131, không nhập lại kho, không đảo
# giá vốn, không cần kho / hoá đơn gốc; bảng kê bán ra và tờ khai 01/GTGT giảm thuế đầu ra; sổ chi tiết bán hàng không trừ số lượng; chỉ TL đánh dấu được;
# đổi lại thành trả hàng thì nhập kho. Chạy: python -I tests/live/t154.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state154.json")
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


def trade(t, date, lines, partner=None, header=None, price_only=False, expect=200, vid=None, src=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": header, "invoice_series": "C26TAA" if t in ("HD", "TL") else None, "invoice_no": f"{t}{date[-2:]}" if t in ("HD", "TL") else None,
         "invoice_date": date if t in ("HD", "TL") else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "price_only": price_only,
         "lines": [{"item_id": st["item"], "warehouse_id": wh, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": None, "source_line_id": src} for q, p, wh in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 and r else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account), '') from voucher_lines where voucher_id = {vid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T154", "name": "Don vi thu giam gia hang ban", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap", "x", ""], ["KH01", "Khach 1", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H154", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    trade("MH", "2026-02-01", [(10, 100_000, wh)], partner=pid["NCC01"], header="331")
    hd = trade("HD", "2026-02-10", [(10, 200_000, wh)], partner=pid["KH01"], header="131")
    trade("HD", "2026-02-10", [(1, 200_000, wh)], partner=pid["KH01"], header="131", price_only=True, expect=400)

    # Giảm giá 20.000 / cái cho 10 cái đã bán: không kho (không cần chọn kho), không giá vốn.
    gb = trade("TL", "2026-02-15", [(10, 20_000, None)], partner=pid["KH01"], header="131", price_only=True)
    check(gl(gb) == "33311/131:20000 5213/131:200000", f"bút toán giảm giá: {gl(gb)}")
    check(sql(f"select count(*) from stock_entries where voucher_id = {gb}") == "0", "không nhập lại kho")
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account = '632'") == "1000000", "giá vốn giữ 1.000.000")
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account like '131%'") == "1980000", "phải thu còn 2,2tr − 0,22tr")
    vout = [r for r in call("GET", "/tax/vat-list?side=out&from=2026-02-01&to=2026-02-28")["rows"] if r["voucher_no"].startswith("TL")]
    check([(r["net"], r["vat"]) for r in vout] == [(-200_000, -20_000)], f"bảng kê bán ra: giảm giá ghi âm ({[(r['net'], r['vat']) for r in vout]})")
    vr = call("GET", "/tax/vat-return?from=2026-02-01&to=2026-02-28")
    check(vr["values"]["28"] == 180_000 and not any("3331" in w for w in vr["warnings"]), f"01/GTGT: thuế đầu ra 200.000 − 20.000 = {vr['values']['28']}")
    lines = [r for r in call("GET", "/trade-vouchers/lines?type=TL&from=2026-02-01&to=2026-02-28") if r["voucher_id"] == gb]
    check(len(lines) == 1 and lines[0]["quantity"] == 0 and lines[0]["price_only"], "sổ chi tiết bán hàng: dòng giảm giá không có số lượng")
    d = call("GET", f"/trade-vouchers/{gb}")
    check(d["header"]["price_only"] and d["lines"][0]["warehouse_id"] is None, "chi tiết: đánh dấu giảm giá, dòng không kho")

    # Trả hàng không chỉ hoá đơn gốc khi kho đã hết: giá vốn theo đơn giá gần nhất (100.000), không phải 0; tính lại giá xuất giữ nguyên.
    t2 = trade("TL", "2026-02-16", [(1, 200_000, wh)], partner=pid["KH01"], header="131")
    check("1561/632:100000" in gl(t2), f"trả hàng khi hết kho: giá vốn đơn giá gần nhất ({gl(t2)})")
    call("POST", "/inventory/recalc-cost", {"from": "2026-02-01", "to": "2026-02-28"})
    check("1561/632:100000" in gl(t2), f"sau tính lại giá xuất: {gl(t2)}")

    # Đổi thành trả hàng thật theo hoá đơn gốc (bỏ đánh dấu): nhập lại kho, đảo giá vốn.
    src = call("GET", f"/trade-vouchers/{hd}")["lines"][0]["id"]
    trade("TL", "2026-02-15", [(2, 200_000, wh)], partner=pid["KH01"], header="131", vid=gb, src=src)
    check(sql(f"select count(*) from stock_entries where voucher_id = {gb}") == "1" and "5212/131:400000" in gl(gb) and "1561/632:200000" in gl(gb),
          f"bỏ đánh dấu: trả hàng nhập kho ({gl(gb)})")
    print("XONG t154")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
