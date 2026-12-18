import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông NHẬP KHẨU ĐỦ CHI PHÍ (docs/CHAY_THONG_QUY_TRINH_20261218.md): hoá đơn nhập khẩu USD theo tờ khai hải quan (thuế nhập khẩu 5%, thuế GTGT
# khâu nhập khẩu 10% trên trị giá tính thuế + thuế NK) → nộp thuế hải quan → chi phí vận chuyển trong nước có hoá đơn GTGT phân bổ vào giá kho
# → trả người bán USD → bán hàng → giá vốn gồm thuế NK + chi phí mua → bảng kê đầu vào, 01/GTGT. Các phép kiểm không dừng ở lỗi đầu.
# Tỷ giá USD dùng chung danh mục: bài thử chỉ thêm ngày chưa có và xoá đúng những ngày đã thêm khi dọn.
# Chạy: python tests/live/t372.py run | clean. Đơn vị T372.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state372.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, files=None):
    data, headers = None, dict(H)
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
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    if not good or code >= 400:
        print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:400]}")
    if not good:
        save(); print("DỪNG: bước trên không làm được"); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        bad.append(msg)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
F, T = "2026-11-01", "2026-11-30"
RATES = {"2026-11-05": 25300, "2026-11-25": 25450}

if step == "run":
    cid = call("POST", "/companies", {"code": "T372", "name": "Đơn vị thử chạy thông nhập khẩu", "tax_code": "0109876572", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; st["rates"] = []; save(); H["X-Company-Id"] = str(cid)
    for d, r in RATES.items():
        if sql(f"select count(*) from exchange_rates where currency = 'USD' and rate_date = '{d}'") == "0":
            call("POST", "/exchange-rates", {"currency": "USD", "rate_date": d, "rate": r}); st["rates"].append(d); save()
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    vcb = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002272", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    usd = call("POST", "/bank-accounts", {"code": "VCB-USD", "account_no": "0011003372", "bank_name": "VCB", "branch": None, "gl_account": "1122", "currency": "USD", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    ncc = P("NCC-CN", "Overseas Factory Ltd", is_supplier=True)
    vt = P("VT1", "Công ty Vận Tải", is_supplier=True, tax_code="0101234567")
    kh = P("KH1", "Khách hàng trong nước", is_customer=True)
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng nhập khẩu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "fifo"})["id"]

    def gl(acc, partner=None, fc=False):
        p = f" and partner_id = {partner}" if partner else ""
        col = "debit_fc - credit_fc" if fc else "debit - credit"
        v = float(sql(f"select coalesce(sum({col}), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0)
        return round(v, 2) if fc else round(v)

    def vnd(vid):
        return sql(f"select string_agg(account || ':' || v::bigint, ' ' order by account) from (select account, sum(debit - credit) v from ledger_entries "
                   f"where voucher_id = {vid} group by account) x")

    def gv(t, d, lines, desc, partner=None, bank_id=None, header=None, cur=None):
        return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner, "partner_name": None,
                                          "partner_address": None, "contact_person": None, "description": desc, "currency": cur, "exchange_rate": RATES[d] if cur else None,
                                          "bank_account_id": bank_id, "header_account": header, "attachments_count": 0, "post": True,
                                          "lines": [{"debit_account": a, "credit_account": b, "amount": amt, "description": desc, "partner_id": partner,
                                                     "job_id": None, "vat_rate": None, "vat_base": None} for a, b, amt in lines]})["id"]

    def tv(t, date, lines, partner, header=None, **extra):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": None, "invoice_no": None,
             "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value",
             "costs": None, "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                                            "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        b.update(extra)
        r = call("POST", "/trade-vouchers", b)
        return call("GET", f"/trade-vouchers/{r['id']}")

    gv("BC", "2026-11-05", [("1121", "4111", 500000000)], "Góp vốn", bank_id=vcb, header="1121")
    gv("BC", "2026-11-05", [("1122", "4111", 10000)], "Góp vốn USD", bank_id=usd, header="1122", cur="USD")

    # ---- 1. Hoá đơn nhập khẩu 1.000 cái × 10 USD @25.300, tờ khai 105123456789: thuế NK 5% = 12.650.000, GTGT NK 10% × 265.650.000 = 26.565.000
    mh = tv("MH", "2026-11-05", [{"item_id": hh, "quantity": 1000, "unit_price": 10, "import_rate": 5}], ncc, header="331",
            currency="USD", exchange_rate=25300, is_import=True, customs_no="105123456789", customs_date="2026-11-05", customs_rate=25300, invoice_no="INV-8899")
    l0 = mh["lines"][0]
    print("    dòng nhập khẩu:", {k: l0.get(k) for k in ("customs_value", "import_rate", "import_tax", "vat_rate", "vat_amount", "import_vat")})
    check(vnd(mh["header"]["id"]) == "1331:26565000 1561:265650000 331:-253000000 33312:-26565000 3333:-12650000",
          f"bút toán nhập khẩu: Nợ 1561 253tr + 12,65tr thuế NK, Nợ 1331 / Có 33312 26.565.000; 331 10.000 USD ({vnd(mh['header']['id'])})")
    check(gl("331", ncc, fc=True) == -10000, f"331 người bán 10.000 USD ({gl('331', ncc, fc=True)})")

    # ---- 2. Nộp thuế hải quan (VND)
    gv("BN", "2026-11-06", [("3333", "1121", 12650000), ("33312", "1121", 26565000)], "Nộp thuế NK, GTGT hàng nhập khẩu tờ khai 105123456789", bank_id=vcb, header="1121")
    check(gl("3333") == 0 and gl("33312") == 0, f"đã nộp thuế hải quan: 3333, 33312 về 0 ({gl('3333')}, {gl('33312')})")

    # ---- 3. Chi phí vận chuyển cảng → kho 5tr + GTGT 8% (hoá đơn riêng của nhà vận tải) phân bổ vào lô hàng
    cp = tv("CP", "2026-11-07", [{"item_id": hh, "quantity": 1000, "source_line_id": l0["id"], "vat_rate": None}], vt, header="331", invoice_series="1C26TVT", invoice_no="0000456",
            costs=[{"description": "Cước vận chuyển cảng Hải Phòng – kho", "account": None, "partner_id": None, "amount": 5000000, "vat_rate": 8}])
    check(vnd(cp["header"]["id"]) == "1331:400000 1561:5000000 331:-5400000", f"chi phí mua: Nợ 1561 5tr, 1331 400k / Có 331 nhà vận tải ({vnd(cp['header']['id'])})")
    check(gl("1561") == 270650000, f"giá trị lô hàng = 253tr + 12,65tr + 5tr = 270,65tr ({gl('1561')})")

    # ---- 4. Trả người bán 10.000 USD @25.450 (tỷ giá giao dịch), trả nhà vận tải
    gv("BN", "2026-11-25", [("331", "1122", 10000)], "Trả tiền hàng nhập khẩu", partner=ncc, bank_id=usd, header="1122", cur="USD")
    gv("BN", "2026-11-25", [("331", "1121", 5400000)], "Trả cước vận chuyển", partner=vt, bank_id=vcb, header="1121")
    check(gl("331", ncc, fc=True) == 0 and gl("331", vt) == 0, f"người bán hết nợ nguyên tệ, nhà vận tải 0 ({gl('331', ncc, fc=True)}, {gl('331', ncc)}, {gl('331', vt)})")

    # Tỷ giá giao dịch: trả 10.000 USD @25.450 cho nợ ghi @25.300 → 331 còn dư Nợ 1,5tr, 1122 dư Có 1,5tr (nguyên tệ 0) đến khi đánh giá cuối tháng.
    check((gl("331", ncc), gl("1122"), gl("1122", fc=True)) == (1500000, -1500000, 0), f"trước đánh giá: 331 +1,5tr, 1122 −1,5tr, nguyên tệ 0 ({gl('331', ncc)}, {gl('1122')})")
    call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 11})
    check((gl("331", ncc), gl("1122"), gl("515"), gl("635")) == (0, 0, -1500000, 1500000), f"đánh giá cuối tháng xoá phần VNĐ còn lại khi nguyên tệ đã hết ({gl('331', ncc)}, {gl('1122')}, {gl('515')}, {gl('635')})")

    # ---- 5. Bán 400 cái × 400.000: giá vốn 400 × 270.650 = 108.260.000
    hd = tv("HD", "2026-11-20", [{"item_id": hh, "quantity": 400, "unit_price": 400000}], kh, header="131", invoice_series="1C26TAA")
    check(gl("632") == 108260000 and gl("1561") == 270650000 - 108260000, f"giá vốn gồm thuế NK và chi phí mua: 108.260.000 ({gl('632')})")

    # ---- 6. Thuế: bảng kê đầu vào, 01/GTGT
    vl = call("GET", f"/tax/vat-list?side=in&from={F}&to={T}")
    rows = sorted((r.get("invoice_no"), round(float(r["net"])), round(float(r["vat"]))) for r in vl["rows"])
    print("    bảng kê đầu vào:", rows)
    check(round(float(vl["total_vat"])) == 26965000 == gl("1331"), f"bảng kê đầu vào = 1331: 26.565.000 (tờ khai) + 400.000 (cước) ({vl['total_vat']}, {gl('1331')})")
    check(any(r[0] in ("105123456789",) and r[1:] == (265650000, 26565000) for r in rows), f"tờ khai hải quan lên bảng kê: giá tính thuế 265.650.000, thuế 26.565.000 ({rows})")
    vr = call("GET", f"/tax/vat-return?from={F}&to={T}")
    v = {k: round(float(x)) for k, x in vr["values"].items() if isinstance(x, (int, float))}
    check(v.get("23") == 265650000 + 5000000 and v.get("25") == 26965000 and v.get("28") == 16000000,
          f"01/GTGT: [23] 270,65tr, [25] 26.965.000, đầu ra [28] 16tr ({v.get('23')}, {v.get('25')}, {v.get('28')}) {vr.get('warnings')}")
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from period_jobs where company_id = {cid}; delete from debt_settlements where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "items", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    for d in st.get("rates", []):
        sql(f"delete from exchange_rates where currency = 'USD' and rate_date = '{d}'")
    if sql("select count(*) from companies where code = 'T372'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
