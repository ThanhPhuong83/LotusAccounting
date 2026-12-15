import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (TODO đợt 5 — bán hàng): phiếu giao theo đơn ngoại tệ; màn trả lại không lẫn giảm giá; giảm giá lấy từ hoá đơn giữ đơn đặt hàng;
# tính giá bán lọc nhóm theo mã nhóm; báo cáo khuyến mại giữ chương trình chỉ có dòng ngoài kỳ; kỳ bảo trì của phiếu từ chối; ký hiệu HĐĐT năm sau.
# Chạy: python -I tests/live/t291.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state291.json")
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


def status(*ids):
    return sql(f"select string_agg(status, ',' order by id) from vouchers where id = any(array[{','.join(str(i) for i in ids)}])")


def bal(acc):
    return int(sql(f"select coalesce(sum(debit - credit), 0)::bigint from ledger_entries where company_id = {st['cid']} and account like '{acc}%'"))


def submit(vid):
    return call("POST", "/approvals/submit", {"voucher_id": vid, "cash_request_id": None, "note": None})


def rule(on=True):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']}")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": "Phieu kho", "doc_kind": "voucher", "doc_types": ["XK", "NK", "CK", "CP"], "min_amount": 0, "is_active": on,
                                     "note": None, "auto_post": True, "auto_submit": False, "skip_submitter": True, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


