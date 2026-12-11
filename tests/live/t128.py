import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: công ty liên kết theo phương pháp vốn chủ sở hữu (095) — M góp 300 tr (TK 222) vào L (30%); L lãi 100 tr năm 2026 → BCTC tổng hợp
# của riêng M có loại trừ: B01 đầu tư liên kết 252 +30 tr, LNST +30 tr, cân; B02 chỉ tiêu 24 = 30 tr; chọn cả L → cảnh báo.
# Thêm: M bán cho L 50 hàng giá 1 tr (giá vốn 600 nghìn), L còn tồn cả → lãi chưa thực hiện 20 tr, phần M 30% = 6 tr trừ khỏi 252 / LNST / chỉ tiêu 24.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state128.json")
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
    ok = code == expect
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


COLS = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán", "Chứng từ nhập",
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo", "Loại tiền", "Tỷ giá"]




def company(code, name, tax):
    return call("POST", "/companies", {"code": code, "name": name, "tax_code": tax, "address": None, "phone": None, "email": None, "director": None,
                                       "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]


def pk(date, debit, credit, amount, desc, partner=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": partner, "job_id": None}]})["id"]


def ln(item, qty, price):
    return {"item_id": item, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": 10, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": None, "source_opening_id": None}


def tv(t, date, partner, lines, header):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Mua ban", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None, "salesperson_id": None}


if step == "run":
    m = company("T128M", "Cong ty dau tu M", "0101000031"); st["cids"] = [m]; save()
    l = company("T128L", "Cong ty lien ket L", "0101000032"); st["cids"] = [m, l]; save()
    H["X-Company-Id"] = str(m)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Mã số thuế"], [["CTL", "Cong ty lien ket L", "x", "0101000032"]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000_000_000, ""], ["4111", "", 1_000_000_000]]))
    ctl = int(sql(f"select id from partners where company_id = {m} and code = 'CTL'"))
    pk("2026-02-01", "222", "1111", 300_000_000, "Gop von lien ket L", ctl)
    H["X-Company-Id"] = str(l)
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 1_000_000_000, ""], ["4111", "", 1_000_000_000]]))
    pk("2026-06-01", "1111", "711", 100_000_000, "Thu nhap khac")
    H.pop("X-Company-Id", None)
    call("POST", "/consolidation-links", {"parent_company_id": m, "subsidiary_company_id": l, "ownership_percent": 30, "acquisition_date": "2026-01-01",
                                          "investment_cost": None, "equity_at_acquisition": None, "goodwill_years": 10, "method": "equity"})
    call("POST", "/consolidation-links", {"parent_company_id": m, "subsidiary_company_id": l, "ownership_percent": 30, "acquisition_date": "2026-01-01",
                                          "goodwill_years": 10, "method": "xyz"}, expect=400)

    def rep(code, ids):
        r = call("GET", f"/reports/financial-combined?code={code}&from=2026-01-01&to=2026-12-31&companies={ids}&eliminate=true")
        return r, {x["code"]: x for x in r["lines"] if x["code"]}

    r1, B1 = rep("B01", m)
    print("   B01 loại trừ:", {c: x["elimination"] for c, x in B1.items() if x["elimination"]})
    check(B1["252"]["consolidated"] == 330e6 and B1["421b"]["elimination"] == 30e6 and B1["270"]["consolidated"] == B1["440"]["consolidated"],
          "B01: đầu tư liên kết 300 tr + 30% × 100 tr = 330 tr, LNST +30 tr, cân")
    check(any("phương pháp vốn chủ sở hữu" in n for n in r1["elimination_notes"]), "ghi chú công ty liên kết")
    r2, B2 = rep("B02", m)
    check(B2["24"]["consolidated"] == 30e6 and B2["60"]["consolidated"] == 30e6, f"B02: chỉ tiêu 24 = 30 tr, LNST hợp nhất 30 tr ({B2['60']['consolidated']:,.0f})")
    r3, _ = rep("B01", f"{m},{l}")
    check(any("công ty liên kết" in w and "bỏ chọn" in w for w in r3["warnings"]), "chọn cả công ty liên kết: cảnh báo")

    # Lãi chưa thực hiện với công ty liên kết: M mua 100 hàng 600 nghìn, bán L 50 giá 1 tr (lãi 40%); L còn tồn 50.
    items = [["HANG", "Hang hoa", "Cái", "Hàng hoá", 10]]
    H["X-Company-Id"] = str(m)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Mã số thuế"], [["NCC9", "NCC ngoai", "x", "0109999991"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], items))
    im = int(sql(f"select id from items where company_id = {m} and code = 'HANG'"))
    call("POST", "/trade-vouchers", tv("MH", "2026-02-01", int(sql(f"select id from partners where company_id = {m} and code = 'NCC9'")), [ln(im, 100, 600_000)], "331"))
    call("POST", "/trade-vouchers", tv("HD", "2026-03-10", ctl, [ln(im, 50, 1_000_000)], "131"))
    H["X-Company-Id"] = str(l)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Mã số thuế"], [["NCCM", "Cong ty dau tu M", "x", "0101000031"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], items))
    il = int(sql(f"select id from items where company_id = {l} and code = 'HANG'"))
    call("POST", "/trade-vouchers", tv("MH", "2026-03-12", int(sql(f"select id from partners where company_id = {l} and code = 'NCCM'")), [ln(il, 50, 1_000_000)], "331"))
    H.pop("X-Company-Id", None)
    r1, B1 = rep("B01", m)
    print("   B01 loại trừ:", {c: x["elimination"] for c, x in B1.items() if x["elimination"]})
    check(B1["252"]["consolidated"] == 324e6 and B1["262"]["elimination"] == 1.2e6 and B1["421b"]["elimination"] == 25.2e6
          and B1["270"]["consolidated"] == B1["440"]["consolidated"],
          "B01: lãi chưa thực hiện 20 tr với công ty liên kết — phần M 6 tr trừ khỏi đầu tư (330 → 324 tr), thuế hoãn lại 6 × 20 % = 1,2 tr, LNST +25,2 tr, cân")
    check(any("lãi chưa thực hiện 20.000.000" in n for n in r1["elimination_notes"]), "ghi chú lãi chưa thực hiện với công ty liên kết")
    r2, B2 = rep("B02", m)
    check(B2["24"]["consolidated"] == 24e6 and B2["52"]["elimination"] == -1.2e6 and B2["60"]["consolidated"] == 20e6 + 24e6 + 1.2e6,
          f"B02: chỉ tiêu 24 = 30 − 6 = 24 tr; thuế hoãn lại −1,2 tr; LNST hợp nhất = 20 + 24 + 1,2 tr ({B2['60']['consolidated']:,.0f})")

    # Chiều ngược + TSCĐ: L (thuế suất 15 %) mua 10 HANG2 × 500 nghìn bán M × 800 nghìn (M còn giữ, lãi 3 tr); M mua MAY 3 tr bán L 5 tr, L ghi TSCĐ 2112
    # (lãi 2 tr, chưa lập thẻ → chưa khấu hao). Phần M: xuôi 6 + 0,6 tr (thuế hoãn lại 1,2 + 0,12 tr); ngược 0,9 tr × (1 − 15 %) = 0,765 tr.
    items2 = [["HANG2", "Hang hoa 2", "Cái", "Hàng hoá", 10], ["MAY", "May mooc", "Cái", "Hàng hoá", 10]]
    H["X-Company-Id"] = str(m)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Mã số thuế"], [["NCCL", "Cong ty lien ket L", "x", "0101000032"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], items2))
    mi = {c: int(sql(f"select id from items where company_id = {m} and code = '{c}'")) for c in ("HANG2", "MAY")}
    ncc9 = int(sql(f"select id from partners where company_id = {m} and code = 'NCC9'"))
    call("POST", "/trade-vouchers", tv("MH", "2026-04-01", ncc9, [ln(mi["MAY"], 1, 3_000_000)], "331"))
    call("POST", "/trade-vouchers", tv("HD", "2026-04-10", ctl, [ln(mi["MAY"], 1, 5_000_000)], "131"))
    H["X-Company-Id"] = str(l)
    call("PUT", "/system/settings", {"cit_rate": 15})
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Mã số thuế"],
                         [["KHM", "Cong ty dau tu M", "x", "", "0101000031"], ["NCCX", "NCC ngoai X", "", "x", "0109999992"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], items2))
    li = {c: int(sql(f"select id from items where company_id = {l} and code = '{c}'")) for c in ("HANG2", "MAY")}
    pl = {c: int(sql(f"select id from partners where company_id = {l} and code = '{c}'")) for c in ("KHM", "NCCX", "NCCM")}
    call("POST", "/trade-vouchers", tv("MH", "2026-04-12", pl["NCCM"], [dict(ln(li["MAY"], 1, 5_000_000), account="2112")], "331"))
    call("POST", "/trade-vouchers", tv("MH", "2026-05-01", pl["NCCX"], [ln(li["HANG2"], 10, 500_000)], "331"))
    call("POST", "/trade-vouchers", tv("HD", "2026-05-10", pl["KHM"], [ln(li["HANG2"], 10, 800_000)], "131"))
    H["X-Company-Id"] = str(m)
    call("POST", "/trade-vouchers", tv("MH", "2026-05-12", int(sql(f"select id from partners where company_id = {m} and code = 'NCCL'")),
                                       [ln(mi["HANG2"], 10, 800_000)], "331"))
    H.pop("X-Company-Id", None)
    r1, B1 = rep("B01", m)
    print("   B01 loại trừ:", {c: x["elimination"] for c, x in B1.items() if x["elimination"]})
    print("  ", r1["elimination_notes"])
    check(B1["252"]["consolidated"] == 323_535_000 and B1["262"]["elimination"] == 1_320_000 and B1["421b"]["elimination"] == 24_855_000
          and B1["270"]["consolidated"] == B1["440"]["consolidated"],
          "B01: đầu tư 300 + 30,9 − (6 + 0,6 + 0,765) = 323,535 tr; thuế hoãn lại 1,32 tr (chỉ chiều xuôi); LNST +24,855 tr; cân")
    check(any("tài sản thuế TNDN hoãn lại 1.320.000" in n and "sau thuế TNDN của T128L" in n for n in r1["elimination_notes"]),
          "ghi chú: hai chiều, chiều L bán tính sau thuế, thuế hoãn lại")
    r2, B2 = rep("B02", m)
    check(B2["24"]["consolidated"] == 23_535_000 and B2["52"]["elimination"] == -1_320_000 and B2["60"]["consolidated"] == 22e6 + 23_535_000 + 1_320_000,
          f"B02: chỉ tiêu 24 = 30,9 − 7,365 = 23,535 tr; thuế hoãn lại −1,32 tr; LNST = 22 + 23,535 + 1,32 tr ({B2['60']['consolidated']:,.0f})")
    print("XONG")

elif step == "clean":
    for cid in st.get("cids", []):
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from consolidation_links"))
    if os.path.exists(SP):
        os.remove(SP)
