import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live C6: chương trình khuyến mại — chiết khấu % theo nhóm hàng cho nhóm khách, giảm tiền theo tổng hoá đơn, mua 4 tặng 1; áp vào hoá đơn bán
# (chương trình lợi hơn trước, không cộng dồn chiết khấu trên cùng dòng), lưu dòng khuyến mại, hàng tặng giá 0 có giá vốn, báo cáo doanh số theo chương trình.
B = "http://localhost:5190/api"
H = {}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state126.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200):
    headers = dict(H)
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    out = json.loads(txt) if txt and txt[0] in "[{" else txt
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {str(out)[:300] if not ok else ''}")
    if not ok:
        save(); sys.exit(1)
    return out


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def pk(date, debit, credit, amount, desc, t="PK", bank=None):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc,
                                                 "partner_id": None, "job_id": None}]})["id"]


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def hd(partner, lines, date="2026-12-10", expect=200):
    return call("POST", "/trade-vouchers", {"voucher_type": "HD", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": "HD KM", "header_account": "131",
                                            "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None, "order_id": None,
                                            "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "account": None,
                                                       "job_id": None, "order_line_id": None, **x} for x in lines]}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T126", "name": "Don vi thu khuyen mai", "tax_code": None, "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    vip = call("POST", "/partner-groups", {"code": "VIP", "name": "Khach VIP", "is_active": True})["id"]
    kvip = call("POST", "/partners", {"code": "KVIP", "name": "Khach VIP 1", "is_customer": True, "is_supplier": False, "group_id": vip})["id"]
    kle = call("POST", "/partners", {"code": "KLE", "name": "Khach le", "is_customer": True, "is_supplier": False})["id"]
    ncc = call("POST", "/partners", {"code": "NCC", "name": "Nha cung cap", "is_customer": False, "is_supplier": True})["id"]
    g1 = call("POST", "/item-groups", {"code": "G1", "name": "Nhom nuoc", "is_active": True})["id"]
    it = lambda code, group=None: call("POST", "/items", {"code": code, "name": code, "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                                         "cost_method": "average", "group_id": group})["id"]
    IA, IB, IG = it("A", g1), it("B"), it("QUA")
    call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_date": "2026-12-01", "posting_date": "2026-12-01", "partner_id": ncc, "header_account": "331",
                                     "currency": "VND", "exchange_rate": 1, "post": True, "description": "x",
                                     "lines": [{"item_id": i, "warehouse_id": None, "quantity": 100, "unit_price": p, "vat_rate": 10} for i, p in ((IA, 60_000), (IB, 30_000), (IG, 20_000))]})
    promo = lambda **kw: call("POST", "/promotions", {"valid_from": "2026-12-01", "valid_to": "2026-12-31", "is_active": True, "min_qty": 0, "min_amount": 0, **kw}, expect=kw.pop("expect", 200) if False else 200)
    p10 = promo(code="P10", name="Giam 10% nuoc cho VIP", kind="percent", discount_rate=10, item_group_id=g1, min_qty=5, partner_group_id=vip)["id"]
    amt = promo(code="AMT", name="Giam 50k don tu 1tr", kind="amount", discount_amount=50_000, min_amount=1_000_000)["id"]
    gift = promo(code="M4T1", name="Mua 4 A tang 1 qua", kind="gift", item_id=IA, gift_item_id=IG, gift_qty=1, per_qty=4)["id"]
    call("POST", "/promotions", {"code": "BAD", "name": "x", "valid_from": "2026-12-01", "valid_to": "2026-12-31", "kind": "percent", "discount_rate": 0}, expect=400)
    call("POST", "/promotions", {"code": "BAD", "name": "x", "valid_from": "2026-12-01", "valid_to": "2026-12-31", "kind": "percent", "discount_rate": 5, "item_id": IA, "item_group_id": g1}, expect=400)

    lines = [{"item_id": IA, "quantity": 10, "unit_price": 100_000}, {"item_id": IB, "quantity": 5, "unit_price": 50_000}]
    r = call("POST", "/promotions/apply", {"partner_id": kvip, "date": "2026-12-10", "lines": lines})
    check([(d["index"], d["promotion_id"], d["discount_rate"]) for d in r["discounts"]] == [(0, p10, 10)] and [(g["item_id"], g["quantity"]) for g in r["gifts"]] == [(IG, 2)],
          f"khách VIP: 10% cho A (lợi hơn giảm 50k), B còn 250k chưa đủ 1 tr; mua 10 A tặng 2 quà ({r['applied']})")
    r = call("POST", "/promotions/apply", {"partner_id": kle, "date": "2026-12-10", "lines": lines})
    check(sorted(d["discount_amount"] for d in r["discounts"]) == [10_000, 40_000] and [a["code"] for a in r["applied"]] == ["AMT", "M4T1"],
          f"khách lẻ: giảm 50k chia theo tiền hàng (40k + 10k) + tặng quà ({r['applied']})")
    check(call("POST", "/promotions/apply", {"partner_id": kle, "date": "2027-01-05", "lines": lines})["available"] == 0, "ngoài thời gian chương trình: không có chương trình")
    # Ngoại tệ: 4 USD / 2 USD × 25.000 = cùng tiền hàng VND → giảm 50k VND đổi ra USD (1,60 + 0,40).
    usd = [{"item_id": IA, "quantity": 10, "unit_price": 4}, {"item_id": IB, "quantity": 5, "unit_price": 2}]
    r = call("POST", "/promotions/apply", {"partner_id": kle, "date": "2026-12-10", "lines": usd, "currency": "USD", "rate": 25_000})
    check(sorted(d["discount_amount"] for d in r["discounts"]) == [0.4, 1.6], f"hoá đơn USD: giảm 50k VND = 2 USD chia theo tiền hàng ({r['discounts']})")
    call("POST", "/promotions/apply", {"partner_id": kle, "date": "2026-12-10", "lines": usd, "currency": "USD"}, expect=400)

    # Lập hoá đơn bán theo gợi ý khuyến mại cho khách VIP.
    v = hd(kvip, [{**lines[0], "discount_rate": 10, "promotion_id": p10}, lines[1], {"item_id": IG, "quantity": 2, "unit_price": 0, "promotion_id": gift}])["id"]
    got = sql(f"select string_agg(coalesce(promotion_id::text, '-')||'|'||discount_amount::bigint||'|'||amount::bigint||'|'||vat_amount::bigint||'|'||(cost_amount > 0), ' ' order by line_no) from trade_lines where voucher_id = {v}")
    check(got == f"{p10}|100000|1000000|90000|true -|0|250000|25000|true {gift}|0|0|0|true", f"dòng khuyến mại: chiết khấu, hàng tặng giá 0 thuế 0 có giá vốn ({got})")
    cogs = sql(f"select sum(debit)::bigint from ledger_entries where voucher_id = {v} and account like '632%'")
    check(cogs == str(10 * 60_000 + 5 * 30_000 + 2 * 20_000), f"giá vốn gồm hàng tặng ({cogs})")
    rep = {x["code"]: x for x in call("GET", "/reports/promotion-sales?from=2026-12-01&to=2026-12-31")}
    check(rep["P10"]["invoices"] == 1 and rep["P10"]["discount"] == 100_000 and rep["M4T1"]["gift_qty"] == 2 and rep["M4T1"]["gift_cost"] == 40_000
          and rep["AMT"]["invoices"] == 0, "báo cáo doanh số theo chương trình")
    e = hd(kvip, [{**lines[1], "promotion_id": 999999}], expect=400)

    # Đơn đặt hàng: lưu dòng khuyến mại (chiết khấu + hàng tặng), đọc lại có mã chương trình; chương trình lạ → chặn.
    so = lambda ls, expect=200: call("POST", "/orders", {"kind": "SO", "order_no": None, "order_date": "2026-12-10", "delivery_date": None, "partner_id": kvip,
                                                         "description": "SO KM", "status": "open", "lines": ls}, expect=expect)
    oid = so([{"item_id": IA, "description": None, "quantity": 10, "unit_price": 100_000, "discount_rate": 10, "discount_amount": None, "vat_rate": 10, "promotion_id": p10},
              {"item_id": IG, "description": "Hang tang", "quantity": 2, "unit_price": 0, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "promotion_id": gift}])["id"]
    d = call("GET", f"/orders/{oid}")
    check([(l["promotion_id"], l["promotion_code"]) for l in d["lines"]] == [(p10, "P10"), (gift, "M4T1")], "đơn đặt hàng lưu dòng khuyến mại")
    so([{"item_id": IA, "description": None, "quantity": 1, "unit_price": 100_000, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "promotion_id": 999999}], expect=400)
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from promotions where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)
