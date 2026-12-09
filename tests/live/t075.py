import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state075.json")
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


if step == "run":
    cid = call("POST", "/companies", {"code": "T075", "name": "Don vi thu hang nhap khau", "tax_code": "0101234567", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp"], [["NCCNN", "Bordeaux Wine Co", "", "x"], ["KH01", "Cong ty A", "x", ""]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["RUOU", "Ruou vang", "Chai", "Hàng hoá", 10], ["MAY", "May dong chai", "Cái", "Hàng hoá", 10]]))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 200_000_000, ""], ["4111", "", 200_000_000]]))
    P = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())}
    I = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())}

    # Lỗi nhập liệu.
    call("POST", "/trade-vouchers", mh([ln(I["RUOU"], 1, 10, import_tax=-5)]), expect=400)
    call("POST", "/trade-vouchers", mh([ln(I["RUOU"], 1, 10, vat=None, import_vat=1000)]), expect=400)
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_date": "2026-03-05", "partner_id": P["KH01"], "is_import": True, "post": False,
                                     "lines": [ln(I["RUOU"], 1, 100)]}, expect=400)

    # Hoá đơn nhập khẩu: rượu (NK 20%, TTĐB 65% tự tính) + máy (trị giá hải quan ghi tay cộng cước, không thuế NK).
    v = call("POST", "/trade-vouchers", mh([ln(I["RUOU"], 100, 10, import_rate=20, excise_rate=65), ln(I["MAY"], 2, 500, customs_value=26_000_000)]))["id"]
    st["v"] = v; save()
    hdr = sql(f"select is_import||' '||customs_no||' '||customs_date||' '||customs_rate::int||' '||total_amount::int||' '||total_amount_vnd::bigint||' '||total_vat::int from vouchers where id = {v}")
    check(hdr == "true 105123456789 2026-03-04 25500 2000 50800000 0", f"đầu chứng từ: tờ khai, 2.000 USD = 50,8 tr, thuế trên HĐ 0 ({hdr})")
    tl = sql(f"select string_agg(customs_value::bigint||'/'||import_tax::bigint||'/'||excise_tax::bigint||'/'||import_vat::bigint||'/'||vat_vnd::bigint||'/'||cost_amount::bigint, ' ' order by line_no) from trade_lines where voucher_id = {v}")
    check(tl == "25500000/5100000/19890000/5049000/5049000/50390000 26000000/0/0/2600000/2600000/25400000",
          f"dòng: trị giá, NK, TTĐB, GTGT NK, giá kho (rượu 25,4 + 5,1 + 19,89 tr) ({tl})")
    gl = dict(x.split("|") for x in sql(f"select account||'|'||(sum(debit) - sum(credit))::bigint from ledger_entries where voucher_id = {v} group by account").splitlines())
    check(gl == {"1561": "75790000", "1331": "7649000", "331": "-50800000", "3333": "-5100000", "3332": "-19890000", "33312": "-7649000"}, f"sổ cái {gl}")
    check(sql(f"select (sum(debit_fc) - sum(credit_fc))::int from ledger_entries where voucher_id = {v} and account = '331'") == "-2000", "331 theo nguyên tệ 2.000 USD")
    d = call("GET", f"/trade-vouchers/{v}")
    check(d["header"]["is_import"] and d["header"]["customs_no"] == "105123456789" and float(d["lines"][0]["excise_rate"]) == 65
          and float(d["lines"][1]["customs_value"]) == 26_000_000, "chi tiết trả tờ khai + thuế từng dòng")

    # Sửa: đổi số lượng rượu 100 → 120 → thuế tự tính lại (máy giữ trị giá ghi tay).
    call("PUT", f"/trade-vouchers/{v}", mh([ln(I["RUOU"], 120, 10, import_rate=20, excise_rate=65), ln(I["MAY"], 2, 500, customs_value=26_000_000)]))
    tl = sql(f"select string_agg(import_tax::bigint||'/'||excise_tax::bigint||'/'||import_vat::bigint, ' ' order by line_no) from trade_lines where voucher_id = {v}")
    check(tl == "6120000/23868000/0 0/0/2600000".replace("/0 ", "/6058800 "), f"sửa số lượng: thuế tính lại ({tl})")

    # Bán trong nước để có GTGT đầu ra; thuế GTGT hàng nhập khẩu ghi tay (PK Nợ 1331 / Có 33312) vẫn là thuế đầu vào.
    call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_date": "2026-03-20", "partner_id": P["KH01"], "post": True, "invoice_series": "C26TAA", "invoice_no": "1",
                                     "invoice_date": "2026-03-20", "lines": [ln(I["RUOU"], 10, 1_000_000)]})
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-03-25", "description": "Thue GTGT hang nhap khau to khai 2", "currency": "VND", "exchange_rate": 1,
                               "post": True, "lines": [{"debit_account": "1331", "credit_account": "33312", "amount": 300_000, "vat_rate": 10, "vat_base": 3_000_000}]})

    vl = call("GET", "/tax/vat-list?side=in&from=2026-03-01&to=2026-03-31")
    imp_rows = [r for r in vl["rows"] if r["imported"]]
    check(len(imp_rows) == 2 and imp_rows[0]["invoice_no"] == "105123456789" and imp_rows[0]["invoice_date"].startswith("2026-03-04"),
          f"bảng kê mua vào: tờ khai {imp_rows[0]['invoice_no']} ngày {imp_rows[0]['invoice_date'][:10]} + dòng ghi tay")
    net = sum(r["net"] for r in imp_rows); vat = sum(r["vat"] for r in imp_rows)
    check((net, vat) == (6_120_000 + 23_868_000 + 30_600_000 + 26_000_000 + 3_000_000, 6_058_800 + 2_600_000 + 300_000),
          f"bảng kê: giá tính thuế GTGT khâu NK {net:,.0f}, thuế {vat:,.0f}")
    vr = call("GET", "/tax/vat-return?from=2026-03-01&to=2026-03-31")
    V = vr["values"]
    check(V["23a"] == net and V["24a"] == vat and V["24"] == vat and V["28"] == 1_000_000, f"tờ khai [23a] {V['23a']:,.0f} [24a] {V['24a']:,.0f} [28] {V['28']:,.0f}")
    check(not any("3331" in w or "133" in w for w in vr["warnings"]), f"không cảnh báo lệch sổ ({vr['warnings']})")
    rec = call("GET", "/tax/vat-reconcile?from=2026-03-01&to=2026-03-31")
    check(len(rec["issues"]) == 0, f"đối chiếu GTGT sổ cái ↔ bảng kê khớp ({rec['issues']})")

    # Nộp thuế: khâu nhập khẩu phải nộp ngay theo ngày; GTGT đầu ra theo tháng.
    s = call("GET", "/tax/payment-status?asOf=2026-03-31")
    S = {x["kind"]: x for x in s["summary"]}
    check(S["vat_import"]["unpaid"] == 8_958_800 and S["customs"]["unpaid"] == 6_120_000 and S["excise"]["unpaid"] == 23_868_000 and S["vat"]["unpaid"] == 1_000_000,
          f"còn nợ: GTGT NK {S['vat_import']['unpaid']:,.0f}, XNK {S['customs']['unpaid']:,.0f}, TTĐB {S['excise']['unpaid']:,.0f}, GTGT {S['vat']['unpaid']:,.0f}")
    check(not S["env"]["used"] and S["vat_import"]["used"], "loại không phát sinh (BVMT) ẩn")
    R = [r for r in s["rows"] if r["kind"] == "excise"]
    check(len(R) == 1 and R[0]["period"] == "Ngày 05/03/2026" and R[0]["due"].startswith("2026-03-05") and R[0]["immediate"] and R[0]["interest"] == 0 and R[0]["accruing"] == 0,
          f"TTĐB hàng nhập khẩu: hạn ngày nhập, không ước tính chậm nộp ({R})")
    call("POST", "/tax/payments", {"kind": "vat_import", "amount": 8_958_800, "date": "2026-03-06", "cash_account": "1111"})
    call("POST", "/tax/payments", {"kind": "customs", "amount": 6_120_000, "date": "2026-03-06", "cash_account": "1111"})
    call("POST", "/tax/payments", {"kind": "excise", "amount": 23_868_000, "date": "2026-03-06", "cash_account": "1111"})
    s = call("GET", "/tax/payment-status?asOf=2026-03-31")
    S = {x["kind"]: x for x in s["summary"]}
    check(S["vat_import"]["unpaid"] == 0 and S["customs"]["unpaid"] == 0 and S["excise"]["unpaid"] == 0, "nộp xong thuế khâu nhập khẩu")
    check(sql(f"select (sum(credit) - sum(debit))::bigint from ledger_entries where company_id = {cid} and account in ('33312', '3333', '3332')") == "0", "333x khâu nhập khẩu về 0")
    call("POST", "/tax/late-interest", {"kind": "vat_import", "amount": 1000, "date": "2026-03-31"}, expect=400)

    # Hoá đơn mua trong nước không đổi: Nợ 1331 / Có 331.
    dom = call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_date": "2026-03-10", "partner_id": P["NCCNN"], "post": True, "lines": [ln(I["MAY"], 1, 1_000_000)]})["id"]
    check(sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount_vnd::bigint, ' ' order by line_no) from voucher_lines where voucher_id = {dom}") == "1561/331:1000000 1331/331:100000",
          "MH trong nước giữ nguyên bút toán")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
