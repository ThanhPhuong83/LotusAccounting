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

if step == "retained":
    st = call("GET", "/period-end/status?year=2026&month=1")
    print([j["job"] for j in st["jobs"]])
    st2 = call("GET", "/period-end/status?year=2026&month=2")
    assert "retained" not in [j["job"] for j in st2["jobs"]]
    p = call("GET", "/period-end/preview?job=retained&year=2026&month=1")
    print(p)
    call("POST", "/period-end/run", {"job": "retained", "year": 2026, "month": 2}, 400)
    r = call("POST", "/period-end/run", {"job": "retained", "year": 2026, "month": 1})
    print(r)
    if r["voucher_id"]:
        call("POST", f"/vouchers/{r['voucher_id']}/post", {}, (400, 404, 405, 409))
    call("POST", "/period-end/undo", {"job": "retained", "year": 2026, "month": 1})

if step == "asset":
    partners = call("GET", "/partners")
    sup = next(p for p in partners if p.get("is_supplier"))
    a = call("POST", "/assets", {"kind": "fixed", "code": "TTEST1", "name": "May thu", "asset_account": "2112", "dep_account": "2141",
                                 "expense_account": "6424", "original_cost": 31000000, "start_date": "2026-01-11", "months": 10,
                                 "accumulated_opening": 0, "prorate_by_day": True})
    aid = a["id"]
    call("POST", f"/assets/{aid}/increase", {"date": "2026-01-11", "credit_account": "331", "partner_id": None, "vat_amount": 3100000, "vat_rate": 10}, 400)
    inc = call("POST", f"/assets/{aid}/increase", {"date": "2026-01-11", "credit_account": "331", "partner_id": sup["id"], "vat_amount": 3100000, "vat_rate": 10})
    call("POST", f"/assets/{aid}/increase", {"date": "2026-01-11", "credit_account": "331", "partner_id": sup["id"]}, 409)
    v = call("GET", f"/vouchers/{inc['voucher_id']}")
    print([(l["debit_account"], l["credit_account"], l["amount"], l["vat_rate"], l["vat_base"]) for l in v["lines"]], v["header"]["voucher_no"])
    call("PUT", f"/vouchers/{inc['voucher_id']}", {**{"voucher_type": "TS", "voucher_date": "2026-01-11", "post": True, "lines": []}}, 400)
    call("DELETE", f"/vouchers/{inc['voucher_id']}", None, 400)
    vl = call("GET", "/tax/vat-list?side=in&from=2026-01-01&to=2026-01-31")
    print([(r["voucher_no"], r["vat_rate"], r["net"], r["vat"]) for r in vl["rows"] if r["voucher_no"] == v["header"]["voucher_no"]])
    # đổi nguyên giá khi đã ghi tăng → chặn
    row = next(x for x in call("GET", "/assets?kind=fixed") if x["id"] == aid)
    body = {k: row[k] for k in ["kind", "code", "name", "category", "asset_account", "dep_account", "expense_account", "department", "job_id",
                                "original_cost", "months", "accumulated_opening", "disposal_date", "note", "prorate_by_day"]}
    body["start_date"] = row["start_date"][:10]
    call("PUT", f"/assets/{aid}", {**body, "original_cost": 32000000}, 400)
    for m in (1, 2):
        p = call("GET", f"/period-end/preview?job=depreciation&year=2026&month={m}")
        call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": m})
    sched = call("GET", "/assets/schedule?kind=fixed&year=2026")
    s = next(x for x in sched if x["id"] == aid)
    print("schedule", [x["amount"] for x in s["months"]][:4], s["year_total"])
    # ghi giảm khi đã chạy tháng sau → chặn; chưa chạy tháng 2 → chặn (thử ở bước khác)
    call("POST", f"/assets/{aid}/disposal/preview", {"date": "2026-02-10"}, 400)
    pv = call("POST", f"/assets/{aid}/disposal/preview", {"date": "2026-03-16"})
    print(pv)
    d = call("POST", f"/assets/{aid}/disposal", {"date": "2026-03-16"})
    call("POST", f"/assets/{aid}/disposal", {"date": "2026-03-16"}, 409)
    call("PUT", f"/assets/{aid}", {**body, "disposal_date": "2026-03-20"}, 400)
    p3 = call("GET", "/period-end/preview?job=depreciation&year=2026&month=3")
    call("POST", "/period-end/run", {"job": "depreciation", "year": 2026, "month": 3})
    call("DELETE", f"/assets/{aid}/disposal", None, 400)
    st = call("GET", "/period-end/status?year=2026&month=3")
    print("stale m3", [(j["job"], j["stale"]) for j in st["jobs"] if j["job"] == "depreciation"])
    b09 = call("GET", "/reports/financial-notes?from=2026-01-01&to=2026-03-31")
    tscd = next(x for x in b09["sections"] if x["no"] == "4")
    print("B09 TSCD", [(r["label"], r["values"][0]) for r in tscd["rows"]])
    print("sections", [x["no"] for x in b09["sections"]])
    for code in ("B01", "B03", "B03I"):
        f = call("GET", f"/reports/financial?code={code}&from=2026-01-01&to=2026-03-31")
        print(code, f["check"], f["warnings"])
    print("ids", aid, inc["voucher_id"], d["voucher_id"])

