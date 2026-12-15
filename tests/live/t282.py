import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập hoá đơn bán từ tệp XML (hoá đơn đơn vị xuất ngoài phần mềm) — chỉ hoá đơn của đơn vị, khách theo MST / tạo mới / khách lẻ, ghép mặt hàng
# (mã, tên, nhớ lần trước), dịch vụ mới, chặn trùng, bút toán + giá vốn, màn hoá đơn điện tử không phát hành lại. Chạy: python -I tests/live/t164.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state282.json")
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
    cid = call("POST", "/companies", {"code": "T282", "name": "Don vi thu XML lo serial", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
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

    # ---- Hoá đơn mua: hạn dùng, số lô, serial
    b1 = buy("101", "2026-02-01", [("LO", 5, 100_000, 10)])
    e = pcreate(b1, [{"stt": 1, "item_id": lo}], expect=400)
    check("hạn dùng" in e["message"] and nv() == 0, "mua: thiếu hạn dùng → báo lỗi, không lập")
    lots = {}
    for no, lot, q, exp in (("101", "L1", 5, "2026-02-10"), ("102", "L0", 3, "2026-02-12"), ("103", "L4", 4, "2026-06-30"), ("104", "L2", 20, "2026-12-31")):
        r = pcreate(buy(no, "2026-02-01", [("LO", q, 100_000, 10)]), [{"stt": 1, "item_id": lo, "lot_no": lot, "expiry_date": exp}])
        lots[lot] = int(sql(f"select id from trade_lines where voucher_id = {r['voucher_id']}"))
    check(sql(f"select string_agg(lot_no||' '||expiry_date, ', ' order by id) from trade_lines where id in ({','.join(map(str, lots.values()))})")
          == "L1 2026-02-10, L0 2026-02-12, L4 2026-06-30, L2 2026-12-31", "mua: ghi số lô, hạn dùng")
    b5 = buy("105", "2026-02-01", [("SE", 4, 50_000, 10)])
    n = nv()
    e = pcreate(b5, [{"stt": 1, "item_id": se}], expect=400)
    check("serial" in e["message"] and nv() == n, "mua: ghi sổ thiếu serial → chặn, không lập")
    e = pcreate(b5, [{"stt": 1, "item_id": se, "serials": ["S1", "S2"]}], expect=400)
    check("đang có 2" in e["message"], "mua: serial ít hơn số lượng → chặn")
    pcreate(b5, [{"stt": 1, "item_id": se, "serials": ["S1", "S2", "S3", "S4"]}])
    check(sql(f"select string_agg(serial_no, ',' order by serial_no) from serials where company_id = {cid}") == "S1,S2,S3,S4", "mua: đủ serial → ghi sổ")

    # ---- Hoá đơn bán: lô
    r = create(sell("201", "2026-02-05", [("LO", 7, 200_000, 10)]).replace("<STCKhau>0</STCKhau><ThTien>1400000</ThTien>", "<STCKhau>10001</STCKhau><ThTien>1389999</ThTien>")
               .replace("<TgTCThue>1400000</TgTCThue><TgTThue>140000</TgTThue>", "<TgTCThue>1389999</TgTCThue><TgTThue>139000</TgTThue>"), [{"stt": 1, "item_id": lo}])
    check(parts(r["voucher_id"]) == "L1 5 7144, L0 2 2857", f"bán: tự chọn lô hạn dùng sớm trước, chia 2 lô, chiết khấu chia đủ ({parts(r['voucher_id'])})")
    check(sql(f"select sum(amount - discount_amount)::bigint from trade_lines where voucher_id = {r['voucher_id']}") == "1389999", "tiền hàng đúng hoá đơn")
    print("   cảnh báo:", r["warnings"])
    r = create(sell("202", "2026-02-15", [("LO", 2, 200_000, 10)]), [{"stt": 1, "item_id": lo}])
    check(parts(r["voucher_id"]) == "L4 2 0", "bán: bỏ qua lô L0 đã hết hạn (còn 1)")
    n = nv()
    e = create(sell("203", "2026-02-15", [("LO", 1, 200_000, 10)]), [{"stt": 1, "item_id": lo, "source_line_id": lots["L0"]}], expect=400)
    check("hết hạn" in e["message"] and nv() == n, "bán: chọn lô hết hạn → chặn")
    call("POST", "/lots/recalls", {"item_id": lo, "lot": "L4", "recall_date": "2026-02-16", "reason": "thu", "block_lots": True})
    sql(f"insert into qc_inspections(company_id, insp_no, voucher_id, line_no, item_id, warehouse_id, receipt_date, quantity, source) "
        f"select {cid}, 'KT282', voucher_id, line_no, item_id, warehouse_id, '2026-02-01', 18, 'MH' from trade_lines where id = {lots['L2']}")
    n = nv()
    e = create(sell("204", "2026-02-16", [("LO", 3, 200_000, 10)]), [{"stt": 1, "item_id": lo}], expect=400)
    check("thiếu 1" in e["message"] and nv() == n, "bán: phần lô chờ kiểm tra chất lượng không lấy (20 − 18 chờ kiểm = 2)")
    sql(f"delete from qc_inspections where company_id = {cid}")
    r = create(sell("204", "2026-02-16", [("LO", 3, 200_000, 10)]), [{"stt": 1, "item_id": lo}])
    check(parts(r["voucher_id"]) == "L2 3 0", "bán: bỏ qua lô L4 đang thu hồi")
    r = create(sell("205", "2026-02-16", [("LO", 1, 200_000, 10), ("LO", 2, 200_000, 10)]), [{"stt": 1, "item_id": lo}, {"stt": 2, "item_id": lo, "source_line_id": lots["L2"]}])
    check(parts(r["voucher_id"]) == "L2 1 0, L2 2 0", "bán: dòng tự chọn + dòng chọn lô")
    n = nv()
    e = create(sell("206", "2026-02-16", [("LO", 14, 200_000, 10), ("LO", 1, 200_000, 10)]), [{"stt": 1, "item_id": lo}, {"stt": 2, "item_id": lo, "source_line_id": lots["L2"]}], expect=400)
    check("thiếu 1" in e["message"] and nv() == n, f"bán: lô đã giữ cho dòng chọn lô, dòng tự chọn báo thiếu ({e['message'][:120]})")

    # ---- Hoá đơn bán: serial
    x = sell("211", "2026-02-16", [("SE", 2, 90_000, 10)])
    e = create(x, [{"stt": 1, "item_id": se}], expect=400)
    check("serial" in e["message"] and nv() == n, "bán: ghi sổ thiếu serial → chặn, không lập")
    create(x, [{"stt": 1, "item_id": se, "serials": ["S1", "S9"]}], expect=400)
    r = create(x, [{"stt": 1, "item_id": se, "serials": ["S1", "S2"]}])
    check(sql(f"select count(*) from trade_line_serials m join trade_lines t on t.id = m.trade_line_id where t.voucher_id = {r['voucher_id']} and m.warranty_months = 12") == "2", "bán: ghi 2 serial, bảo hành 12 tháng")
    n = nv()
    create(sell("212", "2026-02-17", [("SE", 1, 90_000, 10)]), [{"stt": 1, "item_id": se, "serials": ["S1"]}], expect=400)
    check(nv() == n, "bán lại serial đã bán → chặn")
    d = create(sell("213", "2026-02-17", [("SE", 1, 90_000, 10)]), [{"stt": 1, "item_id": se}], post=False)["voucher_id"]
    call("POST", f"/trade-vouchers/{d}/post", expect=400)
    check(status(d) == "draft true", "lưu nháp chưa có serial được; ghi sổ sau đó vẫn chặn")

    # ---- Duyệt
    rule("HD", False, False)
    n = nv(); np = int(sql(f"select count(*) from partners where company_id = {cid}"))
    x = sell("221", "2026-02-18", [("SE", 1, 90_000, 10), ("LO", 1, 200_000, 10)], buyer="0300000777")
    m = [{"stt": 1, "item_id": se, "serials": ["S3"]}, {"stt": 2, "item_id": lo}]
    e = create(x, m, expect=(400, 409))
    check("cần được duyệt" in e["message"] and nv() == n and int(sql(f"select count(*) from partners where company_id = {cid}")) == np, "bán, quy trình không tự gửi duyệt: chặn, không lập, không tạo khách")
    rule("HD", True, False)
    r = create(x, m)
    v = r["voucher_id"]
    check(r["approval"]["status"] == "pending" and not r["approval"]["posted"] and status(v) == "draft true" and r["warnings"][0] == r["approval"]["message"], f"tự gửi duyệt: lưu nháp, chờ duyệt ({r['warnings'][0]})")
    check(parts(v) == "- 1 0, L2 1 0" and int(sql(f"select count(*) from partners where company_id = {cid}")) == np + 1
          and sql(f"select count(*) from trade_line_serials s join trade_lines t on t.id = s.trade_line_id where t.voucher_id = {v}") == "1", "nháp chờ duyệt giữ lô, serial; chỉ tạo một khách")
    rule("HD", True, True)
    r = create(sell("222", "2026-02-18", [("SE", 1, 90_000, 10), ("LO", 1, 200_000, 10)]), [{"stt": 1, "item_id": se, "serials": ["S4"]}, {"stt": 2, "item_id": lo}])
    check(r["approval"]["posted"] and status(r["voucher_id"]) == "posted true" and parts(r["voucher_id"]) == "- 1 0, L2 1 0", "người lập là người duyệt: duyệt xong ghi sổ luôn, giữ lô, vẫn đánh dấu xuất ngoài phần mềm")
    rule("MH", False, False)
    n = nv()
    x = buy("121", "2026-02-18", [("SE", 1, 50_000, 10)])
    m = [{"stt": 1, "item_id": se, "serials": ["S5"]}]
    e = pcreate(x, m, expect=(400, 409))
    check("cần được duyệt" in e["message"] and nv() == n, "mua, quy trình không tự gửi duyệt: chặn, không lập")
    rule("MH", True, False)
    r = pcreate(x, m)
    check(r["approval"]["status"] == "pending" and status(r["voucher_id"]).startswith("draft"), "mua: tự gửi duyệt, lưu nháp")
    rule("MH", True, True)
    r = pcreate(buy("122", "2026-02-18", [("SE", 1, 50_000, 10)]), [{"stt": 1, "item_id": se, "serials": ["S6"]}])
    check(r["approval"]["posted"] and status(r["voucher_id"]).startswith("posted"), "mua: duyệt xong ghi sổ luôn")
    sql(f"update approval_rules set is_active = false where company_id = {cid}")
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
