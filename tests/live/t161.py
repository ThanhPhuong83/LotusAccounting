import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (119): hộp hoá đơn đầu vào — tải nhiều tệp XML (trùng bỏ qua, tệp lỗi báo riêng), đối chiếu: đã hạch toán / lệch / trùng / có hàng chờ hoá đơn /
# chưa hạch toán (gồm dòng thuế ghi tay trên phiếu chi), chiều ngược chứng từ chưa có hoá đơn, bỏ qua, gợi ý nhận hoá đơn, nhập XML tự vào hộp.
# Chạy: python -I tests/live/t161.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state161.json")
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


def upload(files, expect=200):
    boundary = uuid.uuid4().hex
    data = b""
    for n, t in files:
        data += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"files\"; filename=\"{n}\"\r\nContent-Type: text/xml\r\n\r\n").encode() + t.encode("utf-8") + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    headers = dict(H); headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    req = urllib.request.Request(B + "/input-invoices/upload", method="POST", headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    print(f"{'OK ' if code == expect else 'BAD'} POST /input-invoices/upload -> {code}")
    if code != expect:
        print(out.decode()[:300]); save(); sys.exit(1)
    return json.loads(out)


def inbox():
    return {r["invoice_no"]: r for r in call("GET", "/input-invoices?from=2026-01-01&to=2026-12-31")}


if step == "run":
    cid = call("POST", "/companies", {"code": "T161", "name": "Don vi thu hop hoa don", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Mã số thuế"], [["NCC01", "Cong ty cung cap A", "x", "0101234567"],
                                                                                         ["NCC02", "Cong ty cung cap B", "x", "0107654321"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"], st["ncc2"] = pid["NCC01"], pid["NCC02"]
    st["A"] = call("POST", "/items", {"code": "A161", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["B"] = st["A"]
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    n1, n2 = st["ncc"], st["ncc2"]
    def mhi(no, date, qty, partner, later=False):
        v = mh(date, [("A", qty, 100_000, 10)], partner=partner, later=later, inv=None if later else no)
        if not later:
            sql(f"update vouchers set invoice_series = '1C26TAA' where id = {v}")
        return v
    mhi("0000101", "2026-03-01", 10, n1)                       # khớp
    mhi("0000102", "2026-03-02", 5, n1)                        # XML 520.000 → lệch
    mhi("0000201", "2026-03-03", 3, n2); mhi("0000201", "2026-03-04", 3, n2)   # trùng
    p1 = mhi(None, "2026-03-05", 8, n2, later=True)            # hàng về chưa có hoá đơn 800.000
    mhi(None, "2026-03-06", 2, n2, later=True)                 # 200.000
    mhi("0000105", "2026-03-07", 1, n1)                        # chưa có trong hộp
    call("POST", "/vouchers", {"voucher_type": "PT", "voucher_date": "2026-01-02", "description": "Rut tien", "currency": "VND", "exchange_rate": 1, "post": True,
                               "header_account": "1111", "lines": [{"credit_account": "3388", "amount": 50_000_000}]})
    call("POST", "/vouchers", {"voucher_type": "PC", "voucher_date": "2026-03-08", "description": "Chi mua van phong pham", "currency": "VND", "exchange_rate": 1,
                               "post": True, "header_account": "1111", "partner_id": n1, "lines": [
                                   {"debit_account": "6422", "amount": 200_000, "description": "VPP"},
                                   {"debit_account": "1331", "amount": 20_000, "description": "Thue", "vat_rate": 10, "vat_base": 200_000, "invoice_series": "1C26TAA",
                                    "invoice_no": "0000104", "invoice_date": "2026-03-08", "invoice_partner_name": "Cong ty cung cap A", "invoice_tax_code": "0101234567"}]})

    A, Bn = ("0101234567", "Cong ty cung cap A"), ("0107654321", "Cong ty cung cap B")
    files = [("hd101.xml", xml("0000101", "2026-03-01", *A, [("A", 10, 100_000, 10)])),
             ("hd102.xml", xml("0000102", "2026-03-02", *A, [("A", 5, 104_000, 10)])),
             ("hd201.xml", xml("0000201", "2026-03-03", *Bn, [("A", 3, 100_000, 10)])),
             ("hd202.xml", xml("0000202", "2026-03-10", *Bn, [("A", 8, 100_000, 10)])),
             ("hd103.xml", xml("0000103", "2026-03-11", *A, [("A", 1, 50_000, 10)], buyer="0300000000", cqt=False)),
             ("hd104.xml", xml("0000104", "2026-03-08", *A, [("VPP", 1, 200_000, 10)])),
             ("loi.xml", "khong phai xml"), ("anh.png", "x")]
    r = upload(files)["results"]
    check(sum(x["added"] for x in r) == 6 and [x["file"] for x in r if not x["ok"]] == ["loi.xml", "anh.png"], "tải 8 tệp: 6 hoá đơn vào hộp, 2 tệp lỗi")
    r = upload([("hd101-lai.xml", files[0][1])])["results"]
    check(r[0]["ok"] and not r[0]["added"] and "Đã có" in r[0]["message"], "tải lại: đã có trong hộp, không trùng")

    I = inbox()
    S = {k: v["status"] for k, v in I.items()}
    check(S == {"0000101": "booked", "0000102": "diff", "0000201": "dup", "0000202": "pending", "0000103": "missing", "0000104": "booked"}, f"đối chiếu: {S}")
    check(I["0000102"]["booked_net"] == 500_000 and I["0000102"]["net_amount"] == 520_000, "lệch: chứng từ 500.000, hoá đơn 520.000")
    check([b["voucher_type"] for b in I["0000104"]["booked"]] == ["PC"], "khớp dòng thuế ghi tay trên phiếu chi")
    check("MST người mua" in (I["0000103"]["note"] or "") and "mã cơ quan thuế" in I["0000103"]["note"], "ghi chú: MST người mua khác đơn vị, không mã CQT")
    check(I["0000101"]["partner_id"] == n1 and I["0000202"]["partner_id"] == n2, "nhận ra nhà cung cấp theo MST")
    miss = [m["invoice_no"] for m in call("GET", "/input-invoices/missing?from=2026-01-01&to=2026-12-31")]
    check(miss == ["0000105"], f"chiều ngược: chứng từ có số hoá đơn mà hộp chưa có ({miss})")

    # Bỏ qua / khôi phục / xoá.
    call("POST", f"/input-invoices/{I['0000103']['id']}/ignore", {"ignored": True, "note": "Khong phai hoa don cua don vi"})
    check(inbox()["0000103"]["status"] == "ignored", "bỏ qua")
    call("POST", f"/input-invoices/{I['0000103']['id']}/ignore", {"ignored": False, "note": None})
    check(inbox()["0000103"]["status"] == "missing", "khôi phục")
    x = call("GET", f"/input-invoices/{I['0000103']['id']}/xml")
    check("<SHDon>0000103</SHDon>" in x["xml"] and x["file_name"] == "hd103.xml", "tải lại tệp XML để lập hoá đơn mua")

    # Nhận hoá đơn từ hộp: gợi ý đúng hoá đơn mua 800.000, nhóm thuế theo XML; nhận xong → đã hạch toán.
    s = call("GET", f"/input-invoices/{I['0000202']['id']}/receipt")
    check(s["partner_id"] == n2 and s["purchase_ids"] == [p1] and s["invoice_no"] == "0000202" and s["groups"] == [{"rate": 10, "base": 800_000, "vat": 80_000}],
          f"gợi ý nhận hoá đơn: MH 800.000, thuế 10% 80.000 ({s})")
    call("POST", "/invoice-receipts", {"partner_id": n2, "date": "2026-03-12", "invoice_series": s["invoice_series"], "invoice_no": s["invoice_no"],
                                       "invoice_date": s["invoice_date"], "description": None,
                                       "items": [{"purchase_id": p1, "rate": 10, "base": 800_000, "vat": 80_000}]})
    I = inbox()
    check(I["0000202"]["status"] == "booked" and I["0000202"]["booked"][0]["voucher_type"] == "NH", "sau khi nhận: hoá đơn khớp lần nhận (NH)")

    # Nhập hoá đơn mua từ XML → hoá đơn tự vào hộp, đã hạch toán.
    x6 = xml("0000106", "2026-03-15", *A, [("A", 2, 100_000, 10)])
    p = call("POST", "/purchase-xml/parse", None, files=("hd106.xml", x6.encode(), "text/xml"))
    call("POST", "/purchase-xml/create", {"xml": p["xml"], "warehouse_id": st["wh"], "header_account": "331", "post": True, "description": None,
                                          "lines": [{"stt": l["stt"], "item_id": st["A"], "new_type": None, "expense_account": None} for l in p["lines"]]})
    I = inbox()
    check(I["0000106"]["source"] == "xml-import" and I["0000106"]["status"] == "booked", "nhập từ XML: hoá đơn vào hộp, đã hạch toán")
    call("DELETE", f"/input-invoices/{I['0000106']['id']}")
    check("0000106" not in inbox() and "0000106" in [m["invoice_no"] for m in call("GET", "/input-invoices/missing?from=2026-01-01&to=2026-12-31")],
          "xoá khỏi hộp: chứng từ vẫn còn, hiện ở danh sách chưa có hoá đơn")
    print("XONG")
elif step == "ui":
    # Cho ui/erp-161-shot.js: thêm hoá đơn 0000203 của NCC2 khớp hàng chờ 200.000.
    H["X-Company-Id"] = str(st["cid"])
    upload([("hd203.xml", xml("0000203", "2026-03-20", "0107654321", "Cong ty cung cap B", [("A", 2, 100_000, 10)]))])
    print("UI", inbox()["0000203"]["status"])
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; update vouchers set invoice_receipt_id = null where company_id = {cid}; "
                  f"delete from invoice_receipts where company_id = {cid}; delete from input_invoices where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