if step == "run":
    cid = call("POST", "/companies", {"code": "T291", "name": "Don vi thu ban hang dot 5", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nha cung cap", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH", "name": "Khach hang", "is_customer": True, "is_supplier": False, "is_active": True})["id"]
    g1 = call("POST", "/item-groups", {"code": "G1", "name": "Nhom", "is_active": True})["id"]
    g2 = call("POST", "/item-groups", {"code": "G2", "name": "Nhom", "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    A = call("POST", "/items", {**base, "code": "A", "name": "Hang A", "group_id": g1, "purchase_price": 1000})["id"]
    Bi = call("POST", "/items", {**base, "code": "B", "name": "Hang B", "group_id": g2, "purchase_price": 1000})["id"]

    def tv(t, date, lines, partner, acc=None, post=True, expect=200, **kw):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                    "partner_address": None, "contact_person": None, "description": t, "header_account": acc, "invoice_series": None, "invoice_no": None, "invoice_date": date,
                    "due_date": date, "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
                    "lines": [{"warehouse_id": wh, "vat_rate": None, "account": None, **l} for l in lines], **kw}, expect=expect)["id"] if expect == 200 else None

    tv("MH", "2026-02-01", [{"item_id": A, "quantity": 100, "unit_price": 1000}, {"item_id": Bi, "quantity": 100, "unit_price": 1000}], ncc, "331")

    # ---- Phiếu giao hàng theo đơn bán USD (phiếu kho ghi VND)
    so = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": kh, "description": "Don USD", "status": "open",
                                  "currency": "USD", "exchange_rate": 25000,
                                  "lines": [{"item_id": A, "description": None, "quantity": 5, "unit_price": 2, "discount_rate": None, "discount_amount": None, "vat_rate": 10}]})["id"]
    ol = call("GET", f"/orders/{so}")["lines"][0]["id"]
    dl = tv("XK", "2026-03-02", [{"item_id": A, "quantity": 5, "order_line_id": ol}], kh, "157", order_id=so, delivery=True)
    r = sql(f"select is_delivery || '|' || currency || '|' || coalesce(order_id::text, '-') from vouchers where id = {dl}")
    check(r == f"true|VND|{so}", f"lập phiếu giao theo đơn USD (phiếu kho VND): {r}")
    check(float(call("GET", f"/orders/{so}")["lines"][0]["delivered_qty"]) == 5, "đơn ghi nhận đã giao 5")
    tv("MH", "2026-03-03", [{"item_id": A, "quantity": 1, "unit_price": 1000}], ncc, "331", order_id=so, expect=400)   # chứng từ có giá vẫn phải cùng loại tiền

    # ---- Giảm giá lấy từ hoá đơn theo đơn: giữ đơn; màn trả lại không lẫn giảm giá
    so2 = call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-04-01", "delivery_date": None, "partner_id": kh, "description": "Don VND", "status": "open",
                                   "currency": "VND", "exchange_rate": 1,
                                   "lines": [{"item_id": Bi, "description": None, "quantity": 10, "unit_price": 5000, "discount_rate": None, "discount_amount": None, "vat_rate": 10}]})["id"]
    ol2 = call("GET", f"/orders/{so2}")["lines"][0]["id"]
    hd = tv("HD", "2026-04-02", [{"item_id": Bi, "quantity": 10, "unit_price": 5000, "vat_rate": 10, "order_line_id": ol2}], kh, "131", order_id=so2)
    hl = int(sql(f"select id from trade_lines where voucher_id = {hd}"))
    al = tv("TL", "2026-04-05", [{"item_id": Bi, "quantity": 10, "unit_price": 500, "vat_rate": 10, "source_line_id": hl, "warehouse_id": None}], kh, "131", price_only=True)
    check(sql(f"select order_id || '|' || price_only from vouchers where id = {al}") == f"{so2}|true", "giảm giá lấy từ hoá đơn theo đơn: gắn đơn đặt hàng")
    tl = tv("TL", "2026-04-06", [{"item_id": Bi, "quantity": 1, "unit_price": 5000, "vat_rate": 10, "source_line_id": hl}], kh, "131")
    ids = lambda q: sorted(r["id"] for r in call("GET", f"/trade-vouchers?type=TL&from=2026-01-01&to=2026-12-31{q}"))
    check(ids("&priceOnly=false") == [tl] and ids("&priceOnly=true") == [al], "lọc trả lại / giảm giá tách riêng")
    lines = [r for r in call("GET", "/trade-vouchers/lines?type=HD,TL&from=2026-04-01&to=2026-04-30") if r["voucher_id"] == al]
    check(lines and lines[0]["order_id"] == so2, "sổ chi tiết bán hàng: giảm giá tính vào đơn (lãi lỗ theo đơn)")

    # ---- Tính giá bán: lọc theo nhóm (hai nhóm trùng tên)
    pv = call("POST", "/sale-pricing/preview", {"base": "catalog", "method": "markup", "value": 10, "round_to": None, "group_id": g1, "search": None, "price_list_id": None})
    check([r["code"] for r in pv] == ["A"], f"lọc nhóm G1 chỉ ra A ({[r['code'] for r in pv]})")

    # ---- Báo cáo khuyến mại: chương trình chỉ có dòng ngoài kỳ vẫn hiện
    pr = call("POST", "/promotions", {"code": "KM", "name": "Giam 10%", "kind": "percent", "discount_rate": 10, "item_id": A, "valid_from": "2026-11-01", "valid_to": "2026-12-31",
                                      "is_active": True, "min_qty": 0, "min_amount": 0})["id"]
    tv("HD", "2026-11-15", [{"item_id": A, "quantity": 1, "unit_price": 3000, "vat_rate": 10, "discount_rate": 10, "promotion_id": pr}], kh, "131")
    rep = {x["code"]: x for x in call("GET", "/reports/promotion-sales?from=2026-12-01&to=2026-12-31")}
    check("KM" in rep and int(rep["KM"]["invoices"]) == 0, "chương trình có hiệu lực trong kỳ, hoá đơn ngoài kỳ: vẫn hiện, 0 hoá đơn")
    rep = {x["code"]: x for x in call("GET", "/reports/promotion-sales?from=2026-11-01&to=2026-11-30")}
    check(int(rep["KM"]["invoices"]) == 1, "kỳ tháng 11: 1 hoá đơn")

    # ---- Kỳ bảo trì: phiếu bị từ chối → Đã đóng
    ct = call("POST", "/service-contracts", {"code": "BT", "name": "Bao tri", "partner_id": kh, "start_date": "2026-01-10", "end_date": "2026-12-31",
                                             "interval_months": 3, "fee": 1_000_000, "note": None, "is_active": True, "serials": []})["id"]
    v0 = [v for v in call("GET", f"/service-contracts/schedule?contractId={ct}&from=2026-01-01&to=2026-12-31")][0]
    sql(f"""insert into warranty_claims(company_id, claim_no, received_date, partner_id, issue, status, kind, contract_id, planned_date)
            values ({cid}, 'BT-T291', '{v0['planned_date'][:10]}', {kh}, 'Bao tri', 'rejected', 'maintenance', {ct}, '{v0['planned_date'][:10]}')""")
    v1 = [v for v in call("GET", f"/service-contracts/schedule?contractId={ct}&from=2026-01-01&to=2026-12-31") if v["planned_date"] == v0["planned_date"]][0]
    check(v1["state"] == "closed" and v1["ticket_status"] == "rejected", f"kỳ có phiếu từ chối: Đã đóng ({v1['state']})")

    # ---- Ký hiệu HĐĐT năm sau khai trước được; năm khác thì không
    yy = int(sql("select extract(year from current_date)::int")) % 100
    es = {"provider": "none", "environment": "test", "template_code": "1", "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"}
    call("PUT", "/einvoice/settings", {**es, "serial": f"C{yy + 1:02d}TAA"})
    call("PUT", "/einvoice/settings", {**es, "serial": f"C{yy:02d}TAA"})
    call("PUT", "/einvoice/settings", {**es, "serial": f"C{yy + 2:02d}TAA"}, expect=400)
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        for q in (f"delete from warranty_claims where company_id = {cid}; delete from service_contracts where company_id = {cid}",
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from promotions where company_id = {cid}",
                  f"delete from einvoice_settings where company_id = {cid}; delete from einvoice_connections where company_id = {cid}",
                  f"delete from items where company_id = {cid}; delete from item_groups where company_id = {cid}; delete from warehouses where company_id = {cid}",
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"):
            print(sql(q))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
