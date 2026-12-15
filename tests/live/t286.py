import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: vị trí kho khi nhập hoá đơn mua / bán từ tệp XML — kho bắt buộc ghi vị trí, vị trí kho khác, chia lô giữ vị trí, vị trí không đủ hàng, vượt sức chứa,
# dịch vụ, nháp chờ duyệt, kho không khai báo vị trí. Chạy: python -I tests/live/t286.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state286.json")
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
    cid = call("POST", "/companies", {"code": "T286", "name": "Don vi thu XML vi tri kho", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    lo = st["lo"] = call("POST", "/items", {**base, "code": "LO", "name": "Hang LO", "track_lot": True, "track_expiry": True})["id"]
    se = st["se"] = call("POST", "/items", {**base, "code": "SE", "name": "Hang SE", "track_serial": True, "warranty_months": 12})["id"]; save()

    def buy(no, date, rows):
        return xml(no, date, "0109999999", "Nha cung cap", rows, series="C26TNB")

    def sell(no, date, rows, buyer="0300000001"):
        return xml(no, date, *OWN, rows, series="C26TXB", buyer=buyer)

    hh = st["hh"] = call("POST", "/items", {**base, "code": "HH", "name": "Hang HH"})["id"]
    wh2 = st["wh2"] = call("POST", "/warehouses", {"code": "KHO2", "name": "Kho hai", "address": None, "keeper": None, "require_bin": False, "is_active": True})["id"]; save()

    def bin_(wh, code, cap=None, block=False):
        call("POST", "/warehouse-bins", {"warehouse_id": wh, "code": code, "name": f"Ke {code}", "note": None, "is_active": True, "capacity": cap, "capacity_block": block})
        return int(sql(f"select id from warehouse_bins where warehouse_id = {wh} and code = '{code}'"))

    def need(wh, on):
        sql(f"update warehouses set require_bin = {on} where id = {wh}")

    def where(vid):
        """Vị trí trên từng dòng chứng từ."""
        return sql(f"select string_agg(coalesce(b.code, '-')||' '||t.quantity::float, ', ' order by t.line_no) from trade_lines t left join warehouse_bins b on b.id = t.bin_id where t.voucher_id = {vid}")

    def onhand(item, code):
        return float(sql(f"select coalesce(sum(s.qty_in - s.qty_out), 0) from stock_entries s join warehouse_bins b on b.id = s.bin_id where s.company_id = {cid} and s.item_id = {item} and b.code = '{code}'"))

    def snap():
        return tuple(int(sql(f"select count(*) from {t} where company_id = {cid}")) for t in ("vouchers", "items", "partners"))

    # ---- Chưa khai báo vị trí: như cũ
    r = pcreate(buy("101", "2026-02-01", [("HH", 3, 10_000, 10)]), [{"stt": 1, "item_id": hh}])
    check(where(r["voucher_id"]) == "- 3", "kho chưa khai báo vị trí: lập như cũ")
    a1, a2, a3, z1 = bin_(st["wh"], "A1"), bin_(st["wh"], "A2"), bin_(st["wh"], "A3", 5, True), bin_(wh2, "Z1")
    r = pcreate(buy("102", "2026-02-01", [("HH", 1, 10_000, 10)]), [{"stt": 1, "item_id": hh}])
    check(where(r["voucher_id"]) == "- 1", "kho có vị trí, không bắt buộc: để trống được")

    # ---- Mua: kho bắt buộc ghi vị trí
    need(st["wh"], True)
    x = buy("103", "2026-02-02", [("HH", 10, 10_000, 10), ("MOI", 2, 20_000, 10), ("DV", 1, 5_000, 10)])
    svc = {"stt": 3, "item_id": None, "new_type": "service", "expense_account": "6427"}
    n = snap()
    e = pcreate(x, [{"stt": 1, "item_id": hh, "bin_id": a1}, {"stt": 2, "item_id": None, "new_type": "goods"}, svc], expect=400)
    check("Dòng 2 (Hang MOI)" in e["message"] and "bắt buộc ghi vị trí" in e["message"] and snap() == n, f"mua: thiếu vị trí → báo đúng dòng, không tạo mặt hàng / NCC ({e['message']})")
    e = pcreate(x, [{"stt": 1, "item_id": hh}, {"stt": 2, "item_id": None, "new_type": "goods", "bin_id": a1}, svc], expect=400, post=False)
    check("Dòng 1" in e["message"] and snap() == n, "mua: lưu nháp cũng phải có vị trí (như màn hoá đơn)")
    e = pcreate(x, [{"stt": 1, "item_id": hh, "bin_id": z1}, {"stt": 2, "item_id": None, "new_type": "goods", "bin_id": a1}, svc], expect=400)
    check("Z1 không thuộc kho" in e["message"] and snap() == n, "mua: vị trí của kho khác → chặn")
    other = sql(f"select id from warehouse_bins where company_id <> {cid} limit 1") or "999999999"
    e = pcreate(x, [{"stt": 1, "item_id": hh, "bin_id": int(other)}, {"stt": 2, "item_id": None, "new_type": "goods", "bin_id": a1}, svc], expect=400)
    check("không thuộc đơn vị" in e["message"] and snap() == n, "mua: vị trí không thuộc đơn vị → chặn")
    r = pcreate(x, [{"stt": 1, "item_id": hh, "bin_id": a1}, {"stt": 2, "item_id": None, "new_type": "goods", "bin_id": a2}, {**svc, "bin_id": a1}])
    moi = int(sql(f"select id from items where company_id = {cid} and code = 'MOI'"))
    check(where(r["voucher_id"]) == "A1 10, A2 2, - 1" and onhand(hh, "A1") == 10 and onhand(moi, "A2") == 2, "mua: ghi vị trí từng dòng, hàng tạo mới có vị trí, dịch vụ không ghi; tồn vị trí đúng")
    n = snap()
    e = pcreate(buy("104", "2026-02-02", [("HH", 6, 10_000, 10)]), [{"stt": 1, "item_id": hh, "bin_id": a3}], expect=400)
    check("vượt sức chứa" in e["message"] and snap() == n, "mua: vị trí chặn vượt sức chứa → không lập")
    pcreate(buy("105", "2026-02-02", [("HH", 4, 10_000, 10)]), [{"stt": 1, "item_id": hh, "bin_id": a2}])
    for no, lot, q, exp in (("106", "L1", 5, "2026-06-30"), ("107", "L2", 20, "2026-12-31")):
        pcreate(buy(no, "2026-02-02", [("LO", q, 100_000, 10)]), [{"stt": 1, "item_id": lo, "lot_no": lot, "expiry_date": exp, "bin_id": a1}])
    pcreate(buy("108", "2026-02-02", [("SE", 2, 50_000, 10)]), [{"stt": 1, "item_id": se, "serials": ["S1", "S2"], "bin_id": a2}])

    # ---- Bán
    x = sell("201", "2026-02-05", [("LO", 7, 200_000, 10), ("HH", 2, 20_000, 10)])
    n = snap()
    e = create(x, [{"stt": 1, "item_id": lo, "bin_id": a1}, {"stt": 2, "item_id": hh}], expect=400)
    check("Dòng 2 (Hang HH)" in e["message"] and "bắt buộc ghi vị trí" in e["message"] and snap() == n, f"bán: dòng 1 chia 2 lô, dòng 2 thiếu vị trí → báo dòng 2 của hoá đơn ({e['message']})")
    e = create(x, [{"stt": 1, "item_id": lo, "bin_id": a1}, {"stt": 2, "item_id": hh, "bin_id": z1}], expect=400)
    check("Z1 không thuộc kho" in e["message"] and snap() == n, "bán: vị trí của kho khác → chặn")
    r = create(x, [{"stt": 1, "item_id": lo, "bin_id": a1}, {"stt": 2, "item_id": hh, "bin_id": a2}])
    check(where(r["voucher_id"]) == "A1 5, A1 2, A2 2" and onhand(lo, "A1") == 18 and onhand(hh, "A2") == 2, f"bán: dòng chia nhiều lô giữ vị trí, tồn vị trí giảm đúng ({where(r['voucher_id'])})")
    n = snap()
    e = create(sell("202", "2026-02-05", [("HH", 3, 20_000, 10)]), [{"stt": 1, "item_id": hh, "bin_id": a2}], expect=400)
    check("Vị trí A2" in e["message"] and "không đủ hàng" in e["message"] and snap() == n, "bán: vị trí không đủ hàng → không lập")
    d = create(sell("202", "2026-02-05", [("HH", 3, 20_000, 10)]), [{"stt": 1, "item_id": hh, "bin_id": a2}], post=False)["voucher_id"]
    check(where(d) == "A2 3" and status(d) == "draft true", "bán: lưu nháp với vị trí thiếu hàng được, chia vị trí sau trên hoá đơn")
    r = create(sell("203", "2026-02-05", [("SE", 1, 90_000, 10)]), [{"stt": 1, "item_id": se, "serials": ["S1"], "bin_id": a2}])
    check(where(r["voucher_id"]) == "A2 1", "bán: serial kèm vị trí")
    r = create(sell("204", "2026-02-05", [("DVX", 1, 90_000, 10)]), [{"stt": 1, "item_id": None, "new_service": True, "bin_id": a1}])
    check(where(r["voucher_id"]) == "- 1", "bán: dịch vụ không cần vị trí")

    # ---- Duyệt
    rule("HD", True, False)
    r = create(sell("205", "2026-02-06", [("HH", 1, 20_000, 10)]), [{"stt": 1, "item_id": hh, "bin_id": a1}])
    check(status(r["voucher_id"]) == "draft true" and where(r["voucher_id"]) == "A1 1", "bán: nháp chờ duyệt giữ vị trí")
    rule("MH", True, True)
    r = pcreate(buy("109", "2026-02-06", [("HH", 1, 10_000, 10)]), [{"stt": 1, "item_id": hh, "bin_id": a1}])
    check(r["approval"]["posted"] and where(r["voucher_id"]) == "A1 1" and onhand(hh, "A1") == 11, "mua: duyệt xong ghi sổ, tồn vị trí tăng")
    sql(f"update approval_rules set is_active = false where company_id = {cid}")
    need(st["wh"], False)
    r = create(sell("206", "2026-02-07", [("HH", 1, 20_000, 10)]), [{"stt": 1, "item_id": hh}])
    check(where(r["voucher_id"]) == "- 1", "bán: kho thôi bắt buộc → để trống được")
    need(st["wh"], True)
    print("XONG", cid)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from lot_recalls where company_id = {cid}; "
                  f"delete from stock_entries where company_id = {cid}; delete from einvoices where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; "
                  f"delete from input_invoices where company_id = {cid}; delete from trade_lines where source_line_id is not null and voucher_id in (select id from vouchers where company_id = {cid}); "
                  f"delete from vouchers where company_id = {cid}; delete from serials where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
