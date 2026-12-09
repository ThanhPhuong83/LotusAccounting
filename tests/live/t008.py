import json, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}


def call(method, path, body=None, expect=200):
    req = urllib.request.Request(B + path, method=method, headers=H,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode()
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode()
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:220] if not ok or code >= 400 else ''}")
    if not ok:
        sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]

step = sys.argv[1]
ST = "/state008.json"
import os
SP = os.path.dirname(os.path.abspath(__file__)) + ST

def trade(t, date, partner, header, rate, lines, costs=None, method="value"):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu {t} USD", "header_account": header,
            "invoice_series": None, "invoice_no": None, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": True, "lines": lines, "currency": "USD", "exchange_rate": rate, "cost_method": method, "costs": costs}

def ln(item, qty, price, vat=None, wh=1):
    return {"item_id": item, "warehouse_id": wh if item not in (6, 7) else None, "to_warehouse_id": None, "description": None, "quantity": qty,
            "unit_price": price, "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None}

def postings(vid):
    d = call("GET", f"/trade-vouchers/{vid}")
    return d

if step == "run":
    st = {}
    # validation
    call("POST", "/trade-vouchers", {**trade("NK", "2026-03-05", None, "154", 25000, [ln(1, 1, 10)]), "currency": "USD"}, 400)
    call("POST", "/trade-vouchers", trade("HD", "2026-03-05", 1, "131", 25000, [ln(1, 1, 10)], costs=[{"description": "x", "account": "3311", "partner_id": None, "amount": 10}]), 400)
    call("POST", "/trade-vouchers", trade("MH", "2026-03-05", 4, "331", 0, [ln(1, 1, 10)]), 400)
    mh = call("POST", "/trade-vouchers", trade("MH", "2026-03-05", 4, "331", 25000,
        [ln(1, 10, 100), ln(5, 30, 100, 10), {**ln(6, 1, 50), "account": "6427"}],
        costs=[{"description": "Cuoc van chuyen", "account": "331", "partner_id": 5, "amount": 1000001},
               {"description": "Thue nhap khau", "account": "3333", "partner_id": None, "amount": 400000}]))
    st["mh"] = mh["id"]
    d = postings(mh["id"])
    print("MH header", d["header"]["voucher_no"], d["header"]["currency"], d["header"]["exchange_rate"], d["header"]["total_amount"], d["header"]["total_amount_vnd"])
    for l in d["lines"]: print("  line", l["item_code"], l["amount"], l["net_vnd"], l["vat_vnd"], l["extra_cost"], l["cost_amount"])
    for p in d["postings"]: print("  post", p["debit_account"], p["credit_account"], p["amount"], p["partner_code"])
    print("  costs", [(c["account"], c["partner_code"], c["amount"]) for c in d["costs"]])
    hd = call("POST", "/trade-vouchers", trade("HD", "2026-03-10", 1, "131", 25200, [ln(1, 2, 150.5, 10)]))
    st["hd"] = hd["id"]
    d = postings(hd["id"])
    print("HD", d["header"]["voucher_no"], d["header"]["total_amount"], d["header"]["total_amount_vnd"])
    for l in d["lines"]: print("  line", l["item_code"], l["amount"], l["vat_amount"], l["net_vnd"], l["vat_vnd"], l["cost_amount"])
    for p in d["postings"]: print("  post", p["debit_account"], p["credit_account"], p["amount"], p["partner_code"])
    tot = float(d["header"]["total_amount"])
    pk = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-03-20", "posting_date": "2026-03-20",
        "partner_id": None, "partner_name": None, "partner_address": None, "contact_person": None, "description": "Thu USD KH001",
        "currency": "USD", "exchange_rate": 25300, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
        "lines": [{"debit_account": "1122", "credit_account": "131", "amount": tot, "description": "Thu USD", "partner_id": 1, "job_id": None}]})
    st["pk"] = pk["id"]
    call("POST", "/exchange-rates", {"currency": "USD", "rate_date": "2026-03-31", "rate": 25500})
    json.dump(st, open(SP, "w"))
    pv = call("GET", "/period-end/preview?job=fx&year=2026&month=3")
    print("preview", json.dumps(pv, ensure_ascii=False)[:1500])
    r1 = call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 3})
    print("run1", r1)
    st["fx"] = True; json.dump(st, open(SP, "w"))
    v1 = call("GET", f"/vouchers/{r1['voucher_id']}")
    print("TG lines", [(l["debit_account"], l["credit_account"], l["amount"]) for l in v1["lines"]])
    pv2 = call("GET", "/period-end/preview?job=fx&year=2026&month=3")
    print("preview2", [(l.get("debit_account"), l.get("credit_account"), l.get("amount")) for l in pv2.get("lines", [])], pv2.get("stale"))
    r2 = call("POST", "/period-end/run", {"job": "fx", "year": 2026, "month": 3})
    v2 = call("GET", f"/vouchers/{r2['voucher_id']}")
    print("TG rerun", [(l["debit_account"], l["credit_account"], l["amount"]) for l in v2["lines"]])
    for code in ("B03", "B03I"):
        f = call("GET", f"/reports/financial?code={code}&from=2026-03-01&to=2026-03-31")
        print(code, [(l["code"], l["current"]) for l in f["lines"] if l["code"] in ("01", "04", "05", "08", "16", "20", "50", "60", "61", "70")], f.get("check"))
    lines = call("GET", "/trade-vouchers/lines?type=HD&from=2026-03-01&to=2026-03-31")
    print("bang ke", [(r["voucher_no"], r["currency"], r["total_amount"], r.get("gross_profit")) for r in (lines if isinstance(lines, list) else lines.get("rows", []))][:5])

if step == "clean":
    st = json.load(open(SP)) if os.path.exists(SP) else {}
    if st.get("fx"):
        call("POST", "/period-end/undo", {"job": "fx", "year": 2026, "month": 3}, (200, 400))
    if "pk" in st:
        call("DELETE", f"/vouchers/{st['pk']}", None, (200, 400, 404))
    for k in ("hd", "mh"):
        if k in st:
            call("POST", f"/trade-vouchers/{st[k]}/unpost", {}, (200, 400, 404))
            call("DELETE", f"/trade-vouchers/{st[k]}", None, (200, 404))
    rates = call("GET", "/exchange-rates?currency=USD")
    for r in rates:
        if str(r["rate_date"]).startswith("2026-03-31"):
            call("DELETE", f"/exchange-rates/{r['id']}")
    os.remove(SP) if os.path.exists(SP) else None
