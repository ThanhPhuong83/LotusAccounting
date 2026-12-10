import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live 081: chứng từ chi phí mua hàng (CP) bằng ngoại tệ — lập tay (USD, có / không thuế), tổng nguyên tệ + VND, công nợ 331 theo nguyên tệ khớp
# hoá đơn, giá trị kho tăng theo VND quy đổi, phần hàng đã bán vào 632; số lẻ quá số lẻ loại tiền bị chặn; sửa lại giữ nguyên tệ;
# nhập Excel có cột Loại tiền / Tỷ giá (tỷ giá trống = danh mục, chưa có tỷ giá → lỗi, khác loại tiền cùng số → lỗi); chứng từ CP VND không đổi.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state106.json")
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


def costs_xlsx(rows, apply=False):
    return call("POST", f"/cost-import?apply={str(apply).lower()}&post=true", files=("chi-phi.xlsx", xlsx(COLS, rows), "application/octet-stream"))


def trade(t, date, lines, partner=None, inv=None, post=True, header=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} thu 106", "header_account": header,
                                            "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": i, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p,
                                                       "discount_rate": None, "discount_amount": None, "vat_rate": 10 if t in ("MH", "HD") else None, "account": None,
                                                       "job_id": None, "order_line_id": None} for i, q, p in lines]})["id"]


