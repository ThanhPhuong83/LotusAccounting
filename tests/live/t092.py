import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-GAPS A3: thuế TTĐB được khấu trừ của nguyên liệu lên tờ khai 01/TTĐB.
#  NL mua trong nước (TTĐB đã trả ghi ở dòng mua, không hạch toán) + nhập khẩu (TTĐB đã nộp); SP chịu TTĐB 65% có định mức 0,4 NL + hao hụt 25%.
#  Bán / xuất khẩu / trả lại → khấu trừ theo nhập trước xuất trước, chỉ phần hàng chịu thuế; bút toán khấu trừ Nợ 3332 / Có 632 khoá sửa tay; lập lại, xoá.

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state092.json")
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
    return json.loads(txt) if txt and txt[0] in "[{" else (txt if code >= 400 else None)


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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]
WH = [None]


def ln(item, qty, price=None, vat=10, **kw):
    d = {"item_id": item, "warehouse_id": WH[0], "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
         "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
         "source_line_id": None, "source_opening_id": None}
    d.update(kw)
    return d


NO = [0]



def tv(t, date, partner, lines, header, expect=200, **kw):
    NO[0] += 1
    body = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu 092 {t}", "header_account": header,
            "invoice_series": "C26TAA", "invoice_no": str(NO[0]), "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None}
    body.update(kw)
    r = call("POST", "/trade-vouchers", body, expect)
    if expect != 200:
        return r
    return call("GET", f"/trade-vouchers/{r['id']}") | {"id": r["id"]}


def item(code, name, unit, excise=None):
    return call("POST", "/items", {"code": code, "name": name, "unit": unit, "item_type": "goods", "group_id": None, "inventory_account": None,
                                   "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
                                   "min_stock": 0, "cost_method": "fifo", "barcode": None, "note": None, "is_active": True, "excise_rate": excise})["id"]


def gl(vid):
    return sql(f"select string_agg(account||':'||(s)::bigint, ' ' order by account) from (select account, sum(debit-credit) s from ledger_entries "
               f"where voucher_id = {vid} group by account) x")


def excise(frm, to):
    return call("GET", f"/tax/excise?from={frm}&to={to}")


def f(v):
    return float(v)


