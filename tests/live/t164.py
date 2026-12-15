import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập hoá đơn bán từ tệp XML (hoá đơn đơn vị xuất ngoài phần mềm) — chỉ hoá đơn của đơn vị, khách theo MST / tạo mới / khách lẻ, ghép mặt hàng
# (mã, tên, nhớ lần trước), dịch vụ mới, chặn trùng, bút toán + giá vốn, màn hoá đơn điện tử không phát hành lại. Chạy: python -I tests/live/t164.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state164.json")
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

if step == "run":
    cid = call("POST", "/companies", {"code": "T164", "name": "Don vi thu nhap HD ban XML", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế"],
                         [["NCC01", "Nha cung cap", "x", "", "0109999999"], ["KH01", "Khach co MST", "", "x", "0300000001"], ["KHLE", "Khach le", "", "x", ""]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["ncc"] = pid["NCC01"]
    st["A"] = call("POST", "/items", {"code": "A164", "name": "Hang A164", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}")); save()
    mh("2026-01-05", [("A", 20, 100_000, 10)], later=False, inv="0000001")

    x1 = xml("0000051", "2026-02-01", *OWN, [("A164", 2, 200_000, 10)], series="1C26TXX", buyer="0300000001")
    upload([("hd1.xml", x1)], expect=400)                                                    # đơn vị chưa khai MST → báo lỗi
    sql(f"update companies set tax_code = '0101112223' where id = {cid}")
    x2 = xml("0000052", "2026-02-02", *OWN, [("X1", 3, 200_000, 10), ("LD", 1, 500_000, 10)], series="1C26TXX", buyer="0300000002")
    x2 = x2.replace("<THHDVu>Hang X1</THHDVu>", "<THHDVu>Hang A164</THHDVu>").replace("<THHDVu>Hang LD</THHDVu>", "<THHDVu>Phi lap dat</THHDVu>")
    x3 = xml("0000053", "2026-02-03", *OWN, [("A164", 1, 210_000, 10)], series="1C26TXX", buyer="")
    xf = xml("0000099", "2026-02-03", "0109999999", "Nguoi ban khac", [("A164", 1, 1, 10)])
    r = {x["file"]: x for x in parse([("hd1.xml", x1), ("hd2.xml", x2), ("hd3.xml", x3), ("khac.xml", xf), ("loi.xml", "x")])}
    check(not r["khac.xml"]["ok"] and "không phải hoá đơn do đơn vị" in r["khac.xml"]["message"] and not r["loi.xml"]["ok"], "hoá đơn người bán khác / tệp hỏng: báo riêng")
    check(r["hd1.xml"]["customer"]["code"] == "KH01" and r["hd1.xml"]["lines"][0]["item_id"] == st["A"] and r["hd1.xml"]["lines"][0]["matched_by"] == "code",
          "hd1: khách theo MST, dòng ghép theo mã hàng")
    l2 = r["hd2.xml"]["lines"]
    check(r["hd2.xml"]["customer"] is None and l2[0]["matched_by"] == "name" and l2[1]["item_id"] is None, "hd2: khách mới, dòng 1 ghép theo tên, dòng 2 chưa ghép")

    c1 = create(x1, [{"stt": 1, "item_id": st["A"]}])
    v1 = c1["voucher_id"]
    check(sql(f"select voucher_type||'|'||status||'|'||invoice_series||'-'||invoice_no||'|'||invoice_date||'|'||invoice_external from vouchers where id = {v1}")
          == "HD|posted|1C26TXX-0000051|2026-02-01|true", "hd1 → hoá đơn bán đã ghi sổ, số / ngày hoá đơn, đánh dấu xuất ngoài phần mềm")
    check(sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account) from voucher_lines where voucher_id = {v1}")
          == "131/33311:40000 131/5111:400000 632/1561:200000", "bút toán: doanh thu, thuế đầu ra, giá vốn xuất kho")
    create(x1, [{"stt": 1, "item_id": st["A"]}], expect=409)
    create(x2, [{"stt": 1, "item_id": st["A"]}], expect=400)                                   # dòng 2 chưa ghép
    c2 = create(x2, [{"stt": 1, "item_id": st["A"]}, {"stt": 2, "item_id": None, "new_service": True}])
    check(c2["customer_created"] and c2["items_created"] == 1, "hd2: tạo khách hàng mới theo MST + dịch vụ mới")
    check(sql(f"select code||'|'||is_customer from partners where id = {c2['customer_id']}") == "0300000002|true", "khách mới mã = MST")
    create(x3, [{"stt": 1, "item_id": st["A"]}], expect=400)                                   # không MST, chưa chọn khách lẻ
    c3 = create(x3, [{"stt": 1, "item_id": st["A"]}], customer=pid["KHLE"], header="1111")
    check(sql(f"select partner_id||'|'||header_account from vouchers where id = {c3['voucher_id']}") == f"{pid['KHLE']}|1111", "hd3: khách lẻ, thu tiền mặt")
    # Nhớ ghép: đọc lại hd2 → dòng dịch vụ ghép theo lần trước; báo trùng.
    r = parse([("hd2.xml", x2)])[0]
    check(r["duplicate"] and r["lines"][1]["matched_by"] == "remembered", "đọc lại: báo đã nhập, nhớ ghép dòng dịch vụ")
    # Hoá đơn điện tử: hiện "xuất ngoài phần mềm", không lập / phát hành lại.
    e = {x["voucher_id"]: x for x in call("GET", "/einvoices?from=2026-01-01&to=2026-12-31")}
    check(e[v1]["status"] == "external" and e[v1]["serial"] == "1C26TXX" and e[v1]["invoice_no"] == 51, f"màn HĐĐT: trạng thái xuất ngoài phần mềm ({e[v1]['status']})")
    call("POST", "/einvoices/prepare", {"voucher_id": v1}, expect=409)
    # Hạn mức nợ (KH01 nợ 440.000, hạn mức 500.000, chế độ chặn): ghi sổ ngay vượt → 409, không ghi gì; duyệt vượt → ghi; lưu nháp không kiểm.
    sql(f"update partners set credit_limit = 500000 where id = {pid['KH01']}")
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0, "include_orders": True})
    x5 = xml("0000055", "2026-02-05", *OWN, [("A164", 1, 200_000, 10)], series="1C26TXX", buyer="0300000001")
    e5 = create(x5, [{"stt": 1, "item_id": st["A"]}], expect=409)
    check("Duyệt vượt" in e5["message"] and sql(f"select count(*) from vouchers where company_id = {cid} and invoice_no = '0000055'") == "0", "vượt hạn mức nợ: chặn, không ghi")
    create(x5, [{"stt": 1, "item_id": st["A"]}], override=True)
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'credit-override'") == "1", "duyệt vượt: ghi sổ, ghi nhật ký")
    create(xml("0000056", "2026-02-05", *OWN, [("A164", 1, 200_000, 10)], series="1C26TXX", buyer="0300000001"), [{"stt": 1, "item_id": st["A"]}], post=False)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from stock_entries where company_id = {cid}; delete from einvoices where company_id = {cid}; delete from purchase_xml_maps where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
