import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state056.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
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



def imp(kind, content, apply):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def upload_xml(name, text, expect=200):
    boundary = uuid.uuid4().hex
    data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: text/xml\r\n\r\n").encode() \
        + text.encode("utf-8") + f"\r\n--{boundary}--\r\n".encode()
    headers = dict(H); headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    req = urllib.request.Request(B + "/purchase-xml/parse", method="POST", headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} POST /purchase-xml/parse {name} -> {code} {txt[:250] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if code == 200 else None


src = open("D:/Aplication/LotusAccounting/tests/ScarletSails.Erp.Tests/EInvoiceReaderTests.cs", encoding="utf-8").read()
SAMPLE = "\n".join(l[8:] for l in src.split('Sample = """')[1].split('"""')[0].strip("\n").splitlines())
H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T056", "name": "Don vi thu nhap HD XML", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]), True)
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại"], [["MAYIN01", "Máy in laser HP", "Cái", "Hàng hoá"]]), True)
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))
    mayin = int(sql(f"select id from items where company_id = {cid} and code = 'MAYIN01'"))

    upload_xml("x.xml", "khong phai xml", expect=400)
    p = upload_xml("hd123.xml", SAMPLE)
    inv = p["invoice"]
    check((inv["series"], inv["number"], inv["date"][:10], inv["seller_tax_code"], inv["total_payment"]) == ("C26TAB", "123", "2026-03-15", "0109876543", 12_964_000),
          "đọc ký hiệu/số/ngày/MST người bán/tổng thanh toán")
    check(p["partner"] is None and p["duplicate"] is None, "chưa có NCC theo MST, chưa nhập trùng")
    L = {l["stt"]: l for l in p["lines"]}
    check(list(L) == [1, 2, 3, 6], "bỏ dòng khuyến mại + dòng chiết khấu (đã chia vào dòng hàng)")
    check((L[1]["item_id"], L[1]["matched_by"], L[2]["item_id"], L[3]["suggest_type"], L[6]["suggest_type"]) == (mayin, "code", None, "service", "goods"),
          "ghép Máy in theo mã hàng; Phí vận chuyển gợi ý dịch vụ")
    check((L[1]["discount"], L[1]["amount"], L[2]["discount"]) == (500_000, 9_500_000, 100_000), "chiết khấu 600k chia 500k/100k")
    check(any("khuyến mại" in w for w in p["warnings"]) and not any("người mua" in w for w in p["warnings"]), "cảnh báo khuyến mại; MST người mua khớp đơn vị")

    lines = [{"stt": 1, "item_id": mayin, "new_type": None, "expense_account": None},
             {"stt": 2, "item_id": None, "new_type": "goods", "expense_account": None},
             {"stt": 3, "item_id": None, "new_type": "service", "expense_account": "6427"},
             {"stt": 6, "item_id": None, "new_type": "goods", "expense_account": None}]
    body = {"xml": p["xml"], "warehouse_id": None, "header_account": "331", "post": True, "description": None, "lines": lines}
    call("POST", "/purchase-xml/create", body, expect=400)
    body["warehouse_id"] = wh
    body["header_account"] = "112"
    call("POST", "/purchase-xml/create", body, expect=400)
    body["header_account"] = "331"
    r = call("POST", "/purchase-xml/create", body)
    vid = r["voucher_id"]; st["vid"] = vid; save()
    check(r["partner_created"] and r["items_created"] == 3 and r["voucher_no"].startswith("MH"), f"lập {r['voucher_no']}: tạo NCC mới + 3 mặt hàng mới")
    check(sql(f"select code||'|'||is_supplier||'|'||tax_code from partners where id = {r['partner_id']}") == "0109876543|true|0109876543", "NCC mới mã = MST")
    check(sql(f"select string_agg(code||':'||item_type, ',' order by code) from items where company_id = {cid}") == "MAYIN01:goods,X00002:goods,X00003:service,X00004:goods",
          "mặt hàng mới X00002 (Mực in), X00003 dịch vụ (Phí vận chuyển), X00004 (Sách)")
    check(sql(f"select sum(amount - discount_amount)::bigint||'/'||sum(vat_amount)::bigint from trade_lines where voucher_id = {vid}") == "11800000/1164000",
          "tiền hàng 11.800.000, thuế 1.164.000 khớp hoá đơn")
    check(sql(f"select invoice_series||'-'||invoice_no||' '||invoice_date||' '||status from vouchers where id = {vid}") == "C26TAB-123 2026-03-15 posted", "số/ký hiệu/ngày HĐ, đã ghi sổ")
    check(sql(f"select sum(credit)::bigint from ledger_entries where voucher_id = {vid} and account = '331'") == "12964000", "Có 331 = 12.964.000")
    check(sql(f"select string_agg(distinct account, ',' order by account) from ledger_entries where voucher_id = {vid} and debit > 0") == "1331,1561,6427",
          "Nợ 1561 hàng, 6427 phí vận chuyển, 1331 thuế")
    check(not any("lệch" in w for w in r["warnings"]), "không lệch tổng")

    p2 = upload_xml("hd123.xml", SAMPLE)
    check(p2["duplicate"] and p2["duplicate"]["voucher_id"] == vid and p2["partner"]["code"] == "0109876543", "đọc lại: báo đã nhập + nhận NCC")
    call("POST", "/purchase-xml/create", body, expect=409)
    # Ký hiệu hoá đơn gõ chữ thường / thừa khoảng trắng trên chứng từ vẫn nhận ra là đã nhập.
    series0 = sql(f"select invoice_series from vouchers where id = {vid}")
    sql(f"update vouchers set invoice_series = ' ' || lower(invoice_series) where id = {vid}")
    call("POST", "/purchase-xml/create", body, expect=409)
    sql(f"update vouchers set invoice_series = '{series0}' where id = {vid}")
    check(True, "trùng hoá đơn không phân biệt hoa thường / khoảng trắng ở ký hiệu")

    x124 = SAMPLE.replace("<SHDon>123</SHDon>", "<SHDon>124</SHDon>").replace("<NLap>2026-03-15</NLap>", "<NLap>2026-03-20</NLap>")
    p3 = upload_xml("hd124.xml", x124)
    check(all(l["matched_by"] == "remembered" for l in p3["lines"]) and p3["duplicate"] is None, "HĐ 124: cả 4 dòng ghép theo lần trước")
    r3 = call("POST", "/purchase-xml/create", {"xml": p3["xml"], "warehouse_id": wh, "header_account": "1111", "post": False, "description": "HD 124 tra tien mat",
                                               "lines": [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in p3["lines"]]})
    check(not r3["partner_created"] and r3["items_created"] == 0, "HĐ 124: không tạo thêm NCC / mặt hàng")
    check(sql(f"select status||' '||description from vouchers where id = {r3['voucher_id']}") == "draft HD 124 tra tien mat", "lưu chưa ghi sổ, diễn giải tự nhập")

    x125 = SAMPLE.replace("<SHDon>123</SHDon>", "<SHDon>125</SHDon>").replace("<MST>0101112223</MST>", "<MST>0309999999</MST>").replace("<MCCQT>00ABCDEF1234567890</MCCQT>", "")
    p4 = upload_xml("hd125.xml", x125)
    check(any("người mua" in w for w in p4["warnings"]) and any("mã của cơ quan thuế" in w.lower() or "mccqt" in w.lower() or "mã cqt" in w.lower() for w in p4["warnings"]),
          "HĐ 125: cảnh báo MST người mua khác đơn vị + thiếu mã CQT")
    print(p4["warnings"])

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"),
          sql("select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers group by 1) x"),
          sql("select count(*) from partners"), sql("select count(*) from items"), sql("select count(*) from purchase_xml_maps"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
