import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Chạy thông quy trình MUA HÀNG (docs/CHAY_THONG_QUY_TRINH_20261218.md): đơn mua 2 mặt hàng (vật tư bình quân, hàng hoá nhập trước xuất trước, VAT 10% / 8%)
# → nhận hàng + hoá đơn đợt 1 theo đơn → đợt 2 giá lệch đơn → trả lại một phần → giảm giá sau → công nợ, tuổi nợ → trả bằng tiền mặt và chuyển khoản, đối trừ
# → đối chiếu bút toán từng chứng từ, tồn kho (số lượng, giá trị) với sổ cái 152 / 1561, công nợ 331 theo đối tượng, bảng kê thuế đầu vào, tiến độ đơn mua.
# Các phép kiểm không dừng ở lỗi đầu: in hết BAD rồi tổng kết. Chạy: python tests/live/t360.py run | clean. Đơn vị T360.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state360.json")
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
    cid = call("POST", "/companies", {"code": "T360", "name": "Đơn vị thử chạy thông mua hàng", "tax_code": None, "address": None, "phone": None, "email": None, "director": None,
                                      "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    ncc = call("POST", "/partners", {"code": "NCC1", "name": "Nhà cung cấp một", "is_supplier": True, "is_active": True, "payment_terms_days": 30, "tax_code": "0101234567"})["id"]
    vt = call("POST", "/items", {"code": "VT1", "name": "Vật tư bình quân", "unit": "Kg", "item_type": "material", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    hh = call("POST", "/items", {"code": "HH1", "name": "Hàng hoá nhập trước xuất trước", "unit": "Cái", "item_type": "goods", "vat_rate": 8, "is_active": True, "cost_method": "fifo"})["id"]
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002233", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]

    def gl(acc, partner=None):
        p = f" and partner_id = {partner}" if partner else ""
        return round(float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}") or 0))

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def onhand(item):
        r = [x for x in call("GET", f"/inventory/on-hand?date={T}") if x["item_id"] == item]
        return (round(sum(float(x["quantity"]) for x in r), 3), round(sum(float(x["value"]) for x in r)))

    def tv(t, date, lines, header=None, extra=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": ncc, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA", "invoice_no": None, "invoice_date": date,
             "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value", "costs": None,
             "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                             "job_id": None, "order_line_id": None}, **l) for l in lines]}
        b.update(extra or {})
        return call("POST", "/trade-vouchers", b)["id"]

    # ---- 1. Đơn mua
    po = call("POST", "/orders", {"kind": "PO", "order_no": None, "order_date": F, "delivery_date": "2026-12-10", "partner_id": ncc, "description": "Đơn mua thử", "status": "open",
                                  "currency": "VND", "exchange_rate": 1,
                                  "lines": [{"item_id": vt, "quantity": 100, "unit_price": 50000, "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "warehouse_id": wh},
                                            {"item_id": hh, "quantity": 20, "unit_price": 200000, "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 8, "warehouse_id": wh}]})["id"]
    pol = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{po}")["lines"]}
    o = [x for x in call("GET", f"/orders?kind=PO&from={F}&to={T}") if x["id"] == po][0]
    check(float(o["ordered_qty"]) == 120 and float(o.get("total_amount") or 0) in (0, 9820000), f"đơn mua: 120 đơn vị, tổng 9.820.000 ({o.get('ordered_qty')}, {o.get('total_amount')})")

    # ---- 2. Nhận hàng + hoá đơn đợt 1 theo đơn
    m1 = tv("MH", "2026-12-03", [{"item_id": vt, "quantity": 60, "unit_price": 50000, "vat_rate": 10, "order_line_id": pol[vt]},
                                 {"item_id": hh, "quantity": 20, "unit_price": 200000, "vat_rate": 8, "order_line_id": pol[hh]}], extra={"invoice_no": "0000101", "order_id": po})
    check(postings(m1) == "1331/331:620000 152/331:3000000 1561/331:4000000", f"MH đợt 1: Nợ 152 3tr, 1561 4tr, 1331 620k / Có 331 ({postings(m1)})")
    check(onhand(vt) == (60, 3000000) and onhand(hh) == (20, 4000000), f"tồn sau đợt 1: VT 60 / 3tr, HH 20 / 4tr ({onhand(vt)}, {onhand(hh)})")
    lines = {l["item_id"]: l for l in call("GET", f"/orders/{po}")["lines"]}
    check(float(lines[vt]["delivered_qty"] or 0) == 60 or float(lines[vt]["invoiced_qty"] or 0) == 60, f"đơn mua dòng VT đã nhận 60 (nhận {lines[vt]['delivered_qty']}, hoá đơn {lines[vt]['invoiced_qty']})")

    # ---- 3. Đợt 2: giá lệch đơn (52.000 thay 50.000)
    m2 = tv("MH", "2026-12-05", [{"item_id": vt, "quantity": 40, "unit_price": 52000, "vat_rate": 10, "order_line_id": pol[vt]}], extra={"invoice_no": "0000102", "order_id": po})
    check(postings(m2) == "1331/331:208000 152/331:2080000", f"MH đợt 2: 152 2.080.000, 1331 208.000 ({postings(m2)})")
    check(onhand(vt) == (100, 5080000), f"tồn VT 100 / 5.080.000 ({onhand(vt)})")
    o = [x for x in call("GET", f"/orders?kind=PO&from={F}&to={T}") if x["id"] == po][0]
    check(o["status"] != "open", f"đơn mua nhận đủ 120 / 120: trạng thái tự chuyển khỏi 'đang thực hiện' (đang: {o['status']})")

    # ---- 4. Trả lại 10 kg VT của đợt 2
    src = [x for x in call("GET", f"/trade-vouchers/source-lines?type=TM&partnerId={ncc}&date=2026-12-07") if x["item_id"] == vt]
    s2 = [x for x in src if x.get("voucher_id") == m2 or str(x.get("voucher_no", "")).endswith(sql(f"select voucher_no from vouchers where id = {m2}"))]
    src_line = (s2 or src)[-1]["source_line_id"]
    tm = tv("TM", "2026-12-07", [{"item_id": vt, "quantity": 10, "unit_price": 52000, "vat_rate": 10, "source_line_id": src_line}], header="331", extra={"invoice_no": "0000201"})
    pt = postings(tm)
    check("331/1331:52000" in pt, f"trả lại: Nợ 331 / Có 1331 52.000 ({pt})")
    check(onhand(vt)[0] == 90, f"tồn VT sau trả lại 90 ({onhand(vt)})")
    check(gl("152") == onhand(vt)[1], f"sổ cái 152 = giá trị tồn VT ({gl('152')} / {onhand(vt)[1]})")

    # ---- 5. Giảm giá sau mua cho HH (200.000 + VAT 8%)
    hl = call("GET", f"/trade-vouchers/{m1}")["lines"]
    hline = [l for l in hl if l["item_id"] == hh][0]["id"]
    cp = tv("CP", "2026-12-08", [{"item_id": hh, "quantity": 20, "unit_price": None, "vat_rate": 8, "source_line_id": hline}], header="331",
            extra={"price_only": True, "invoice_no": "0000301", "costs": [{"description": "Giảm giá", "account": None, "partner_id": None, "amount": 200000, "vat_rate": 8}]})
    check(postings(cp) == "331/1331:16000 331/1561:200000", f"giảm giá: Nợ 331 / Có 1561 200.000, Có 1331 16.000 ({postings(cp)})")
    check(onhand(hh) == (20, 3800000) and gl("1561") == 3800000, f"HH 20 / 3.800.000, sổ cái 1561 khớp ({onhand(hh)}, {gl('1561')})")

    # ---- 6. Công nợ
    owe = 7620000 + 2288000 - 572000 - 216000
    check(gl("331", ncc) == -owe, f"sổ cái 331 của NCC1 dư Có {owe:,} ({gl('331', ncc)})")
    pb = [r for r in call("GET", f"/reports/partner-balances?account=331&from={F}&to={T}") if r["partner_id"] == ncc][0]
    check(round(float(pb["closing_credit"])) == owe, f"số dư công nợ theo đối tượng {owe:,} ({pb['closing_credit']})")
    ag = call("GET", f"/reports/debt-aging?account=331&date={T}&partnerId={ncc}&detail=true")
    docs = {d["voucher_id"]: d for d in ag["docs"]}
    check(sum(round(float(d["remaining"])) for d in ag["docs"]) == owe, f"tuổi nợ: tổng còn phải trả theo chứng từ {owe:,} ({[(d['doc_no'], d['remaining']) for d in ag['docs']]})")
    check(m1 in docs and docs[m1].get("due_date", "")[:10] == "2027-01-02", f"hạn trả MH đợt 1 theo điều khoản 30 ngày: 02/01/2027 ({docs.get(m1, {}).get('due_date')})")
    ws = call("GET", f"/debt-settlements/workspace?account=331&partnerId={ncc}")
    inv = {i["voucher_id"]: i for i in ws["invoices"]}
    pay = {p["voucher_id"]: p for p in ws["payments"]}
    check(tm in pay or tm in [s.get("payment_voucher_id") for s in ws["settlements"]], f"trả lại hàng có ở phía 'thanh toán' để đối trừ với hoá đơn (thanh toán: {list(pay)})")

    # ---- 7. Trả tiền: tiền mặt cho đợt 1, chuyển khoản phần còn lại đợt 2
    p1 = call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": ncc, "debt_account": "331", "cash_account": "1111", "bank_account_id": None, "date": "2026-12-10",
                                              "description": None, "items": [{"invoice_voucher_id": m1, "opening_invoice_id": None, "amount": 7620000 - 216000}]})
    check(postings(p1["id"]) == "331/1111:7404000", f"phiếu chi: Nợ 331 / Có 1111 7.404.000 ({postings(p1['id'])})")
    rest = [i for i in call("GET", f"/cash/open-invoices?kind=payment&partnerId={ncc}")["rows"]]
    check(sum(round(float(r["remaining"])) for r in rest) == owe - 7404000, f"còn phải trả {owe - 7404000:,} sau phiếu chi ({[(r['doc_no'], r['remaining']) for r in rest]})")
    items = [{"invoice_voucher_id": r["voucher_id"], "opening_invoice_id": None, "amount": round(float(r["remaining"]))} for r in rest if float(r["remaining"]) > 0]
    if items:
        p2 = call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": ncc, "debt_account": "331", "cash_account": "1121", "bank_account_id": bank, "date": "2026-12-12",
                                                  "description": None, "items": items})
        check(p2.get("voucher_type") == "BN", f"chuyển khoản lập giấy báo nợ ({p2.get('voucher_type')})")
    check(gl("331", ncc) == 0, f"công nợ NCC1 về 0 ({gl('331', ncc)})")
    ag = call("GET", f"/reports/debt-aging?account=331&date={T}&partnerId={ncc}&detail=true")
    check(all(round(float(d["remaining"])) == 0 for d in ag["docs"]) and not [r for r in ag["rows"] if round(float(r["balance"]))], f"tuổi nợ hết ({[(d['doc_no'], d['remaining']) for d in ag['docs']]})")
    ip = call("GET", f"/reports/invoice-payments?account=331&from={F}&to={T}")
    rows = ip["rows"] if isinstance(ip, dict) else ip
    check(all(r.get("status") in ("paid", None) for r in rows if r.get("voucher_id") in (m1, m2)), f"sổ theo dõi thanh toán: hai hoá đơn đã trả ({[(r.get('doc_no'), r.get('status')) for r in rows]})")

    # ---- 8. Thuế đầu vào, đối chiếu kho – sổ cái
    vl = call("GET", f"/tax/vat-list?side=in&from={F}&to={T}")
    vat = 300000 + 320000 + 208000 - 52000 - 16000
    check(round(float(vl["total_vat"])) == vat and gl("1331") == vat, f"bảng kê đầu vào và sổ cái 1331 = {vat:,} ({vl['total_vat']}, {gl('1331')})")
    check({r["vat_rate"] for r in vl["rows"]} >= {10, 8}, f"bảng kê tách thuế suất 10% / 8% ({sorted({r['vat_rate'] for r in vl['rows']})})")
    ss = call("GET", f"/inventory/stock-summary?from={F}&to={T}")
    ssm = {r["item_id"]: r for r in (ss["rows"] if isinstance(ss, dict) else ss)}
    check(round(float(ssm[vt]["close_value"])) == gl("152") and round(float(ssm[hh]["close_value"])) == gl("1561"),
          f"tổng hợp nhập xuất tồn khớp sổ cái 152 / 1561 ({ssm[vt]['close_value']} / {gl('152')}, {ssm[hh]['close_value']} / {gl('1561')})")
    tb = call("GET", f"/reports/trial-balance?from={F}&to={T}&level=99")
    tot = tb["total"]
    check(round(float(tot["closing_debit"])) == round(float(tot["closing_credit"])), f"bảng cân đối tài khoản cân ({tot['closing_debit']} / {tot['closing_credit']})")
    # ---- 9. Trả lại có nhà cung cấp giao bù (304): 5 kg VT của đợt 1 → đơn mở lại còn 5 → nhận hàng giao bù → đơn tự hoàn thành
    sto = lambda: sql(f"select status || '/' || auto_done from orders where id = {po}")
    vline = lambda: [l for l in call("GET", f"/orders/{po}")["lines"] if l["item_id"] == vt][0]
    check(sql(f"select bool_or(order_line_id is not null)::text from trade_lines where voucher_id = {tm}") == "false", "trả lại không giao bù: không gắn đơn mua")
    src = [x for x in call("GET", f"/trade-vouchers/source-lines?type=TM&partnerId={ncc}&date=2026-12-14") if x["item_id"] == vt and x.get("voucher_id") == m1]
    tm2 = tv("TM", "2026-12-14", [{"item_id": vt, "quantity": 5, "unit_price": 50000, "vat_rate": 10, "source_line_id": src[0]["source_line_id"]}], header="331",
             extra={"invoice_no": "0000202", "redeliver": True})
    l = vline()
    check(sto() == "open/false" and float(l["delivered_qty"]) == 95 and float(l["invoiced_qty"]) == 95,
          f"giao bù: đơn mở lại Đang thực hiện, VT đã nhận / đã lập HĐ 95 / 100 ({sto()}, {l['delivered_qty']}, {l['invoiced_qty']})")
    prog = call("GET", f"/reports/order-progress?kind=PO&from={F}&to={T}")
    pr = [r for r in (prog["rows"] if isinstance(prog, dict) else prog) if r.get("order_id") == po]
    check(pr and round(float(pr[0]["remaining_qty"])) == 5, f"tiến độ đơn mua: còn phải nhận 5 ({pr[0]['remaining_qty'] if pr else '?'})")
    m3 = tv("MH", "2026-12-15", [{"item_id": vt, "quantity": 5, "unit_price": 50000, "vat_rate": 10, "order_line_id": pol[vt]}], extra={"invoice_no": "0000103", "order_id": po})
    check(sto() == "done/true", f"nhận hàng giao bù 5: đơn tự hoàn thành lại ({sto()})")
    call("POST", f"/trade-vouchers/{tm2}/unpost")
    check(sto() == "done/true" and float(vline()["delivered_qty"]) == 105, f"bỏ ghi phiếu giao bù: đã nhận 105 > 100, đơn vẫn hoàn thành ({sto()}, {vline()['delivered_qty']})")
    call("POST", f"/trade-vouchers/{tm2}/post")
    call("PUT", f"/orders/{po}/status", {"status": "done"})
    tm3 = tv("TM", "2026-12-16", [{"item_id": vt, "quantity": 2, "unit_price": 50000, "vat_rate": 10, "source_line_id": src[0]["source_line_id"]}], header="331",
             extra={"invoice_no": "0000203", "redeliver": True})
    check(sto() == "open/false", f"đơn đóng tay, trả lại giao bù 2: đơn mở lại để nhận phần giao bù ({sto()})")
    call("DELETE", f"/trade-vouchers/{tm3}")
    check(sto() == "done/true", f"xoá phiếu giao bù: đơn đủ lại, tự hoàn thành ({sto()})")
    call("POST", "/trade-vouchers", {"voucher_type": "CP", "voucher_no": None, "voucher_date": "2026-12-16", "posting_date": "2026-12-16", "partner_id": ncc, "partner_name": None,
                                    "partner_address": None, "contact_person": None, "description": None, "header_account": "331", "invoice_series": None, "invoice_no": "X",
                                    "invoice_date": "2026-12-16", "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                    "cost_method": "value", "costs": None, "price_only": True, "redeliver": True, "lines": []}, expect=400)
    prog = call("GET", f"/reports/order-progress?kind=PO&from={F}&to={T}")
    pr = [r for r in (prog["rows"] if isinstance(prog, dict) else prog) if r.get("order_id") == po]
    check(pr and round(float(pr[0]["remaining_qty"])) == 0, f"tiến độ đơn mua: còn lại 0 sau khi nhận hàng giao bù ({pr[0]['remaining_qty'] if pr else '?'})")
    save()
    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  f"update vouchers set invoice_receipt_id = null where company_id = {cid}; delete from invoice_receipts where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "orders", "items", "warehouses", "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T360'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
