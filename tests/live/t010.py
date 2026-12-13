import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"Content-Type": "application/json", "X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state010.json")
PSQL = r"C:\Program Files\PostgreSQL\17\bin\psql.exe"


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, raw=False):
    req = urllib.request.Request(B + path, method=method, headers=H,
                                 data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req) as r:
            code, data = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, data = e.code, e.read()
    txt = data.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:260] if not ok or code >= 400 else ''}")
    if not ok:
        save()
        sys.exit(1)
    if raw:
        return data
    return json.loads(txt) if txt and txt[0] in "[{" else None


st = json.load(open(SP)) if os.path.exists(SP) else {"vouchers": [], "items": [], "einv": False}


def save():
    json.dump(st, open(SP, "w"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def ln(item, qty, price=None, vat=None, wh=1, src=None, opening=None, to=None):
    return {"item_id": item, "warehouse_id": wh, "to_warehouse_id": to, "description": None, "quantity": qty, "unit_price": price,
            "discount_rate": None, "discount_amount": None, "vat_rate": vat, "account": None, "job_id": None, "order_line_id": None,
            "source_line_id": src, "source_opening_id": opening}


def doc(t, date, partner, lines, header=None, costs=None, post=True, currency="VND", rate=1, inv=None):
    return {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": f"Thu 010 {t}", "header_account": header,
            "invoice_series": None, "invoice_no": inv, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0,
            "post": post, "lines": lines, "currency": currency, "exchange_rate": rate, "cost_method": "value", "costs": costs}


def new(t, *a, **k):
    r = call("POST", "/trade-vouchers", doc(t, *a, **k))
    st["vouchers"].append(r["id"]); save()
    d = call("GET", f"/trade-vouchers/{r['id']}")
    d["id"], d["voucher_no"] = r["id"], d["header"]["voucher_no"]
    return d


def bad(t, *a, **k):
    call("POST", "/trade-vouchers", doc(t, *a, **k), 400)


def get(v):
    return call("GET", f"/trade-vouchers/{v['id']}")  # chi tiết: header + lines


def item(code, method):
    body = {"code": code, "name": f"Hang thu {method}", "unit": "Cai", "item_type": "goods", "group_id": None, "inventory_account": None,
            "revenue_account": None, "cogs_account": None, "expense_account": None, "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
            "min_stock": 0, "cost_method": method, "barcode": None, "note": None, "is_active": True}
    r = call("POST", "/items", body)
    st["items"].append(r["id"]); save()
    return r["id"]


def postings(v):
    return sorted((l["debit_account"], l["credit_account"], float(l["amount_vnd"])) for l in v.get("postings", v.get("voucher_lines", [])))


def check(label, got, want):
    flag = "OK " if abs(float(got) - float(want)) < 0.005 else "BAD"
    print(f"{flag} {label}: {got} (mong đợi {want})")
    if flag == "BAD":
        save(); sys.exit(1)


if step == "einv":
    hu = st["hu"]
    sql("update companies set tax_code = '0100109106', address = '1 Duong Thu, Ha Noi' where id = 1 and tax_code is null and address is null")
    st["company_patched"] = True; save()
    e = call("POST", "/einvoices/prepare", {"voucher_id": hu})
    st["einv"] = True; save()
    r = call("POST", f"/einvoices/{e['id']}/issue")
    print("  phát hành:", {k: r.get(k) for k in ("status", "invoice_no", "serial")} if isinstance(r, dict) else r)
    xml = call("GET", f"/einvoices/{e['id']}/xml", raw=True).decode("utf-8")
    import re
    for tag in ("DVTTe", "TGia", "DGia", "ThTien", "TgTCThue", "TgTThue", "TgTTTBSo"):
        print(f"  {tag}: {re.findall(rf'<{tag}>([^<]*)</{tag}>', xml)[:3]}")
    assert "<ThTien>361.65</ThTien>" in xml, "ThTien phải giữ cent"
    assert "<TgTTTBSo>397.82</TgTTTBSo>" in xml, "tổng thanh toán phải giữ cent"
    pdf = call("GET", f"/einvoices/{e['id']}/pdf", raw=True)
    print("  PDF bytes:", len(pdf), pdf[:5])
    open(os.path.join(os.path.dirname(SP), "hd_usd.pdf"), "wb").write(pdf)
    print("XONG einv")

elif step == "lot2":
    sp = st["items"][2]
    s2 = new("MH", "2026-05-04", 4, [ln(sp, 2, 7000000, wh=2)], header="331")     # lô thứ hai nhập thẳng KHO2
    lot1 = st["lot1"]
    bad("HD", "2026-05-08", 1, [ln(sp, 1, 9000000, 10, wh=2, src=lot1)], header="131")   # KHO2 còn hàng nhưng lô 1 không ở đó
    h = new("HD", "2026-05-08", 1, [ln(sp, 1, 9000000, 10, wh=2, src=s2["lines"][0]["id"])], header="131")
    check("HD lô 2 ở KHO2", h["lines"][0]["cost_amount"], 7000000)
    print("XONG lot2")

elif step == "lot3":
    sp = st["items"][2]
    s3 = new("MH", "2026-05-09", 4, [ln(sp, 2, 8000000, wh=1)], header="331")     # lô 3 ở KHO1; KHO2 còn 1 cái của lô 2
    bad("HD", "2026-05-10", 1, [ln(sp, 1, 9000000, 10, wh=2, src=s3["lines"][0]["id"])], header="131")
    print("XONG lot3")

elif step == "run":
    fifo = item("TFIFO2", "fifo")
    avg = item("TAVG2", "average")
    sp = item("TDD2", "specific")

    # ---------- 1. Chi phí mua về sau khi đã bán một phần (FIFO)
    m1 = new("MH", "2026-05-04", 4, [ln(fifo, 10, 100000)], header="331")
    h1 = new("HD", "2026-05-10", 1, [ln(fifo, 6, 200000, 10)], header="131")
    check("HD1 giá vốn", h1["lines"][0]["cost_amount"], 600000)
    bad("CP", "2026-05-03", 2, [ln(fifo, 0, src=m1["lines"][0]["id"])], header="331",
        costs=[{"description": "Cuoc", "amount": 200000, "vat_rate": 10}])          # trước ngày nhập
    cp = new("CP", "2026-05-12", 2, [ln(fifo, 0, src=m1["lines"][0]["id"])], header="331",
             costs=[{"description": "Cuoc", "amount": 200000, "vat_rate": 10}], inv="0000888")
    l = cp["lines"][0]
    check("CP đã bán trước", l["sold_qty"], 6)
    check("CP vào giá vốn", l["expensed_cost"], 120000)
    check("CP vào kho", l["cost_amount"], 80000)
    print("  bút toán CP:", sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint, ', ' order by line_no) from voucher_lines where voucher_id={cp['id']}"))
    h2 = new("HD", "2026-05-15", 1, [ln(fifo, 4, 200000, 10)], header="131")
    check("HD2 giá vốn (4 × 120.000)", h2["lines"][0]["cost_amount"], 480000)
    call("POST", "/inventory/recalc-cost", {"from": "2026-05-01", "to": "2026-05-31"})
    check("sau tính lại HD1", get(h1)["lines"][0]["cost_amount"], 600000)
    check("sau tính lại HD2", get(h2)["lines"][0]["cost_amount"], 480000)
    check("sau tính lại CP vào giá vốn", get(cp)["lines"][0]["expensed_cost"], 120000)
    check("tồn giá trị FIFO", sql(f"select coalesce(sum(value_in-value_out),0) from stock_entries where item_id={fifo}"), 0)

    # ---------- 2. Bình quân: chi phí về sau khi đã bán hết một phần
    a1 = new("MH", "2026-05-04", 4, [ln(avg, 10, 100000)], header="331")
    ha = new("HD", "2026-05-08", 1, [ln(avg, 7, 200000, 10)], header="131")
    cpa = new("CP", "2026-05-12", 2, [ln(avg, 0, src=a1["lines"][0]["id"])], header="331", costs=[{"description": "Boc xep", "amount": 100000}])
    check("CP bình quân đã bán", cpa["lines"][0]["sold_qty"], 7)
    check("CP bình quân vào giá vốn", cpa["lines"][0]["expensed_cost"], 70000)

    # ---------- 3. Trả lại hàng mua theo giá nhập thực tế
    m3 = new("MH", "2026-05-20", 4, [ln(avg, 10, 100000)], header="331", costs=[{"description": "Cuoc", "account": "331", "partner_id": 2, "amount": 50000}])
    check("MH3 giá nhập gồm cước", m3["lines"][0]["cost_amount"], 1050000)
    tm = new("TM", "2026-05-22", 4, [ln(avg, 2, 100000, 10, src=m3["lines"][0]["id"])], header="331")
    check("TM giá trị kho xuất (2 × 105.000)", tm["lines"][0]["cost_amount"], 210000)
    print("  bút toán TM:", sql(f"select string_agg(debit_account||'/'||credit_account||' '||amount_vnd::bigint, ', ' order by line_no) from voucher_lines where voucher_id={tm['id']}"))
    check("TM chênh lệch 632", sql(f"select coalesce(sum(amount_vnd),0) from voucher_lines where voucher_id={tm['id']} and debit_account='632'"), 10000)
    tf = new("TM", "2026-05-22", 4, [ln(fifo, 1, 90000, 10)], header="331", post=False)   # FIFO hết hàng → giữ nháp chỉ để xem giá
    call("DELETE", f"/trade-vouchers/{tf['id']}"); st["vouchers"].remove(tf["id"]); save()

    # ---------- 4. Chuyển kho mang lô (đích danh)
    s1 = new("MH", "2026-05-04", 4, [ln(sp, 3, 5000000, wh=1)], header="331")
    lot = s1["lines"][0]["id"]
    st["lot1"] = lot; save()
    bad("HD", "2026-05-06", 1, [ln(sp, 1, 9000000, 10, wh=2, src=lot)], header="131")        # lô chưa ở KHO2
    bad("CK", "2026-05-05", None, [ln(sp, 1, wh=1, to=2)])                                     # chuyển kho thiếu lô
    ck = new("CK", "2026-05-05", None, [ln(sp, 2, wh=1, to=2, src=lot)])
    check("CK giá trị lô", ck["lines"][0]["cost_amount"], 10000000)
    lots = call("GET", f"/inventory/lots?itemId={sp}&date=2026-05-31")
    print("  lô theo kho:", [(x["warehouse_code"], float(x["warehouse_remaining"])) for x in lots])
    hs = new("HD", "2026-05-06", 1, [ln(sp, 2, 9000000, 10, wh=2, src=lot)], header="131")
    check("HD lô ở KHO2", hs["lines"][0]["cost_amount"], 10000000)
    bad("HD", "2026-05-07", 1, [ln(sp, 1, 9000000, 10, wh=2, src=lot)], header="131")        # KHO2 hết lô
    call("POST", f"/trade-vouchers/{ck['id']}/unpost", {}, 400)                             # bỏ chuyển kho → KHO2 âm lô
    call("DELETE", f"/trade-vouchers/{ck['id']}", None, 400)
    hk1 = new("HD", "2026-05-07", 1, [ln(sp, 1, 9000000, 10, wh=1, src=lot)], header="131")   # 1 cái còn ở KHO1
    check("HD lô ở KHO1", hk1["lines"][0]["cost_amount"], 5000000)

    # ---------- 5. Hoá đơn điện tử USD qua nhà cung cấp giả lập
    had = sql("select count(*) from einvoice_settings where company_id=1")
    st["einv_settings_existed"] = had != "0"; save()
    if had == "0":
        call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                           "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    hu = new("HD", "2026-05-25", 1, [ln(avg, 3, 120.55, 10)], header="131", currency="USD", rate=25400)
    st["hu"] = hu["id"]; save()
    print("XONG")

elif step == "clean":
    if st.get("einv"):
        ids = ",".join(map(str, st["vouchers"]))
        print(sql(f"delete from einvoice_events where einvoice_id in (select id from einvoices where voucher_id in ({ids})); "
                  f"delete from einvoices where voucher_id in ({ids})"))
    if not st.get("einv_settings_existed", True):
        print(sql("delete from einvoice_settings where company_id=1; delete from einvoice_connections where company_id=1 "
                  "and not exists (select 1 from einvoices e where e.connection_id = einvoice_connections.id)"))
    if st.get("company_patched"):
        print(sql("update companies set tax_code = null, address = null where id = 1 and tax_code = '0100109106'"))
    for v in reversed(st["vouchers"]):
        call("POST", f"/trade-vouchers/{v}/unpost", {}, (200, 404))
        call("DELETE", f"/trade-vouchers/{v}", None, (200, 404))
    for i in st["items"]:
        call("DELETE", f"/items/{i}", None, (200, 404))
    os.remove(SP)
