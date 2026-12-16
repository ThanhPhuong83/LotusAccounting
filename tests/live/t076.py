import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state076.json")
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


def hd(lines, date="2026-03-05", typ="HD", **kw):
    b = {"voucher_type": typ, "voucher_date": date, "partner_id": P["KH01"], "post": True, "lines": lines}
    b.update(kw)
    return call("POST", "/trade-vouchers", b)["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T076", "name": "Don vi thu thue TTDB", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    wh = sql(f"select code from warehouses where company_id = {cid} order by code limit 1")
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["KH01", "Dai ly bia", "x"], ["KHNN", "Foreign buyer", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT", "Thuế suất TTĐB"],
                      [["BIA", "Bia lon (thung)", "Thùng", "Thành phẩm", 10, 65], ["GAO", "Gao", "Kg", "Hàng hoá", 5, ""]]))
    imp("item-openings", xlsx(["Mã hàng", "Mã kho", "Số lượng", "Giá trị"], [["BIA", wh, 100, 50_000_000], ["GAO", wh, 1000, 10_000_000]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["155", 50_000_000, ""], ["1561", 10_000_000, ""], ["4111", "", 60_000_000]]))
    P = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}
    items = {x["code"]: x for x in call("GET", "/items")}
    check(float(items["BIA"]["excise_rate"]) == 65 and items["GAO"]["excise_rate"] is None, "danh mục: BIA TTĐB 65% (nhập Excel), GAO không chịu")

    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_date": "2026-03-05", "partner_id": P["KH01"], "post": False,
                                     "lines": [ln(I["BIA"], 1, 1_000, excise_rate=1200)]}, expect=400)
    h1 = hd([ln(I["BIA"], 10, 1_650_000)])
    gl = dict(x.split("|") for x in sql(f"select account||'|'||(sum(credit) - sum(debit))::bigint from ledger_entries where voucher_id = {h1} and account not like '15%' and account not like '632%' group by account").splitlines())
    check(gl == {"131": "-18150000", "5112": "10000000", "3332": "6500000", "33311": "1650000"}, f"HĐ bia: doanh thu 10 tr + TTĐB 6,5 tr + GTGT 1,65 tr ({gl})")
    h2 = hd([ln(I["GAO"], 100, 2, vat=0, export_rate=2), ln(I["BIA"], 5, 50, vat=0)], date="2026-03-08", partner_id=P["KHNN"], currency="USD", exchange_rate=25_400)
    tl2 = sql(f"select string_agg(coalesce(excise_rate::text, '-')||'/'||excise_tax::bigint||'/'||coalesce(export_rate::text, '-')||'/'||export_tax::bigint, ' ' order by line_no) from trade_lines where voucher_id = {h2}")
    check(tl2 == "-/0/2.00/101600 -/0/-/0", f"xuất khẩu: gạo thuế XK 2% = 101.600, bia GTGT 0% không chịu TTĐB ({tl2})")
    check(sql(f"select (sum(credit) - sum(debit))::bigint from ledger_entries where voucher_id = {h2} and account = '3333'") == "101600"
          and sql(f"select (sum(debit_fc) - sum(credit_fc))::numeric(12,2) from ledger_entries where voucher_id = {h2} and account = '131'") == "450.00",
          "xuất khẩu: Có 3333 101.600, công nợ 131 đủ 450 USD")
    h3 = hd([ln(I["BIA"], 1, 1_650_000, excise_tax=649_999)], date="2026-03-10")
    h4 = hd([ln(I["BIA"], 1, 1_000_000, excise_rate=0)], date="2026-03-11")
    check(sql(f"select excise_rate::int||'/'||excise_tax::bigint from trade_lines where voucher_id = {h4}") == "0/0", "ghi TS TTĐB 0 → không chịu (lưu 0)")
    src = int(sql(f"select id from trade_lines where voucher_id = {h1}"))
    t1 = hd([ln(I["BIA"], 2, 1_650_000, source_line_id=src)], date="2026-03-15", typ="TL")
    gl = dict(x.split("|") for x in sql(f"select account||'|'||(sum(debit) - sum(credit))::bigint from ledger_entries where voucher_id = {t1} and account in ('5212', '3332', '33311', '131') group by account").splitlines())
    check(gl == {"5212": "2000000", "3332": "1300000", "33311": "330000", "131": "-3630000"}, f"hàng bán bị trả lại: giảm doanh thu 2 tr + giảm TTĐB 1,3 tr ({gl})")

    # Sửa HĐ 4: bỏ TS 0 (trống = theo mặt hàng 65%) → TTĐB tự tính lại; HĐ 1 có hàng trả lại tham chiếu thì không sửa được.
    call("PUT", f"/trade-vouchers/{h1}", {"voucher_type": "HD", "voucher_date": "2026-03-05", "partner_id": P["KH01"], "post": True, "lines": [ln(I["BIA"], 12, 1_650_000)]}, expect=400)
    call("PUT", f"/trade-vouchers/{h4}", {"voucher_type": "HD", "voucher_date": "2026-03-11", "partner_id": P["KH01"], "post": True, "lines": [ln(I["BIA"], 1, 1_000_000)]})
    check(sql(f"select excise_rate::int||'/'||excise_tax::bigint from trade_lines where voucher_id = {h4}") == "65/393939", "sửa HĐ 4: TTĐB tính lại theo mặt hàng (393.939)")
    call("PUT", f"/trade-vouchers/{h4}", {"voucher_type": "HD", "voucher_date": "2026-03-11", "partner_id": P["KH01"], "post": True, "lines": [ln(I["BIA"], 1, 1_000_000, excise_rate=0)]})

    # Doanh thu thuần ở biểu đồ = TK 511 trừ 521 trên sổ (đã trừ thuế TTĐB, thuế xuất khẩu)
    k = call("GET", "/reports/sales-dashboard?from=2026-03-01&to=2026-03-31")["kpi"]; gl = float(sql(f"select sum(credit - debit) from ledger_entries where company_id = {cid} and (account like '511%' or account like '521%') and posting_date between '2026-03-01' and '2026-03-31' and voucher_type <> 'KC'"))
    check(float(k["net"]) == gl, f"biểu đồ bán hàng: doanh thu thuần khớp sổ cái ({k['net']}, {gl})")
    e = call("GET", "/tax/excise?from=2026-03-01&to=2026-03-31")
    it = e["items"]
    check(len(it) == 1 and it[0]["item_code"] == "BIA" and float(it[0]["rate"]) == 65 and it[0]["quantity"] == 9 and it[0]["sales"] == 14_850_000
          and it[0]["excise"] == 5_849_999 and it[0]["taxable"] == 9_000_001, f"tờ khai TTĐB: BIA 9 thùng, doanh số 14,85 tr, TTĐB 5.849.999 ({it})")
    check(len(e["invoices"]) == 4 and e["total_export"] == 101_600 and not e["warnings"], f"bảng kê 4 dòng, thuế XK 101.600, khớp sổ ({len(e['invoices'])} {e['warnings']})")
    lines = call("GET", "/trade-vouchers/lines?type=HD&from=2026-03-01&to=2026-03-31")
    l1 = next(x for x in lines if x["voucher_id"] == h1)
    check(l1["gross_profit"] == 16_500_000 - 6_500_000 - l1["cost_amount"] and l1["excise_tax"] == 6_500_000, f"lãi gộp trừ TTĐB ({l1['gross_profit']:,.0f})")

    s = call("GET", "/tax/payment-status?asOf=2026-04-30")
    R = {r["kind"]: r for r in s["rows"] if r["kind"] in ("excise", "customs")}
    check(R["excise"]["period"] == "Tháng 03/2026" and R["excise"]["due"].startswith("2026-04-20") and R["excise"]["amount"] == 5_849_999,
          f"TTĐB đầu ra: kỳ tháng 03, hạn 20/04 ({R['excise']['period']} {R['excise']['due'][:10]} {R['excise']['amount']:,.0f})")
    check(R["customs"]["period"] == "Ngày 08/03/2026" and R["customs"]["amount"] == 101_600, "thuế xuất khẩu: nộp ngay theo ngày")
    d = call("GET", f"/trade-vouchers/{h3}")
    check(float(d["lines"][0]["excise_tax"]) == 649_999 and float(d["lines"][0]["excise_rate"]) == 65, "chi tiết HĐ trả TTĐB ghi tay + thuế suất")
    st["h1"] = h1; save()

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from item_openings where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
