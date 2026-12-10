import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state074.json")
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



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


TI = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "TK công nợ / thanh toán", "Loại tiền", "Tỷ giá",
      "Chứng từ gốc", "Mã hàng", "Mã kho", "Mã kho nhận", "Lô xuất", "Số lượng", "Đơn giá", "Thuế suất GTGT", "Diễn giải"]


def row(t, no, d, partner="", series="", inv="", header="", cur="", rate="", src="", item="H01", wh="", to="", lot="", qty=1, price="", vat="", desc=""):
    return [t, no, d, partner, series, inv, header, cur, rate, src, item, wh, to, lot, qty, price, vat, desc]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T074", "name": "Don vi thu nhap ngoai te tra lai chuyen kho", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chinh"], ["K2", "Cua hang"]]))
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"],
                         [["KH01", "Cong ty A", "x", ""], ["KH02", "Khach nuoc ngoai", "x", ""], ["NCC01", "Nha cung cap B", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT", "Tính giá xuất"],
                      [["H01", "Hang 1", "Cái", "Hàng hoá", 10, ""], ["LK1", "Chip", "Cái", "Hàng hoá", 10, "đích danh"]]))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị", "Số lô"], [["LK1", "K1", 2, 5_600_000, "L-DK"]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1561", 5_600_000, ""], ["4111", "", 5_600_000]]))
    code, data = raw_get("/trade-import/template")
    wb = openpyxl.load_workbook(io.BytesIO(data))
    hdr = [c.value for c in wb.worksheets[0][1]]
    check(all(h in hdr for h in ["Loại tiền", "Tỷ giá", "Chứng từ gốc", "Mã kho nhận", "Lô xuất"]) and wb.worksheets[0].max_row == 11,
          f"tệp mẫu có 5 cột mới + 10 dòng ví dụ (có TL, TM, CK, HD USD, chi phí mua)")
    # Dòng ví dụ khớp đúng cột (cột mới thêm sau phải ở cuối — trước đây chèn giữa làm lệch: số lượng rơi vào cột Hạn dùng).
    ws0 = wb.worksheets[0]
    col = {h: i for i, h in enumerate(hdr)}
    r2 = [c.value for c in ws0[2]]
    check(r2[col["Số lượng"]] == 10 and r2[col["Đơn giá"]] == 150_000 and not r2[col["Hạn dùng"]] and not r2[col["Chi phí theo loại tiền HĐ"]]
          and [c.value for c in ws0[6]][col["TK Có chi phí"]] == "1111", "tệp mẫu: giá trị ví dụ nằm đúng cột")

    good = xlsx(TI, [
        row("MH", "MH-01", "02/03/2026", "NCC01", "C26TBB", "1001", item="H01", wh="K1", qty=100, price=100_000, vat=10, desc="Mua H01"),
        row("MH", "MH-02", "03/03/2026", "NCC01", "C26TBB", "1002", item="LK1", wh="K1", qty=5, price=3_000_000, vat=10, desc="Mua chip"),
        row("MH", "MH-USD", "04/03/2026", "NCC01", "C26TBB", "2001", cur="usd", item="H01", wh="K1", qty=10, price=4, vat=0, desc="Nhap khau, ty gia danh muc"),
        row("HD", "BAN-01", "05/03/2026", "KH01", "C26TAA", "11", item="H01", wh="K1", qty=20, price=150_000, vat=10, desc="Ban trong nuoc"),
        row("HD", "BAN-01", "05/03/2026", "KH01", "C26TAA", "11", item="LK1", wh="K1", qty=4, price=4_000_000, vat=10),
        row("HD", "BAN-USD", "06/03/2026", "KH02", "C26TAA", "12", cur="USD", rate=25_500, item="H01", wh="K1", qty=5, price=8, vat=0, desc="Xuat khau"),
        row("HD", "BAN-03", "06/03/2026", "KH02", "C26TBB", "11", item="H01", wh="K1", qty=1, price=150_000, vat=10, desc="Trung so HD khac ky hieu"),
        row("CK", "", "07/03/2026", item="H01", wh="K1", to="K2", qty=10, desc="Chuyen ra cua hang"),
        row("Chuyển kho", "", "07/03/2026", item="LK1", wh="K1", to="K2", lot="MH-02", qty=1, desc="Chuyen chip lo MH-02"),
        row("TL", "", "08/03/2026", src="BAN-01", item="H01", qty=3, desc="Khach tra lai"),
        row("TL", "", "08/03/2026", src="12", item="H01", qty=1, desc="Tra lai hang xuat khau"),
        row("Trả lại hàng mua", "", "09/03/2026", src="1001", item="H01", qty=5, desc="Tra NCC"),
        row("TM", "", "09/03/2026", src="MH-02", item="LK1", qty=1, desc="Tra chip"),
        row("XK", "", "10/03/2026", header="621", item="LK1", wh="K2", qty=1, desc="Xuat chip o cua hang"),
    ])
    r = ti(good, False)
    errs = [(i["rows"], i["message"]) for i in r["items"] if i["action"] == "error"]
    check(r["errors"] == 0 and r["vouchers"] == 13 and r["rows"] == 14, f"kiểm tra: 14 dòng → 13 chứng từ, không lỗi {errs}")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "0", "kiểm tra không ghi gì")
    I = {i["rows"]: i for i in r["items"]}
    check(I["5–6"]["lines"] == 3, f"BAN-01: chip 4 cái tự chia 2 lô (tồn đầu kỳ 2 + MH-02 2) → 3 dòng hàng ({I['5–6']['lines']})")
    check((I["4"]["currency"], I["4"]["rate"], I["4"]["amount_fc"], I["4"]["amount"]) == ("USD", 25_400, 40, 1_016_000),
          f"MH-USD: tỷ giá danh mục 25.400, 40 USD = 1.016.000 ({I['4']['currency']} {I['4']['rate']} {I['4']['amount_fc']} {I['4']['amount']})")
    check(I["12"]["currency"] == "USD" and I["12"]["rate"] == 25_500 and I["12"]["amount_fc"] == 8 and I["12"]["partner"].startswith("KH02"),
          f"TL theo HĐ số 12: USD, tỷ giá gốc 25.500, 8 USD, khách KH02 ({I['12']})")
    check(I["11"]["partner"].startswith("KH01") and I["11"]["amount"] == 495_000 and I["11"]["currency"] is None,
          f"TL theo BAN-01: khách KH01, 3 × 150.000 + 10% = 495.000 ({I['11']['partner']} {I['11']['amount']})")

    r = ti(good, True)
    check(r["applied"] and r["posted"] and r["vouchers"] == 13, "nhập + ghi sổ 13 chứng từ")
    V = {k: int(v) for k, v in (x.split("|") for x in sql(f"select voucher_no||'|'||id from vouchers where company_id = {cid}").splitlines())}
    check(sql(f"select string_agg(voucher_type||count, ' ' order by voucher_type) from (select voucher_type, count(*) from vouchers where company_id = {cid} and status = 'posted' group by 1) x")
          == "CK2 HD3 MH3 TL2 TM2 XK1", "đủ CK2 HD3 MH3 TL2 TM2 XK1 đã ghi sổ")
    mh02 = int(sql(f"select id from trade_lines where voucher_id = {V['MH-02']}"))
    check(sql(f"select string_agg(coalesce(source_line_id::text, 'O'||source_opening_id::text, '-')||':'||quantity::int||':'||cost_amount::bigint, ';' order by line_no) "
              f"from trade_lines where voucher_id = {V['BAN-01']}").split(";")[1:] == ["O" + sql(f"select id from item_openings where company_id = {cid}") + ":2:5600000", f"{mh02}:2:6000000"],
          "BAN-01: chip lấy lô tồn đầu kỳ 2 (5,6 tr) rồi lô MH-02 2 (6 tr)")
    check(sql(f"select trim(currency)||' '||exchange_rate::int||' '||total_amount::int||' '||total_amount_vnd::bigint from vouchers where id = {V['MH-USD']}") == "USD 25400 40 1016000",
          "MH-USD lưu USD 25.400, 40 USD")
    tl = sql(f"select v.voucher_no from vouchers v where v.company_id = {cid} and v.voucher_type = 'TL' and trim(v.currency) = 'VND'")
    check(sql(f"select v.partner_id = (select id from partners where company_id = {cid} and code = 'KH01') and v.header_account = '131' "
              f"and l.unit_price = 150000 and l.vat_rate = 10 and l.source_line_id is not null and l.warehouse_id = (select id from warehouses where company_id = {cid} and code = 'K1') "
              f"from vouchers v join trade_lines l on l.voucher_id = v.id where v.voucher_no = '{tl}' and v.company_id = {cid}") == "t",
          "TL theo BAN-01: khách, TK 131, đơn giá, thuế suất, kho K1 lấy từ hoá đơn gốc + nối dòng gốc")
    check(sql(f"select l.source_line_id = s.id from vouchers v join trade_lines l on l.voucher_id = v.id join trade_lines s on s.voucher_id = {V['MH-02']} "
              f"where v.company_id = {cid} and v.voucher_type = 'TM' and l.item_id = s.item_id") == "t", "TM chip: dòng gốc MH-02 (cũng là lô xuất)")
    check(sql(f"select l.cost_amount::bigint from vouchers v join trade_lines l on l.voucher_id = v.id where v.company_id = {cid} and v.voucher_type = 'TM' and l.source_line_id = {mh02}") == "3000000",
          "TM chip trả theo giá nhập 3 tr")
    check(sql(f"select l.source_line_id from vouchers v join trade_lines l on l.voucher_id = v.id where v.company_id = {cid} and v.voucher_type = 'XK'") == str(mh02),
          "XK chip ở K2 tự lấy lô MH-02 đã chuyển sang K2")
    check(sql(f"select string_agg(w.code||':'||x.q, ',' order by w.code) from (select warehouse_id, sum(qty_in - qty_out)::int q from stock_entries s join items i on i.id = s.item_id "
              f"where s.company_id = {cid} and i.code = 'H01' group by 1) x join warehouses w on w.id = x.warehouse_id") == "K1:73,K2:10",
          "H01: K1 = 100+10−20−5−1−10+3+1−5 = 73, K2 = 10")
    check(sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account like '131%'") == str(20_900_000 + 1_020_000 + 165_000 - 495_000 - 204_000),
          "131: bán 3 HĐ − 2 hàng trả lại")

    bad = xlsx(TI, [
        row("TL", "", "11/03/2026", src="BAN-01", item="H01", qty=100),
        row("TL", "", "11/03/2026", src="KHONGCO", item="H01", qty=1),
        row("HD", "", "11/03/2026", "KH02", cur="EUR", item="H01", wh="K1", qty=1, price=5),
        row("NK", "", "11/03/2026", cur="USD", item="H01", wh="K1", qty=1, price=5),
        row("CK", "", "11/03/2026", item="H01", wh="K1", qty=1),
        row("HD", "", "11/03/2026", "KH02", cur="XAU", item="H01", wh="K1", qty=1, price=5),
        row("XK", "", "11/03/2026", header="621", item="LK1", wh="K1", lot="MH-99", qty=1),
        row("XK", "", "11/03/2026", header="621", item="LK1", wh="K1", qty=50),
        row("TL", "", "11/03/2026", cur="VND", src="BAN-USD", item="H01", qty=1),
        row("TM", "", "11/03/2026", "KH01", src="1001", item="H01", qty=1),
        row("TL", "", "11/03/2026", src="11", item="H01", qty=1),
        row("HD", "", "11/03/2026", "KH01", item="H01", wh="K1", qty=1, price=1000, vat=10),
    ])
    r = ti(bad, True)
    check(not r["applied"] and r["errors"] == 11 and r["vouchers"] == 1, f"tệp lỗi: 11 lỗi, 1 hợp lệ, không ghi gì ({r['errors']} lỗi)")
    M = {i["rows"]: i["message"] or "" for i in r["items"]}
    for rn, frag in [("2", "chỉ còn trả lại được 17"), ("3", "không thấy H01"), ("4", "chưa có tỷ giá EUR"), ("5", "chỉ lập bằng VND"), ("6", "cần Mã kho nhận"),
                     ("7", "vàng tiền tệ"), ("8", "không có lô \"MH-99\""), ("9", "không đủ 50"), ("10", "cùng loại tiền"), ("11", "của đối tượng này"),
                     ("12", "khớp nhiều chứng từ")]:
        check(frag in M[rn], f"dòng {rn}: {M[rn][:140]}")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == "13", "không thêm chứng từ")
    # API lập chứng từ trực tiếp bằng vàng cũng bị chặn.
    it = int(sql(f"select id from items where company_id = {cid} and code = 'H01'"))
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH02'"))
    e = call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_date": "2026-03-12", "partner_id": kh, "currency": "XAU", "exchange_rate": 15_000_000, "post": False,
                                         "lines": [{"item_id": it, "quantity": 1, "unit_price": 1}]}, expect=400)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