if step == "cleanup":
    aid = int(sys.argv[2])
    for m in (3, 2, 1):
        call("POST", "/period-end/undo", {"job": "depreciation", "year": 2026, "month": m}, (200, 404))
    call("DELETE", f"/assets/{aid}", None, 409)
    call("DELETE", f"/assets/{aid}/disposal")
    call("DELETE", f"/assets/{aid}/increase")
    call("DELETE", f"/assets/{aid}")

if step == "vat":
    v = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_date": "2026-01-20", "description": "Thu thue ghi tay", "currency": "VND",
                                   "exchange_rate": 1, "post": True, "lines": [
                                       {"debit_account": "6427", "amount": 1000000},
                                       {"debit_account": "1331", "amount": 80000, "vat_rate": 8, "vat_base": 1000000}]})
    vl = call("GET", "/tax/vat-list?side=in&from=2026-01-01&to=2026-01-31")
    print([(r["voucher_no"], r["vat_rate"], r["net"], r["vat"], r["manual"]) for r in vl["rows"] if r["manual"]])
    rt = call("GET", "/tax/vat-return?from=2026-01-01&to=2026-01-31")
    print(rt["values"]["23"], rt["values"]["24"], rt["warnings"])
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_date": "2026-01-20", "currency": "VND", "exchange_rate": 1, "post": False,
                               "lines": [{"debit_account": "6427", "credit_account": "1111", "amount": 1, "vat_rate": 10}]}, 400)
    call("POST", f"/vouchers/{v['id']}/unpost", {}, (200, 404, 405))
    call("DELETE", f"/vouchers/{v['id']}")

if step == "retained2":
    kc = call("POST", "/period-end/run", {"job": "closing", "year": 2026, "month": 12})
    print("KC", kc)
    p = call("GET", "/period-end/preview?job=retained&year=2027&month=1")
    print(p)
    r = call("POST", "/period-end/run", {"job": "retained", "year": 2027, "month": 1})
    v = call("GET", f"/vouchers/{r['voucher_id']}")
    print(v["header"]["voucher_no"], v["header"]["voucher_date"], [(l["debit_account"], l["credit_account"], l["amount"]) for l in v["lines"]])
    call("DELETE", f"/vouchers/{r['voucher_id']}", None, 400)
    st = call("GET", "/period-end/status?year=2027&month=1")
    print([(j["job"], j["stale"]) for j in st["jobs"]][:1])
    b01 = call("GET", "/reports/financial?code=B01&from=2027-01-01&to=2027-01-31")
    print({l["code"]: (l["current"], l["previous"]) for l in b01["lines"] if l["code"] in ("421a", "421b", "270", "440")})
    call("POST", "/period-end/undo", {"job": "retained", "year": 2027, "month": 1})
    call("POST", "/period-end/undo", {"job": "closing", "year": 2026, "month": 12})
