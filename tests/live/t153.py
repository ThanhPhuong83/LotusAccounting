import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (113): hàng gửi bán đại lý — kho có TK kho riêng 157 (bắt buộc tính giá xuất theo từng kho), chuyển hàng sang kho đại lý (Nợ 157 / Có 1561),
# đại lý bán (giá vốn Nợ 632 / Có 157), nhận lại hàng (Nợ 1561 / Có 157), chuyển giữa hai kho thường không hạch toán, S11 đối chiếu 157 khớp sổ cái, tính lại
# giá xuất giữ bút toán 157, chặn đổi TK kho đã có phát sinh, TK không phải hàng tồn kho. Chạy: python -I tests/live/t153.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state153.json")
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


def trade(t, date, lines, partner=None, header=None, expect=200):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": st["item"], "warehouse_id": wh, "to_warehouse_id": to, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": None} for q, p, wh, to in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by line_no), '') from voucher_lines where voucher_id = {vid}")


def company(cost_by_wh):
    return {"code": "T153", "name": "Don vi thu hang gui ban", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
            "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True, "cost_by_warehouse": cost_by_wh}


def warehouse(code, name, acc=None, partner=None, wid=None, expect=200):
    b = {"code": code, "name": name, "address": None, "keeper": None, "inventory_account": acc, "partner_id": partner, "is_active": True}
    return call("PUT" if wid else "POST", f"/warehouses/{wid}" if wid else "/warehouses", b, expect=expect)


if step == "run":
    cid = call("POST", "/companies", company(False))["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"],
                         [["NCC01", "Nha cung cap", "x", ""], ["DL01", "Dai ly A", "", "x"], ["KH01", "Khach le", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H153", "name": "Hang gui ban", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    k1 = int(sql(f"select min(id) from warehouses where company_id = {cid}"))

    # Kho TK riêng: cần tính giá theo kho; TK phải là hàng tồn kho, TK chi tiết.
    warehouse("KDL", "Kho dai ly A", acc="157", partner=pid["DL01"], expect=400)
    call("PUT", f"/companies/{cid}", company(True))
    warehouse("KDL", "Kho dai ly A", acc="6427", expect=400)
    kdl = warehouse("KDL", "Kho dai ly A", acc="157", partner=pid["DL01"])["id"]
    k2 = warehouse("KHO2", "Kho phu")["id"]
    w = next(x for x in call("GET", "/warehouses") if x["id"] == kdl)
    check((w["inventory_account"], w["partner_code"]) == ("157", "DL01"), "danh mục kho: TK riêng 157, đại lý DL01")

    trade("MH", "2026-02-01", [(100, 100_000, k1, None)], partner=pid["NCC01"], header="331")
    ck1 = trade("CK", "2026-02-05", [(40, None, k1, kdl)])
    check(gl(ck1) == "157/1561:4000000", f"chuyển hàng sang đại lý: {gl(ck1)}")
    ck2 = trade("CK", "2026-02-06", [(2, None, k1, k2)])
    check(gl(ck2) == "", "chuyển giữa hai kho thường: không hạch toán")
    hd = trade("HD", "2026-02-20", [(30, 150_000, kdl, None)], partner=pid["KH01"], header="131")
    check("632/157:3000000" in gl(hd) and "1561" not in gl(hd), f"đại lý bán: giá vốn Có 157 ({gl(hd)})")
    ck3 = trade("CK", "2026-02-25", [(5, None, kdl, k1)])
    check(gl(ck3) == "1561/157:500000", f"nhận lại hàng từ đại lý: {gl(ck3)}")
    bal = sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account = '157'")
    check(bal == "500000", f"dư Nợ 157 = 5 cái còn ở đại lý × 100.000 ({bal})")

    r = call("GET", "/inventory/stock-by-account?from=2026-02-01&to=2026-02-28")
    acc = {a["account"]: a for a in r["accounts"]}
    check(set(acc) >= {"1561", "157"}, f"S11 theo TK: {sorted(acc)}")
    a157 = acc["157"]
    print("   157:", {k: a157[k] for k in a157 if k != "items"})
    check(a157["close_value"] == 500_000 and a157["diff_close"] == 0 and acc["1561"]["diff_close"] == 0, "S11: 157 và 1561 khớp sổ cái")

    sg = next(x for x in call("GET", "/periods/2026/2/close-check")["items"] if x["key"] == "stock-gl")
    check(sg["severity"] == "ok" and sg["detail"].startswith("2 TK"), f"kiểm tra khoá sổ: 1561 và 157 khớp sổ cái ({sg['detail']})")
    # Tính lại giá xuất: bút toán 157 giữ nguyên.
    call("POST", "/inventory/recalc-cost", {"from": "2026-02-01", "to": "2026-02-28"})
    check(gl(ck1) == "157/1561:4000000" and "632/157:3000000" in gl(hd) and sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account = '157'") == "500000",
          "tính lại giá xuất: giữ bút toán 157")
    # Đổi TK riêng của kho đã có phát sinh bị chặn; sửa tên được.
    warehouse("KDL", "Kho dai ly A", acc=None, partner=pid["DL01"], wid=kdl, expect=400)
    warehouse("KDL", "Kho dai ly A (Ha Noi)", acc="157", partner=pid["DL01"], wid=kdl)
    print("XONG t153")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
