import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: bảng tổng hợp chi tiết vật tư, hàng hoá theo TK kho (S11-DN) — tồn đầu / nhập / xuất / tồn cuối theo TK của mặt hàng, đối chiếu sổ cái
# (bút toán tay vào TK kho → lệch), lọc TK; thẻ kho vẫn chạy. Chạy: python -I tests/live/t145.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state145.json")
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


def trade(t, date, partner, lines, header=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
                                            "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                                                       "unit_price": p, "order_line_id": None} for it, q, p in lines]})["id"]


def gl(t, date, debit, credit, amount, partner):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {debit}/{credit}",
                                      "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0,
                                      "post": True, "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": None,
                                                               "partner_id": partner, "job_id": None}]})["id"]


def journal(kind, account=None, expect=200):
    q = f"/reports/trade-journal?kind={kind}&from=2026-02-01&to=2026-02-28" + (f"&account={account}" if account else "")
    return call("GET", q, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T145", "name": "Don vi thu S11", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"], [["NCC01", "Nha cung cap 1", "x", ""], ["KH01", "Khach 1", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    item = lambda c, t: call("POST", "/items", {"code": c, "name": f"Hang {c}", "unit": "Cái", "item_type": t, "vat_rate": 10, "is_active": True,
                                                 "cost_method": "average"})["id"]
    g, m = item("G145", "goods"), item("M145", "material")
    trade("MH", "2026-01-10", pid["NCC01"], [(g, 10, 100_000)])
    trade("MH", "2026-01-11", pid["NCC01"], [(m, 5, 200_000)])
    trade("HD", "2026-02-05", pid["KH01"], [(g, 4, 300_000)])
    trade("XK", "2026-02-06", None, [(m, 2, None)])
    trade("MH", "2026-02-07", pid["NCC01"], [(g, 5, 120_000)])
    gl("PK", "2026-02-20", "1561", "711", 50_000, None)

    r = call("GET", "/inventory/stock-by-account?from=2026-02-01&to=2026-02-28")
    acc = {a["account"]: a for a in r["accounts"]}
    for a in r["accounts"]:
        print("  ", a["account"], [a[k] for k in ("open_value", "in_value", "out_value", "close_value", "gl_open", "gl_debit", "gl_credit", "gl_close", "diff_open", "diff_close")],
              [(i["code"], i["open_qty"], i["in_qty"], i["out_qty"], i["close_qty"]) for i in a["items"]])
    check(sorted(acc) == ["152", "1561"], "hai TK kho: 152 (vật liệu), 1561 (hàng hoá)")
    a152, a156 = acc["152"], acc["1561"]
    check((a152["open_value"], a152["in_value"], a152["out_value"], a152["close_value"]) == (1_000_000, 0, 400_000, 600_000)
          and (a152["diff_open"], a152["diff_close"]) == (0, 0), "152: đầu 1tr, xuất 400k, cuối 600k — khớp sổ cái")
    i = a152["items"][0]
    check((i["code"], i["open_qty"], i["out_qty"], i["close_qty"]) == ("M145", 5, 2, 3), "152: M145 tồn 5 → xuất 2 → còn 3")
    check((a156["open_value"], a156["in_value"], a156["out_value"], a156["close_value"]) == (1_000_000, 600_000, 400_000, 1_200_000),
          "1561: đầu 1tr, nhập 600k, xuất 400k, cuối 1,2tr")
    check((a156["gl_close"], a156["diff_open"], a156["diff_close"]) == (1_250_000, 0, -50_000), "1561: sổ cái 1,25tr (bút toán tay 50k) → lệch cuối kỳ −50k")
    check([a["account"] for a in call("GET", "/inventory/stock-by-account?from=2026-02-01&to=2026-02-28&account=152")["accounts"]] == ["152"], "lọc TK 152")
    jan = {a["account"]: a for a in call("GET", "/inventory/stock-by-account?from=2026-01-01&to=2026-01-31")["accounts"]}
    check(jan["1561"]["open_value"] == 0 and jan["1561"]["in_value"] == 1_000_000 and jan["1561"]["diff_close"] == 0, "tháng 1: nhập 1tr, khớp")
    led = call("GET", f"/inventory/item-ledger?itemId={g}&from=2026-02-01&to=2026-02-28")
    check(led["opening_qty"] == 10 and len(led["rows"]) == 2, "thẻ kho G145 tháng 2: tồn đầu 10, 2 dòng")
    print("XONG t145")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