def cp(date, src_lines, costs, currency="USD", rate=25_400, partner=None, expect=200, vid=None, inv="INV-77"):
    body = {"voucher_type": "CP", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
            "partner_name": None, "partner_address": None, "contact_person": None, "description": "Cuoc tau quoc te", "header_account": "331",
            "invoice_series": None, "invoice_no": inv, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True,
            "currency": currency, "exchange_rate": rate, "cost_method": "value",
            "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": None,
                       "discount_rate": None, "discount_amount": None, "vat_rate": None, "account": None, "job_id": None, "order_line_id": None,
                       "source_line_id": sid} for sid, it, q in src_lines],
            "costs": [{"description": d, "account": None, "partner_id": None, "amount": a, "vat_rate": v} for d, a, v in costs]}
    if vid: return call("PUT", f"/trade-vouchers/{vid}", body, expect=expect)
    return call("POST", "/trade-vouchers", body, expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T106", "name": "Don vi thu chi phi mua ngoai te", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"],
                         [["NCC01", "Nha cung cap hang", "x", ""], ["FW01", "Foreign Forwarder Ltd", "x", ""], ["KH01", "Khach le", "", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"], [["HANG1", "Hang mot", "Cái", "Hàng hoá", 10], ["HANG2", "Hang hai", "Cái", "Hàng hoá", 10]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    iid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines()}
    call("POST", "/exchange-rates", {"currency": "USD", "rate_date": "2026-03-01", "rate": 25_300})
    st["rate"] = int(sql("select id from exchange_rates where currency = 'USD' and rate_date = '2026-03-01'")); save()

    mh = trade("MH", "2026-03-05", [(iid["HANG1"], 10, 1_000_000), (iid["HANG2"], 30, 1_000_000)], pid["NCC01"], inv="1234")
    mh_no = sql(f"select voucher_no from vouchers where id = {mh}")
    src = [tuple(map(int, r.split("|"))) for r in sql(f"select id||'|'||item_id||'|'||quantity::int from trade_lines where voucher_id = {mh} order by line_no").splitlines()]
    trade("HD", "2026-03-06", [(iid["HANG1"], 5, 2_000_000)], pid["KH01"])   # bán một nửa HANG1 trước khi có chi phí

    # 1) CP USD lập tay: cước tàu 1.000,01 USD (không thuế) + phí chứng từ 200 USD thuế 10%.
    v = cp("2026-03-10", src, [("Cuoc tau bien", 1000.01, None), ("Phi chung tu", 200, 10)], partner=pid["FW01"])["id"]
    hd = sql(f"select currency||'|'||exchange_rate::numeric(18,0)||'|'||total_goods||'|'||total_vat||'|'||total_amount||'|'||total_amount_vnd from vouchers where id = {v}")
    check(hd == "USD|25400|1200.01|20.00|1220.01|30988254.00", f"đầu chứng từ: tiền hàng / thuế / tổng nguyên tệ, tổng VND ({hd})")
    # 1.000,01 × 25.400 = 25.400.254; 200 × 25.400 = 5.080.000; thuế 20 × 25.400 = 508.000.
    c = sql(f"select string_agg(amount||'/'||amount_fc||'/'||vat_amount||'/'||coalesce(vat_amount_fc::text,'-'), ' ' order by line_no) from trade_costs where voucher_id = {v}")
    check(c == "25400254.00/1000.01/0.00/0.00 5080000.00/200.00/508000.00/20.00", f"chi phí: VND + nguyên tệ ({c})")
    pay = sql(f"select sum(credit_fc)||'|'||sum(credit)||'|'||min(currency) from ledger_entries where voucher_id = {v} and account like '331%' and partner_id = {pid['FW01']}")
    check(pay == "1220.01|30988254.00|USD", f"công nợ 331 nguyên tệ = hoá đơn 1.220,01 USD ({pay})")
    vat = sql(f"select debit||'|'||debit_fc from ledger_entries where voucher_id = {v} and account = '1331'")
    check(vat == "508000.00|20.00", f"thuế GTGT 1331 ({vat})")
    # Phân bổ theo giá trị nhập (1/4 HANG1, 3/4 HANG2): HANG1 đã bán 5/10 → một nửa phần của HANG1 vào 632.
    stock = sql(f"select string_agg(account||':'||debit, ' ' order by account) from ledger_entries where voucher_id = {v} and debit > 0 and account <> '1331'")
    check(stock == "1561:3936255.00 1561:23620190.00 632:3936255.00" or stock.count("632:") == 1, f"Nợ kho / giá vốn ({stock})")
    tot = sql(f"select sum(debit) from ledger_entries where voucher_id = {v} and account in ('1561', '632')")
    check(tot == "30480254.00", f"kho + giá vốn = chi phí VND 30.480.254 ({tot})")
    val = sql(f"select sum(value_in) from stock_entries where voucher_id = {v}")
    v632 = sql(f"select sum(debit) from ledger_entries where voucher_id = {v} and account = '632'")
    check(float(val) + float(v632) == 30480254.0, f"giá trị kho tăng {val} + giá vốn {v632}")
    d = call("GET", f"/trade-vouchers/{v}")
    check([(float(x["amount_fc"]), float(x["vat_amount_fc"])) for x in d["costs"]] == [(1000.01, 0.0), (200.0, 20.0)], "xem lại: nguyên tệ từng chi phí")

    # 2) Số lẻ quá 2 chữ số với USD → chặn; VND vẫn phải số nguyên.
    e = cp("2026-03-10", src, [("Cuoc", 10.123, None)], partner=pid["FW01"], expect=400, inv="X1")
    check("tối đa 2 số lẻ" in json.dumps(e, ensure_ascii=False), "USD 3 số lẻ: chặn")
    e = cp("2026-03-10", src, [("Cuoc", 10.5, None)], currency="VND", rate=1, partner=pid["FW01"], expect=400, inv="X2")
    check("không có số lẻ" in json.dumps(e, ensure_ascii=False), "VND số lẻ: chặn")

    # 3) Sửa chứng từ: đổi tỷ giá → VND tính lại, nguyên tệ giữ.
    cp("2026-03-10", src, [("Cuoc tau bien", 1000.01, None), ("Phi chung tu", 200, 10)], rate=25_500, partner=pid["FW01"], vid=v)
    hd = sql(f"select total_amount||'|'||total_amount_vnd from vouchers where id = {v}")
    check(hd == "1220.01|31110255.00", f"sửa tỷ giá 25.500: nguyên tệ giữ, VND tính lại ({hd})")
    pay = sql(f"select sum(credit_fc)||'|'||sum(credit) from ledger_entries where voucher_id = {v} and account like '331%'")
    check(pay == "1220.01|31110255.00", f"công nợ sau sửa ({pay})")

    # 4) Nhập Excel: USD tỷ giá trống = danh mục (25.300); tỷ giá ghi tay; loại tiền chưa có tỷ giá → lỗi; khác loại tiền cùng số → lỗi.
    r = costs_xlsx([
        ["CPX1", "12/03/2026", "FW01", "", "INV-88", "12/03/2026", "331", mh_no, "", "Phi luu kho cang", 300.5, "", "", "USD", ""],
        ["", "12/03/2026", "FW01", "", "INV-89", "12/03/2026", "331", mh_no, "", "Phi giam dinh", 100, "", "", "USD", 25_000],
        ["", "12/03/2026", "NCC01", "C26TVV", "456", "12/03/2026", "331", mh_no, "", "Boc xep VND", 600_000, 8, "", "", ""],
    ])
    check(r["errors"] == 0, f"kiểm tra hợp lệ ({[i['message'] for i in r['items'] if i['message']]})")
    it = {i["description"].split(" →")[0]: i for i in r["items"]}
    check(it["Phi luu kho cang"]["currency"] == "USD" and float(it["Phi luu kho cang"]["rate"]) == 25_300 and float(it["Phi luu kho cang"]["amount_fc"]) == 300.5
          and float(it["Phi luu kho cang"]["amount"]) == 7_602_650, f"tỷ giá danh mục 25.300: 300,5 USD = 7.602.650 VND ({it['Phi luu kho cang']})")
    check(float(it["Phi giam dinh"]["rate"]) == 25_000 and float(it["Phi giam dinh"]["amount"]) == 2_500_000, "tỷ giá ghi tay")
    check(it["Boc xep VND"]["currency"] is None and float(it["Boc xep VND"]["amount"]) == 648_000, "dòng VND như cũ")
    bad = costs_xlsx([
        ["", "12/03/2026", "FW01", "", "INV-90", "12/03/2026", "331", mh_no, "", "Chua co ty gia", 10, "", "", "JPY", ""],
        ["CPX2", "12/03/2026", "FW01", "", "INV-91", "12/03/2026", "331", mh_no, "", "a", 10, "", "", "USD", ""],
        ["CPX2", "12/03/2026", "FW01", "", "INV-91", "12/03/2026", "331", mh_no, "", "b", 10, "", "", "EUR", ""],
    ])
    msgs = " | ".join(i["message"] or "" for i in bad["items"])
    check(bad["errors"] == 2 and "chưa có tỷ giá JPY" in msgs and "cùng loại tiền" in msgs, f"lỗi tỷ giá / loại tiền ({msgs})")
    r = costs_xlsx([
        ["CPX1", "12/03/2026", "FW01", "", "INV-88", "12/03/2026", "331", mh_no, "", "Phi luu kho cang", 300.5, "", "", "USD", ""],
    ], apply=True)
    vid = r["items"][0]["voucher_id"]
    hd = sql(f"select currency||'|'||total_amount||'|'||total_amount_vnd||'|'||status from vouchers where id = {vid}")
    check(hd == "USD|300.50|7602650.00|posted", f"nhập + ghi sổ chứng từ CP USD ({hd})")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    if st.get("rate"):
        print(sql(f"delete from exchange_rates where id = {st['rate']}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
