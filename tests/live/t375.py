import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Hai màn riêng (305): XOÁ NỢ PHẢI THU KHÓ ĐÒI — hoá đơn đầu kỳ quá hạn nhiều năm → trích dự phòng → màn Xoá nợ (bù bằng dự phòng + phần vào 6426,
# đối trừ đích danh, quyết định, lý do) → sổ theo dõi nợ đã xoá → thu hồi (Nợ 1121 / Có 711) → huỷ thu hồi, huỷ xoá nợ; và DỰ PHÒNG GIẢM GIÁ HÀNG TỒN KHO —
# mua, bán → bảng tính tại 31/12 (giá gốc, giá bán gần nhất) → nhập giá trị thuần → trích Nợ 632 / Có 2294 → B01 [149] → năm sau bán hết → hoàn nhập;
# huỷ lần lập sau cùng. Các phép kiểm không dừng ở lỗi đầu. Chạy: python tests/live/t375.py run | clean. Đơn vị T375.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state375.json")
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
if step == "run":
    cid = call("POST", "/companies", {"code": "T375", "name": "Đơn vị thử xoá nợ, dự phòng hàng tồn", "tax_code": "0109876575", "address": "1 Đường Thử, Hà Nội", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    bank = call("POST", "/bank-accounts", {"code": "VCB", "account_no": "0011002275", "bank_name": "VCB", "branch": None, "gl_account": "1121", "currency": "VND", "is_active": True})["id"]
    P = lambda code, name, **k: call("POST", "/partners", {"code": code, "name": name, "is_active": True, **k})["id"]
    k2, ncc, kh = P("KH2", "Khách phá sản", is_customer=True), P("NCC1", "Nhà cung cấp", is_supplier=True), P("KH1", "Khách hàng", is_customer=True)
    I = lambda code, name: call("POST", "/items", {"code": code, "name": name, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    h1, h2 = I("HH1", "Hàng lỗi mốt"), I("HH2", "Hàng bán chạy")

    def gl(acc, partner=None, to=None):
        p = f" and partner_id = {partner}" if partner else ""
        d = f" and posting_date <= '{to}'" if to else ""
        led = float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {cid} and account like '{acc}%'{p}{d}") or 0)
        opn = float(sql(f"select coalesce(sum(debit - credit), 0) from opening_balances where company_id = {cid} and account like '{acc}%'{p}") or 0)
        return round(led + opn)

    def postings(vid):
        return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || amount::bigint, ' ' order by debit_account, credit_account, amount) "
                   f"from voucher_lines where voucher_id = {vid}")

    def tv(t, date, lines, partner, header=None):
        b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None, "partner_address": None,
             "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if t == "HD" else None, "invoice_no": None,
             "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "cost_method": "value",
             "costs": None, "lines": [dict({"warehouse_id": wh, "to_warehouse_id": None, "description": None, "discount_rate": None, "discount_amount": None, "account": None,
                                            "job_id": None, "order_line_id": None, "vat_rate": 10}, **l) for l in lines]}
        return call("POST", "/trade-vouchers", b)["id"]

    O = lambda acc, debit=0, credit=0, partner=None: call("POST", "/opening-balances", {"account": acc, "partner_id": partner, "debit": debit, "credit": credit,
                                                                                         "debit_fc": 0, "credit_fc": 0, "currency": None})
    OI = lambda p, no, d, due, amt: call("POST", "/opening-invoices", {"id": None, "account": "131", "partner_id": p, "invoice_no": no, "invoice_date": d, "due_date": due,
                                                                       "amount": amt, "note": None})
    fin = lambda code, frm, to: {l["code"]: round(float(l["current"] or 0)) for l in call("GET", f"/reports/financial?code={code}&from={frm}&to={to}")["lines"] if l["code"]}

    # =============================== A. XOÁ NỢ PHẢI THU KHÓ ĐÒI
    O("131", 56000000, partner=k2); O("1121", 500000000); O("4111", credit=556000000)
    OI(k2, "0000001", "2023-05-01", "2023-06-01", 6000000)      # quá hạn > 3 năm: 100%
    OI(k2, "0000002", "2025-02-01", "2025-03-01", 40000000)     # > 1 năm: 50%
    OI(k2, "0000003", "2025-12-01", "2026-05-01", 10000000)     # > 6 tháng: 30%
    r = call("POST", "/ar/provision", {"date": "2026-11-30", "expense_account": None, "provision_account": None})
    check(postings(r["id"]) == "6426/2293:29000000", f"trích dự phòng 30/11: 6 + 20 + 3 = 29tr ({postings(r['id'])})")

    c = call("GET", f"/ar/write-offs/candidates?date=2026-12-10&account=131")
    docs = {d["doc_no"]: d for d in c["docs"]}
    check(round(float(c["provision_balance"])) == 29000000 and sorted(docs) == ["0000001", "0000002", "0000003"]
          and [round(float(docs[k]["provision"])) for k in ("0000001", "0000002", "0000003")] == [6000000, 20000000, 3000000],
          f"khoản có thể xoá 10/12: 3 hoá đơn KH2, dự phòng theo tuổi nợ 6tr / 20tr / 3tr, số dư 2293 29tr ({c['provision_balance']}, {sorted(docs)})")
    oi = lambda no: docs[no]["opening_invoice_id"]
    base = {"date": "2026-12-10", "account": "131", "partner_id": k2, "decision_no": "05/QĐ-XLN", "decision_date": "2026-12-08",
            "reason": "Khách hàng đã có quyết định tuyên bố phá sản", "provision_account": None, "expense_account": None, "description": None}
    item = lambda no, amt, used: {"invoice_voucher_id": None, "opening_invoice_id": oi(no), "amount": amt, "provision_used": used}
    call("POST", "/ar/write-offs", dict(base, reason=" ", items=[item("0000001", 6000000, 6000000)]), expect=400)
    call("POST", "/ar/write-offs", dict(base, items=[item("0000001", 7000000, 6000000)]), expect=400)                    # quá số còn nợ
    call("POST", "/ar/write-offs", dict(base, items=[item("0000001", 6000000, 6000000), item("0000002", 40000000, 24000000)]), expect=400)   # quá số dư 2293
    call("POST", "/ar/write-offs", dict(base, decision_date="2026-12-11", items=[item("0000001", 6000000, 6000000)]), expect=400)
    print("OK  chặn: thiếu lý do, xoá quá số còn nợ, dùng quá dự phòng, quyết định sau ngày xoá")
    w = call("POST", "/ar/write-offs", dict(base, items=[item("0000001", 6000000, 6000000), item("0000002", 40000000, 20000000)]))
    check(postings(w["id"]) == "2293/131:6000000 2293/131:20000000 6426/131:20000000",
          f"xoá nợ: Nợ 2293 6tr + 20tr (bù bằng dự phòng), Nợ 6426 20tr / Có 131 ({postings(w['id'])})")
    check(gl("131", k2) == 10000000 and gl("2293") == -3000000, f"KH2 còn 10tr, 2293 còn 3tr ({gl('131', k2)}, {gl('2293')})")
    ag = call("GET", "/reports/debt-aging?account=131&date=2026-12-31")
    rows = {r["partner_code"]: round(float(r["balance"])) for r in ag["rows"]}
    c2 = call("GET", "/ar/write-offs/candidates?date=2026-12-31&account=131")
    check(rows.get("KH2") == 10000000 and [d["doc_no"] for d in c2["docs"]] == ["0000003"], f"tuổi nợ KH2 10tr, chỉ còn hoá đơn 0000003 ({rows}, {[d['doc_no'] for d in c2['docs']]})")
    pv = call("GET", "/ar/provision?date=2026-12-31")
    check(round(float(pv["required"])) == 3000000 and round(float(pv["existing"])) == 3000000, f"dự phòng 31/12: cần 3tr = đang có 3tr ({pv['required']}, {pv['existing']})")
    call("DELETE", f"/vouchers/{w['id']}", expect=400)
    print("OK  phiếu xoá nợ không xoá được ở màn chứng từ")
    book = {b["doc_no"]: b for b in call("GET", "/ar/write-offs")}
    b2 = book["0000002"]
    check(len(book) == 2 and round(float(b2["expense"])) == 20000000 and b2["track_until"][:10] == "2036-12-10" and b2["decision_no"] == "05/QĐ-XLN",
          f"sổ theo dõi: 2 khoản, 0000002 vào chi phí 20tr, theo dõi đến 10/12/2036 ({b2['expense']}, {b2['track_until']})")

    # Thu hồi 5tr của 0000002 năm 2027
    call("POST", f"/ar/write-offs/{b2['id']}/recover", {"date": "2027-03-01", "amount": 41000000, "cash_account": "1121", "bank_account_id": bank}, expect=400)
    call("POST", f"/ar/write-offs/{b2['id']}/recover", {"date": "2026-12-01", "amount": 5000000, "cash_account": "1121", "bank_account_id": bank}, expect=400)
    rc = call("POST", f"/ar/write-offs/{b2['id']}/recover", {"date": "2027-03-01", "amount": 5000000, "cash_account": "1121", "bank_account_id": bank})
    vt = sql(f"select voucher_type from vouchers where id = {rc['id']}")
    check(postings(rc["id"]) == "1121/711:5000000" and vt == "BC", f"thu hồi: giấy báo có Nợ 1121 / Có 711 5tr ({vt} {postings(rc['id'])})")
    b2 = {b["doc_no"]: b for b in call("GET", "/ar/write-offs")}["0000002"]
    check(round(float(b2["recovered"])) == 5000000 and round(float(b2["outstanding"])) == 35000000, f"0000002 đã thu hồi 5tr, còn theo dõi 35tr ({b2['recovered']}, {b2['outstanding']})")
    call("DELETE", f"/ar/write-offs/voucher/{w['id']}", expect=400)
    call("DELETE", f"/ar/write-offs/recoveries/{b2['recoveries'][0]['id']}", expect=204)
    call("DELETE", f"/ar/write-offs/voucher/{w['id']}", expect=204)
    check(gl("131", k2) == 56000000 and gl("711") == 0 and sql(f"select count(*) from bad_debt_writeoffs where company_id = {cid}") == "0"
          and sql(f"select count(*) from debt_settlements where company_id = {cid}") == "0",
          f"huỷ thu hồi rồi huỷ xoá nợ: KH2 về 56tr, 711 về 0, hết bản ghi và đối trừ ({gl('131', k2)}, {gl('711')})")
    w = call("POST", "/ar/write-offs", dict(base, items=[item("0000001", 6000000, 6000000)]))
    check(gl("131", k2) == 50000000, f"xoá lại 0000001: KH2 còn 50tr ({gl('131', k2)})")

    # =============================== B. DỰ PHÒNG GIẢM GIÁ HÀNG TỒN KHO
    tv("MH", "2026-11-10", [{"item_id": h1, "quantity": 100, "unit_price": 1000000}, {"item_id": h2, "quantity": 50, "unit_price": 200000}], ncc, header="331")
    tv("HD", "2026-12-05", [{"item_id": h1, "quantity": 10, "unit_price": 950000}], kh, header="131")
    p = call("GET", "/inventory-provisions/plan?date=2026-12-31")
    L = {l["code"]: l for l in p["lines"]}
    check(p["cost_dirty_from"] is not None, f"cảnh báo chưa tính giá xuất kho ({p['cost_dirty_from']})")
    call("POST", "/inventory/recalc-cost", {"from": "2026-11-01", "to": "2026-11-30"})
    call("POST", "/inventory/recalc-cost", {"from": "2026-12-01", "to": "2026-12-31"})
    p = call("GET", "/inventory-provisions/plan?date=2026-12-31")
    L = {l["code"]: l for l in p["lines"]}
    check(p["cost_dirty_from"] is None and round(float(L["HH1"]["quantity"])) == 90 and round(float(L["HH1"]["cost"])) == 90000000
          and round(float(L["HH2"]["cost"])) == 10000000 and round(float(L["HH1"]["last_sale_price"])) == 950000 and L["HH1"]["nrv_price"] is None,
          f"bảng tính 31/12: HH1 90 cái 90tr (giá bán gần nhất 950.000), HH2 10tr ({L['HH1']['quantity']}, {L['HH1']['cost']}, {L['HH1']['last_sale_price']})")
    call("POST", "/inventory-provisions", {"date": "2026-12-31", "lines": [{"item_id": 999999, "nrv_price": 1}]}, expect=400)
    call("POST", "/inventory-provisions", {"date": "2026-12-31", "lines": [{"item_id": h1, "nrv_price": -1}]}, expect=400)
    r1 = call("POST", "/inventory-provisions", {"date": "2026-12-31", "note": "Hàng lỗi mốt",
                                                 "lines": [{"item_id": h1, "nrv_price": 850000, "basis": "Giá bán 900.000 − chi phí bán 50.000"}, {"item_id": h2, "nrv_price": 250000}]})
    check(round(float(r1["required"])) == 13500000 and postings(r1["voucher_id"]) == "632/2294:13500000",
          f"trích dự phòng: HH1 90 × (1.000.000 − 850.000) = 13,5tr, HH2 không giảm giá; Nợ 632 / Có 2294 ({r1['required']}, {postings(r1['voucher_id'])})")
    r1b = call("POST", "/inventory-provisions", {"date": "2026-12-31", "lines": [{"item_id": h1, "nrv_price": 850000}]})
    check(r1b["voucher_id"] is None and round(float(r1b["difference"])) == 0, f"lập lại cùng số: không chênh lệch, không lập phiếu ({r1b})")
    call("DELETE", f"/vouchers/{r1['voucher_id']}", expect=400)
    p = call("GET", "/inventory-provisions/plan?date=2026-12-31")
    L = {l["code"]: l for l in p["lines"]}
    check(round(float(L["HH1"]["nrv_price"])) == 850000 and round(float(p["existing"])) == 13500000, f"mở lại: giá trị thuần gợi ý 850.000, số dư 2294 13,5tr ({L['HH1']['nrv_price']}, {p['existing']})")
    b01 = fin("B01", "2026-01-01", "2026-12-31")
    check(b01.get("149") == -13500000 and b01.get("137") == -23000000 and b01.get("270") == b01.get("440"),
          f"B01 31/12: dự phòng giảm giá hàng tồn kho [149] (13,5tr), dự phòng phải thu [137] (29tr − 6tr dùng khi xoá lại 0000001 = 23tr), cân ({b01.get('149')}, {b01.get('137')})")
    call("POST", "/inventory-provisions", {"date": "2026-12-30", "lines": []}, expect=400)
    print("OK  chặn: mặt hàng không còn tồn, giá trị thuần âm, lập trước lần đã lập, xoá phiếu ở màn chứng từ")

    # 2027: bán hết HH1 → hoàn nhập
    tv("HD", "2027-01-20", [{"item_id": h1, "quantity": 90, "unit_price": 880000}], kh, header="131")
    call("POST", "/inventory/recalc-cost", {"from": "2027-01-01", "to": "2027-01-31"})
    p = call("GET", "/inventory-provisions/plan?date=2027-01-31")
    codes = [l["code"] for l in p["lines"]]
    call("POST", "/inventory-provisions", {"date": "2027-01-31", "lines": [{"item_id": h1, "nrv_price": 850000}]}, expect=400)
    r2 = call("POST", "/inventory-provisions", {"date": "2027-01-31", "lines": [{"item_id": h2, "nrv_price": 250000}]})
    check(codes == ["HH2"] and round(float(r2["difference"])) == -13500000 and postings(r2["voucher_id"]) == "2294/632:13500000",
          f"31/01/2027 hết HH1: hoàn nhập Nợ 2294 / Có 632 13,5tr ({codes}, {postings(r2['voucher_id'])})")
    runs = call("GET", "/inventory-provisions")
    call("DELETE", f"/inventory-provisions/{runs[-1]['id']}", expect=400)
    call("DELETE", f"/inventory-provisions/{runs[0]['id']}", expect=204)
    check(gl("2294") == -13500000 and sql(f"select count(*) from vouchers where id = {r2['voucher_id']}") == "0",
          f"huỷ lần lập sau cùng: xoá phiếu hoàn nhập, 2294 về (13,5tr) ({gl('2294')})")
    tb = call("GET", "/reports/trial-balance?from=2026-01-01&to=2027-01-31&level=99")["total"]
    check(round(float(tb["closing_debit"])) == round(float(tb["closing_credit"])), "bảng cân đối tài khoản cân")

    print(f"\nTỔNG KẾT: {len(bad)} phép kiểm không đạt")
    for b in bad: print("  - " + b)

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from inventory_provisions where company_id = {cid}; delete from bad_debt_writeoffs where company_id = {cid}; "
                  f"delete from debt_settlements where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("vouchers", "opening_invoices", "opening_balances", "item_openings", "items", "warehouses",
                                                                                   "partners", "bank_accounts", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    if sql("select count(*) from companies where code = 'T375'") == "0" and os.path.exists(SP):
        os.remove(SP)
    print("đã dọn")
