# Thử live (176): phiếu xuất kho điện tử — chứng từ quản lý như hoá đơn (khoản 7 Điều 8 NĐ 254/2026/NĐ-CP), mẫu số 6 (Phụ lục I TT 91/2026/TT-BTC):
# chữ N = phiếu xuất kho kiêm vận chuyển nội bộ (03/XKNB), chữ B = phiếu xuất kho hàng gửi bán đại lý (04/HGĐL); XML QĐ 1233/QĐ-CT mục d / e (2.1.1).
# Lập từ phiếu chuyển kho (CK) đã ghi sổ; kho nhận TK 157 → gửi bán đại lý. Thay thế được, điều chỉnh không; nhà cung cấp chưa hỗ trợ → chặn.
# Chạy: python -I tests/live/t221.py run | ui | clean.
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state221.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, raw=False):
    headers = dict(H)
    data = None
    if body is not None:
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
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
    if code >= 400:
        return {"error": txt}
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def ln(item, qty, price=None, wh=None, to=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": to, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10 if price else None, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def voucher(t, date, partner, lines, header=None, post=True):
    return call("POST", "/trade-vouchers", {
        "voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
        "partner_address": None, "contact_person": None, "description": f"Thu 221 {t} {date}", "header_account": header, "invoice_series": None,
        "invoice_no": None, "invoice_date": date if t == "MH" else None, "due_date": None, "order_id": None, "attachments_count": 0, "post": post,
        "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "lines": lines})["id"]


def ser(s, tpl="6", default=False, connection=None, expect=200, provider_template=None):
    return call("POST", "/einvoice/series", {"template_code": tpl, "serial": s, "name": None, "is_default": default, "is_active": True, "note": None,
                                             "connection_id": connection, "provider_template": provider_template, "provider_invoice_type": None}, expect)


def internal(**k):
    t = {"order_ref": "LDD 01/12: dieu hang ve kho chi nhanh", "contract_no": None, "contract_date": None, "transport_contract": None,
         "shipper": "Nguyen Thu Kho", "carrier": "Tran Lai Xe", "vehicle": "29C-123.45", "from_address": "Kho chinh, 1 Duong Thu, Ha Noi",
         "receiver_name": "Chi nhanh Ha Nam", "receiver_tax_code": None, "to_address": "Kho Ha Nam, 5 Duong Moi", "receiver_contact": "Le Nhan",
         "show_price": False}
    t.update(k)
    return t


def agency(**k):
    t = {"order_ref": None, "contract_no": "HDDL 05/2026", "contract_date": "2026-01-05", "transport_contract": "VC-09", "shipper": "Nguyen Thu Kho",
         "carrier": "Tran Lai Xe", "vehicle": "29C-123.45", "from_address": "Kho chinh, 1 Duong Thu, Ha Noi", "receiver_name": "Dai ly Ban Le",
         "receiver_tax_code": "0102223334", "to_address": "Kho dai ly, 9 Duong Ban", "receiver_contact": None, "show_price": True}
    t.update(k)
    return t


def prepare(v, t, series_id=None, expect=200):
    r = call("POST", "/einvoices/stock/prepare", {"voucher_id": v, "series_id": series_id, "transport": t}, expect)
    return r.get("id") if expect == 200 else r.get("error", "")


def row(v):
    return next(x for x in call("GET", "/einvoices/stock?from=2026-01-01&to=2026-12-31") if x["voucher_id"] == v)


def status(eid):
    return sql(f"select status from einvoices where id = {eid}")


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T221", "name": "Don vi thu phieu xuat kho dien tu", "tax_code": "0101112221", "address": "1 Duong Thu, Ha Noi",
                                      "phone": None, "email": None, "director": "Nguyen Van A", "chief_accountant": None, "cashier": None,
                                      "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    sql(f"insert into partners(company_id, code, name, tax_code, address, is_supplier, is_customer) values "
        f"({cid}, 'NCC01', 'Cong ty Cung Cap', '0300000009', '7 Duong Cung', true, false), "
        f"({cid}, 'DL01', 'Dai ly Ban Le', '0102223334', '9 Duong Ban', false, true)")
    ncc = int(sql(f"select id from partners where company_id = {cid} and code = 'NCC01'"))
    dl = int(sql(f"select id from partners where company_id = {cid} and code = 'DL01'"))
    item = call("POST", "/items", {"code": "XM221", "name": "Xi mang PCB40", "unit": "Bao", "item_type": "goods", "group_id": None, "inventory_account": None,
                                   "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0,
                                   "purchase_price": 0, "min_stock": 0, "cost_method": "average", "barcode": None, "note": None, "is_active": True})["id"]
    sql(f"update companies set cost_by_warehouse = true where id = {cid}")
    k1 = int(sql(f"select id from warehouses where company_id = {cid} and code = 'KHO1'"))

    def wh(code, name, address, keeper, account=None, partner=None):
        return call("POST", "/warehouses", {"code": code, "name": name, "address": address, "keeper": keeper, "inventory_account": account,
                                            "partner_id": partner, "require_bin": False, "is_subcontract": False, "is_active": True})["id"]
    k2 = wh("KHO2", "Kho chi nhanh Ha Nam", "Kho Ha Nam, 5 Duong Moi", "Le Nhan")
    kd = wh("KDL", "Kho hang gui dai ly", "Kho dai ly, 9 Duong Ban", None, "157", dl)
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    voucher("MH", "2026-12-01", ncc, [ln(item, 100, 50_000, wh=k1)], header="331")
    ck1 = voucher("CK", "2026-12-05", None, [ln(item, 10, wh=k1, to=k2)])
    ck2 = voucher("CK", "2026-12-06", None, [ln(item, 5, wh=k1, to=kd)])
    ck3 = voucher("CK", "2026-12-07", None, [ln(item, 2, wh=k1, to=k2)], post=False)
    st.update({"ck1": ck1, "ck2": ck2}); save()

    # 1) Danh sách: phiếu chuyển kho trong kỳ, loại phiếu theo kho nhận.
    r1, r2 = row(ck1), row(ck2)
    check(r1["status"] == "none" and not r1["agency"] and r2["agency"] and float(r1["total_cost"]) == 500_000, "danh sách CK: CK1 nội bộ, CK2 gửi đại lý, giá vốn 500.000")

    # 2) Chưa khai ký hiệu mẫu 6 → báo; khai ký hiệu: N / B chỉ cho mẫu 6, mẫu 6 không làm mặc định.
    e = prepare(ck1, internal(), expect=400)
    check("mẫu số 6" in e, "chưa có ký hiệu mẫu 6 → hướng dẫn khai")
    ser("K26NAA", tpl="1", expect=400)
    ser("K26TAA", tpl="6", expect=400)
    ser("K26NAB", default=True, expect=400)
    sn = ser("K26NAA")["id"]
    sb = ser("K26BAA")["id"]
    st.update({"sn": sn, "sb": sb}); save()

    # 3) Thông tin điền sẵn từ danh mục kho / đại lý.
    d1 = call("GET", f"/einvoices/stock/defaults?voucherId={ck1}")
    check(d1["form"] == "03/XKNB" and [s["code"] for s in d1["series"]] == ["6K26NAA"] and d1["transport"]["to_address"] == "Kho Ha Nam, 5 Duong Moi"
          and d1["transport"]["receiver_contact"] == "Le Nhan", "mặc định CK1: 03/XKNB, ký hiệu N, địa chỉ / thủ kho kho nhận")
    d2 = call("GET", f"/einvoices/stock/defaults?voucherId={ck2}")
    check(d2["form"] == "04/HGĐL" and d2["agency"] and d2["transport"]["receiver_name"] == "Dai ly Ban Le" and d2["transport"]["receiver_tax_code"] == "0102223334"
          and [s["code"] for s in d2["series"]] == ["6K26BAA"], "mặc định CK2: 04/HGĐL, đại lý + MST từ đối tượng của kho 157")
    if step == "ui":
        e1 = prepare(ck1, internal())
        call("POST", f"/einvoices/{e1}/issue", {"issue_date": "2026-12-05"})
        prepare(ck2, agency())
        print("cid", cid)
        sys.exit(0)

    # 4) Kiểm tra nội dung theo mẫu: thiếu lệnh điều động / phương tiện; ký hiệu sai loại; CK chưa ghi sổ.
    e = prepare(ck1, internal(order_ref=None, vehicle=""), expect=400)
    check("lệnh điều động" in e and "phương tiện" in e, "03/XKNB thiếu lệnh điều động + phương tiện → lỗi gom một lần")
    e = prepare(ck1, internal(), series_id=sb, expect=400)
    check("B" in e or "gửi bán" in e, "CK nội bộ dùng ký hiệu chữ B → lỗi")
    prepare(ck3, internal(), expect=400)
    e = prepare(ck2, agency(contract_no=None, receiver_tax_code=None), expect=400)
    check("hợp đồng kinh tế" in e and "mã số thuế" in e, "04/HGĐL thiếu hợp đồng kinh tế + MST đại lý → lỗi")

    # 5) Lập + phát hành 03/XKNB.
    e1 = prepare(ck1, internal())
    x = call("GET", f"/einvoices/{e1}/xml", raw=True).decode("utf-8")
    check("<KHMSHDon>6</KHMSHDon>" in x and "<LDDNBo>" in x and "<DGia>" not in x and "<TToan>" not in x and "<PBan>2.1.1</PBan>" in x,
          "XML nháp 03/XKNB: mẫu 6, lệnh điều động, không giá (không chọn), không TToan")
    r = call("POST", f"/einvoices/{e1}/issue", {"issue_date": "2026-12-05"})
    check(r["invoice_no"] == 1 and status(e1) in ("issued", "accepted"), f"phát hành 03/XKNB số 1 ({status(e1)})")
    check(sql(f"select coalesce(invoice_no, '') from vouchers where id = {ck1}") == "", "không ghi số hoá đơn vào phiếu chuyển kho")
    pdf = call("GET", f"/einvoices/{e1}/pdf", raw=True)
    check(pdf[:4] == b"%PDF", "PDF phiếu xuất kho")
    call("POST", "/einvoices/stock/prepare", {"voucher_id": ck1, "series_id": None, "transport": internal()}, 409)
    m = call("POST", f"/trade-vouchers/{ck1}/unpost", None, 409)
    check("phiếu xuất kho điện tử 6K26NAA số 1" in m["error"] and "phiếu thay thế" in m["error"], "phiếu chuyển kho đã phát hành phiếu xuất kho → khoá bỏ ghi sổ / sửa")

    # 6) 04/HGĐL: đơn giá / thành tiền theo giá vốn.
    e2 = prepare(ck2, agency())
    x = call("GET", f"/einvoices/{e2}/xml", raw=True).decode("utf-8")
    check("<HDKTSo>HDDL 05/2026</HDKTSo>" in x and "<HDKTNgay>2026-01-05</HDKTNgay>" in x and "<DGia>50000</DGia>" in x and "<ThTien>250000</ThTien>" in x
          and "<MST>0102223334</MST>" in x, "XML 04/HGĐL: hợp đồng kinh tế, MST đại lý, đơn giá 50.000, thành tiền 250.000")
    r = call("POST", f"/einvoices/{e2}/issue", {"issue_date": "2026-12-06"})
    check(r["invoice_no"] == 1, "phát hành 04/HGĐL số 1 (dãy riêng của ký hiệu B)")

    # 7) Điều chỉnh không hỗ trợ; thay thế được.
    call("POST", "/einvoices/adjust", {"voucher_id": ck1, "related_id": e1}, (400, 409))
    rp = call("POST", f"/einvoices/{e1}/replace", {"reason": 13})["id"]
    check(row(ck1)["pending_replace_id"] == rp, "đang thay thế: danh sách trỏ bản thay thế")
    rp2 = prepare(ck1, internal(vehicle="29C-999.99", show_price=True))
    check(rp2 == rp, "sửa thông tin vận chuyển trên bản thay thế")
    x = call("GET", f"/einvoices/{rp}/xml", raw=True).decode("utf-8")
    check("<TTHDLQuan>" in x and "<TCHDon>1</TCHDon>" in x and "<PTVChuyen>29C-999.99</PTVChuyen>" in x and "<DGia>" in x,
          "XML thay thế: TTHDLQuan TCHDon 1, phương tiện mới, có đơn giá")
    r = call("POST", f"/einvoices/{rp}/issue", {"issue_date": "2026-12-08"})
    check(r["invoice_no"] == 2 and status(e1) == "replaced", "phát hành thay thế số 2, phiếu cũ bị thay thế")
    check(row(ck1)["id"] == rp and row(ck1)["vehicle"] == "29C-999.99", "danh sách hiện phiếu thay thế")

    # 8) Nhà cung cấp chưa hỗ trợ phiếu xuất kho (Viettel) → chặn phát hành.
    vc = call("POST", "/einvoice/connections", {"name": "Viettel thu", "provider": "viettel", "environment": "test",
                                                 "api_url": "http://127.0.0.1:9444/services/einvoiceapplication/api/", "username": "0101112221-509",
                                                 "secret_env": "EINV_T217_PW", "supplier_tax_code": None, "timeout_seconds": 15, "is_default": False,
                                                 "is_active": True, "note": None})["id"]
    sv = ser("K26NVT", connection=vc, provider_template="6/001")["id"]
    ck4 = voucher("CK", "2026-12-09", None, [ln(item, 1, wh=k1, to=k2)])
    e4 = prepare(ck4, internal(), series_id=sv)
    m = call("POST", f"/einvoices/{e4}/issue", {"issue_date": "2026-12-09"}, 409)
    check(status(e4) == "draft", "Viettel: chặn, bản nháp giữ nguyên")
    call("POST", f"/einvoices/{e4}/cancel", {"reason": "Bo ban nhap"})

    # 9) Hoá đơn bán hàng không dùng được ký hiệu mẫu 6; danh sách hoá đơn bán không có phiếu chuyển kho.
    check(all(not x.get("voucher_no", "").startswith("CK") for x in call("GET", "/einvoices?from=2026-01-01&to=2026-12-31")),
          "danh sách hoá đơn điện tử bán hàng không lẫn phiếu chuyển kho")
    print("cid", cid)
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from einvoices where company_id = {cid}; delete from einvoice_series where company_id = {cid}; "
                  f"delete from einvoice_connections where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)
