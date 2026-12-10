import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: dự báo dòng tiền ước tính thuế khâu nhập khẩu (NK, TTĐB, GTGT hàng NK) phải nộp khi hàng về của đơn mua đang mở từ nhà cung cấp
# nước ngoài — thuế suất theo lần nhập khẩu gần nhất của mặt hàng; mặt hàng chưa nhập khẩu lần nào → cảnh báo; đơn mua trong nước không ước tính.
# (Phần trợ giúp chép từ t075.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state114.json")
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


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def ln(item, qty, price, vat=10, **kw):
    d = {"item_id": item, "warehouse_id": None, "quantity": qty, "unit_price": price, "vat_rate": vat}
    d.update(kw)
    return d


def mh(lines, post=True, **kw):
    b = {"voucher_type": "MH", "voucher_date": "2026-03-05", "partner_id": P["NCCNN"], "currency": "USD", "exchange_rate": 25_400, "post": post,
         "is_import": True, "customs_no": "105123456789", "customs_date": "2026-03-04", "customs_rate": 25_500, "lines": lines}
    b.update(kw)
    return b


def po(partner, lines, cur="USD", rate=25_000, delivery="2026-05-10", date="2026-03-20"):
    return call("POST", "/orders", {"kind": "PO", "order_no": None, "order_date": date, "delivery_date": delivery, "partner_id": partner, "description": None,
                                    "status": "open", "lines": [{"item_id": i, "description": None, "quantity": q, "unit_price": p, "discount_rate": None,
                                                                 "discount_amount": None, "vat_rate": v} for i, q, p, v in lines],
                                    "currency": cur, "exchange_rate": rate, "valid_until": None, "salesperson_id": None, "source_order_id": None})


def fc(**kw):
    q = "&".join(f"{k}={str(v).lower() if isinstance(v, bool) else v}" for k, v in {"unit": "month", "count": 3, "date": "2026-04-01", **kw}.items())
    return call("GET", "/reports/cash-forecast?" + q)


def imp_items(f):
    return [i for i in f["items"] if i["kind"] == "taxe" and i["doc"].startswith("Thuế khâu nhập khẩu")]


if step == "run":
    cid = call("POST", "/companies", {"code": "T114", "name": "Don vi thu du bao thue nhap khau", "tax_code": "0101234568", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["NCCNN", "Bordeaux Wine Co", "", "x"], ["NCC02", "Cong ty trong nuoc", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"],
                      [["RUOU", "Ruou vang", "Chai", "Hàng hoá", 10], ["MAY", "May dong chai", "Cái", "Hàng hoá", 10], ["NUT", "Nut chai moi", "Cái", "Hàng hoá", 10]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 200_000_000, ""], ["4111", "", 200_000_000]]))
    P = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}

    # Chưa có hoá đơn nhập khẩu: đơn mua NCC nước ngoài chưa ước tính.
    p1 = po(P["NCCNN"], [(I["RUOU"], 200, 10, 0), (I["MAY"], 1, 500, 0), (I["NUT"], 5, 100, 0)])
    check(imp_items(fc()) == [], "chưa từng nhập khẩu từ NCC: không ước tính")

    # Lần nhập khẩu 05/03: rượu NK 20%, TTĐB 65%, GTGT 10%; máy trị giá ghi tay, không thuế NK.
    call("POST", "/trade-vouchers", mh([ln(I["RUOU"], 100, 10, import_rate=20, excise_rate=65), ln(I["MAY"], 2, 500, customs_value=26_000_000)]))
    po(P["NCC02"], [(I["RUOU"], 50, 300_000, 10)], cur="VND", rate=1)   # đơn mua trong nước: không ước tính

    # Đơn mua 200 chai × 10 USD + 1 máy × 500 USD, tỷ giá 25.000, giao 10/05:
    #  rượu trị giá 50 tr → NK 10 tr, TTĐB (50 + 10) × 65% = 39 tr, GTGT 9,9 tr; máy 12,5 tr → GTGT 1,25 tr. Nút chai chưa nhập khẩu lần nào → cảnh báo.
    f = fc()
    it = imp_items(f)
    print("   ", it, [w for w in f["warnings"] if "nhập khẩu" in w])
    check(len(it) == 1 and it[0]["amount"] == 60_150_000 and it[0]["date"].startswith("2026-05-10")
          and it[0]["doc"].endswith("(ước tính theo lần nhập khẩu trước): NK 10.000.000, TTĐB 39.000.000, GTGT hàng NK 11.150.000"),
          "đơn mua NCC nước ngoài: thuế khâu nhập khẩu ước tính 60,15 tr ngày hàng về 10/05")
    check(any("1 mặt hàng chưa nhập khẩu lần nào" in w for w in f["warnings"]), "mặt hàng chưa nhập khẩu lần nào: cảnh báo")
    may = next(x for x in f["periods"] if x["label"] == "T05/2026")
    check(may["tax_est_out"] >= 60_150_000, f"vào cột thuế ước tính tháng 05 ({may['tax_est_out']})")
    check(imp_items(fc(includeTaxEstimates=False)) == [] and imp_items(fc(includeOrders=False)) == [], "tắt thuế ước tính / đơn hàng: không ước tính")
    check(imp_items(fc(date="2026-05-20", includeOverdue=False)) == [] and len(imp_items(fc(date="2026-05-20"))) == 1, "hàng về đã qua ngày: chỉ vào khi tính khoản quá hạn")

    # GTGT hàng nhập khẩu nộp khi hàng về (10/05) là thuế đầu vào tháng 05 → GTGT tháng 05 ước tính trừ 11.150.000.
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-03-28", "description": "Doanh thu T3", "currency": "VND", "exchange_rate": 1, "post": True,
                               "lines": [{"debit_account": "1111", "credit_account": "5111", "amount": 300_000_000},
                                         {"debit_account": "1111", "credit_account": "33311", "amount": 30_000_000}]})
    vat5 = lambda f: next(((i["amount"], i["doc"]) for i in f["items"] if i["kind"] == "taxe" and i["doc"].startswith("Thuế GTGT tháng 05/2026")), None)
    with_po, without = vat5(fc()), vat5(fc(includeOrders=False))
    print("   GTGT tháng 05:", without, "→", with_po)
    check(without and with_po and with_po[0] == without[0] - 11_150_000 and "trừ GTGT hàng nhập khẩu dự kiến khấu trừ 11.150.000" in with_po[1],
          "GTGT tháng 05 ước tính trừ GTGT hàng nhập khẩu dự kiến khấu trừ 11.150.000")

    # Lần nhập khẩu mới hơn đổi thuế suất rượu (NK 15%) → ước tính theo lần gần nhất.
    call("POST", "/trade-vouchers", mh([ln(I["RUOU"], 10, 10, import_rate=15, excise_rate=65)], voucher_date="2026-03-15", customs_date="2026-03-14", customs_no="105123456790"))
    it = imp_items(fc())
    check(it[0]["amount"] == 7_500_000 + 37_375_000 + 9_487_500 + 1_250_000, f"theo lần nhập khẩu gần nhất: NK 15% ({it[0]['doc']})")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