if step == "run":
    cid = call("POST", "/companies", {"code": "T092", "name": "Don vi thu khau tru TTDB nguyen lieu", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", f"/import/partners?apply=true&replace=false", files=("partners.xlsx", xlsx(
        ["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"],
        [["KH01", "Khach hang", "x", ""], ["NCC01", "Co so san xuat con", "", "x"], ["NCCNN", "Nha cung cap nuoc ngoai", "", "x"]])))
    pid = lambda c: int(sql(f"select id from partners where company_id = {cid} and code = '{c}'"))
    kh, ncc, nn = pid("KH01"), pid("NCC01"), pid("NCCNN")
    WH[0] = int(sql(f"select id from warehouses where company_id = {cid}"))
    nl = item("NL", "Con thuc pham", "Lit")
    sp = item("SP", "Ruou thanh pham", "Chai", 65)
    call("PUT", f"/boms/{sp}", {"lines": [{"material_id": nl, "quantity": 0.4, "loss_rate": 25, "note": None}]})

    # Lỗi nhập TTĐB nguyên liệu ở dòng mua trong nước.
    tv("MH", "2026-03-01", ncc, [ln(nl, 1, 1000, excise_tax=2000)], "331", expect=400)
    tv("MH", "2026-03-01", ncc, [ln(nl, 1, 1000, excise_rate=1000)], "331", expect=400)
    tv("MH", "2026-03-01", ncc, [ln(nl, 1, 1000, excise_tax=-1)], "331", expect=400)

    # Mua trong nước: 100 lít × 330.000, TTĐB 10% nằm trong giá → 3.000.000; không hạch toán 3332.
    mh = tv("MH", "2026-03-01", ncc, [ln(nl, 100, 330000, excise_rate=10)], "331")
    l = mh["lines"][0]
    check(f(l["excise_rate"]) == 10 and f(l["excise_tax"]) == 3000000, f"dòng mua trong nước lưu TTĐB đã trả 3.000.000 ({l['excise_rate']}, {l['excise_tax']})")
    check(gl(mh["id"]) == "1331:3300000 1561:33000000 331:-36300000", f"mua trong nước không ghi 3332: {gl(mh['id'])}")
    # Nhập khẩu: 100 lít, trị giá 20.000.000, TTĐB 50% → 10.000.000 (đã nộp, Có 3332).
    nk = tv("MH", "2026-03-02", nn, [ln(nl, 100, 200000, import_rate=0, excise_rate=50)], "331", is_import=True, customs_no="105000000092",
            customs_date="2026-03-02", customs_rate=1)
    check(f(nk["lines"][0]["excise_tax"]) == 10000000, f"nhập khẩu: TTĐB 10.000.000 ({nk['lines'][0]['excise_tax']})")

    # Xuất NL sản xuất, nhập kho thành phẩm 300 chai (không ảnh hưởng số khấu trừ: tính theo hàng bán × định mức).
    tv("XK", "2026-03-03", None, [ln(nl, 150, vat=None)], "154", invoice_series=None, invoice_no=None, invoice_date=None)
    tv("NK", "2026-03-04", None, [ln(sp, 300, 150000, vat=None)], "154", invoice_series=None, invoice_no=None, invoice_date=None)

    # Bán 120 chai (TTĐB 65%), xuất khẩu 40 chai (không chịu TTĐB), trả lại 10 chai.
    hd = tv("HD", "2026-03-10", kh, [ln(sp, 120, 1650000)], "131")
    check(f(hd["lines"][0]["excise_tax"]) == 78000000, f"bán 120 chai: TTĐB 78.000.000 ({hd['lines'][0]['excise_tax']})")
    xk = tv("HD", "2026-03-12", kh, [ln(sp, 40, 1000000, vat=0)], "131")
    check(f(xk["lines"][0]["excise_tax"]) == 0, "xuất khẩu: không có TTĐB")
    tl = tv("TL", "2026-03-15", kh, [ln(sp, 10, 1650000)], "131")
    check(f(tl["lines"][0]["excise_tax"]) == 6500000, f"trả lại 10 chai: TTĐB 6.500.000 ({tl['lines'][0]['excise_tax']})")

    # Tháng 3: NL dùng 120×0,5 + 40×0,5 − 10×0,5 = 75 lít (chịu thuế 55) lấy từ lô trong nước 30.000 / lít → 2.250.000 × 55/75 = 1.650.000.
    e = excise("2026-03-01", "2026-03-31")
    print("   tờ khai 3:", {k: e[k] for k in ("total_excise", "total_deductible", "total_payable", "import_excise", "month", "deduction", "warnings")})
    check(f(e["total_excise"]) == 71500000 and f(e["total_deductible"]) == 1650000 and f(e["total_payable"]) == 69850000 and e["month"] and e["deduction"] is None,
          "tờ khai tháng 3: thuế 71.500.000 − khấu trừ 1.650.000 = 69.850.000")
    it = e["items"]
    check(len(it) == 1 and f(it[0]["quantity"]) == 110 and f(it[0]["deductible"]) == 1650000 and f(it[0]["payable"]) == 69850000, f"dòng tờ khai SP: {it}")
    m = e["materials"]
    check(len(m) == 1 and m[0]["item_code"] == "NL" and m[0]["products"] == "SP" and f(m[0]["paid_qty"]) == 200 and f(m[0]["paid_excise"]) == 13000000
          and f(m[0]["used_qty"]) == 75 and f(m[0]["taxed_qty"]) == 55 and f(m[0]["covered_qty"]) == 75 and f(m[0]["deductible"]) == 1650000
          and f(m[0]["unit_excise"]) == 30000 and f(m[0]["remaining_qty"]) == 125 and f(m[0]["remaining_excise"]) == 10750000 and f(m[0]["shortfall_qty"]) == 0,
          f"bảng nguyên liệu: {m}")
    check(f(e["import_excise"]) == 10000000 and not e["warnings"], f"TTĐB khâu nhập khẩu 10.000.000, không cảnh báo ({e['warnings']})")

    # Tháng 4: bán 100 chai → 50 lít: 25 lít trong nước còn lại (750.000) + 25 lít nhập khẩu (2.500.000).
    tv("HD", "2026-04-05", kh, [ln(sp, 100, 1650000)], "131")
    e4 = excise("2026-04-01", "2026-04-30")
    check(f(e4["total_deductible"]) == 3250000 and f(e4["materials"][0]["paid_qty"]) == 0 and f(e4["materials"][0]["remaining_excise"]) == 7500000,
          f"tháng 4: khấu trừ 3.250.000, còn 75 lít nhập khẩu 7.500.000 ({e4['total_deductible']}, {e4['materials']})")
    check(not excise("2026-03-01", "2026-04-30")["month"], "khoảng nhiều tháng: không lập bút toán")

    # Bút toán khấu trừ tháng 3: Nợ 3332 / Có 632, ngày 31/03.
    call("POST", "/tax/excise/deduction", {"year": 2026, "month": 2, "account": None}, expect=400)
    r = call("POST", "/tax/excise/deduction", {"year": 2026, "month": 3, "account": None})
    pk = r["voucher_id"]
    check(f(r["amount"]) == 1650000 and r["voucher_no"], f"lập bút toán khấu trừ {r}")
    check(gl(pk) == "3332:1650000 632:-1650000" and sql(f"select voucher_type||' '||posting_date from vouchers where id = {pk}") == "PK 2026-03-31",
          f"PK ngày 31/03 Nợ 3332 / Có 632 ({gl(pk)})")
    d = excise("2026-03-01", "2026-03-31")["deduction"]
    check(d and d["voucher_id"] == pk and f(d["amount"]) == 1650000 and d["account"] == "632", f"tờ khai hiện bút toán đã lập {d}")
    call("DELETE", f"/vouchers/{pk}", expect=400)
    call("POST", f"/vouchers/{pk}/unpost", expect=400)
    vd = call("GET", f"/vouchers/{pk}")
    e = call("PUT", f"/vouchers/{pk}", {**{k: vd["header"][k] for k in ("voucher_type", "voucher_no", "voucher_date", "posting_date", "partner_id", "partner_name",
                                                                       "partner_address", "contact_person", "description", "currency", "exchange_rate",
                                                                       "bank_account_id", "header_account", "attachments_count")}, "post": True,
                                        "lines": [{"debit_account": "3332", "credit_account": "632", "amount": 1, "description": None, "partner_id": None,
                                                   "job_id": None}]}, expect=400)
    check("TTĐB" in e["message"] and gl(pk) == "3332:1650000 632:-1650000", f"sửa tay bị chặn: {e['message']}")

    # Phát sinh thêm trong tháng 3 → cảnh báo lệch; lập lại thay phiếu cũ: dùng 80 lít (chịu thuế 60) → 2.400.000 × 60/80 = 1.800.000.
    tv("HD", "2026-03-25", kh, [ln(sp, 10, 1650000)], "131")
    e = excise("2026-03-01", "2026-03-31")
    check(f(e["total_deductible"]) == 1800000 and any("Lập lại" in w for w in e["warnings"]), f"lệch bút toán đã lập: {e['warnings']}")
    r2 = call("POST", "/tax/excise/deduction", {"year": 2026, "month": 3, "account": None})
    check(f(r2["amount"]) == 1800000 and r2["voucher_id"] != pk and sql(f"select count(*) from vouchers where id = {pk}") == "0",
          f"lập lại: phiếu mới {r2['voucher_no']} 1.800.000, phiếu cũ đã gỡ")
    check(not excise("2026-03-01", "2026-03-31")["warnings"], "hết cảnh báo sau khi lập lại")
    e4 = excise("2026-04-01", "2026-04-30")
    check(f(e4["total_deductible"]) == 3600000, f"tháng 4 tính lại theo tháng 3 mới: 20 lít trong nước + 30 lít nhập khẩu = 3.600.000 ({e4['total_deductible']})")

    # Tháng 4: lập rồi xoá.
    call("POST", "/tax/excise/deduction", {"year": 2026, "month": 4, "account": "6399"}, expect=400)
    r4 = call("POST", "/tax/excise/deduction", {"year": 2026, "month": 4, "account": "711"})
    check(gl(r4["voucher_id"]) == "3332:3600000 711:-3600000" and excise("2026-04-01", "2026-04-30")["deduction"]["account"] == "711",
          f"tháng 4 ghi Có TK chọn 711: {gl(r4['voucher_id'])}")
    call("DELETE", "/tax/excise/deduction?year=2026&month=4")
    check(sql(f"select count(*) from vouchers where id = {r4['voucher_id']}") == "0" and excise("2026-04-01", "2026-04-30")["deduction"] is None,
          "xoá bút toán tháng 4: phiếu đã gỡ")
    call("DELETE", "/tax/excise/deduction?year=2026&month=4", expect=404)
    s3332 = sql(f"select sum(debit - credit)::bigint from ledger_entries where company_id = {cid} and account like '3332%'")
    check(s3332 == str(-78000000 + 6500000 - 6500000 - 65000000 - 10000000 + 1800000),
          f"sổ cái 3332 = − TTĐB bán − TTĐB nhập khẩu chưa nộp + khấu trừ tháng 3 ({s3332})")

    # Tháng 5: trả lại người bán 20 lít NL không chọn dòng hoá đơn gốc → bớt 20 lít + TTĐB bình quân các lần nhập còn lại (trước đây: bỏ qua).
    tv("HD", "2026-05-20", kh, [ln(sp, 20, 1650000)], "131")
    e5 = excise("2026-05-01", "2026-05-31")["materials"][0]
    tv("TM", "2026-05-02", nn, [ln(nl, 20, 200000, vat=0)], "331")
    e5b = excise("2026-05-01", "2026-05-31")["materials"][0]
    unit = f(e5["remaining_excise"]) / f(e5["remaining_qty"]) if f(e5["remaining_qty"]) else 0
    print("   tháng 5:", {k: e5[k] for k in ("remaining_qty", "remaining_excise", "deductible")}, "→", {k: e5b[k] for k in ("remaining_qty", "remaining_excise", "deductible")})
    check(f(e5b["remaining_qty"]) == f(e5["remaining_qty"]) - 20 and abs(f(e5b["remaining_excise"]) - (f(e5["remaining_excise"]) - 20 * unit)) <= 1
          and f(e5b["deductible"]) == f(e5["deductible"]),
          "trả lại không theo dòng gốc: còn lại bớt 20 lít + TTĐB bình quân (lô còn lại cùng đơn giá TTĐB → số khấu trừ tháng 5 không đổi)")

    # Định mức theo thời kỳ (085): từ 01/06 mỗi chai 0,5 lít (+25% hao hụt) thay 0,4 — tháng 3, 5 không đổi, không cảnh báo lệch bút toán đã lập.
    call("PUT", f"/boms/{sp}", {"reason": "Thử đổi", "lines": [{"material_id": nl, "quantity": 0.5, "loss_rate": 25, "note": None}], "valid_from": "2026-06-01"})
    e = call("PUT", f"/boms/{sp}", {"reason": "Thử đổi", "lines": [{"material_id": nl, "quantity": 0.5, "loss_rate": 25, "note": None}], "valid_from": "2026-05-15"}, expect=400)
    check("sau 01/06/2026" in e["message"], f"không lùi về trước định mức đang dùng ({e['message']})")
    e3 = excise("2026-03-01", "2026-03-31")
    check(f(e3["total_deductible"]) == 1800000 and not e3["warnings"], f"đổi định mức từ 01/06: tháng 3 vẫn 1.800.000, không cảnh báo ({e3['warnings']})")
    check(f(excise("2026-05-01", "2026-05-31")["total_deductible"]) == 1000000, "tháng 5 vẫn theo định mức cũ")
    tv("HD", "2026-06-10", kh, [ln(sp, 10, 1650000)], "131")
    e6 = excise("2026-06-01", "2026-06-30")["materials"][0]
    check(f(e6["used_qty"]) == 6.25 and f(e6["deductible"]) == 625000, f"tháng 6: 10 chai × 0,625 lít = 6,25 lít × 100.000 ({e6['used_qty']}, {e6['deductible']})")
    old = lambda: [v for v in call("GET", f"/boms/{sp}/sets")["versions"] if v["status"] == "active" and v["valid_to"]]
    h = old()
    cur = [x for x in call("GET", f"/boms?productId={sp}")]
    check(len(h) == 1 and h[0]["valid_from"] is None and h[0]["valid_to"].startswith("2026-05-31") and f(next(l for l in call("GET", f"/boms/{sp}/sets")["lines"] if l["version_id"] == h[0]["id"])["quantity"]) == 0.4
          and cur[0]["valid_from"].startswith("2026-06-01"), f"định mức cũ lưu đến 31/05, định mức đang dùng từ 01/06 ({h}, {cur[0]['valid_from']})")
    # Sửa định mức đang dùng (không ngày): giữ ngày bắt đầu 01/06, tháng 5 không đổi.
    call("PUT", f"/boms/{sp}", {"reason": "Thử đổi", "lines": [{"material_id": nl, "quantity": 0.6, "loss_rate": 25, "note": None}]})
    check(call("GET", f"/boms?productId={sp}")[0]["valid_from"].startswith("2026-06-01") and len(old()) == 1
          and f(excise("2026-05-01", "2026-05-31")["total_deductible"]) == 1000000 and f(excise("2026-06-01", "2026-06-30")["materials"][0]["used_qty"]) == 7.5,
          "sửa định mức đang dùng: giữ từ 01/06, tháng 6 theo số mới 7,5 lít, tháng 5 không đổi")

    # Tệp XML 01/TTĐB + phụ lục 01-1/TTĐB tháng 3 (chưa đối chiếu XSD chính thức).
    e = call("GET", "/tax/excise/xml?from=2026-03-01&to=2026-03-31", expect=400)
    check("mã số thuế" in e["message"], f"chưa có mã số thuế: không xuất ({e['message']})")
    sql(f"update companies set tax_code = '0101092092' where id = {cid}")
    call("GET", "/tax/excise/xml?from=2026-03-01&to=2026-04-30", expect=400)
    import xml.etree.ElementTree as ET
    req = urllib.request.Request(B + "/tax/excise/xml?from=2026-03-01&to=2026-03-31", headers=H)
    with urllib.request.urlopen(req) as r:
        disp, body = r.headers.get("Content-Disposition", ""), r.read()
    ns = {"t": "http://kekhaithue.gdt.gov.vn/TKhaiThue"}
    root = ET.fromstring(body)
    e3 = excise("2026-03-01", "2026-03-31")
    rows = root.findall(".//t:ChiTietHHDVu", ns)
    tot = root.find(".//t:CTieuTKhaiChinh/t:tongCong", ns)
    mats = root.findall(".//t:ChiTietNLieu", ns)
    print("   XML:", disp, len(rows), "dòng,", len(mats), "nguyên liệu, phải nộp", tot.find("t:ct9", ns).text)
    check("01TTDB-0101092092-T03-2026.xml" in disp and root.find(".//t:mst", ns).text == "0101092092" and root.find(".//t:kyKKhai", ns).text == "03/2026"
          and len(rows) == len(e3["items"]) and int(tot.find("t:ct9", ns).text) == round(f(e3["total_payable"]))
          and int(tot.find("t:ct8", ns).text) == round(f(e3["total_deductible"])) and len(mats) == 1 and mats[0].find("t:ct2", ns).text == "Con thuc pham",
          "XML 01/TTĐB tháng 3: đầu hồ sơ, dòng hàng, tổng phải nộp / khấu trừ khớp màn hình, phụ lục nguyên liệu")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
