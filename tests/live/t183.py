# Thử live (141): phiếu giao hàng tách hoá đơn — phiếu giao (phiếu xuất kho đánh dấu giao hàng: Nợ 157 / Có 156, giảm tồn), hoá đơn lập từ phiếu giao
# (không xuất kho lại, giá vốn Nợ 632 / Có 157 theo giá trị phiếu giao, lần cuối nhận phần còn lại → 157 về 0), chặn sai khách / quá số đã giao / sửa phiếu
# giao đã lập hoá đơn, tính lại giá, đơn hàng đã giao / đã lập hoá đơn. Chạy: python -I tests/live/t183.py run | ui | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state183.json")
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


def tv(t, date, lines, partner, order=None, post=True, expect=200, delivery=False, header=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} thu 183", "header_account": header, "invoice_series": None,
         "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": order, "attachments_count": 0, "post": post, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "delivery": delivery,
         "lines": [dict({"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10 if t in ("HD", "MH") else None,
                         "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None}, **l) for l in lines]}
    r = call("POST", "/trade-vouchers", b, expect)
    return r.get("id") if isinstance(r, dict) else None


def bal(acc):
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'") or 0)


def stock():
    return float(sql(f"select coalesce(sum(qty_in - qty_out), 0) from stock_entries where company_id = {st['cid']} and item_id = {st['item']}") or 0)


def order_line(so):
    return call("GET", f"/orders/{so}")["lines"][0]


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T183", "name": "Don vi thu phieu giao hang", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"],
                         [["KH01", "Khach mot", "", "x"], ["KH02", "Khach hai", "", "x"], ["NCC01", "Nha cung cap", "x", ""]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "HANG", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    tv("MH", "2026-03-02", [{"quantity": 100, "unit_price": 10_000}], pid["NCC01"])
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-03-03", "delivery_date": None, "partner_id": pid["KH01"],
                                  "description": "Don giao", "status": "open",
                                  "lines": [{"item_id": st["item"], "description": None, "quantity": 60, "unit_price": 20_000, "discount_rate": None,
                                             "discount_amount": None, "vat_rate": 10}]})["id"]
    ol = order_line(so)
    gh = tv("XK", "2026-03-05", [{"quantity": 40, "order_line_id": ol["id"]}], pid["KH01"], order=so, delivery=True)
    if step == "ui":
        print("cid", cid, "so", so)
        sys.exit(0)
    # 1) Phiếu giao: Nợ 157 / Có 1561, giảm tồn; kiểm tra.
    tv("XK", "2026-03-05", [{"quantity": 1}], None, delivery=True, expect=400)
    tv("NK", "2026-03-05", [{"quantity": 1, "unit_price": 1}], pid["KH01"], delivery=True, expect=400)
    check(sql(f"select is_delivery::text || header_account from vouchers where id = {gh}") == "true157", "phiếu giao: cờ giao hàng, TK 157")
    check(bal("157") == 400_000 and stock() == 60, f"Nợ 157 400.000, tồn còn 60 ({bal('157')}, {stock()})")
    ol = order_line(so)
    check(float(ol["delivered_qty"]) == 40 and float(ol["invoiced_qty"]) == 0, "đơn hàng: đã giao 40, chưa lập hoá đơn")
    pend = call("GET", f"/deliveries/pending?partnerId={pid['KH01']}")
    check(len(pend) == 1 and float(pend[0]["remaining_qty"]) == 40 and float(pend[0]["order_unit_price"]) == 20_000, "phiếu giao chờ lập hoá đơn")
    dl = pend[0]["delivery_line_id"]
    # 2) Hoá đơn từ phiếu giao: không xuất kho, giá vốn Có 157.
    tv("HD", "2026-03-10", [{"quantity": 25, "unit_price": 20_000, "delivery_line_id": dl}], pid["KH02"], expect=400)        # khác khách
    tv("HD", "2026-03-10", [{"quantity": 41, "unit_price": 20_000, "delivery_line_id": dl}], pid["KH01"], expect=400)        # quá số đã giao
    tv("XK", "2026-03-10", [{"quantity": 1, "delivery_line_id": dl}], pid["KH01"], expect=400)                              # chỉ hoá đơn bán
    h1 = tv("HD", "2026-03-10", [{"quantity": 25, "unit_price": 20_000, "delivery_line_id": dl, "order_line_id": ol["id"]}], pid["KH01"], order=so)
    check(stock() == 60 and bal("157") == 150_000 and bal("632") == 250_000 and bal("511") == -500_000, f"hoá đơn 1: giá vốn Có 157 ({bal('157')}, {bal('632')})")
    l1 = call("GET", f"/trade-vouchers/{h1}")["lines"][0]
    check(l1["delivery_voucher_no"] and l1["delivery_line_id"] == dl, "dòng hoá đơn ghi phiếu giao")
    call("DELETE", f"/trade-vouchers/{gh}", expect=409)
    call("POST", f"/trade-vouchers/{gh}/unpost", {}, expect=409)
    # 3) Tính lại giá: mua lùi ngày đổi giá bình quân → phiếu giao, hoá đơn theo.
    tv("MH", "2026-03-01", [{"quantity": 100, "unit_price": 13_000}], pid["NCC01"])
    call("POST", "/inventory/recalc-cost", {"from": "2026-03-01", "to": "2026-03-31"})
    check(bal("157") == 172_500 and bal("632") == 287_500, f"tính lại: bình quân 11.500 ({bal('157')}, {bal('632')})")
    # 4) Hoá đơn 2 nhận phần còn lại → 157 về 0; đơn hàng.
    h2 = tv("HD", "2026-03-12", [{"quantity": 15, "unit_price": 20_000, "delivery_line_id": dl, "order_line_id": ol["id"]}], pid["KH01"], order=so)
    check(bal("157") == 0 and bal("632") == 460_000, f"hoá đơn 2: 157 về 0 ({bal('157')})")
    check(call("GET", f"/deliveries/pending?partnerId={pid['KH01']}") == [], "hết phiếu giao chờ lập hoá đơn")
    ol = order_line(so)
    check(float(ol["delivered_qty"]) == 40 and float(ol["invoiced_qty"]) == 40, "đơn hàng: đã giao 40, đã lập hoá đơn 40")
    prog = [x for x in call("GET", "/reports/order-progress?kind=SO&from=2026-01-01&to=2026-12-31") if x["order_id"] == so]
    check(len(prog) == 1 and float(prog[0]["invoiced_qty"]) == 40 and float(prog[0]["invoiced_value"]) == 800_000,
          f"tình hình thực hiện đơn: đã lập HĐ 40 — không cộng thêm phiếu giao: {[(x['invoiced_qty'], x['invoiced_value']) for x in prog]}")
    # Chi phí, giá thành theo đơn hàng: % đã giao không cộng trùng hoá đơn lập từ phiếu giao, tính đến ngày xem.
    call("POST", f"/orders/{so}/job", {"job_id": None})
    rate = lambda d: float([x for x in call("GET", f"/reports/order-costing?asOf={d}") if x["id"] == so][0]["delivered_rate"])
    check(rate("2026-03-31") == 66.7 and rate("2026-03-04") == 0, f"giá thành theo đơn: đã giao 40/60 = 66,7% ({rate('2026-03-31')}, {rate('2026-03-04')})")
    call("DELETE", f"/orders/{so}/job")
    # 4b) Hoá đơn nháp theo đơn chưa tính là đã lập hoá đơn (người dùng 15/12) — hiện riêng ở "trên HĐ nháp".
    hd_draft = tv("HD", "2026-03-14", [{"quantity": 20, "unit_price": 20_000, "order_line_id": ol["id"]}], pid["KH01"], order=so, post=False)
    ol = order_line(so)
    check(float(ol["invoiced_qty"]) == 40 and float(ol["draft_invoiced_qty"]) == 20, f"HĐ nháp: đã lập 40, trên HĐ nháp 20 ({ol['invoiced_qty']}, {ol['draft_invoiced_qty']})")
    check(float(ol["delivered_qty"]) == 40 and float(ol["draft_delivered_qty"]) == 20, f"HĐ nháp xuất thẳng: đã giao 40, giao trên CT nháp 20 ({ol['delivered_qty']}, {ol['draft_delivered_qty']})")
    lrow = [x for x in call("GET", "/orders?kind=SO&from=2026-01-01&to=2026-12-31") if x["id"] == so][0]
    check(float(lrow["invoiced_qty"]) == 40 and float(lrow["draft_invoiced_qty"]) == 20 and float(lrow["delivered_qty"]) == 40
          and float(lrow["draft_delivered_qty"]) == 20, "danh sách đơn: đã xuất HĐ / đã giao không tính HĐ nháp")
    prog = [x for x in call("GET", "/reports/order-progress?kind=SO&from=2026-01-01&to=2026-12-31") if x["order_id"] == so]
    check(float(prog[0]["invoiced_qty"]) == 40 and float(prog[0]["remaining_qty"]) == 20 and float(prog[0]["draft_qty"]) == 20
          and prog[0]["draft_vouchers"] and float(prog[0]["invoiced_value"]) == 800_000, f"tình hình thực hiện đơn: HĐ nháp hiện riêng {prog}")
    eng = [r["cells"] for r in call("GET", "/report-engine/sales/order-analysis/run?from=2026-01-01&to=2026-12-31&group1=order")["rows"]
           if r["kind"] == "row" and lrow["order_no"] in r["label"]]
    check(len(eng) == 1 and float(eng[0]["invoiced"]) == 40 and float(eng[0]["remaining"]) == 20 and float(eng[0]["delivered"]) == 40,
          f"đơn hàng phân tích: không tính HĐ nháp (đã xuất HĐ, đã giao) {eng}")
    call("DELETE", f"/trade-vouchers/{hd_draft}")
    # 5) Phần còn lại bán thẳng (không qua phiếu giao): xuất kho ở hoá đơn.
    tv("HD", "2026-03-15", [{"quantity": 20, "unit_price": 20_000, "order_line_id": ol["id"]}], pid["KH01"], order=so)
    ol = order_line(so)
    check(float(ol["delivered_qty"]) == 60 and float(ol["invoiced_qty"]) == 60 and stock() == 140, "bán thẳng phần còn lại: đã giao 60, tồn 140")
    lst = {x["id"]: x for x in call("GET", "/trade-vouchers?type=XK&from=2026-01-01&to=2026-12-31&delivery=true")}
    check(list(lst) == [gh], "danh sách phiếu giao hàng")
    # 6) Xoá hoá đơn → sửa được phiếu giao.
    call("DELETE", f"/trade-vouchers/{h2}")
    call("DELETE", f"/trade-vouchers/{h1}")
    call("POST", f"/trade-vouchers/{gh}/unpost", {})
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"update trade_lines set delivery_line_id = null where voucher_id in (select id from vouchers where company_id = {cid}); "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from jobs where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
