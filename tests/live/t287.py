import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: các chốt chặn dữ liệu kho / đơn hàng — đổi sang giá đích danh, tắt serial, thêm trùng tồn đầu kỳ, xếp vị trí lùi ngày, hạn mức âm, đơn đã huỷ,
# xoá đơn lập từ báo giá, mã mặt hàng tự sinh trùng. Chạy: python -I tests/live/t287.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state287.json")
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



def mh(date, lines, later=True, partner=None, inv=None, currency="VND", rate=1, is_import=False, costs=None, expect=200, vid=None, post=True):
    b = {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner or st["ncc"],
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"Mua hang {date}",
         "header_account": "331", "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": post, "currency": currency, "exchange_rate": rate, "cost_method": "value", "invoice_later": later,
         "is_import": is_import, "costs": costs,
         "lines": [{"item_id": st[it], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": vr, "discount_rate": None,
                    "discount_amount": None, "account": None, "job_id": None, "quantity": q, "unit_price": p, "order_line_id": None} for it, q, p, vr in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return (vid or r["id"]) if expect == 200 else r


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account, amount), '') "
               f"from voucher_lines where voucher_id = {vid}")


def bal(acc):
    return int(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'")))


def vat_in(f, t):
    return [(r["voucher_no"][:2], r["invoice_no"], r["net"], r["vat"]) for r in call("GET", f"/tax/vat-list?side=in&from={f}&to={t}")["rows"]]



def xml(no, date, tax, name, lines, series="1C26TAA", buyer="0101112223", cqt=True):
    rows, net, vat = "", 0, 0
    for i, (item, qty, price, rate) in enumerate(lines, 1):
        amt = qty * price
        net += amt
        vat += round(amt * (rate or 0) / 100)
        rows += (f"<HHDVu><TChat>1</TChat><STT>{i}</STT><MHHDVu>{item}</MHHDVu><THHDVu>Hang {item}</THHDVu><DVTinh>Cai</DVTinh><SLuong>{qty}</SLuong>"
                 f"<DGia>{price}</DGia><STCKhau>0</STCKhau><ThTien>{amt}</ThTien><TSuat>{'KCT' if rate is None else f'{rate}%'}</TSuat></HHDVu>")
    return (f"<?xml version=\"1.0\" encoding=\"UTF-8\"?><HDon><DLHDon><TTChung><KHMSHDon>1</KHMSHDon><KHHDon>{series}</KHHDon><SHDon>{no}</SHDon><NLap>{date}</NLap>"
            f"<DVTTe>VND</DVTTe><TGia>1</TGia><HTTToan>TM/CK</HTTToan></TTChung><NDHDon><NBan><Ten>{name}</Ten><MST>{tax}</MST><DChi>Ha Noi</DChi></NBan>"
            f"<NMua><Ten>Don vi thu</Ten><MST>{buyer}</MST></NMua><DSHHDVu>{rows}</DSHHDVu><TToan><TgTCThue>{net}</TgTCThue><TgTThue>{vat}</TgTThue>"
            f"<TgTTTBSo>{net + vat}</TgTTTBSo></TToan></NDHDon></DLHDon>{'<MCCQT>00ABC</MCCQT>' if cqt else ''}</HDon>")


PATH = "/sales-xml/parse"


def upload(files, expect=200):
    boundary = uuid.uuid4().hex
    data = b""
    for n, t in files:
        data += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"files\"; filename=\"{n}\"\r\nContent-Type: text/xml\r\n\r\n").encode() + t.encode("utf-8") + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    headers = dict(H); headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    req = urllib.request.Request(B + PATH, method="POST", headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    print(f"{'OK ' if code == expect else 'BAD'} POST {PATH} -> {code}")
    if code != expect:
        print(out.decode()[:300]); save(); sys.exit(1)
    return json.loads(out)



def parse(files):
    return upload(files)["results"]


def create(x, lines, customer=None, wh=True, expect=200, header="131", post=True, override=False):
    return call("POST", "/sales-xml/create", {"xml": x, "customer_id": customer, "warehouse_id": st["wh"] if wh else None, "header_account": header, "post": post,
                                              "credit_override": override, "lines": lines}, expect=expect)


OWN = ("0101112223", "Don vi thu ban hang XML")


def pcreate(x, lines, expect=200, post=True):
    return call("POST", "/purchase-xml/create", {"xml": x, "warehouse_id": st["wh"], "header_account": "331", "post": post, "description": None, "lines": lines}, expect=expect)


def nv():
    return int(sql(f"select count(*) from vouchers where company_id = {st['cid']}"))


def parts(vid):
    """Các dòng của chứng từ: số lô xuất × số lượng × chiết khấu."""
    return sql(f"select string_agg(coalesce(s.lot_no, '-')||' '||t.quantity::float||' '||t.discount_amount::bigint, ', ' order by t.line_no) "
               f"from trade_lines t left join trade_lines s on s.id = t.source_line_id where t.voucher_id = {vid}")


def status(vid):
    return sql(f"select status||' '||invoice_external from vouchers where id = {vid}")


def rule(kind, auto, skip):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'R{kind}'")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": f"R{kind}", "doc_kind": "voucher", "doc_types": [kind], "min_amount": 0, "is_active": True,
                                     "note": None, "auto_post": True, "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


if step == "run":
    cid = call("POST", "/companies", {"code": "T287", "name": "Don vi thu chan du lieu kho", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    it = {}

    def buy(no, date, rows):
        return xml(no, date, "0109999999", "Nha cung cap", rows, series="C26TNB")

    def sell(no, date, rows, buyer="0300000001"):
        return xml(no, date, *OWN, rows, series="C26TXB", buyer=buyer)

    def item(code, expect=200, iid=None, **kw):
        r = call("PUT" if iid else "POST", f"/items/{iid}" if iid else "/items", {**base, "code": code, "name": "Hang " + code, **kw}, expect=expect)
        if expect == 200:
            it[code] = iid or r["id"]
        return r

    def opening(code, q, v, expect=200, **kw):
        return call("POST", "/item-openings", {"item_id": it[code], "warehouse_id": st["wh"], "quantity": q, "value": v, **kw}, expect=expect)

    def doc(t, date, code, q, expect=200, order=None, **kw):
        return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": pid, "partner_name": None,
                    "partner_address": None, "contact_person": None, "description": t, "header_account": {"XK": "632", "NK": "3388"}.get(t), "invoice_series": None, "invoice_no": None,
                    "invoice_date": None, "due_date": None, "order_id": order, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                    "lines": [{"item_id": it[code], "warehouse_id": st["wh"], "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": 100, "discount_rate": None,
                               "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None, **kw}]}, expect=expect)

    pid = call("POST", "/partners", {"code": "KH", "name": "Khach", "is_customer": True, "is_supplier": True, "is_active": True})["id"]
    e = call("POST", "/partners", {"code": "KX", "name": "Khach", "is_customer": True, "is_active": True, "credit_limit": -1}, expect=400)
    check("không được âm" in e["message"], "khách hàng: hạn mức nợ âm → chặn")
    e = call("POST", "/partners", {"code": "KX", "name": "Khach", "is_customer": True, "is_active": True, "payment_terms_days": -5}, expect=400)
    check("không được âm" in e["message"], "khách hàng: hạn thanh toán âm → chặn")

    # ---- Đổi phương pháp tính giá
    item("A"); item("B"); item("C")
    doc("NK", "2026-02-01", "A", 10); doc("NK", "2026-02-01", "B", 10)
    x = doc("XK", "2026-02-02", "A", 1)["id"]
    e = item("A", expect=400, iid=it["A"], cost_method="specific")
    check("XK" in e["message"] and "đích danh" in e["message"], f"đã xuất không lô → không đổi sang đích danh ({e['message']})")
    item("B", iid=it["B"], cost_method="specific")
    item("C", iid=it["C"], cost_method="specific")
    item("A", iid=it["A"], cost_method="fifo")
    check(call("POST", "/inventory/recalc-cost", {"from": "2026-02-01", "to": "2026-02-28"})["months"] == 1, "mặt hàng mới nhập, chưa xuất: đổi được, tính giá xuất chạy bình thường")

    # ---- Serial
    item("S", track_serial=True); item("S2", track_serial=True)
    doc("NK", "2026-02-01", "S", 1, serials=["S-1"])
    e = item("S", expect=400, iid=it["S"], track_serial=False)
    check("không tắt được" in e["message"], "đã nhập kho → không tắt theo dõi serial")
    item("S2", iid=it["S2"], track_serial=False)

    # ---- Tồn đầu kỳ
    item("D")
    opening("D", 10, 1000, create_only=True)
    e = opening("D", 5, 500, expect=409, create_only=True)
    check("bấm Sửa" in e["message"] and sql(f"select quantity::float from item_openings where item_id = {it['D']}") == "10", "Thêm trùng → báo lỗi, giữ số cũ")
    opening("D", 12, 1200)
    opening("D", 3, 300, create_only=True, lot_no="L1")
    check(sql(f"select string_agg(quantity::float::text, ',' order by id) from item_openings where item_id = {it['D']}") == "12,3", "Sửa ghi số mới; lô khác thêm được")

    # ---- Xếp vị trí lùi ngày
    a1 = call("POST", "/warehouse-bins", {"warehouse_id": st["wh"], "code": "A1", "name": None, "note": None, "is_active": True})["id"]
    doc("XK", "2026-02-10", "D", 10)      # chưa xếp: 15 → 5 từ 10/02

    def move(date, q, expect=200, frm=None, to=a1, mid=None):
        return call("PUT" if mid else "POST", f"/bin-moves/{mid}" if mid else "/bin-moves", {"move_no": None, "move_date": date, "warehouse_id": st["wh"], "description": None,
                    "lines": [{"item_id": it["D"], "from_bin_id": frm, "to_bin_id": to, "quantity": q, "note": None}]}, expect=expect)

    e = move("2026-02-05", 8, expect=400)
    check("ngày 10/02/2026 không đủ (thiếu 3)" in e["message"], f"lùi ngày, ngày sau thiếu → chặn ({e['message']})")
    m = move("2026-02-05", 5)["id"]
    move("2026-02-05", 6, expect=400, mid=m)
    move("2026-02-04", 4, mid=m)
    check(sql(f"select string_agg(action, ',' order by id) from audit_log where company_id = {cid} and entity = 'bin_moves'") == "create,update", "nhật ký ghi đúng tạo mới / sửa")
    r = call("POST", "/import/bin-placements?apply=true", files=("v.xlsx", xlsx(["Mã kho", "Mã vị trí", "Mã hàng", "Số lượng", "Ngày"], [["KHO1", "A1", "D", 2, "06/02/2026"]]), "application/octet-stream"))
    check(r["errors"] == 1 and "10/02/2026" in r["rows"][0]["message"], "nhập Excel xếp vị trí: cùng quy tắc")
    r = call("POST", "/import/bin-placements?apply=true", files=("v.xlsx", xlsx(["Mã kho", "Mã vị trí", "Mã hàng", "Số lượng", "Ngày"], [["KHO1", "A1", "D", 1, "06/02/2026"]]), "application/octet-stream"))
    check(r["errors"] == 0, "nhập Excel xếp vị trí đủ hàng: được")

    # ---- Đơn hàng
    def order(kind, expect=200, src=None, status="open"):
        return call("POST", "/orders", {"kind": kind, "order_no": None, "order_date": "2026-03-01", "delivery_date": None, "partner_id": pid, "description": kind, "status": status,
                    "currency": "VND", "exchange_rate": 1, "source_order_id": src,
                    "lines": [{"item_id": it["A"], "description": None, "quantity": 2, "unit_price": 200, "discount_rate": None, "discount_amount": None, "vat_rate": None}]}, expect=expect)

    ost = lambda o: sql(f"select status from orders where id = {o}")
    qt = order("QT")["id"]; so = order("SO", src=qt)["id"]
    check(ost(qt) == "done", "báo giá đã chốt đơn")
    call("DELETE", f"/orders/{so}")
    check(ost(qt) == "open", "xoá đơn bán → báo giá mở lại")
    so = order("SO", src=qt)["id"]
    v = doc("HD", "2026-03-02", "A", 1, order=so)["id"]
    call("PUT", f"/orders/{so}/status", {"status": "cancelled"})
    e = doc("HD", "2026-03-02", "A", 1, order=so, expect=409)
    check("đã huỷ" in e["message"], f"hoá đơn mới theo đơn đã huỷ → chặn ({e['message']})")
    b = {"voucher_type": "HD", "voucher_no": None, "voucher_date": "2026-03-02", "posting_date": "2026-03-02", "partner_id": pid, "description": "sua", "header_account": None, "order_id": so,
         "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "lines": [{"item_id": it["A"], "warehouse_id": st["wh"], "quantity": 1, "unit_price": 150}]}
    call("PUT", f"/trade-vouchers/{v}", b)
    po = order("PO", status="cancelled")["id"]
    doc("MH", "2026-03-02", "A", 1, order=po, expect=409)
    call("PUT", f"/orders/{so}/status", {"status": "open"})
    doc("HD", "2026-03-02", "A", 1, order=so)

    # ---- Mã tự sinh khi nhập XML
    n = int(sql(f"select count(*) from items where company_id = {cid}"))
    item(f"DV{n + 2:05d}")
    for no, code in (("301", f"DV{n + 3:05d}"), ("302", f"DV{n + 4:05d}")):
        r = create(sell(no, "2026-03-03", [("DVX" + no, 1, 1000, 10)]), [{"stt": 1, "new_service": True, "item_id": None}])
        check(sql(f"select i.code from trade_lines t join items i on i.id = t.item_id where t.voucher_id = {r['voucher_id']}") == code, f"dịch vụ mới bỏ qua mã đã dùng: {code}")
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from lot_recalls where company_id = {cid}; delete from bin_moves where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from einvoices where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; "
                  f"delete from input_invoices where company_id = {cid}; delete from trade_lines where source_line_id is not null and voucher_id in (select id from vouchers where company_id = {cid}); "
                  f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid} and source_order_id is not null; delete from orders where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from serials where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
