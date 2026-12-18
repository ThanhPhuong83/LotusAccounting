import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình BÁN HÀNG (docs/CHAY_THONG_QUY_TRINH_20261218.md): nhập kho hàng bình quân và hàng nhập trước xuất trước (hai giá) → báo giá → đơn bán
# → giao hàng trước (phiếu giao, 157) → hoá đơn từ phiếu giao → hoá đơn phần còn lại (xuất kho luôn) → hoá đơn điện tử (nhà cung cấp thử) → trả lại một phần
# → giảm giá → thu tiền mặt / chuyển khoản, đối trừ → đối chiếu bút toán, giá vốn, tồn kho với sổ cái 1561 / 157, công nợ 131, bảng kê đầu ra, lãi gộp, tiến độ đơn bán.
# Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t361.py run | clean. Đơn vị T361.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state361.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
bad = []


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200):
    data, headers = None, dict(H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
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
F, T = "2026-12-01", "2026-12-31"

if step == "run":
    cid = call("POST", "/companies", {"code": "T361", "name": "Đơn vị thử chạy thông bán hàng", "tax_code": "0109876543", "address": "1 Đường Thử, Hà Nội", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Nhà cung cấp", "is_supplier": True, "is_active": True})["id"]
    kh = call("POST", "/partners", {"code": "KH1", "name": "Khách hàng một", "is_customer": True, "is_active": True, "payment_terms_days": 15, "tax_code": "0102345678",
                                    "address": "2 Phố Khách, Hà Nội"})["id"]
    hb = call("POST", "/items", {"code": "HB", "name": "Hàng bình quân", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "sale_price": 150000, "is_active": True, "cost_method": "average"})["id"]
    hf = call("POST", "/items", {"code": "HF", "name": "Hàng nhập trước xuất trước", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "sale_price": 200000, "is_active": True, "cost_method": "fifo"})["id"]
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002233", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]

    def gl(acc, partner=None, frm=None):
        p = f" and partner_id = {partner}" if partner else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def onhand(item):
        r = [x for x in call("GET", f"/inventory/on-hand?date={T}") if x["item_id"] == item]
        return (round(sum(float(x["quantity"]) for x in r), 3), round(sum(float(x["value"]) for x in r)))

    def tv(t, date, lines, partner, header=None, extra=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": date,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None,
             "salesperson_id": None, "credit_override": False, "price_only": False, "delivery": False,
             "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                             "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        b.update(extra or {})
        return call("POST", "/trade-vouchers", b)["id"]

    # ---- 0. Nhập kho: HB 100 × 100.000; HF 10 × 100.000 rồi 10 × 120.000
    tv("MH", "2026-12-01", [{"item_id": hb, "quantity": 100, "unit_price": 100000}, {"item_id": hf, "quantity": 10, "unit_price": 100000}], ncc, extra={"invoice_no": "1"})
    tv("MH", "2026-12-02", [{"item_id": hf, "quantity": 10, "unit_price": 120000}], ncc, extra={"invoice_no": "2"})

    # ---- 1. Báo giá → đơn bán
    OL = lambda it, q, p: {"item_id": it, "description": None, "quantity": q, "unit_price": p, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "warehouse_id": None}
    head = {"order_no": None, "order_date": "2026-12-03", "delivery_date": "2026-12-10", "partner_id": kh, "description": "Bán thử", "status": "open", "currency": "VND",
            "exchange_rate": 1, "salesperson_id": None}
    qt = call("POST", "/orders", dict(head, kind="QT", valid_until="2026-12-31", source_order_id=None, lines=[OL(hb, 50, 150000), OL(hf, 15, 200000)]))["id"]
    so = call("POST", "/orders", dict(head, kind="SO", valid_until=None, source_order_id=qt, lines=[OL(hb, 50, 150000), OL(hf, 15, 200000)]))["id"]
    check(call("GET", f"/orders/{qt}")["header"]["status"] == "done", "báo giá chuyển 'đã chốt đơn' khi lập đơn bán")
    sol = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{so}")["lines"]}

    # ---- 2. Giao trước 30 HB (phiếu giao, 157), hoá đơn từ phiếu giao
    xk = tv("XK", "2026-12-04", [{"item_id": hb, "quantity": 30, "order_line_id": sol[hb], "vat_rate": None}], kh, extra={"delivery": True, "order_id": so})
    check(postings(xk) == "157/1561:3000000", f"phiếu giao: Nợ 157 / Có 1561 3.000.000 ({postings(xk)})")
    pend = [x for x in call("GET", f"/deliveries/pending?partnerId={kh}") if x["voucher_id"] == xk]
    h1 = tv("HD", "2026-12-05", [{"item_id": hb, "quantity": 30, "unit_price": 150000, "delivery_line_id": pend[0]["delivery_line_id"], "order_line_id": sol[hb]}], kh,
            header="131", extra={"order_id": so})
    check(postings(h1) == "131/33311:450000 131/5111:4500000 632/157:3000000", f"hoá đơn từ phiếu giao: 131 / 5111, 33311; 632 / 157 ({postings(h1)})")
    check(gl("157") == 0, f"157 hết sau khi lập hoá đơn ({gl('157')})")

    # ---- 3. Hoá đơn phần còn lại: 20 HB + 15 HF (xuất kho luôn)
    h2 = tv("HD", "2026-12-06", [{"item_id": hb, "quantity": 20, "unit_price": 150000, "order_line_id": sol[hb]},
                                 {"item_id": hf, "quantity": 15, "unit_price": 200000, "order_line_id": sol[hf]}], kh, header="131", extra={"order_id": so})
    p2 = postings(h2)
    check("632/1561:3600000" in p2 or ("632/1561:2000000" in p2 and "632/1561:1600000" in p2),
          f"giá vốn HD2: HB 20 × 100.000 + HF nhập trước xuất trước 10 × 100.000 + 5 × 120.000 = 3.600.000 ({p2})")
    check(onhand(hb) == (50, 5000000) and onhand(hf) == (5, 600000), f"tồn HB 50 / 5tr, HF 5 / 600k ({onhand(hb)}, {onhand(hf)})")
    o = [x for x in call("GET", f"/orders?kind=SO&from={F}&to={T}") if x["id"] == so][0]
    check(float(o["invoiced_qty"]) == 65 and float(o["delivered_qty"] or 0) >= 30, f"đơn bán đã lập HĐ 65 / 65 ({o['invoiced_qty']}, giao {o['delivered_qty']})")
    check(o["status"] != "open", f"đơn bán đủ hoá đơn: trạng thái tự chuyển khỏi 'đang thực hiện' (đang: {o['status']})")
    # Tự hoàn thành (303): bỏ ghi hoá đơn → đơn mở lại; ghi lại → tự hoàn thành; đổi tay → giữ nguyên dù chứng từ đổi.
    sto = lambda: sql(f"select status || '/' || auto_done from orders where id = {so}")
    check(sto() == "done/true", f"đơn bán: Hoàn thành (tự) ({sto()})")
    call("POST", f"/trade-vouchers/{h2}/unpost")
    check(sto() == "open/false", f"bỏ ghi HD2: đơn mở lại Đang thực hiện ({sto()})")
    call("POST", f"/trade-vouchers/{h2}/post")
    check(sto() == "done/true", f"ghi sổ lại HD2: đơn tự hoàn thành ({sto()})")
    call("PUT", f"/orders/{so}/status", {"status": "done"})
    call("POST", f"/trade-vouchers/{h2}/unpost")
    check(sto() == "done/false", f"đơn đóng tay: bỏ ghi HD2 không mở lại ({sto()})")
    call("PUT", f"/orders/{so}/status", {"status": "open"})
    call("POST", f"/trade-vouchers/{h2}/post")
    check(sto() == "done/true", f"mở tay rồi ghi sổ đủ: lại tự hoàn thành ({sto()})")

    # ---- 4. Hoá đơn điện tử (nhà cung cấp thử)
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA", "api_url": None, "username": None,
                                       "secret_env": None, "payment_method": "TM/CK"})
    ei = call("POST", "/einvoices/prepare", {"voucher_id": h2})["id"]
    iss = call("POST", f"/einvoices/{ei}/issue", {"issue_date": "2026-12-06"})
    check(iss["status"] in ("issued", "accepted") and iss.get("invoice_no"), f"phát hành hoá đơn điện tử ({iss['status']}, số {iss.get('invoice_no')})")
    vn = sql(f"select coalesce(invoice_no, '') || '|' || coalesce(invoice_series, '') from vouchers where id = {h2}")
    check(vn.split("|")[0] != "", f"số hoá đơn điện tử ghi về chứng từ bán ({vn})")

    # ---- 5. Trả lại 5 HF (của HD2), giảm giá 300.000 cho HB
    src = [x for x in call("GET", f"/trade-vouchers/source-lines?type=TL&partnerId={kh}&from={F}&to={T}") if x["item_id"] == hf]
    tl = tv("TL", "2026-12-08", [{"item_id": hf, "quantity": 5, "unit_price": 200000, "source_line_id": src[0]["source_line_id"]}], kh, header="131", extra={"invoice_no": "TL1"})
    pt = postings(tl)
    check("5212/131:1000000" in pt and "33311/131:100000" in pt, f"trả lại: Nợ 5212 1tr, 33311 100k / Có 131 ({pt})")
    check(onhand(hf)[0] == 10, f"HF về kho 10 ({onhand(hf)})")
    gg = tv("TL", "2026-12-09", [{"item_id": hb, "quantity": 50, "unit_price": 6000, "warehouse_id": None}], kh, header="131", extra={"price_only": True, "invoice_no": "GG1"})
    check(postings(gg) == "33311/131:30000 5213/131:300000", f"giảm giá: 5213 300k, 33311 30k / 131 ({postings(gg)})")

    # ---- 6. Công nợ, thu tiền
    owe = 4950000 + (3000000 + 3000000) * 1.1 - 1100000 - 330000
    owe = round(owe)
    check(gl("131", kh) == owe, f"131 KH1 dư Nợ {owe:,} ({gl('131', kh)})")
    ag = call("GET", f"/reports/debt-aging?account=131&date={T}&partnerId={kh}&detail=true")
    check(sum(round(float(d["remaining"])) for d in ag["docs"]) == owe, f"tuổi nợ theo chứng từ = {owe:,} ({[(d['doc_no'], d['remaining']) for d in ag['docs']]})")
    r1 = call("POST", "/cash/from-invoices", {"kind": "receipt", "partner_id": kh, "debt_account": "131", "cash_account": "1111", "bank_account_id": None, "date": "2026-12-10",
                                              "description": None, "items": [{"invoice_voucher_id": h1, "opening_invoice_id": None, "amount": 4950000}]})
    check(postings(r1["id"]) == "1111/131:4950000" and r1["voucher_type"] == "PT", f"phiếu thu 4.950.000 ({postings(r1['id'])})")
    rest = call("GET", f"/cash/open-invoices?kind=receipt&partnerId={kh}")["rows"]
    items = [{"invoice_voucher_id": r["voucher_id"], "opening_invoice_id": None, "amount": round(float(r["remaining"]))} for r in rest if float(r["remaining"]) > 0]
    check(sum(i["amount"] for i in items) == owe - 4950000, f"còn phải thu {owe - 4950000:,} ({[(r['doc_no'], r['remaining']) for r in rest]})")
    if items:
        r2 = call("POST", "/cash/from-invoices", {"kind": "receipt", "partner_id": kh, "debt_account": "131", "cash_account": "1121", "bank_account_id": bank, "date": "2026-12-12",
                                                  "description": None, "items": items})
        check(r2["voucher_type"] == "BC", f"chuyển khoản: giấy báo có ({r2['voucher_type']})")
    check(gl("131", kh) == 0, f"công nợ KH1 về 0 ({gl('131', kh)})")
    ag = call("GET", f"/reports/debt-aging?account=131&date={T}&partnerId={kh}&detail=true")
    check(not [d for d in ag["docs"] if round(float(d["remaining"]))], f"tuổi nợ hết ({[(d['doc_no'], d['remaining']) for d in ag['docs']]})")

    # ---- 7. Thuế đầu ra, lãi gộp, kho – sổ cái
    vl = call("GET", f"/tax/vat-list?side=out&from={F}&to={T}")
    check(round(float(vl["total_vat"])) == -gl("33311"), f"bảng kê đầu ra = sổ cái 33311 ({vl['total_vat']}, {-gl('33311')})")
    rev = -gl("511") - gl("521")
    cogs = gl("632")
    sa = call("GET", f"/report-engine/sales/sales-analysis/run?from={F}&to={T}&group1=partner")
    tot = [r for r in sa["rows"] if r["kind"] == "total"]
    cells = tot[-1]["cells"] if tot else {}
    check(round(float(cells.get("revenue", 0))) == rev and round(float(cells.get("cost", 0))) == cogs,
          f"phân tích bán hàng: doanh thu thuần {rev:,} / giá vốn {cogs:,} khớp sổ cái ({cells.get('revenue')}, {cells.get('cost')})")
    ss = call("GET", f"/inventory/stock-summary?from={F}&to={T}")
    ssr = ss["rows"] if isinstance(ss, dict) else ss
    check(round(sum(float(r["close_value"]) for r in ssr)) == gl("1561") and gl("157") == 0, f"nhập xuất tồn khớp 1561 ({sum(float(r['close_value']) for r in ssr)}, {gl('1561')})")
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")
    prog = call("GET", f"/reports/order-progress?kind=SO&from={F}&to={T}")
    pr = [r for r in (prog["rows"] if isinstance(prog, dict) else prog) if r.get("order_id") == so]
    check(pr and round(sum(float(r["remaining_qty"]) for r in pr)) == 0, f"tiến độ đơn bán còn 0 ({[(r.get('item_code'), r['remaining_qty']) for r in pr]})")
    save()
    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from stock_entries where company_id = {cid}; delete from einvoices where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "orders", "items", "warehouses", "partners", "bank_accounts", "einvoice_settings", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T361'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
